using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Editor.Roads.GeNa
{
/// <summary>
/// Optional GeNa Pro bridge. Reflection keeps BSCCityBuilder independent from
/// GeNa's predefined Unity assembly and lets the base package compile without it.
/// </summary>
[RoadMeshEngine(
    EngineId,
    "GeNa Pro Roads",
    "Crea una spline GeNa dalla rete City Builder. GeNa resta opzionale e la rete logica non viene modificata.",
    Order = 100)]
public sealed class GeNaRoadMeshGenerationEngine :
    IRoadMeshGenerationEngine,
    IRoadMeshGenerationEngineEditorUI
{
    public const string EngineId = "bsc.gena-pro-road-mesh";
    private const string OutputName = "Generated Roads (GeNa Pro)";
    private const string BuildingOutputName = "Generated Roads (GeNa Pro) - Building";
    private const float MinimumPointDistance = 0.001f;
    private bool isProfileGroupBuild;
    private string profileGroupOutputName;
    private GeNaRoadProfileMapping profileGroupMapping;

    private sealed class CurveControlOverride
    {
        public object curve;
        public Vector3 controlPointA;
        public Vector3 controlPointB;
    }

    private sealed class RoundaboutRing
    {
        public RoadJunctionBuildData junction;
        public readonly List<RoundaboutRingNode> nodes = new List<RoundaboutRingNode>();
    }

    private sealed class RoadProfileGroup
    {
        public RoadProfile profile;
        public readonly List<RoadPathBuildData> paths = new List<RoadPathBuildData>();
    }

    /// <summary>Incrocio tra tipi di strada diversi: contorno dell'asfalto e punti in cui fermare le strade.</summary>
    private sealed class MixedJunctionPlan
    {
        public RoadJunctionBuildData junction;
        public RoadPathBuildData dominant;
        public EffectiveRoadSettings dominantSettings;
        public List<Vector2> outline;
        /// <summary>Quote attorno al nodo, prese dalle strade che arrivano (null: piano alla quota del nodo).</summary>
        public JunctionHeightField heights;
        /// <summary>
        /// Solo per le svolte a due strade: i due bordi dell'asfalto da un ramo all'altro (relativi al nodo).
        /// L'angolo diventa un pezzo di strada con le UV di GeNa, non una toppa d'incrocio.
        /// </summary>
        public List<Vector2> bendSideA, bendSideB;
        public readonly List<(int segmentId, bool atStart, float distance)> trims =
            new List<(int, bool, float)>();
    }

    private sealed class EffectiveRoadSettings
    {
        public UnityEngine.Object roadProfile;
        public float width;
        /// <summary>Allargamento per lato sotto il marciapiede, già compreso in <see cref="width"/>.</summary>
        public float sidewalkOverlap;
        public bool smoothSpline;
        public float smoothStrength;
        public bool levelIntersectionTangents;
        public float intersectionSize;
        public bool useSlopedCrossSection;
        public bool conformToGround;
        public float groundAttractDistance;
        public bool addCollider;
        public bool raycastTerrainOnly;
        public bool splitAtTerrains;
        public bool castShadows;
        public bool receiveShadows;
        public bool attachCarveExtension;
        public float carveShoulder;
        public bool attachClearTreesExtension;
        public bool attachClearDetailsExtension;
        public bool attachClearCollidersExtension;
        public bool attachTerrainTextureExtension;
        public int terrainTexturePrototypeIndex;
    }

    private sealed class RoundaboutRingNode
    {
        public int nodeId;
        public Vector3 position;
        public float angle;
    }

    private sealed class RoundaboutArmChange
    {
        public int pathIndex;
        public bool atStart;
        public List<Vector3> points;
        public RoundaboutRingNode ringNode;
    }

    private static readonly Dictionary<string, Type> ResolvedTypes =
        new Dictionary<string, Type>(StringComparer.Ordinal);
    private static readonly HashSet<RoadProfile> ExpandedProfileMappings =
        new HashSet<RoadProfile>();

    private static readonly string[] SplineTypeNames =
    {
        "GeNa.Core.Spline",
        "GeNa.Core.GeNaSpline"
    };

    public RoadMeshBuildResult Build(RoadNetworkBuildRequest request)
    {
        var result = new RoadMeshBuildResult();
        if (request == null || request.outputParent == null)
        {
            result.messages.Add("Richiesta di generazione non valida.");
            return result;
        }

        List<RoadPathBuildData> validPaths = CollectValidPaths(request.paths);
        if (validPaths.Count == 0)
        {
            result.messages.Add("La rete non contiene segmenti stradali validi.");
            return result;
        }

        GeNaRoadMeshSettings settings = request.sourceManager != null
            ? request.sourceManager.GetGeNaRoadMeshSettings()
            : new GeNaRoadMeshSettings();
        EnsureProfileMappings(settings, validPaths, request.sourceManager);
        if (!isProfileGroupBuild && CountRoadProfileGroups(validPaths) > 1)
        {
            return BuildMultipleProfileGroups(request, validPaths, settings);
        }

        // Incroci e svolte nette (gli angoli di un isolato): le strade si fermano prima del nodo e una
        // superficie raccordata come il marciapiede copre il nodo. Con più tipi di strada lo fa
        // BuildMultipleProfileGroups prima di dividere i gruppi.
        var bendPlans = new List<MixedJunctionPlan>();
        if (!isProfileGroupBuild)
        {
            bendPlans = PlanMixedJunctions(request, validPaths, settings, onlyMixedProfiles: false);
            validPaths = TrimPathsAtMixedJunctions(validPaths, bendPlans, result);
        }

        List<RoundaboutRing> roundaboutRings;
        validPaths = PrepareRoundabouts(validPaths, request, out roundaboutRings, result);

        Type splineType = FindType(SplineTypeNames);
        Type roadExtensionType = FindType("GeNa.Core.GeNaRoadExtension");
        if (splineType == null || roadExtensionType == null)
        {
            result.messages.Add(
                "GeNa Pro non è disponibile. Verificare che il package sia importato e privo di errori di compilazione.");
            return result;
        }

        GeNaRoadProfileMapping mapping = profileGroupMapping ??
            FindProfileMapping(settings, validPaths[0].profile);
        EffectiveRoadSettings effective = ResolveRoadSettings(settings, mapping, validPaths);
        GameObject outputRoot = null;
        GameObject splineObject = null;
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Generate GeNa Roads");

        try
        {
            outputRoot = new GameObject(isProfileGroupBuild
                ? profileGroupOutputName + " - Building"
                : BuildingOutputName);
            CityGeneratedUndo.RegisterCreated(outputRoot, "Generate GeNa Roads");
            outputRoot.transform.SetParent(request.outputParent, false);
            RoadMeshGeneratedOutput marker = outputRoot.AddComponent<RoadMeshGeneratedOutput>();
            marker.Initialize(EngineId);

            string splineName = string.IsNullOrWhiteSpace(request.cityName)
                ? "City Road Network"
                : request.cityName + " Road Network";
            Component spline = CreateGeNaSpline(splineType, splineName);
            if (spline == null)
            {
                throw new InvalidOperationException(
                    "GeNaSpline.CreateSpline non ha restituito una spline valida.");
            }

            // Costruzione deterministica: evita smoothing intermedi mentre la
            // topologia è ancora incompleta e non piega i bracci dentro il nodo.
            SetProperty(spline, "AutoSmooth", false);
            SetProperty(spline, "SmoothIntersections", false);

            splineObject = spline.gameObject;
            CityGeneratedUndo.RegisterCreated(splineObject, "Create GeNa Road Spline");
            CityGeneratedUndo.SetParent(
                splineObject.transform,
                outputRoot.transform,
                "Parent GeNa Road Spline");
            float width = effective.width;
            AttachOptionalTerrainExtensions(spline, width, effective, result);

            object roadExtension = AddExtension(spline, roadExtensionType);
            if (roadExtension == null)
            {
                throw new InvalidOperationException("GeNa non ha creato la Road Extension.");
            }

            SetProperty(roadExtension, "Width", width);
            SetProperty(roadExtension, "IntersectionSize",
                effective.intersectionSize);
            SetProperty(roadExtension, "UseSlopedCrossSection",
                effective.useSlopedCrossSection);
            SetProperty(roadExtension, "ConformToGround", effective.conformToGround);
            SetProperty(roadExtension, "GroundAttractDistance",
                effective.groundAttractDistance);
            SetProperty(roadExtension, "AddRoadCollider", effective.addCollider);
            SetProperty(roadExtension, "RaycastTerrainOnly", effective.raycastTerrainOnly);
            SetProperty(roadExtension, "SplitAtTerrains", effective.splitAtTerrains);
            SetProperty(roadExtension, "CastShadows", effective.castShadows);
            SetProperty(roadExtension, "ReceiveShadows", effective.receiveShadows);
            ApplyRoadProfile(roadExtension, roadExtensionType, effective.roadProfile);
            // Senza profilo scelto GeNa usa il suo predefinito: gli angoli prendono l'asfalto d'incrocio da lì,
            // non il materiale del tipo di strada (diverso, si vedrebbe come una toppa).
            var usedProfile = roadExtensionType.GetProperty("RoadProfile")?.GetValue(roadExtension, null)
                as UnityEngine.Object;
            foreach (MixedJunctionPlan plan in bendPlans)
                if (plan.dominantSettings.roadProfile == null) plan.dominantSettings.roadProfile = usedProfile;

            MethodInfo createNode = FindMethodWithRequiredPrefix(
                splineType, "CreateNewNode", typeof(Vector3));
            MethodInfo addCurve = FindMethodWithRequiredPrefix(
                splineType, "AddCurve", null, null);
            MethodInfo updateSpline = FindParameterlessMethod(splineType, "UpdateSpline");
            MethodInfo refreshNodeCurves = FindParameterlessMethod(
                splineType, "RefreshNodeToCurveDictionary");
            if (createNode == null || addCurve == null || updateSpline == null)
            {
                throw new MissingMethodException(
                    "La versione installata di GeNa non espone CreateNewNode, AddCurve o UpdateSpline.");
            }

            var endpointNodes = new Dictionary<int, object>();
            var controlOverrides = new List<CurveControlOverride>();
            int curvesCreated = 0;
            // I tratti dritti restano dritti, sull'asse dei segmenti (marciapiedi, cordoli e lotti lo seguono).
            // Dove si incontrano solo due strade dritte la spline non passa per il nodo: i due tratti si fermano
            // poco prima e una curva corta raccorda l'angolo.
            Dictionary<int, float> cuts = CornerCuts(
                CollectCornerDirections(validPaths, roundaboutRings), CornerCutLength(effective));
            var cornerEnds = new Dictionary<int, List<(object node, Vector3 point, Vector3 vertex)>>();
            foreach (RoadPathBuildData path in validPaths)
            {
                if (path.hasBezierControls)
                {
                    object previous = GetOrCreateEndpoint(
                        endpointNodes, path.startNodeId, path.points[0], spline, createNode);
                    object next = GetOrCreateEndpoint(
                        endpointNodes,
                        path.endNodeId,
                        path.points[path.points.Count - 1],
                        spline,
                        createNode);
                    object curve = InvokeWithOptionalArguments(addCurve, spline, previous, next);
                    controlOverrides.Add(new CurveControlOverride
                    {
                        curve = curve,
                        controlPointA = path.controlPointA,
                        controlPointB = path.controlPointB
                    });
                    curvesCreated++;
                }
                else
                {
                    int last = path.points.Count - 1;
                    var points = new List<Vector3>(path.points);
                    bool cutStart = CornerCut(path, true, cuts, out Vector3 startPoint);
                    bool cutEnd = CornerCut(path, false, cuts, out Vector3 endPoint);
                    Vector3 startVertex = points[0], endVertex = points[last];
                    if (cutStart) points[0] = startPoint;
                    if (cutEnd) points[last] = endPoint;

                    object previous = cutStart
                        ? CornerEnd(cornerEnds, path.startNodeId, startPoint, startVertex, spline, createNode)
                        : GetOrCreateEndpoint(endpointNodes, path.startNodeId, points[0], spline, createNode);
                    for (int i = 1; i <= last; i++)
                    {
                        object next = i < last
                            ? InvokeWithOptionalArguments(createNode, spline, points[i])
                            : cutEnd
                                ? CornerEnd(cornerEnds, path.endNodeId, endPoint, endVertex, spline, createNode)
                                : GetOrCreateEndpoint(endpointNodes, path.endNodeId, points[i], spline, createNode);
                        object curve = InvokeWithOptionalArguments(addCurve, spline, previous, next);
                        Vector3 chord = points[i] - points[i - 1];
                        controlOverrides.Add(new CurveControlOverride
                        {
                            curve = curve,
                            controlPointA = points[i - 1] + chord / 3f,
                            controlPointB = points[i] - chord / 3f
                        });
                        previous = next;
                        curvesCreated++;
                    }
                }
                result.roadsGenerated++;
            }

            // Raccordi: una curva tra i due tratti che si fermano prima dell'angolo, con le maniglie verso il nodo.
            foreach (KeyValuePair<int, List<(object node, Vector3 point, Vector3 vertex)>> pair in cornerEnds)
            {
                if (pair.Value.Count != 2) continue; // non succede: CornerCuts decide per nodo, non per tratto
                CornerControls(pair.Value[0].point, pair.Value[0].vertex, pair.Value[1].point,
                    out Vector3 controlA, out Vector3 controlB);
                object curve = InvokeWithOptionalArguments(addCurve, spline, pair.Value[0].node, pair.Value[1].node);
                controlOverrides.Add(new CurveControlOverride
                {
                    curve = curve,
                    controlPointA = controlA,
                    controlPointB = controlB
                });
                curvesCreated++;
            }

            curvesCreated += AddRoundaboutCurves(
                roundaboutRings,
                endpointNodes,
                spline,
                createNode,
                addCurve,
                controlOverrides);

            // GeNa classifica le intersezioni dalla relazione nodo -> curve.
            // Ricostruirla esplicitamente evita che una rete creata interamente
            // via API venga processata con la cache dell'editor ancora vuota.
            refreshNodeCurves?.Invoke(spline, null);

            // Niente Smooth di GeNa: arrotonda l'intera catena di curve e sposta l'asfalto fuori
            // dall'asse dei segmenti (fino a metri su un anello). Ogni curva ha le sue maniglie:
            // dritte, Bezier del City Builder, archi delle rotatorie, raccordi agli angoli.
            ApplyCurveControlOverrides(controlOverrides);
            refreshNodeCurves?.Invoke(spline, null);
            if (effective.levelIntersectionTangents)
            {
                MethodInfo levelIntersections = FindParameterlessMethod(
                    roadExtension.GetType(), "LevelIntersectionTangents");
                if (levelIntersections != null)
                {
                    levelIntersections.Invoke(roadExtension, null);
                }
                else
                {
                    result.messages.Add(
                        "La versione GeNa installata non supporta il livellamento automatico delle intersezioni.");
                }
            }

            // UpdateSpline already calls PreExecute/Execute for active extensions.
            // Calling the extension again creates the complete road mesh twice.
            updateSpline.Invoke(spline, null);
            LowerRoadSurface(spline, updateSpline, outputRoot, validPaths, result);

            int generatedMeshCount = CountGeneratedMeshes(outputRoot);
            if (generatedMeshCount == 0)
            {
                throw new InvalidOperationException(
                    "GeNa ha creato la spline ma non ha prodotto mesh stradali. Verificare il GeNa Road Profile.");
            }

            result.junctionsGenerated = CountJunctions(request);
            result.roundaboutsGenerated = roundaboutRings.Count;
            result.succeeded = true;
            result.messages.Add(
                "Spline GeNa creata con " + curvesCreated + " curve e " +
                generatedMeshCount + " mesh valide.");
            if ((mapping != null && mapping.overrideRoadWidth) ||
                (mapping == null && settings.overrideRoadWidth))
            {
                result.messages.Add(
                    "Larghezza GeNa sovrascritta a " + width.ToString("0.##") + " m.");
            }
            else
            {
                AddWidthWarning(validPaths, width - 2f * effective.sidewalkOverlap, result);
                if (effective.sidewalkOverlap > 0f)
                {
                    result.messages.Add(
                        "Carreggiata GeNa allargata di " + effective.sidewalkOverlap.ToString("0.##") +
                        " m per lato sotto il marciapiede.");
                }
            }
            if (!isProfileGroupBuild)
            {
                AddProfileWarning(validPaths, result);
            }
            if (roundaboutRings.Count > 0)
            {
                result.messages.Add(
                    "Rotonde convertite in anelli spline: " + roundaboutRings.Count + ".");
            }

            if (!isProfileGroupBuild)
            {
                int bends = BuildMixedJunctionSurfaces(bendPlans, outputRoot.transform, result);
                if (bends > 0)
                    result.messages.Add(bends + " incroci e angoli costruiti raccordati al cordolo.");
                ClearExistingOutput(request, outputRoot);
                AddCityDetails(request, outputRoot, settings, result);
            }
            outputRoot.name = isProfileGroupBuild ? profileGroupOutputName : OutputName;
            result.outputRoot = outputRoot;
            EditorUtility.SetDirty(splineObject);
            if (request.sourceManager != null)
            {
                EditorUtility.SetDirty(request.sourceManager);
                EditorUtility.SetDirty(request.sourceManager.GetRoadMeshSettingsOwner());
            }
            Undo.CollapseUndoOperations(undoGroup);
            return result;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (splineObject != null &&
                (outputRoot == null || !splineObject.transform.IsChildOf(outputRoot.transform)))
            {
                CityGeneratedUndo.Destroy(splineObject);
            }
            if (outputRoot != null)
            {
                CityGeneratedUndo.Destroy(outputRoot);
            }
            result.outputRoot = null;
            result.succeeded = false;
            result.messages.Add("Errore GeNa: " + Unwrap(exception).Message);
            Undo.CollapseUndoOperations(undoGroup);
            return result;
        }
    }

    /// <summary>
    /// GeNa genera solo la carreggiata: marciapiedi, cordoli (ed eventualmente segnaletica) vengono
    /// dalla geometria del City Builder, con larghezze e materiali dei tipi di strada.
    /// </summary>
    private static void AddCityDetails(RoadNetworkBuildRequest request, GameObject outputRoot,
        GeNaRoadMeshSettings settings, RoadMeshBuildResult result)
    {
        if (outputRoot == null || settings == null || (!settings.generateSidewalks && !settings.generateMarkings))
        {
            return;
        }
        int created;
        if (settings.generateSidewalks)
        {
            created = DefaultRoadMeshGenerationEngine.BuildDetailObjects(
                request, outputRoot.transform, result, settings.generateMarkings);
        }
        else
        {
            // Solo segnaletica: si escludono marciapiedi e cordoli dopo la costruzione.
            created = DefaultRoadMeshGenerationEngine.BuildDetailObjects(
                request, outputRoot.transform, result, true);
            Transform details = outputRoot.transform.Find("RoadDetails");
            if (details != null)
            {
                for (int i = details.childCount - 1; i >= 0; i--)
                {
                    Transform child = details.GetChild(i);
                    if (child.name.StartsWith(RoadDetailKind.Sidewalk.ToString()) ||
                        child.name.StartsWith(RoadDetailKind.Curb.ToString()))
                    {
                        UnityEngine.Object.DestroyImmediate(child.gameObject);
                        created--;
                    }
                }
            }
        }
        if (created > 0)
        {
            result.messages.Add("Marciapiedi e dettagli del City Builder: " + created + " oggetti.");
        }
        else if (settings.generateSidewalks)
        {
            result.messages.Add("Nessun marciapiede generato: i tipi di strada non hanno larghezza o materiale del marciapiede.");
        }
    }

    public bool Clear(RoadNetworkBuildRequest request)
    {
        if (request == null || request.outputParent == null)
        {
            return false;
        }
        return ClearExistingOutput(request, null);
    }

    private RoadMeshBuildResult BuildMultipleProfileGroups(
        RoadNetworkBuildRequest request,
        List<RoadPathBuildData> validPaths,
        GeNaRoadMeshSettings settings)
    {
        var result = new RoadMeshBuildResult();
        // A tutti gli incroci (anche tra strade dello stesso tipo) e alle svolte nette le strade si fermano al
        // bordo della superficie d'incrocio: gli incroci di GeNa hanno un raccordo loro, diverso da quello dei
        // marciapiedi, e la loro linea di bordo finirebbe sotto gli angoli del marciapiede.
        List<MixedJunctionPlan> mixedPlans = PlanMixedJunctions(request, validPaths, settings, onlyMixedProfiles: false);
        List<RoadPathBuildData> groupPaths = TrimPathsAtMixedJunctions(validPaths, mixedPlans, result);
        var groups = new List<RoadProfileGroup>();
        for (int i = 0; i < groupPaths.Count; i++)
        {
            RoadPathBuildData path = groupPaths[i];
            RoadProfileGroup group = groups.FirstOrDefault(item =>
                ReferenceEquals(item.profile, path.profile));
            if (group == null)
            {
                group = new RoadProfileGroup { profile = path.profile };
                groups.Add(group);
            }
            group.paths.Add(path);
        }

        GameObject outputRoot = null;
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Generate GeNa Roads By Profile");
        try
        {
            outputRoot = new GameObject(BuildingOutputName);
            CityGeneratedUndo.RegisterCreated(outputRoot, "Generate GeNa Roads By Profile");
            outputRoot.transform.SetParent(request.outputParent, false);
            outputRoot.AddComponent<RoadMeshGeneratedOutput>().Initialize(EngineId);

            for (int i = 0; i < groups.Count; i++)
            {
                RoadProfileGroup group = groups[i];
                string displayName = group.profile != null
                    ? group.profile.GetDisplayName()
                    : "Profilo predefinito";
                GeNaRoadProfileMapping mapping = FindProfileMapping(settings, group.profile);
                var groupRequest = new RoadNetworkBuildRequest
                {
                    cityName = request.cityName,
                    outputRootName = request.outputRootName,
                    outputParent = outputRoot.transform,
                    sourceManager = request.sourceManager,
                    paths = group.paths,
                    junctions = request.junctions
                };
                var groupEngine = new GeNaRoadMeshGenerationEngine
                {
                    isProfileGroupBuild = true,
                    profileGroupOutputName = "Strade - " + displayName,
                    profileGroupMapping = mapping
                };
                RoadMeshBuildResult groupResult = groupEngine.Build(groupRequest);
                if (groupResult == null || !groupResult.succeeded)
                {
                    string details = groupResult != null
                        ? string.Join("\n", groupResult.messages)
                        : "nessun risultato restituito";
                    throw new InvalidOperationException(
                        "Generazione del tipo '" + displayName + "' non riuscita: " + details);
                }
                result.roadsGenerated += groupResult.roadsGenerated;
                result.roundaboutsGenerated += groupResult.roundaboutsGenerated;
                result.messages.Add(
                    displayName + ": " + group.paths.Count + " segmenti, profilo GeNa " +
                    ((mapping != null && mapping.geNaRoadProfile != null)
                        ? mapping.geNaRoadProfile.name
                        : "fallback") + ".");
                for (int messageIndex = 0; messageIndex < groupResult.messages.Count; messageIndex++)
                {
                    string message = groupResult.messages[messageIndex];
                    if (!string.IsNullOrWhiteSpace(message) &&
                        (message.Contains("Rotonda") || message.Contains("non supporta") ||
                         message.Contains("non disponibile")))
                    {
                        result.messages.Add(displayName + ": " + message);
                    }
                }
            }

            int mixedJunctionCount = BuildMixedJunctionSurfaces(
                mixedPlans, outputRoot.transform, result);
            int meshCount = CountGeneratedMeshes(outputRoot);
            if (meshCount == 0)
            {
                throw new InvalidOperationException(
                    "Le spline dei profili sono state create ma non contengono mesh valide.");
            }

            // I raccordi sono dettagli di mesh, non nuove strade logiche.
            result.roadsGenerated = CollectValidPaths(request.paths).Count;
            result.junctionsGenerated = CountJunctions(request);
            ClearExistingOutput(request, outputRoot);
            AddCityDetails(request, outputRoot, settings, result);
            outputRoot.name = OutputName;
            result.outputRoot = outputRoot;
            result.succeeded = true;
            result.messages.Insert(0,
                groups.Count + " tipi di strada generati in spline GeNa separate (" +
                meshCount + " mesh).");
            if (mixedJunctionCount > 0)
            {
                result.messages.Add(
                    mixedJunctionCount +
                    " incroci e svolte costruiti con angoli raccordati al cordolo.");
            }
            if (request.sourceManager != null)
            {
                EditorUtility.SetDirty(request.sourceManager);
                EditorUtility.SetDirty(request.sourceManager.GetRoadMeshSettingsOwner());
            }
            Undo.CollapseUndoOperations(undoGroup);
            return result;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (outputRoot != null)
            {
                CityGeneratedUndo.Destroy(outputRoot);
            }
            result.outputRoot = null;
            result.succeeded = false;
            result.messages.Add("Errore GeNa multi-profilo: " + Unwrap(exception).Message);
            Undo.CollapseUndoOperations(undoGroup);
            return result;
        }
    }

    private static int CountRoadProfileGroups(IReadOnlyList<RoadPathBuildData> paths)
    {
        var profiles = new List<RoadProfile>();
        for (int i = 0; i < paths.Count; i++)
        {
            RoadProfile profile = paths[i].profile;
            if (!profiles.Any(item => ReferenceEquals(item, profile)))
            {
                profiles.Add(profile);
            }
        }
        return profiles.Count;
    }

    private static void EnsureProfileMappings(
        GeNaRoadMeshSettings settings,
        IReadOnlyList<RoadPathBuildData> paths,
        CityManager manager)
    {
        if (settings.profileMappings == null)
        {
            settings.profileMappings = new List<GeNaRoadProfileMapping>();
        }

        bool changed = false;
        for (int i = 0; i < paths.Count; i++)
        {
            RoadProfile profile = paths[i].profile;
            if (profile == null || FindProfileMapping(settings, profile) != null)
            {
                continue;
            }
            if (!changed && manager != null)
            {
                Undo.RecordObject(manager.GetRoadMeshSettingsOwner(), "Add GeNa Road Profile Mappings");
            }
            settings.profileMappings.Add(CreateProfileMapping(profile, settings));
            changed = true;
        }
        if (changed && manager != null)
        {
            EditorUtility.SetDirty(manager.GetRoadMeshSettingsOwner());
        }
    }

    internal static GeNaRoadProfileMapping CreateProfileMapping(
        RoadProfile profile,
        GeNaRoadMeshSettings settings)
    {
        return new GeNaRoadProfileMapping
        {
            cityRoadProfile = profile,
            geNaRoadProfile = settings.roadProfile,
            roadWidth = profile != null
                ? Mathf.Max(0.5f, profile.roadWidth)
                : Mathf.Max(0.5f, settings.roadWidth),
            smoothSpline = settings.smoothSpline,
            smoothStrength = settings.smoothStrength,
            levelIntersectionTangents = settings.levelIntersectionTangents,
            intersectionSize = settings.intersectionSize,
            useSlopedCrossSection = settings.useSlopedCrossSection,
            conformToGround = settings.conformToGround,
            groundAttractDistance = settings.groundAttractDistance,
            addCollider = settings.addCollider,
            raycastTerrainOnly = settings.raycastTerrainOnly,
            splitAtTerrains = settings.splitAtTerrains,
            castShadows = settings.castShadows,
            receiveShadows = settings.receiveShadows,
            attachCarveExtension = settings.attachCarveExtension,
            carveShoulder = settings.carveShoulder,
            attachClearTreesExtension = settings.attachClearTreesExtension,
            attachClearDetailsExtension = settings.attachClearDetailsExtension,
            attachClearCollidersExtension = settings.attachClearCollidersExtension,
            attachTerrainTextureExtension = settings.attachTerrainTextureExtension,
            terrainTexturePrototypeIndex = settings.terrainTexturePrototypeIndex
        };
    }

    private static void EnsureProfileMappingsFromCity(
        CityManager manager,
        GeNaRoadMeshSettings settings)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null)
        {
            return;
        }
        var profiles = new List<RoadProfile>();
        CityPalette palette = data.GetPalette();
        if (palette != null && palette.RoadProfiles != null)
        {
            for (int i = 0; i < palette.RoadProfiles.Count; i++)
            {
                RoadProfile profile = palette.RoadProfiles[i];
                if (profile != null && !profiles.Contains(profile)) profiles.Add(profile);
            }
        }
        RoadProfile defaultProfile = data.GetDefaultRoadProfile();
        if (defaultProfile != null && !profiles.Contains(defaultProfile)) profiles.Add(defaultProfile);
        if (data.segments != null)
        {
            for (int i = 0; i < data.segments.Count; i++)
            {
                RoadProfile profile = data.segments[i] != null ? data.segments[i].roadProfile : null;
                if (profile != null && !profiles.Contains(profile)) profiles.Add(profile);
            }
        }
        if (settings.profileMappings == null)
        {
            settings.profileMappings = new List<GeNaRoadProfileMapping>();
        }
        bool changed = false;
        for (int i = 0; i < profiles.Count; i++)
        {
            if (FindProfileMapping(settings, profiles[i]) == null)
            {
                if (!changed)
                {
                    Undo.RecordObject(manager.GetRoadMeshSettingsOwner(), "Synchronize GeNa Road Profile Mappings");
                }
                settings.profileMappings.Add(CreateProfileMapping(profiles[i], settings));
                changed = true;
            }
        }
        if (changed)
        {
            EditorUtility.SetDirty(manager.GetRoadMeshSettingsOwner());
        }
    }

    private static GeNaRoadProfileMapping FindProfileMapping(
        GeNaRoadMeshSettings settings,
        RoadProfile profile)
    {
        if (settings == null || settings.profileMappings == null || profile == null)
        {
            return null;
        }
        return settings.profileMappings.FirstOrDefault(mapping =>
            mapping != null && ReferenceEquals(mapping.cityRoadProfile, profile));
    }

    private static EffectiveRoadSettings ResolveRoadSettings(
        GeNaRoadMeshSettings settings,
        GeNaRoadProfileMapping mapping,
        IReadOnlyList<RoadPathBuildData> paths)
    {
        EffectiveRoadSettings effective = ResolveBaseRoadSettings(settings, mapping, paths);
        bool overridden = mapping != null ? mapping.overrideRoadWidth : settings.overrideRoadWidth;
        effective.sidewalkOverlap = SidewalkOverlapFor(settings, paths, overridden);
        effective.width += 2f * effective.sidewalkOverlap;
        return effective;
    }

    /// <summary>
    /// GeNa disegna un bordo chiaro lungo la carreggiata: se il City Builder aggiunge i marciapiedi,
    /// la carreggiata si allarga di poco sotto il cordolo così quel bordo resta coperto.
    /// </summary>
    internal static float SidewalkOverlapFor(
        GeNaRoadMeshSettings settings,
        IReadOnlyList<RoadPathBuildData> paths,
        bool widthOverridden)
    {
        if (settings == null || !settings.generateSidewalks || widthOverridden || paths == null) return 0f;
        float overlap = Mathf.Clamp(settings.sidewalkOverlap, 0f, 1.5f);
        if (overlap <= 0f) return 0f;
        // Tutti i tratti della spline devono avere il marciapiede: altrimenti l'asfalto in più resterebbe scoperto.
        bool any = false;
        foreach (RoadPathBuildData path in paths)
        {
            if (path == null) continue;
            if (path.profile == null || !path.profile.HasSidewalks) return 0f;
            any = true;
        }
        return any ? overlap : 0f;
    }

    private static EffectiveRoadSettings ResolveBaseRoadSettings(
        GeNaRoadMeshSettings settings,
        GeNaRoadProfileMapping mapping,
        IReadOnlyList<RoadPathBuildData> paths)
    {
        if (mapping == null)
        {
            return new EffectiveRoadSettings
            {
                roadProfile = settings.roadProfile,
                width = settings.overrideRoadWidth
                    ? Mathf.Max(0.5f, settings.roadWidth)
                    : GetRepresentativeWidth(paths),
                smoothSpline = settings.smoothSpline,
                smoothStrength = Mathf.Clamp01(settings.smoothStrength),
                levelIntersectionTangents = settings.levelIntersectionTangents,
                intersectionSize = Mathf.Clamp(settings.intersectionSize, 0.8f, 1.2f),
                useSlopedCrossSection = settings.useSlopedCrossSection,
                conformToGround = settings.conformToGround,
                groundAttractDistance = Mathf.Clamp(settings.groundAttractDistance, 0f, 20f),
                addCollider = settings.addCollider,
                raycastTerrainOnly = settings.raycastTerrainOnly,
                splitAtTerrains = settings.splitAtTerrains,
                castShadows = settings.castShadows,
                receiveShadows = settings.receiveShadows,
                attachCarveExtension = settings.attachCarveExtension,
                carveShoulder = Mathf.Max(0f, settings.carveShoulder),
                attachClearTreesExtension = settings.attachClearTreesExtension,
                attachClearDetailsExtension = settings.attachClearDetailsExtension,
                attachClearCollidersExtension = settings.attachClearCollidersExtension,
                attachTerrainTextureExtension = settings.attachTerrainTextureExtension,
                terrainTexturePrototypeIndex = Mathf.Max(0, settings.terrainTexturePrototypeIndex)
            };
        }

        return new EffectiveRoadSettings
        {
            roadProfile = mapping.geNaRoadProfile != null
                ? mapping.geNaRoadProfile
                : settings.roadProfile,
            width = mapping.overrideRoadWidth
                ? Mathf.Max(0.5f, mapping.roadWidth)
                : GetRepresentativeWidth(paths),
            smoothSpline = mapping.smoothSpline,
            smoothStrength = Mathf.Clamp01(mapping.smoothStrength),
            levelIntersectionTangents = mapping.levelIntersectionTangents,
            intersectionSize = Mathf.Clamp(mapping.intersectionSize, 0.8f, 1.2f),
            useSlopedCrossSection = mapping.useSlopedCrossSection,
            conformToGround = mapping.conformToGround,
            groundAttractDistance = Mathf.Clamp(mapping.groundAttractDistance, 0f, 20f),
            addCollider = mapping.addCollider,
            raycastTerrainOnly = mapping.raycastTerrainOnly,
            splitAtTerrains = mapping.splitAtTerrains,
            castShadows = mapping.castShadows,
            receiveShadows = mapping.receiveShadows,
            attachCarveExtension = mapping.attachCarveExtension,
            carveShoulder = Mathf.Max(0f, mapping.carveShoulder),
            attachClearTreesExtension = mapping.attachClearTreesExtension,
            attachClearDetailsExtension = mapping.attachClearDetailsExtension,
            attachClearCollidersExtension = mapping.attachClearCollidersExtension,
            attachTerrainTextureExtension = mapping.attachTerrainTextureExtension,
            terrainTexturePrototypeIndex = Mathf.Max(0, mapping.terrainTexturePrototypeIndex)
        };
    }

    /// <param name="onlyMixedProfiles">
    /// true: solo gli incroci tra tipi di strada diversi. false: tutti gli incroci a tre o più rami, così l'asfalto
    /// segue sempre il raccordo del cordolo (gli incroci di GeNa hanno un raccordo loro e lasciano scoperto il
    /// suolo tra asfalto e marciapiede).
    /// </param>
    private static List<MixedJunctionPlan> PlanMixedJunctions(
        RoadNetworkBuildRequest request,
        IReadOnlyList<RoadPathBuildData> paths,
        GeNaRoadMeshSettings settings,
        bool onlyMixedProfiles = true)
    {
        var plans = new List<MixedJunctionPlan>();
        if (request == null || request.junctions == null || paths == null)
        {
            return plans;
        }

        var pathsById = new Dictionary<int, RoadPathBuildData>();
        for (int i = 0; i < paths.Count; i++)
        {
            if (paths[i] != null) pathsById[paths[i].segmentId] = paths[i];
        }

        foreach (RoadJunctionBuildData junction in request.junctions)
        {
            if (junction == null || junction.connectedSegmentIds == null ||
                junction.connectedSegmentIds.Count < 3 ||
                junction.IsRoundabout(junction.connectedSegmentIds.Count))
            {
                continue;
            }

            var inputs = new List<MixedJunctionArmInput>();
            var armPaths = new List<RoadPathBuildData>();
            var profiles = new List<RoadProfile>();
            RoadPathBuildData dominant = null;
            foreach (int segmentId in junction.connectedSegmentIds)
            {
                if (!pathsById.TryGetValue(segmentId, out RoadPathBuildData path) ||
                    (path.startNodeId == junction.nodeId && path.endNodeId == junction.nodeId) ||
                    !TryGetJunctionDirection(path, junction.nodeId, out Vector3 direction))
                {
                    continue;
                }

                RoadProfile profile = path.profile;
                inputs.Add(new MixedJunctionArmInput
                {
                    direction = new Vector2(direction.x, direction.z).normalized,
                    curbHalfWidth = Mathf.Max(0.25f, path.width * 0.5f),
                    // Asfalto fino al cordolo, non sotto il marciapiede: il materiale delle strade GeNa da lontano
                    // viene spinto verso la camera (_TerrainLODOffset) e la parte sotto il marciapiede si vedrebbe
                    // attraverso. La giunzione la copre la parete del cordolo, che scende sotto l'asfalto.
                    overlap = 0f,
                    curbRadius = profile != null ? Mathf.Max(0f, profile.curbRadius) : 0f,
                    sidewalkWidth = profile != null ? Mathf.Max(0f, profile.sidewalkWidth) : 0f,
                    length = PolylineLength(path.points)
                });
                armPaths.Add(path);
                if (!profiles.Any(item => ReferenceEquals(item, profile))) profiles.Add(profile);
                if (dominant == null || IsHigherPriority(path, dominant)) dominant = path;
            }

            if (inputs.Count < 3 || (onlyMixedProfiles && profiles.Count < 2) || dominant == null)
            {
                continue;
            }

            MixedJunctionOutlineResult outline = MixedJunctionOutline.Build(inputs);
            if (outline.outline.Count < 3)
            {
                continue;
            }

            var plan = new MixedJunctionPlan
            {
                junction = junction,
                dominant = dominant,
                dominantSettings = ResolveRoadSettings(
                    settings, FindProfileMapping(settings, dominant.profile), new[] { dominant }),
                outline = outline.outline,
                heights = HeightsAround(junction, armPaths)
            };
            for (int i = 0; i < armPaths.Count; i++)
            {
                plan.trims.Add((armPaths[i].segmentId, armPaths[i].startNodeId == junction.nodeId,
                    Mathf.Max(0.25f, outline.armExtent[i] - MixedJunctionRoadOverlap)));
            }
            plans.Add(plan);
        }

        PlanSharpBends(request, paths, settings, plans);
        return plans;
    }

    /// <summary>
    /// Quote attorno al nodo dalle strade (non tagliate) che ci arrivano: la superficie d'incrocio segue la
    /// pendenza di ogni ramo come gli angoli dei marciapiedi (stessa regola in RoadDetailGeometry).
    /// </summary>
    private static JunctionHeightField HeightsAround(RoadJunctionBuildData junction, IEnumerable<RoadPathBuildData> arms)
    {
        var heights = new JunctionHeightField(junction.position);
        foreach (RoadPathBuildData path in arms)
        {
            if (path == null || path.points == null) continue;
            if (path.startNodeId == junction.nodeId) heights.AddArm(path.points, true);
            else if (path.endNodeId == junction.nodeId) heights.AddArm(path.points, false);
        }
        return heights;
    }

    /// <summary>Sotto questo angolo tra i due rami un nodo a due rami è una svolta, non un rettilineo.</summary>
    private const float BendMaxArmAngle = 160f;

    /// <summary>
    /// Nodi a due rami con una svolta netta (es. l'angolo di un isolato): lo smoothing di GeNa li
    /// trasformerebbe in una curva larga decine di metri, fuori dai marciapiedi. Si usa la stessa
    /// superficie degli incroci misti, raccordata al cordolo come l'angolo del marciapiede.
    /// </summary>
    private static void PlanSharpBends(
        RoadNetworkBuildRequest request,
        IReadOnlyList<RoadPathBuildData> paths,
        GeNaRoadMeshSettings settings,
        List<MixedJunctionPlan> plans)
    {
        var planned = new HashSet<int>(plans.Select(plan => plan.junction.nodeId));
        var junctionById = new Dictionary<int, RoadJunctionBuildData>();
        if (request.junctions != null)
        {
            foreach (RoadJunctionBuildData junction in request.junctions)
            {
                if (junction != null) junctionById[junction.nodeId] = junction;
            }
        }

        var ends = new Dictionary<int, List<RoadPathBuildData>>();
        foreach (RoadPathBuildData path in paths)
        {
            if (path == null || path.points == null || path.points.Count < 2 ||
                path.startNodeId == path.endNodeId)
            {
                continue;
            }
            foreach (int nodeId in new[] { path.startNodeId, path.endNodeId })
            {
                if (!ends.TryGetValue(nodeId, out List<RoadPathBuildData> list))
                {
                    ends[nodeId] = list = new List<RoadPathBuildData>();
                }
                list.Add(path);
            }
        }

        foreach (KeyValuePair<int, List<RoadPathBuildData>> entry in ends)
        {
            int nodeId = entry.Key;
            if (entry.Value.Count != 2 || planned.Contains(nodeId)) continue;
            if (junctionById.TryGetValue(nodeId, out RoadJunctionBuildData known) &&
                (known.connectedSegmentIds != null && known.connectedSegmentIds.Count != 2 ||
                 known.IsRoundabout(2)))
            {
                continue;
            }

            var inputs = new List<MixedJunctionArmInput>();
            RoadPathBuildData dominant = null;
            foreach (RoadPathBuildData path in entry.Value)
            {
                if (!TryGetJunctionDirection(path, nodeId, out Vector3 direction)) break;
                RoadProfile profile = path.profile;
                inputs.Add(new MixedJunctionArmInput
                {
                    direction = new Vector2(direction.x, direction.z).normalized,
                    curbHalfWidth = Mathf.Max(0.25f, path.width * 0.5f),
                    // Asfalto fino al cordolo, non sotto il marciapiede: il materiale delle strade GeNa da lontano
                    // viene spinto verso la camera (_TerrainLODOffset) e la parte sotto il marciapiede si vedrebbe
                    // attraverso. La giunzione la copre la parete del cordolo, che scende sotto l'asfalto.
                    overlap = 0f,
                    curbRadius = profile != null ? Mathf.Max(0f, profile.curbRadius) : 0f,
                    sidewalkWidth = profile != null ? Mathf.Max(0f, profile.sidewalkWidth) : 0f,
                    length = PolylineLength(path.points)
                });
                if (dominant == null || IsHigherPriority(path, dominant)) dominant = path;
            }
            if (inputs.Count != 2 || Vector2.Angle(inputs[0].direction, inputs[1].direction) > BendMaxArmAngle)
            {
                continue;
            }

            MixedJunctionOutlineResult outline = MixedJunctionOutline.Build(inputs);
            if (outline.outline.Count < 3) continue;

            RoadPathBuildData first = entry.Value[0];
            Vector3 position = first.startNodeId == nodeId
                ? first.points[0]
                : first.points[first.points.Count - 1];
            var plan = new MixedJunctionPlan
            {
                junction = known ?? new RoadJunctionBuildData
                {
                    nodeId = nodeId,
                    position = position,
                    connectedSegmentIds = entry.Value.Select(path => path.segmentId).ToList()
                },
                dominant = dominant,
                dominantSettings = ResolveRoadSettings(
                    settings, FindProfileMapping(settings, dominant.profile), new[] { dominant }),
                outline = outline.outline
            };
            plan.heights = HeightsAround(plan.junction, entry.Value);
            BendSides(outline, out plan.bendSideA, out plan.bendSideB);
            for (int i = 0; i < entry.Value.Count; i++)
            {
                plan.trims.Add((entry.Value[i].segmentId, entry.Value[i].startNodeId == nodeId,
                    Mathf.Max(0.25f, outline.armExtent[i] - MixedJunctionRoadOverlap)));
            }
            plans.Add(plan);
        }
    }

    /// <summary>
    /// Quanto la strada GeNa entra sotto la superficie d'incrocio: copre la rampa di 0,5 m con cui
    /// GeNa chiude le estremità libere, così non si vede uno scalino.
    /// </summary>
    private const float MixedJunctionRoadOverlap = 0.8f;

    private static List<RoadPathBuildData> TrimPathsAtMixedJunctions(
        List<RoadPathBuildData> paths,
        List<MixedJunctionPlan> plans,
        RoadMeshBuildResult result)
    {
        if (plans == null || plans.Count == 0)
        {
            return paths;
        }

        var trimmed = new List<RoadPathBuildData>(paths);
        var indexById = new Dictionary<int, int>();
        for (int i = 0; i < trimmed.Count; i++)
        {
            if (trimmed[i] != null) indexById[trimmed[i].segmentId] = i;
        }

        // Estremi staccati dal nodo: GeNa non deve ricollegare tra loro i rami dello stesso tipo.
        int syntheticNodeId = int.MinValue / 2;
        foreach (MixedJunctionPlan plan in plans)
        {
            foreach ((int segmentId, bool atStart, float distance) in plan.trims)
            {
                if (!indexById.TryGetValue(segmentId, out int index)) continue;
                RoadPathBuildData source = trimmed[index];
                if (!TryTrimPathToRoundabout(source.points, plan.junction.position, distance, atStart,
                        out List<Vector3> points))
                {
                    result.messages.Add(
                        "Tratto " + segmentId + " troppo corto per l'incrocio al nodo " +
                        plan.junction.nodeId + ": lasciato intero.");
                    continue;
                }
                int detached = syntheticNodeId++;
                RoadPathBuildData copy = CopyPath(
                    source,
                    points,
                    atStart ? detached : source.startNodeId,
                    atStart ? source.endNodeId : detached,
                    false);
                // Tratti curvi: senza i punti di controllo GeNa smussa la polilinea a modo suo e la
                // strada esce dal tracciato. Si tiene la stessa curva, tagliata nel punto giusto.
                if (source.hasBezierControls &&
                    TryTrimBezier(source, plan.junction.position, distance, atStart,
                        out Vector3 p0, out Vector3 c1, out Vector3 c2, out Vector3 p3))
                {
                    var bezierPoints = new List<Vector3>(points);
                    bezierPoints[0] = p0;
                    bezierPoints[bezierPoints.Count - 1] = p3;
                    copy.points = bezierPoints;
                    copy.hasBezierControls = true;
                    copy.controlPointA = c1;
                    copy.controlPointB = c2;
                }
                trimmed[index] = copy;
            }
        }
        return trimmed;
    }

    /// <summary>
    /// Taglia la Bézier cubica di un tratto dove entra nel cerchio di raggio <paramref name="distance"/>
    /// attorno all'incrocio (de Casteljau: la parte che resta è la stessa curva).
    /// </summary>
    internal static bool TryTrimBezier(RoadPathBuildData path, Vector3 centre, float distance, bool atStart,
        out Vector3 p0, out Vector3 c1, out Vector3 c2, out Vector3 p3)
    {
        Vector3 a = path.points[0], b = path.controlPointA, c = path.controlPointB, d = path.points[path.points.Count - 1];
        p0 = a; c1 = b; c2 = c; p3 = d;
        const int Steps = 256;
        float previousT = atStart ? 0f : 1f;
        float found = -1f;
        for (int i = 1; i <= Steps; i++)
        {
            float t = atStart ? (float)i / Steps : 1f - (float)i / Steps;
            if (PlanarDistance(Bezier(a, b, c, d, t), centre) >= distance)
            {
                float lo = previousT, hi = t;
                for (int k = 0; k < 24; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (PlanarDistance(Bezier(a, b, c, d, mid), centre) >= distance) hi = mid; else lo = mid;
                }
                found = hi;
                break;
            }
            previousT = t;
        }
        if (found <= 0f || found >= 1f) return false;

        // de Casteljau a 'found'.
        Vector3 ab = Vector3.Lerp(a, b, found), bc = Vector3.Lerp(b, c, found), cd = Vector3.Lerp(c, d, found);
        Vector3 abc = Vector3.Lerp(ab, bc, found), bcd = Vector3.Lerp(bc, cd, found);
        Vector3 split = Vector3.Lerp(abc, bcd, found);
        if (atStart) { p0 = split; c1 = bcd; c2 = cd; p3 = d; }
        else { p0 = a; c1 = ab; c2 = abc; p3 = split; }
        return true;
    }

    private static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float u = 1f - t;
        return u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * c + t * t * t * d;
    }

    private static int BuildMixedJunctionSurfaces(
        List<MixedJunctionPlan> plans,
        Transform parent,
        RoadMeshBuildResult result)
    {
        if (plans == null || plans.Count == 0 || parent == null)
        {
            return 0;
        }

        GameObject patchRoot = null;
        Material generatedIntersectionMaterial = null;
        Material generatedRoadMaterial = null;
        int generated = 0;
        foreach (MixedJunctionPlan plan in plans)
        {
            // Senza profilo GeNa: lo stesso asfalto degli incroci generati da GeNa, non il materiale
            // del tipo di strada (diverso, si vedrebbe come una toppa).
            Material material = GetGeNaIntersectionMaterial(plan.dominantSettings.roadProfile) ??
                                (generatedIntersectionMaterial ??= FindGeneratedIntersectionMaterial(parent)) ??
                                plan.dominant.material;
            if (material == null)
            {
                result.messages.Add(
                    "Incrocio misto al nodo " + plan.junction.nodeId +
                    " non coperto: nessun materiale d'intersezione disponibile.");
                continue;
            }

            if (patchRoot == null)
            {
                patchRoot = new GameObject("Mixed Profile Junctions");
                CityGeneratedUndo.RegisterCreated(patchRoot, "Generate Mixed Road Junctions");
                patchRoot.transform.SetParent(parent, false);
            }
            // Il materiale delle strade, non quello d'incrocio: il materiale d'incrocio di GeNa si fonde con il
            // terreno sottostante (_BlendWithGround alto) e senza terreno diventa trasparente, mostrando i
            // marciapiedi vicini e la griglia dell'editor attraverso l'asfalto.
            Material roadMaterial = generatedRoadMaterial ??= FindGeneratedRoadMaterial(parent);
            if (roadMaterial != null && plan.bendSideA != null) BuildBendSurface(plan, roadMaterial, patchRoot.transform);
            else if (roadMaterial != null) BuildMixedJunctionSurface(plan, roadMaterial, patchRoot.transform, true);
            else BuildMixedJunctionSurface(plan, material, patchRoot.transform, false);
            generated++;
        }
        return generated;
    }

    private static float PolylineLength(IReadOnlyList<Vector3> points)
    {
        float length = 0f;
        if (points == null) return length;
        for (int i = 1; i < points.Count; i++) length += PlanarDistance(points[i - 1], points[i]);
        return length;
    }

    private static bool TryGetJunctionDirection(
        RoadPathBuildData path,
        int nodeId,
        out Vector3 direction)
    {
        direction = Vector3.zero;
        if (path == null || path.points == null || path.points.Count < 2)
        {
            return false;
        }
        if (path.startNodeId == nodeId)
        {
            direction = path.points[1] - path.points[0];
        }
        else if (path.endNodeId == nodeId)
        {
            int last = path.points.Count - 1;
            direction = path.points[last - 1] - path.points[last];
        }
        else
        {
            return false;
        }
        direction.y = 0f;
        if (direction.sqrMagnitude <= MinimumPointDistance * MinimumPointDistance)
        {
            return false;
        }
        direction.Normalize();
        return true;
    }

    /// <summary>Parte della texture d'incrocio GeNa senza le linee di bordo (che stanno a U ≈ 0,1 e 0,9).</summary>
    private const float JunctionBandMinU = 0.16f, JunctionBandMaxU = 0.84f;

    /// <summary>Parte della texture delle strade GeNa tra la linea di bordo (U ≈ 0,1) e la mezzeria (U ≈ 0,5).</summary>
    /// <remarks>Con margine: da lontano i mip della texture allargano le linee.</remarks>
    private const float RoadBandMinU = 0.2f, RoadBandMaxU = 0.42f;

    /// <summary>La parte di poligono convesso con la prima coordinata tra <paramref name="from"/> e <paramref name="to"/>.</summary>
    internal static List<Vector2> ClipSlab(List<Vector2> polygon, float from, float to)
    {
        List<Vector2> result = ClipHalf(polygon, from, true);
        return ClipHalf(result, to, false);
    }

    private static List<Vector2> ClipHalf(List<Vector2> polygon, float limit, bool keepAbove)
    {
        var result = new List<Vector2>();
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
            bool inA = keepAbove ? a.x >= limit : a.x <= limit;
            bool inB = keepAbove ? b.x >= limit : b.x <= limit;
            if (inA) result.Add(a);
            if (inA != inB)
            {
                float t = (limit - a.x) / (b.x - a.x);
                result.Add(Vector2.Lerp(a, b, t));
            }
        }
        return result;
    }

    private static void BuildMixedJunctionSurface(
        MixedJunctionPlan plan,
        Material material,
        Transform parent,
        bool roadMaterial)
    {
        RoadJunctionBuildData junction = plan.junction;
        List<Vector2> outline = plan.outline;
        const float surfaceOffset = 0.035f;

        // Stessa grana delle strade: si stende la texture alla scala delle strade (U sulla larghezza, V in
        // metri / larghezza) a fasce larghe quanto una parte della texture senza segnaletica (linee di bordo e,
        // nel materiale delle strade, mezzeria), così le linee non compaiono nell'incrocio.
        float width = Mathf.Max(0.5f, plan.dominantSettings.width);
        float metersPerU = width / (1f - 2f * GeNaRoadEdgeU);
        float metersPerV = width;
        float bandMinU = roadMaterial ? RoadBandMinU : JunctionBandMinU;
        float bandMaxU = roadMaterial ? RoadBandMaxU : JunctionBandMaxU;
        float band = (bandMaxU - bandMinU) * metersPerU;
        Vector2 along = Vector2.up;
        if (TryGetJunctionDirection(plan.dominant, junction.nodeId, out Vector3 dominantDirection))
            along = new Vector2(dominantDirection.x, dominantDirection.z).normalized;
        Vector2 across = new Vector2(along.y, -along.x);

        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        for (int i = 0; i < outline.Count; i++)
        {
            Vector2 a = outline[i], b = outline[(i + 1) % outline.Count];
            // Triangolo del ventaglio in coordinate (traverso, lungo) del ramo principale.
            var triangle = new List<Vector2>
            {
                Vector2.zero,
                new Vector2(Vector2.Dot(a, across), Vector2.Dot(a, along)),
                new Vector2(Vector2.Dot(b, across), Vector2.Dot(b, along))
            };
            float min = Mathf.Min(triangle[1].x, Mathf.Min(triangle[2].x, 0f));
            float max = Mathf.Max(triangle[1].x, Mathf.Max(triangle[2].x, 0f));
            for (int slab = Mathf.FloorToInt(min / band); slab * band < max; slab++)
            {
                List<Vector2> piece = ClipSlab(triangle, slab * band, (slab + 1) * band);
                if (piece.Count < 3) continue;
                int first = vertices.Count;
                foreach (Vector2 p in piece)
                {
                    Vector2 local = across * p.x + along * p.y;
                    Vector3 vertex = junction.position + new Vector3(local.x, surfaceOffset, local.y);
                    if (plan.heights != null) vertex.y = plan.heights.At(vertex) + surfaceOffset;
                    vertices.Add(vertex);
                    // Fasce alterne a specchio: la texture continua senza salti tra una fascia e l'altra.
                    float offset = (p.x - slab * band) / metersPerU;
                    float u = (slab & 1) == 0 ? bandMinU + offset : bandMaxU - offset;
                    uvs.Add(new Vector2(u, p.y / metersPerV));
                }
                // Contorno antiorario visto dall'alto: triangoli orari per Unity (normale verso l'alto).
                for (int k = 1; k < piece.Count - 1; k++)
                {
                    // Schegge lungo i tagli delle fasce: senza area darebbero normali nulle.
                    Vector2 e1 = piece[k] - piece[0], e2 = piece[k + 1] - piece[0];
                    if (Mathf.Abs(e1.x * e2.y - e1.y * e2.x) < 1e-5f) continue;
                    triangles.Add(first);
                    triangles.Add(first + k + 1);
                    triangles.Add(first + k);
                }
            }
        }

        var mesh = new Mesh
        {
            name = "GeNaMixedJunction_" + junction.nodeId,
            vertices = vertices.ToArray(),
            triangles = triangles.ToArray(),
            uv = uvs.ToArray()
        };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        GameObject surface = new GameObject("Mixed Junction " + junction.nodeId);
        surface.transform.SetParent(parent, true);
        surface.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = surface.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = plan.dominantSettings.castShadows
            ? UnityEngine.Rendering.ShadowCastingMode.On
            : UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = plan.dominantSettings.receiveShadows;
        if (plan.dominantSettings.addCollider)
        {
            // Le strade GeNa ora si fermano al bordo dell'incrocio: serve il collider della superficie.
            surface.AddComponent<MeshCollider>().sharedMesh = mesh;
        }
        CityGeneratedUndo.RegisterCreated(surface, "Generate Mixed Road Junction");
    }

    /// <summary>
    /// I due bordi dell'asfalto di una svolta a due strade, dall'estremo del primo ramo a quello del secondo:
    /// uno passa per il raccordo del cordolo interno, l'altro per l'arco esterno attorno al nodo.
    /// </summary>
    private static void BendSides(MixedJunctionOutlineResult outline, out List<Vector2> sideA, out List<Vector2> sideB)
    {
        sideA = sideB = null;
        if (outline.armOutlineIndex == null || outline.armOutlineIndex.Length != 2) return;
        List<Vector2> points = outline.outline;
        int first = outline.armOutlineIndex[0], second = outline.armOutlineIndex[1];
        if (first != 0 || second < 2 || second + 1 >= points.Count) return;
        // Contorno: R0, L0, angolo 0→1, R1, L1, angolo 1→0.
        sideA = points.GetRange(first + 1, second - first);
        sideB = new List<Vector2> { points[first] };
        for (int i = points.Count - 1; i >= second + 2; i--) sideB.Add(points[i]);
        sideB.Add(points[second + 1]);
    }

    /// <summary>Materiale delle strade GeNa già generate sotto <paramref name="root"/>, se ci sono.</summary>
    private static Material FindGeneratedRoadMaterial(Transform root)
    {
        if (root == null) return null;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer == null || renderer.sharedMaterial == null) continue;
            if (renderer.name.StartsWith("Road Mesh", StringComparison.Ordinal)) return renderer.sharedMaterial;
        }
        return null;
    }

    /// <summary>Bordi della carreggiata nelle U delle strade GeNa (fuori ci sono le spallette inclinate).</summary>
    private const float GeNaRoadEdgeU = 0.046f;

    /// <summary>Passo massimo tra due sezioni della striscia d'angolo.</summary>
    private const float BendStep = 0.5f;

    /// <summary>
    /// L'angolo come un pezzo di strada: una striscia tra i due bordi con le stesse UV di GeNa (U sulla larghezza,
    /// V = metri / larghezza), così texture, linee di bordo e mezzeria proseguono e girano con l'angolo.
    /// </summary>
    private static void BuildBendSurface(MixedJunctionPlan plan, Material material, Transform parent)
    {
        RoadJunctionBuildData junction = plan.junction;
        const float surfaceOffset = 0.035f;
        int steps = Mathf.Max(8, Mathf.CeilToInt(
            Mathf.Max(PolylineLength2D(plan.bendSideA), PolylineLength2D(plan.bendSideB)) / BendStep));
        List<Vector2> a = Resample(plan.bendSideA, steps), b = Resample(plan.bendSideB, steps);
        float metersPerV = Mathf.Max(0.5f, plan.dominantSettings.width);

        var vertices = new Vector3[(steps + 1) * 2];
        var uvs = new Vector2[vertices.Length];
        float v = 0f;
        for (int i = 0; i <= steps; i++)
        {
            if (i > 0) v += Vector2.Distance((a[i] + b[i]) * 0.5f, (a[i - 1] + b[i - 1]) * 0.5f) / metersPerV;
            vertices[i * 2] = junction.position + new Vector3(a[i].x, surfaceOffset, a[i].y);
            vertices[i * 2 + 1] = junction.position + new Vector3(b[i].x, surfaceOffset, b[i].y);
            if (plan.heights != null)
            {
                vertices[i * 2].y = plan.heights.At(vertices[i * 2]) + surfaceOffset;
                vertices[i * 2 + 1].y = plan.heights.At(vertices[i * 2 + 1]) + surfaceOffset;
            }
            uvs[i * 2] = new Vector2(GeNaRoadEdgeU, v);
            uvs[i * 2 + 1] = new Vector2(1f - GeNaRoadEdgeU, v);
        }

        // Faccia verso l'alto: Unity prende la normale da cross(p1 - p0, p2 - p0).
        Vector3 probe = Vector3.Cross(vertices[2] - vertices[0], vertices[1] - vertices[0]);
        bool flip = probe.y < 0f;
        var triangles = new List<int>(steps * 6);
        for (int i = 0; i < steps; i++)
        {
            int a0 = i * 2, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
            if (!flip) triangles.AddRange(new[] { a0, a1, b0, b0, a1, b1 });
            else triangles.AddRange(new[] { a0, b0, a1, b0, b1, a1 });
        }

        var mesh = new Mesh
        {
            name = "GeNaBend_" + junction.nodeId,
            vertices = vertices,
            triangles = triangles.ToArray(),
            uv = uvs
        };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        GameObject surface = new GameObject("Bend " + junction.nodeId);
        surface.transform.SetParent(parent, true);
        surface.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = surface.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = plan.dominantSettings.castShadows
            ? UnityEngine.Rendering.ShadowCastingMode.On
            : UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = plan.dominantSettings.receiveShadows;
        if (plan.dominantSettings.addCollider) surface.AddComponent<MeshCollider>().sharedMesh = mesh;
        CityGeneratedUndo.RegisterCreated(surface, "Generate Road Bend");
    }

    private static float PolylineLength2D(IReadOnlyList<Vector2> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++) length += Vector2.Distance(points[i - 1], points[i]);
        return length;
    }

    /// <summary><paramref name="steps"/> + 1 punti alla stessa distanza lungo la polilinea.</summary>
    internal static List<Vector2> Resample(IReadOnlyList<Vector2> points, int steps)
    {
        var result = new List<Vector2>(steps + 1);
        float total = PolylineLength2D(points);
        if (points.Count < 2 || total < 1e-5f)
        {
            for (int i = 0; i <= steps; i++) result.Add(points.Count > 0 ? points[0] : Vector2.zero);
            return result;
        }
        int segment = 1;
        float before = 0f;
        for (int i = 0; i <= steps; i++)
        {
            float target = total * i / steps;
            while (segment < points.Count - 1 &&
                   before + Vector2.Distance(points[segment - 1], points[segment]) < target)
            {
                before += Vector2.Distance(points[segment - 1], points[segment]);
                segment++;
            }
            float length = Vector2.Distance(points[segment - 1], points[segment]);
            float t = length > 1e-6f ? Mathf.Clamp01((target - before) / length) : 0f;
            result.Add(Vector2.Lerp(points[segment - 1], points[segment], t));
        }
        return result;
    }

    /// <summary>Materiale di un incrocio già generato da GeNa sotto <paramref name="root"/>, se c'è.</summary>
    private static Material FindGeneratedIntersectionMaterial(Transform root)
    {
        if (root == null) return null;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer == null || renderer.sharedMaterial == null) continue;
            if (renderer.name.StartsWith("IntersectionMesh", StringComparison.Ordinal))
                return renderer.sharedMaterial;
        }
        return null;
    }

    private static Material GetGeNaIntersectionMaterial(UnityEngine.Object geNaProfile)
    {
        if (geNaProfile == null)
        {
            return null;
        }
        MethodInfo apply = FindMethodWithRequiredPrefix(
            geNaProfile.GetType(), "ApplyIntersectionProfile");
        if (apply == null)
        {
            return null;
        }
        try
        {
            return InvokeWithOptionalArguments(apply, geNaProfile) as Material;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[GeNa Roads] Materiale intersezione non disponibile: " +
                Unwrap(exception).Message);
            return null;
        }
    }

    private static bool IsHigherPriority(
        RoadPathBuildData candidate,
        RoadPathBuildData current)
    {
        RoadHierarchyLevel candidateLevel = candidate.profile != null
            ? candidate.profile.hierarchyLevel
            : RoadHierarchyLevel.LocalStreet;
        RoadHierarchyLevel currentLevel = current.profile != null
            ? current.profile.hierarchyLevel
            : RoadHierarchyLevel.LocalStreet;
        return candidateLevel > currentLevel ||
               (candidateLevel == currentLevel && candidate.width > current.width);
    }


    public void DrawSettings(CityManager manager)
    {
        bool available = FindType(SplineTypeNames) != null &&
                         FindType("GeNa.Core.GeNaRoadExtension") != null;
        if (!available)
        {
            EditorGUILayout.HelpBox(
                "GeNa Pro non rilevato o non compilato. L'engine predefinito di City Builder rimane disponibile.",
                MessageType.Warning);
            return;
        }

        if (manager == null)
        {
            EditorGUILayout.HelpBox("CityManager non disponibile.", MessageType.Warning);
            return;
        }

        GeNaRoadMeshSettings settings = manager.GetGeNaRoadMeshSettings();
        EnsureProfileMappingsFromCity(manager, settings);
        bool overrideRoadWidth = settings.overrideRoadWidth;
        float roadWidth = settings.roadWidth;
        bool smoothSpline = settings.smoothSpline;
        float smoothStrength = settings.smoothStrength;
        bool levelIntersectionTangents = settings.levelIntersectionTangents;
        float intersectionSize = settings.intersectionSize;
        bool useSlopedCrossSection = settings.useSlopedCrossSection;
        bool conformToGround = settings.conformToGround;
        float groundAttractDistance = settings.groundAttractDistance;
        bool addCollider = settings.addCollider;
        bool raycastTerrainOnly = settings.raycastTerrainOnly;
        bool splitAtTerrains = settings.splitAtTerrains;
        bool castShadows = settings.castShadows;
        bool receiveShadows = settings.receiveShadows;
        UnityEngine.Object roadProfile = settings.roadProfile;
        bool attachCarve = settings.attachCarveExtension;
        float carveShoulder = settings.carveShoulder;
        bool attachClearTrees = settings.attachClearTreesExtension;
        bool attachClearDetails = settings.attachClearDetailsExtension;
        bool attachClearColliders = settings.attachClearCollidersExtension;
        bool attachTerrainTexture = settings.attachTerrainTextureExtension;
        int terrainTexturePrototypeIndex = settings.terrainTexturePrototypeIndex;
        bool generateSidewalks = settings.generateSidewalks;
        bool generateMarkings = settings.generateMarkings;
        float sidewalkOverlap = settings.sidewalkOverlap;

        EditorGUILayout.LabelField("Dettagli del City Builder", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        generateSidewalks = EditorGUILayout.Toggle(
            new GUIContent("Marciapiedi e cordoli", "GeNa genera solo la carreggiata: i marciapiedi vengono dai tipi di strada."),
            generateSidewalks);
        generateMarkings = EditorGUILayout.Toggle(
            new GUIContent("Segnaletica del City Builder", "Corsie e strisce pedonali; di solito il profilo GeNa ha già la sua."),
            generateMarkings);
        using (new EditorGUI.DisabledScope(!generateSidewalks))
        {
            sidewalkOverlap = EditorGUILayout.Slider(
                new GUIContent("Sovrapposizione sotto il marciapiede",
                    "Metri per lato di cui la carreggiata GeNa passa sotto il marciapiede: copre il bordo chiaro " +
                    "della texture GeNa. Solo tipi di strada con marciapiede e larghezza non sovrascritta."),
                sidewalkOverlap, 0f, 1.5f);
        }
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(manager.GetRoadMeshSettingsOwner(), "Change GeNa Road Settings");
            settings.generateSidewalks = generateSidewalks;
            settings.generateMarkings = generateMarkings;
            settings.sidewalkOverlap = Mathf.Clamp(sidewalkOverlap, 0f, 1.5f);
            EditorUtility.SetDirty(manager.GetRoadMeshSettingsOwner());
        }
        EditorGUILayout.Space(3f);

        EditorGUILayout.LabelField("Impostazioni generali / fallback", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Questi valori vengono usati per segmenti senza RoadProfile e come base per i nuovi mapping.",
            MessageType.None);
        EditorGUI.BeginChangeCheck();
        roadProfile = DrawGeNaRoadProfileField("Profilo GeNa fallback", roadProfile);
        overrideRoadWidth = EditorGUILayout.Toggle("Sovrascrivi larghezza", overrideRoadWidth);
        if (overrideRoadWidth)
        {
            roadWidth = EditorGUILayout.FloatField("Larghezza GeNa", roadWidth);
        }
        smoothSpline = EditorGUILayout.Toggle("Smussa spline", smoothSpline);
        if (smoothSpline)
        {
            smoothStrength = EditorGUILayout.Slider("Intensità smoothing", smoothStrength, 0f, 1f);
        }
        levelIntersectionTangents = EditorGUILayout.Toggle(
            "Livella tangenti intersezioni", levelIntersectionTangents);
        intersectionSize = EditorGUILayout.Slider(
            "Dimensione intersezioni", intersectionSize, 0.8f, 1.2f);
        useSlopedCrossSection = EditorGUILayout.Toggle(
            "Sezione trasversale inclinata", useSlopedCrossSection);
        conformToGround = EditorGUILayout.Toggle("Conforma al terreno", conformToGround);
        if (!conformToGround)
        {
            groundAttractDistance = EditorGUILayout.Slider(
                "Distanza aggancio terreno", groundAttractDistance, 0f, 20f);
        }
        addCollider = EditorGUILayout.Toggle("Aggiungi collider", addCollider);
        raycastTerrainOnly = EditorGUILayout.Toggle("Raycast solo Terrain", raycastTerrainOnly);
        splitAtTerrains = EditorGUILayout.Toggle("Dividi tra Terrain", splitAtTerrains);
        castShadows = EditorGUILayout.Toggle("Proietta ombre", castShadows);
        receiveShadows = EditorGUILayout.Toggle("Ricevi ombre", receiveShadows);

        EditorGUILayout.Space(3f);
        EditorGUILayout.LabelField("Estensioni Terrain (opzionali)", EditorStyles.boldLabel);
        attachCarve = EditorGUILayout.Toggle("Collega Carve", attachCarve);
        if (attachCarve)
        {
            carveShoulder = EditorGUILayout.FloatField("Spalla Carve", carveShoulder);
        }
        attachClearTrees = EditorGUILayout.Toggle("Collega Clear Trees", attachClearTrees);
        attachClearDetails = EditorGUILayout.Toggle("Collega Clear Details", attachClearDetails);
        attachClearColliders = EditorGUILayout.Toggle(
            "Collega Clear Colliders", attachClearColliders);
        attachTerrainTexture = EditorGUILayout.Toggle(
            "Collega Terrain Texture", attachTerrainTexture);
        if (attachTerrainTexture)
        {
            terrainTexturePrototypeIndex = EditorGUILayout.IntField(
                "Indice texture Terrain", terrainTexturePrototypeIndex);
        }

        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(manager.GetRoadMeshSettingsOwner(), "Change GeNa Road Settings");
            settings.roadProfile = roadProfile;
            settings.overrideRoadWidth = overrideRoadWidth;
            settings.roadWidth = Mathf.Max(0.5f, roadWidth);
            settings.smoothSpline = smoothSpline;
            settings.smoothStrength = Mathf.Clamp01(smoothStrength);
            settings.levelIntersectionTangents = levelIntersectionTangents;
            settings.intersectionSize = Mathf.Clamp(intersectionSize, 0.8f, 1.2f);
            settings.useSlopedCrossSection = useSlopedCrossSection;
            settings.conformToGround = conformToGround;
            settings.groundAttractDistance = Mathf.Clamp(groundAttractDistance, 0f, 20f);
            settings.addCollider = addCollider;
            settings.raycastTerrainOnly = raycastTerrainOnly;
            settings.splitAtTerrains = splitAtTerrains;
            settings.castShadows = castShadows;
            settings.receiveShadows = receiveShadows;
            settings.attachCarveExtension = attachCarve;
            settings.carveShoulder = Mathf.Max(0f, carveShoulder);
            settings.attachClearTreesExtension = attachClearTrees;
            settings.attachClearDetailsExtension = attachClearDetails;
            settings.attachClearCollidersExtension = attachClearColliders;
            settings.attachTerrainTextureExtension = attachTerrainTexture;
            settings.terrainTexturePrototypeIndex = Mathf.Max(0, terrainTexturePrototypeIndex);
            EditorUtility.SetDirty(manager.GetRoadMeshSettingsOwner());
        }

        EditorGUILayout.Space(6f);
        EditorGUILayout.LabelField("Mappatura tipi di strada", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Ogni RoadProfile City Builder genera una spline GeNa separata con il proprio profilo, " +
            "larghezza e proprietà.",
            MessageType.Info);
        if (settings.profileMappings == null || settings.profileMappings.Count == 0)
        {
            EditorGUILayout.HelpBox(
                "Nessun RoadProfile presente nella palette o nei segmenti della città.",
                MessageType.Warning);
        }
        else
        {
            int withoutExplicitProfile = 0;
            for (int i = 0; i < settings.profileMappings.Count; i++)
            {
                GeNaRoadProfileMapping mapping = settings.profileMappings[i];
                if (mapping != null && mapping.cityRoadProfile != null)
                {
                    DrawProfileMapping(manager, settings, mapping);
                    if (mapping.geNaRoadProfile == null)
                    {
                        withoutExplicitProfile++;
                    }
                }
            }
            if (withoutExplicitProfile > 0)
            {
                EditorGUILayout.HelpBox(
                    withoutExplicitProfile + " tipi non hanno un profilo GeNa esplicito e useranno il fallback.",
                    MessageType.Warning);
            }
        }

        if (attachCarve || attachClearTrees || attachClearDetails ||
            attachClearColliders || attachTerrainTexture)
        {
            EditorGUILayout.HelpBox(
                "Le estensioni vengono collegate alla spline ma non applicate automaticamente al Terrain. " +
                "Eseguire Carve/Clear dall'Inspector GeNa quando si è pronti.",
                MessageType.Warning);
        }
        EditorGUILayout.HelpBox(
            "GeNa supporta un profilo per spline: l'adapter crea automaticamente una spline per ogni " +
            "tipo City Builder. Agli incroci misti sovrappone una superficie compatta usando il profilo " +
            "stradale gerarchicamente dominante, senza interrompere le spline.",
            MessageType.Info);

        List<Component> generatedSplines = FindGeneratedSplines(manager);
        using (new EditorGUI.DisabledScope(generatedSplines.Count == 0))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Bake tutte le strade GeNa"))
            {
                for (int i = 0; i < generatedSplines.Count; i++)
                {
                    BakeGeneratedRoad(generatedSplines[i]);
                }
            }
            if (GUILayout.Button("Elimina tutti i bake e riattiva"))
            {
                for (int i = 0; i < generatedSplines.Count; i++)
                {
                    DeleteBakedRoads(generatedSplines[i], true);
                }
            }
            EditorGUILayout.EndHorizontal();
        }
    }

    private static void DrawProfileMapping(
        CityManager manager,
        GeNaRoadMeshSettings fallback,
        GeNaRoadProfileMapping mapping)
    {
        RoadProfile cityProfile = mapping.cityRoadProfile;
        bool expanded = ExpandedProfileMappings.Contains(cityProfile);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        bool nextExpanded = EditorGUILayout.Foldout(
            expanded,
            cityProfile.GetDisplayName() + "  (" + cityProfile.roadWidth.ToString("0.##") + " m)",
            true);
        if (nextExpanded != expanded)
        {
            if (nextExpanded) ExpandedProfileMappings.Add(cityProfile);
            else ExpandedProfileMappings.Remove(cityProfile);
        }

        if (nextExpanded)
        {
            UnityEngine.Object geNaProfile = mapping.geNaRoadProfile;
            bool overrideWidth = mapping.overrideRoadWidth;
            float roadWidth = mapping.roadWidth;
            bool smoothSpline = mapping.smoothSpline;
            float smoothStrength = mapping.smoothStrength;
            bool levelTangents = mapping.levelIntersectionTangents;
            float intersectionSize = mapping.intersectionSize;
            bool sloped = mapping.useSlopedCrossSection;
            bool conform = mapping.conformToGround;
            float attract = mapping.groundAttractDistance;
            bool collider = mapping.addCollider;
            bool terrainOnly = mapping.raycastTerrainOnly;
            bool splitTerrains = mapping.splitAtTerrains;
            bool cast = mapping.castShadows;
            bool receive = mapping.receiveShadows;
            bool carve = mapping.attachCarveExtension;
            float shoulder = mapping.carveShoulder;
            bool clearTrees = mapping.attachClearTreesExtension;
            bool clearDetails = mapping.attachClearDetailsExtension;
            bool clearColliders = mapping.attachClearCollidersExtension;
            bool terrainTexture = mapping.attachTerrainTextureExtension;
            int textureIndex = mapping.terrainTexturePrototypeIndex;

            EditorGUI.BeginChangeCheck();
            geNaProfile = DrawGeNaRoadProfileField("Profilo GeNa", geNaProfile);
            overrideWidth = EditorGUILayout.Toggle("Sovrascrivi larghezza", overrideWidth);
            if (overrideWidth)
            {
                roadWidth = EditorGUILayout.FloatField("Larghezza", roadWidth);
            }
            else
            {
                EditorGUILayout.LabelField(
                    "Larghezza effettiva",
                    Mathf.Max(0.5f, cityProfile.roadWidth).ToString("0.##") + " m (City Builder)");
            }
            smoothSpline = EditorGUILayout.Toggle("Smussa spline", smoothSpline);
            if (smoothSpline)
            {
                smoothStrength = EditorGUILayout.Slider(
                    "Intensità smoothing", smoothStrength, 0f, 1f);
            }
            levelTangents = EditorGUILayout.Toggle(
                "Livella tangenti intersezioni", levelTangents);
            intersectionSize = EditorGUILayout.Slider(
                "Dimensione intersezioni", intersectionSize, 0.8f, 1.2f);
            sloped = EditorGUILayout.Toggle("Sezione inclinata", sloped);
            conform = EditorGUILayout.Toggle("Conforma al terreno", conform);
            if (!conform)
            {
                attract = EditorGUILayout.Slider("Aggancio terreno", attract, 0f, 20f);
            }
            collider = EditorGUILayout.Toggle("Aggiungi collider", collider);
            terrainOnly = EditorGUILayout.Toggle("Raycast solo Terrain", terrainOnly);
            splitTerrains = EditorGUILayout.Toggle("Dividi tra Terrain", splitTerrains);
            cast = EditorGUILayout.Toggle("Proietta ombre", cast);
            receive = EditorGUILayout.Toggle("Ricevi ombre", receive);

            EditorGUILayout.LabelField("Terrain", EditorStyles.miniBoldLabel);
            carve = EditorGUILayout.Toggle("Collega Carve", carve);
            if (carve)
            {
                shoulder = EditorGUILayout.FloatField("Spalla Carve", shoulder);
            }
            clearTrees = EditorGUILayout.Toggle("Clear Trees", clearTrees);
            clearDetails = EditorGUILayout.Toggle("Clear Details", clearDetails);
            clearColliders = EditorGUILayout.Toggle("Clear Colliders", clearColliders);
            terrainTexture = EditorGUILayout.Toggle("Terrain Texture", terrainTexture);
            if (terrainTexture)
            {
                textureIndex = EditorGUILayout.IntField("Indice texture", textureIndex);
            }

            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(manager.GetRoadMeshSettingsOwner(), "Change GeNa Road Profile Mapping");
                mapping.geNaRoadProfile = geNaProfile;
                mapping.overrideRoadWidth = overrideWidth;
                mapping.roadWidth = Mathf.Max(0.5f, roadWidth);
                mapping.smoothSpline = smoothSpline;
                mapping.smoothStrength = Mathf.Clamp01(smoothStrength);
                mapping.levelIntersectionTangents = levelTangents;
                mapping.intersectionSize = Mathf.Clamp(intersectionSize, 0.8f, 1.2f);
                mapping.useSlopedCrossSection = sloped;
                mapping.conformToGround = conform;
                mapping.groundAttractDistance = Mathf.Clamp(attract, 0f, 20f);
                mapping.addCollider = collider;
                mapping.raycastTerrainOnly = terrainOnly;
                mapping.splitAtTerrains = splitTerrains;
                mapping.castShadows = cast;
                mapping.receiveShadows = receive;
                mapping.attachCarveExtension = carve;
                mapping.carveShoulder = Mathf.Max(0f, shoulder);
                mapping.attachClearTreesExtension = clearTrees;
                mapping.attachClearDetailsExtension = clearDetails;
                mapping.attachClearCollidersExtension = clearColliders;
                mapping.attachTerrainTextureExtension = terrainTexture;
                mapping.terrainTexturePrototypeIndex = Mathf.Max(0, textureIndex);
                EditorUtility.SetDirty(manager.GetRoadMeshSettingsOwner());
            }

            if (mapping.geNaRoadProfile == null)
            {
                EditorGUILayout.HelpBox(
                    fallback.roadProfile != null
                        ? "Usa il profilo GeNa fallback."
                        : "Nessun profilo assegnato: GeNa proverà il proprio profilo predefinito.",
                    MessageType.Warning);
            }
            if (GUILayout.Button("Copia proprietà dal fallback"))
            {
                Undo.RecordObject(manager.GetRoadMeshSettingsOwner(), "Copy GeNa Fallback Settings");
                GeNaRoadProfileMapping copy = CreateProfileMapping(cityProfile, fallback);
                mapping.geNaRoadProfile = copy.geNaRoadProfile;
                mapping.overrideRoadWidth = copy.overrideRoadWidth;
                mapping.roadWidth = copy.roadWidth;
                mapping.smoothSpline = copy.smoothSpline;
                mapping.smoothStrength = copy.smoothStrength;
                mapping.levelIntersectionTangents = copy.levelIntersectionTangents;
                mapping.intersectionSize = copy.intersectionSize;
                mapping.useSlopedCrossSection = copy.useSlopedCrossSection;
                mapping.conformToGround = copy.conformToGround;
                mapping.groundAttractDistance = copy.groundAttractDistance;
                mapping.addCollider = copy.addCollider;
                mapping.raycastTerrainOnly = copy.raycastTerrainOnly;
                mapping.splitAtTerrains = copy.splitAtTerrains;
                mapping.castShadows = copy.castShadows;
                mapping.receiveShadows = copy.receiveShadows;
                mapping.attachCarveExtension = copy.attachCarveExtension;
                mapping.carveShoulder = copy.carveShoulder;
                mapping.attachClearTreesExtension = copy.attachClearTreesExtension;
                mapping.attachClearDetailsExtension = copy.attachClearDetailsExtension;
                mapping.attachClearCollidersExtension = copy.attachClearCollidersExtension;
                mapping.attachTerrainTextureExtension = copy.attachTerrainTextureExtension;
                mapping.terrainTexturePrototypeIndex = copy.terrainTexturePrototypeIndex;
                EditorUtility.SetDirty(manager.GetRoadMeshSettingsOwner());
            }
        }
        EditorGUILayout.EndVertical();
    }

    private static object AddExtension(Component spline, Type extensionType)
    {
        MethodInfo method = spline.GetType()
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(candidate =>
                candidate.Name == "AddExtension" &&
                candidate.IsGenericMethodDefinition &&
                candidate.GetGenericArguments().Length == 1 &&
                candidate.GetParameters().Length == 0);
        return method?.MakeGenericMethod(extensionType).Invoke(spline, null);
    }

    private static void AttachOptionalTerrainExtensions(
        Component spline,
        float roadWidth,
        EffectiveRoadSettings settings,
        RoadMeshBuildResult result)
    {
        AttachOptionalExtension(
            spline,
            "GeNa.Core.GeNaCarveExtension",
            settings.attachCarveExtension,
            roadWidth * 1.2f,
            settings.carveShoulder,
            result,
            extension =>
            {
                SetProperty(extension, "RoadLike", true);
                SetProperty(extension, "ShowPreview", false);
            });
        AttachOptionalExtension(
            spline,
            "GeNa.Core.GeNaClearTreesExtension",
            settings.attachClearTreesExtension,
            roadWidth,
            Mathf.Max(1f, settings.carveShoulder * 0.5f),
            result);
        AttachOptionalExtension(
            spline,
            "GeNa.Core.GeNaClearDetailsExtension",
            settings.attachClearDetailsExtension,
            roadWidth,
            Mathf.Max(1f, settings.carveShoulder * 0.5f),
            result);
        AttachOptionalExtension(
            spline,
            "GeNa.Core.GeNaClearCollidersExtension",
            settings.attachClearCollidersExtension,
            roadWidth * 2f,
            0f,
            result);
        AttachOptionalExtension(
            spline,
            "GeNa.Core.GeNaTerrainExtension",
            settings.attachTerrainTextureExtension,
            roadWidth,
            Mathf.Max(1f, settings.carveShoulder * 0.5f),
            result,
            extension =>
            {
                SetProperty(extension, "RoadLike", true);
                SetProperty(extension, "TextureProtoIndex",
                    Mathf.Max(0, settings.terrainTexturePrototypeIndex));
                SetEnumProperty(extension, "EffectType", "Texture");
            });
    }

    private static void AttachOptionalExtension(
        Component spline,
        string typeName,
        bool enabled,
        float width,
        float shoulder,
        RoadMeshBuildResult result,
        Action<object> configure = null)
    {
        if (!enabled)
        {
            return;
        }

        Type extensionType = FindType(typeName);
        if (extensionType == null)
        {
            result.messages.Add("Estensione GeNa non disponibile: " + typeName + ".");
            return;
        }

        object extension = AddExtension(spline, extensionType);
        if (extension == null)
        {
            result.messages.Add("Impossibile collegare l'estensione GeNa: " + typeName + ".");
            return;
        }

        SetProperty(extension, "Width", Mathf.Max(0.5f, width));
        if (shoulder > 0f)
        {
            SetProperty(extension, "Shoulder", shoulder);
        }
        configure?.Invoke(extension);
    }

    private static void ApplyRoadProfile(
        object roadExtension,
        Type roadExtensionType,
        UnityEngine.Object selectedProfile)
    {
        PropertyInfo property = roadExtensionType.GetProperty(
            "RoadProfile", BindingFlags.Instance | BindingFlags.Public);
        if (property == null || !property.CanRead || !property.CanWrite)
        {
            throw new MissingMemberException(
                "La versione installata di GeNa non espone RoadProfile.");
        }

        if (selectedProfile != null)
        {
            if (!property.PropertyType.IsInstanceOfType(selectedProfile))
            {
                throw new InvalidOperationException(
                    "Il profilo selezionato non è un GeNaRoadProfile valido.");
            }
            property.SetValue(roadExtension, selectedProfile, null);
        }

        if (property.GetValue(roadExtension, null) == null)
        {
            throw new InvalidOperationException(
                "Nessun GeNa Road Profile disponibile. Selezionarne uno nelle impostazioni.");
        }
    }

    private static UnityEngine.Object DrawGeNaRoadProfileField(
        string label,
        UnityEngine.Object current)
    {
        Type profileType = FindType("GeNa.Core.GeNaRoadProfile");
        if (profileType == null)
        {
            return current;
        }
        if (current != null && !profileType.IsInstanceOfType(current))
        {
            current = null;
        }
        return EditorGUILayout.ObjectField(label, current, profileType, false);
    }

    private static Component CreateGeNaSpline(Type splineType, string name)
    {
        MethodInfo factory = splineType.GetMethod(
            "CreateSpline",
            BindingFlags.Static | BindingFlags.Public,
            null,
            new[] { typeof(string) },
            null);

        // Some GeNa releases declare the factory only on GeNaSpline while the
        // concrete Spline class is the component returned by that factory.
        if (factory == null)
        {
            Type baseSplineType = FindType("GeNa.Core.GeNaSpline");
            factory = baseSplineType?.GetMethod(
                "CreateSpline",
                BindingFlags.Static | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
        }

        object created = factory?.Invoke(null, new object[] { name });
        Component component = created as Component;
        if (component != null)
        {
            return component;
        }

        GameObject gameObject = created as GameObject;
        return gameObject != null ? gameObject.GetComponent(splineType) : null;
    }

    private static object GetOrCreateEndpoint(
        Dictionary<int, object> nodes,
        int nodeId,
        Vector3 position,
        Component spline,
        MethodInfo createNode)
    {
        object node;
        if (nodes.TryGetValue(nodeId, out node))
        {
            return node;
        }
        node = InvokeWithOptionalArguments(createNode, spline, position);
        nodes[nodeId] = node;
        return node;
    }

    private static List<RoadPathBuildData> CollectValidPaths(
        IReadOnlyList<RoadPathBuildData> paths)
    {
        var result = new List<RoadPathBuildData>();
        if (paths == null)
        {
            return result;
        }

        float minimumSqrDistance = MinimumPointDistance * MinimumPointDistance;
        for (int pathIndex = 0; pathIndex < paths.Count; pathIndex++)
        {
            RoadPathBuildData source = paths[pathIndex];
            if (source == null || source.points == null || source.points.Count < 2)
            {
                continue;
            }

            var points = new List<Vector3>(source.points.Count) { source.points[0] };
            for (int pointIndex = 1; pointIndex < source.points.Count; pointIndex++)
            {
                Vector3 point = source.points[pointIndex];
                if ((point - points[points.Count - 1]).sqrMagnitude > minimumSqrDistance)
                {
                    points.Add(point);
                }
            }

            if (points.Count < 2)
            {
                continue;
            }

            result.Add(new RoadPathBuildData
            {
                segmentId = source.segmentId,
                startNodeId = source.startNodeId,
                endNodeId = source.endNodeId,
                width = source.width,
                intersectionClearance = source.intersectionClearance,
                profile = source.profile,
                material = source.material,
                points = points,
                hasBezierControls = source.hasBezierControls,
                controlPointA = source.controlPointA,
                controlPointB = source.controlPointB
            });
        }
        return result;
    }

    private static List<RoadPathBuildData> PrepareRoundabouts(
        List<RoadPathBuildData> paths,
        RoadNetworkBuildRequest request,
        out List<RoundaboutRing> rings,
        RoadMeshBuildResult result)
    {
        rings = new List<RoundaboutRing>();
        if (request.junctions == null)
        {
            return paths;
        }

        var prepared = new List<RoadPathBuildData>(paths);
        int syntheticNodeId = int.MinValue;
        for (int junctionIndex = 0; junctionIndex < request.junctions.Count; junctionIndex++)
        {
            RoadJunctionBuildData junction = request.junctions[junctionIndex];
            int connections = junction != null && junction.connectedSegmentIds != null
                ? junction.connectedSegmentIds.Count
                : 0;
            if (junction == null || !junction.IsRoundabout(connections))
            {
                continue;
            }
            int pathsInCurrentSpline = 0;
            for (int pathIndex = 0; pathIndex < prepared.Count; pathIndex++)
            {
                if (junction.connectedSegmentIds.Contains(prepared[pathIndex].segmentId))
                {
                    pathsInCurrentSpline++;
                }
            }
            if (pathsInCurrentSpline != connections)
            {
                result.messages.Add(
                    "Rotonda al nodo " + junction.nodeId +
                    " non convertita in anello in questa spline: gli approcci usano profili differenti.");
                continue;
            }

            float radius = Mathf.Max(1f, junction.roundaboutIslandRadius) +
                           Mathf.Max(2f, junction.roundaboutCarriagewayWidth) * 0.5f;
            var changes = new List<RoundaboutArmChange>();
            for (int pathIndex = 0; pathIndex < prepared.Count; pathIndex++)
            {
                RoadPathBuildData path = prepared[pathIndex];
                bool atStart = path.startNodeId == junction.nodeId;
                bool atEnd = path.endNodeId == junction.nodeId;
                if (!atStart && !atEnd)
                {
                    continue;
                }

                List<Vector3> trimmed;
                if (!TryTrimPathToRoundabout(path.points, junction.position, radius, atStart, out trimmed))
                {
                    result.messages.Add(
                        "Approccio troppo corto per la rotonda al nodo " + junction.nodeId +
                        " (segmento " + path.segmentId + ").");
                    continue;
                }

                Vector3 connection = atStart ? trimmed[0] : trimmed[trimmed.Count - 1];
                Vector3 radial = connection - junction.position;
                radial.y = 0f;
                if (radial.sqrMagnitude <= 0.000001f)
                {
                    continue;
                }
                connection = junction.position + radial.normalized * radius;
                connection.y = junction.position.y;
                if (atStart)
                {
                    trimmed[0] = connection;
                }
                else
                {
                    trimmed[trimmed.Count - 1] = connection;
                }

                changes.Add(new RoundaboutArmChange
                {
                    pathIndex = pathIndex,
                    atStart = atStart,
                    points = trimmed,
                    ringNode = new RoundaboutRingNode
                    {
                        nodeId = syntheticNodeId++,
                        position = connection,
                        angle = Mathf.Atan2(radial.z, radial.x)
                    }
                });
            }

            changes.Sort((left, right) =>
                left.ringNode.angle.CompareTo(right.ringNode.angle));
            var uniqueRingNodes = new List<RoundaboutRingNode>();
            for (int i = 0; i < changes.Count; i++)
            {
                RoundaboutRingNode existing = uniqueRingNodes.FirstOrDefault(node =>
                    Mathf.Abs(Mathf.DeltaAngle(
                        node.angle * Mathf.Rad2Deg,
                        changes[i].ringNode.angle * Mathf.Rad2Deg)) < 1f);
                if (existing != null)
                {
                    changes[i].ringNode = existing;
                }
                else
                {
                    uniqueRingNodes.Add(changes[i].ringNode);
                }
            }

            if (uniqueRingNodes.Count < 3)
            {
                result.messages.Add(
                    "Rotonda al nodo " + junction.nodeId +
                    " mantenuta come intersezione: servono almeno tre approcci validi.");
                continue;
            }

            var ring = new RoundaboutRing { junction = junction };
            for (int i = 0; i < changes.Count; i++)
            {
                RoundaboutArmChange change = changes[i];
                RoadPathBuildData source = prepared[change.pathIndex];
                prepared[change.pathIndex] = CopyPath(
                    source,
                    change.points,
                    change.atStart ? change.ringNode.nodeId : source.startNodeId,
                    change.atStart ? source.endNodeId : change.ringNode.nodeId,
                    false);
            }
            ring.nodes.AddRange(uniqueRingNodes);
            ring.nodes.Sort((left, right) => left.angle.CompareTo(right.angle));
            rings.Add(ring);
        }
        return prepared;
    }

    private static bool TryTrimPathToRoundabout(
        IReadOnlyList<Vector3> source,
        Vector3 center,
        float radius,
        bool trimStart,
        out List<Vector3> result)
    {
        var oriented = new List<Vector3>(source);
        if (!trimStart)
        {
            oriented.Reverse();
        }

        int crossingIndex = -1;
        float interpolation = 0f;
        float previousDistance = PlanarDistance(oriented[0], center);
        for (int i = 1; i < oriented.Count; i++)
        {
            float distance = PlanarDistance(oriented[i], center);
            if (distance >= radius)
            {
                float denominator = distance - previousDistance;
                interpolation = Mathf.Abs(denominator) > 0.00001f
                    ? Mathf.Clamp01((radius - previousDistance) / denominator)
                    : 1f;
                crossingIndex = i;
                break;
            }
            previousDistance = distance;
        }

        if (crossingIndex < 1)
        {
            result = null;
            return false;
        }

        result = new List<Vector3>(oriented.Count - crossingIndex + 1)
        {
            Vector3.Lerp(oriented[crossingIndex - 1], oriented[crossingIndex], interpolation)
        };
        for (int i = crossingIndex; i < oriented.Count; i++)
        {
            result.Add(oriented[i]);
        }
        if (!trimStart)
        {
            result.Reverse();
        }
        return result.Count >= 2;
    }

    private static float PlanarDistance(Vector3 left, Vector3 right)
    {
        float x = left.x - right.x;
        float z = left.z - right.z;
        return Mathf.Sqrt(x * x + z * z);
    }

    private static RoadPathBuildData CopyPath(
        RoadPathBuildData source,
        IReadOnlyList<Vector3> points,
        int startNodeId,
        int endNodeId,
        bool preserveBezier)
    {
        return new RoadPathBuildData
        {
            segmentId = source.segmentId,
            startNodeId = startNodeId,
            endNodeId = endNodeId,
            width = source.width,
            intersectionClearance = source.intersectionClearance,
            profile = source.profile,
            material = source.material,
            points = points,
            hasBezierControls = preserveBezier && source.hasBezierControls,
            controlPointA = source.controlPointA,
            controlPointB = source.controlPointB
        };
    }

    private static int AddRoundaboutCurves(
        IReadOnlyList<RoundaboutRing> rings,
        Dictionary<int, object> endpointNodes,
        Component spline,
        MethodInfo createNode,
        MethodInfo addCurve,
        List<CurveControlOverride> controlOverrides)
    {
        int curvesCreated = 0;
        for (int ringIndex = 0; ringIndex < rings.Count; ringIndex++)
        {
            RoundaboutRing ring = rings[ringIndex];
            float radius = Mathf.Max(1f, ring.junction.roundaboutIslandRadius) +
                           Mathf.Max(2f, ring.junction.roundaboutCarriagewayWidth) * 0.5f;
            for (int i = 0; i < ring.nodes.Count; i++)
            {
                RoundaboutRingNode start = ring.nodes[i];
                RoundaboutRingNode end = ring.nodes[(i + 1) % ring.nodes.Count];
                object startNode = GetOrCreateEndpoint(
                    endpointNodes, start.nodeId, start.position, spline, createNode);
                object endNode = GetOrCreateEndpoint(
                    endpointNodes, end.nodeId, end.position, spline, createNode);

                float delta = end.angle - start.angle;
                if (delta <= 0f)
                {
                    delta += Mathf.PI * 2f;
                }
                int subdivisions = Mathf.Max(1, Mathf.CeilToInt(delta / (Mathf.PI * 0.5f)));
                object previousNode = startNode;
                Vector3 previousPosition = start.position;
                float previousAngle = start.angle;
                for (int subdivision = 1; subdivision <= subdivisions; subdivision++)
                {
                    float t = subdivision / (float)subdivisions;
                    float nextAngle = start.angle + delta * t;
                    bool isLast = subdivision == subdivisions;
                    Vector3 nextPosition = isLast
                        ? end.position
                        : ring.junction.position +
                          new Vector3(Mathf.Cos(nextAngle), 0f, Mathf.Sin(nextAngle)) * radius;
                    nextPosition.y = ring.junction.position.y;
                    object nextNode = isLast
                        ? endNode
                        : InvokeWithOptionalArguments(createNode, spline, nextPosition);
                    object curve = InvokeWithOptionalArguments(
                        addCurve, spline, previousNode, nextNode);

                    float arc = nextAngle - previousAngle;
                    float handleLength = 4f / 3f * Mathf.Tan(arc * 0.25f) * radius;
                    Vector3 previousTangent = new Vector3(
                        -Mathf.Sin(previousAngle), 0f, Mathf.Cos(previousAngle));
                    Vector3 nextTangent = new Vector3(
                        -Mathf.Sin(nextAngle), 0f, Mathf.Cos(nextAngle));
                    controlOverrides.Add(new CurveControlOverride
                    {
                        curve = curve,
                        controlPointA = previousPosition + previousTangent * handleLength,
                        controlPointB = nextPosition - nextTangent * handleLength
                    });
                    previousNode = nextNode;
                    previousPosition = nextPosition;
                    previousAngle = nextAngle;
                    curvesCreated++;
                }
            }
        }
        return curvesCreated;
    }

    /// <summary>GeNa Pro è nel progetto (spline ed estensione strade compilate).</summary>
    internal static bool IsAvailable => FindType(SplineTypeNames) != null && FindType("GeNa.Core.GeNaRoadExtension") != null;

    internal static Type FindType(params string[] fullNames)
    {
        Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (int n = 0; n < fullNames.Length; n++)
        {
            Type cached;
            if (ResolvedTypes.TryGetValue(fullNames[n], out cached))
            {
                return cached;
            }
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type type = assemblies[i].GetType(fullNames[n], false);
                if (type != null)
                {
                    ResolvedTypes[fullNames[n]] = type;
                    return type;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Per ogni nodo del City Builder le direzioni con cui le strade dritte ne escono (lunghe quanto il primo
    /// tratto). Le strade curve (Bezier) valgono zero: lì non si raccorda. Ai nodi delle rotatorie si aggiungono
    /// due voci zero: l'anello fa da incrocio e i bracci arrivano dritti.
    /// </summary>
    public static Dictionary<int, List<Vector3>> CollectCornerDirections(
        IReadOnlyList<RoadPathBuildData> paths, IReadOnlyList<RoundaboutRingNodeIds> rings)
    {
        var result = new Dictionary<int, List<Vector3>>();
        void Add(int nodeId, Vector3 direction)
        {
            if (!result.TryGetValue(nodeId, out List<Vector3> list)) result[nodeId] = list = new List<Vector3>();
            list.Add(direction);
        }
        foreach (RoadPathBuildData path in paths)
        {
            if (path?.points == null || path.points.Count < 2) continue;
            int last = path.points.Count - 1;
            Add(path.startNodeId, path.hasBezierControls ? Vector3.zero : Flat(path.points[1] - path.points[0]));
            Add(path.endNodeId, path.hasBezierControls ? Vector3.zero : Flat(path.points[last - 1] - path.points[last]));
        }
        if (rings != null)
            foreach (RoundaboutRingNodeIds ring in rings)
                foreach (int nodeId in ring.NodeIds)
                {
                    Add(nodeId, Vector3.zero);
                    Add(nodeId, Vector3.zero);
                }
        return result;
    }

    private static Dictionary<int, List<Vector3>> CollectCornerDirections(
        IReadOnlyList<RoadPathBuildData> paths, IReadOnlyList<RoundaboutRing> rings)
    {
        var ids = new List<RoundaboutRingNodeIds>();
        if (rings != null)
            foreach (RoundaboutRing ring in rings)
                ids.Add(new RoundaboutRingNodeIds(ring.nodes.ConvertAll(node => node.nodeId)));
        return CollectCornerDirections(paths, ids);
    }

    /// <summary>Nodi di un anello di rotatoria (solo gli id, per <see cref="CollectCornerDirections"/>).</summary>
    public sealed class RoundaboutRingNodeIds
    {
        public readonly IReadOnlyList<int> NodeIds;
        public RoundaboutRingNodeIds(IReadOnlyList<int> nodeIds) { NodeIds = nodeIds; }
    }

    /// <summary>
    /// Distanza dal nodo a cui i tratti si fermano per il raccordo: "Curve morbide" e "Morbidezza" decidono quanto
    /// è ampio, al massimo mezza carreggiata (il raccordo resta dentro il pezzo d'angolo del marciapiede).
    /// </summary>
    private static float CornerCutLength(EffectiveRoadSettings effective)
    {
        if (!effective.smoothSpline) return 0f;
        float halfCarriageway = Mathf.Max(0.25f, (effective.width - 2f * effective.sidewalkOverlap) * 0.5f);
        return Mathf.Clamp01(effective.smoothStrength) * halfCarriageway;
    }

    /// <summary>Raccordi più corti di così non servono: GeNa unisce già le due curve.</summary>
    private const float MinCornerCut = 0.25f;

    /// <summary>Quota massima del tratto che il raccordo può prendersi.</summary>
    private const float MaxCornerCutFraction = 0.4f;

    /// <summary>
    /// Per ogni nodo con esattamente due strade dritte che fanno angolo, di quanto accorciarle per il raccordo.
    /// Deciso per nodo, quindi uguale per entrambe le strade.
    /// </summary>
    public static Dictionary<int, float> CornerCuts(Dictionary<int, List<Vector3>> corners, float cut)
    {
        var result = new Dictionary<int, float>();
        if (cut < MinCornerCut) return result;
        foreach (KeyValuePair<int, List<Vector3>> pair in corners)
        {
            if (pair.Value.Count != 2) continue;
            Vector3 a = pair.Value[0], b = pair.Value[1];
            if (a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) continue;
            float dot = Vector3.Dot(a.normalized, b.normalized);
            // Già allineate (nessun angolo) o svolta oltre i 120°: niente raccordo.
            if (dot < -0.996f || dot > 0.5f) continue;
            float d = Mathf.Min(cut, MaxCornerCutFraction * Mathf.Min(a.magnitude, b.magnitude));
            if (d >= MinCornerCut) result[pair.Key] = d;
        }
        return result;
    }

    /// <summary>
    /// Se l'estremo del tratto è un angolo da raccordare, il punto a cui il tratto si ferma
    /// (sul primo pezzo del tratto, alla distanza decisa per quel nodo).
    /// </summary>
    public static bool CornerCut(RoadPathBuildData path, bool atStart, IReadOnlyDictionary<int, float> cuts,
        out Vector3 point)
    {
        int last = path.points.Count - 1;
        Vector3 vertex = atStart ? path.points[0] : path.points[last];
        point = vertex;
        if (!cuts.TryGetValue(atStart ? path.startNodeId : path.endNodeId, out float d)) return false;
        Vector3 toward = atStart ? path.points[1] : path.points[last - 1];
        float length = Flat(toward - vertex).magnitude;
        if (length < 1e-4f) return false;
        point = Vector3.Lerp(vertex, toward, d / length);
        return true;
    }

    private static object CornerEnd(
        Dictionary<int, List<(object node, Vector3 point, Vector3 vertex)>> cornerEnds,
        int nodeId, Vector3 point, Vector3 vertex, Component spline, MethodInfo createNode)
    {
        object node = InvokeWithOptionalArguments(createNode, spline, point);
        if (!cornerEnds.TryGetValue(nodeId, out var ends)) cornerEnds[nodeId] = ends = new List<(object, Vector3, Vector3)>();
        ends.Add((node, point, vertex));
        return node;
    }

    /// <summary>
    /// Maniglie del raccordo da <paramref name="a"/> a <paramref name="b"/>, i punti in cui si fermano i due tratti:
    /// verso il nodo, così la curva parte e arriva nella direzione dei tratti. Con i due punti alla stessa distanza
    /// dal nodo è un arco di cerchio (quasi esatto).
    /// </summary>
    public static void CornerControls(Vector3 a, Vector3 vertex, Vector3 b, out Vector3 controlA, out Vector3 controlB)
    {
        Vector3 toA = Flat(a - vertex), toB = Flat(b - vertex);
        float angle = Vector3.Angle(toA, toB) * Mathf.Deg2Rad; // angolo interno tra i due tratti
        float turn = Mathf.PI - angle;                          // di quanto si svolta
        // Arco tangente ai due tratti: maniglia = 4/3 tan(turn/4) R, con R = d tan(angle/2).
        float k = turn < 1e-4f ? 1f / 3f
            : 4f / 3f * Mathf.Tan(turn * 0.25f) * Mathf.Tan(angle * 0.5f);
        controlA = a + (vertex - a) * Mathf.Clamp01(k);
        controlB = b + (vertex - b) * Mathf.Clamp01(k);
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    private static void ApplyCurveControlOverrides(
        IReadOnlyList<CurveControlOverride> overrides)
    {
        for (int i = 0; i < overrides.Count; i++)
        {
            CurveControlOverride item = overrides[i];
            if (item.curve == null)
            {
                throw new InvalidOperationException(
                    "GeNa non ha restituito la curva necessaria per applicare i control point.");
            }
            if (!SetProperty(item.curve, "P1", item.controlPointA) ||
                !SetProperty(item.curve, "P2", item.controlPointB))
            {
                throw new MissingMemberException(
                    "La versione installata di GeNa non permette di impostare P1/P2 sulle curve.");
            }
        }
    }

    /// <summary>Quota della sommità della carreggiata rispetto ai nodi: sotto marciapiedi e incroci.</summary>
    internal const float RoadSurfaceTop = 0.03f;

    /// <summary>Rialzo oltre il quale la misura della bombatura è considerata inattendibile.</summary>
    internal const float MaxPlausibleRoadCrown = 2f;

    /// <summary>
    /// GeNa costruisce la carreggiata bombata e rialzata di circa il 2,5% della larghezza (+0,31 m per una
    /// strada di 12 m): più alta del marciapiede e delle superfici d'incrocio, con uno scalino ai bordi.
    /// Si misura il rialzo sulle mesh generate e si abbassano i nodi della spline della stessa quantità,
    /// poi si rigenera: spostare solo le mesh non basta, GeNa le ricostruisce dalla spline al primo
    /// aggiornamento dell'editor.
    /// Il rialzo si misura punto per punto rispetto alla quota della strada sotto quel vertice, non tra
    /// la quota massima delle mesh e quella minima dei nodi: su un terreno in pendenza la differenza
    /// globale è il dislivello della città, e abbassarla seppellirebbe le strade.
    /// </summary>
    private static void LowerRoadSurface(
        Component spline,
        MethodInfo updateSpline,
        GameObject outputRoot,
        IReadOnlyList<RoadPathBuildData> paths,
        RoadMeshBuildResult result)
    {
        if (spline == null || outputRoot == null || paths == null || paths.Count == 0) return;

        float crown = MeasureRoadCrown(outputRoot, paths);
        if (float.IsNaN(crown)) return;
        if (crown > MaxPlausibleRoadCrown)
        {
            result.messages.Add("Bombatura GeNa misurata a " + crown.ToString("0.##") +
                                " m: valore non plausibile, carreggiata lasciata alla quota di GeNa.");
            return;
        }
        float delta = RoadSurfaceTop - crown;
        if (Mathf.Abs(delta) < 0.005f) return;

        if (!(spline.GetType().GetProperty("Nodes")?.GetValue(spline) is System.Collections.IList nodes) || nodes.Count == 0)
        {
            result.messages.Add("Impossibile abbassare la carreggiata GeNa: la spline non espone i nodi.");
            return;
        }
        PropertyInfo position = nodes[0].GetType().GetProperty("Position");
        if (position == null || !position.CanWrite)
        {
            result.messages.Add("Impossibile abbassare la carreggiata GeNa: i nodi non permettono di cambiare la posizione.");
            return;
        }
        foreach (object node in nodes)
        {
            var current = (Vector3)position.GetValue(node);
            position.SetValue(node, current + Vector3.up * delta);
        }
        updateSpline.Invoke(spline, null);

        float lowered = MeasureRoadCrown(outputRoot, paths);
        result.messages.Add("Carreggiata GeNa abbassata di " + (-delta).ToString("0.##") +
                            " m (sommità a " + (float.IsNaN(lowered) ? 0f : lowered).ToString("0.###") +
                            " m sopra i nodi).");
    }

    /// <summary>
    /// Rialzo della carreggiata rispetto alla linea della strada: per ogni vertice entro la semilarghezza
    /// di un tratto si confronta la quota del vertice con quella del tratto nello stesso punto. Si usa il
    /// 98° percentile per ignorare i pochi vertici anomali degli incroci. NaN se non c'è nulla da misurare.
    /// </summary>
    internal static float MeasureRoadCrown(GameObject outputRoot, IReadOnlyList<RoadPathBuildData> paths)
    {
        if (outputRoot == null || paths == null) return float.NaN;
        var index = new RoadLineIndex(paths);
        if (index.IsEmpty) return float.NaN;

        var crowns = new List<float>();
        foreach (MeshFilter filter in outputRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0) continue;
            Matrix4x4 toWorld = filter.transform.localToWorldMatrix;
            foreach (Vector3 vertex in mesh.vertices)
            {
                Vector3 world = toWorld.MultiplyPoint3x4(vertex);
                if (index.TryGetLineHeight(world, out float lineY)) crowns.Add(world.y - lineY);
            }
        }
        if (crowns.Count == 0) return float.NaN;
        crowns.Sort();
        return crowns[Mathf.Clamp(Mathf.FloorToInt((crowns.Count - 1) * 0.98f), 0, crowns.Count - 1)];
    }

    /// <summary>Indice spaziale dei tratti stradali sul piano XZ, per trovare la quota della strada sotto un punto.</summary>
    private sealed class RoadLineIndex
    {
        private const float CellSize = 16f;
        private const int BezierSteps = 16;

        private readonly List<Vector3> starts = new List<Vector3>();
        private readonly List<Vector3> ends = new List<Vector3>();
        private readonly List<float> halfWidths = new List<float>();
        private readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();

        public bool IsEmpty => starts.Count == 0;

        public RoadLineIndex(IReadOnlyList<RoadPathBuildData> paths)
        {
            foreach (RoadPathBuildData path in paths)
            {
                if (path?.points == null || path.points.Count < 2) continue;
                float halfWidth = Mathf.Max(1f, path.width * 0.5f) + 0.5f;
                List<Vector3> line = new List<Vector3>();
                if (path.hasBezierControls)
                {
                    Vector3 a = path.points[0];
                    Vector3 d = path.points[path.points.Count - 1];
                    for (int i = 0; i <= BezierSteps; i++)
                    {
                        float t = i / (float)BezierSteps;
                        float u = 1f - t;
                        line.Add(u * u * u * a + 3f * u * u * t * path.controlPointA +
                                 3f * u * t * t * path.controlPointB + t * t * t * d);
                    }
                }
                else
                {
                    line.AddRange(path.points);
                }
                for (int i = 1; i < line.Count; i++) Add(line[i - 1], line[i], halfWidth);
            }
        }

        private void Add(Vector3 a, Vector3 b, float halfWidth)
        {
            int id = starts.Count;
            starts.Add(a);
            ends.Add(b);
            halfWidths.Add(halfWidth);
            int x0 = Mathf.FloorToInt((Mathf.Min(a.x, b.x) - halfWidth) / CellSize);
            int x1 = Mathf.FloorToInt((Mathf.Max(a.x, b.x) + halfWidth) / CellSize);
            int z0 = Mathf.FloorToInt((Mathf.Min(a.z, b.z) - halfWidth) / CellSize);
            int z1 = Mathf.FloorToInt((Mathf.Max(a.z, b.z) + halfWidth) / CellSize);
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                long key = Key(x, z);
                if (!cells.TryGetValue(key, out List<int> list)) cells[key] = list = new List<int>();
                list.Add(id);
            }
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>Quota del tratto più vicino in pianta, se il punto cade entro la sua semilarghezza.</summary>
        public bool TryGetLineHeight(Vector3 point, out float height)
        {
            height = 0f;
            long key = Key(Mathf.FloorToInt(point.x / CellSize), Mathf.FloorToInt(point.z / CellSize));
            if (!cells.TryGetValue(key, out List<int> candidates)) return false;
            float best = float.MaxValue;
            bool found = false;
            foreach (int id in candidates)
            {
                Vector2 a = new Vector2(starts[id].x, starts[id].z);
                Vector2 b = new Vector2(ends[id].x, ends[id].z);
                Vector2 p = new Vector2(point.x, point.z);
                Vector2 ab = b - a;
                float lengthSq = ab.sqrMagnitude;
                float t = lengthSq > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq) : 0f;
                float distance = Vector2.Distance(p, a + ab * t);
                if (distance > halfWidths[id] || distance >= best) continue;
                best = distance;
                height = Mathf.Lerp(starts[id].y, ends[id].y, t);
                found = true;
            }
            return found;
        }
    }

    private static int CountGeneratedMeshes(GameObject outputRoot)
    {
        if (outputRoot == null)
        {
            return 0;
        }

        MeshFilter[] filters = outputRoot.GetComponentsInChildren<MeshFilter>(true);
        int count = 0;
        for (int i = 0; i < filters.Length; i++)
        {
            Mesh mesh = filters[i] != null ? filters[i].sharedMesh : null;
            if (mesh != null && mesh.vertexCount > 0)
            {
                count++;
            }
        }
        return count;
    }

    private static bool ClearExistingOutput(
        RoadNetworkBuildRequest request,
        GameObject exception)
    {
        bool removed = false;
        for (int i = request.outputParent.childCount - 1; i >= 0; i--)
        {
            Transform child = request.outputParent.GetChild(i);
            RoadMeshGeneratedOutput marker = child != null
                ? child.GetComponent<RoadMeshGeneratedOutput>()
                : null;
            bool belongsToEngine = marker != null
                ? string.Equals(marker.EngineId, EngineId, StringComparison.OrdinalIgnoreCase)
                : child != null && child.name == OutputName;
            if (child != null && child.gameObject != exception && belongsToEngine)
            {
                List<Component> splines = FindSplinesInRoot(child.gameObject);
                for (int splineIndex = 0; splineIndex < splines.Count; splineIndex++)
                {
                    DeleteBakedRoads(splines[splineIndex], false);
                }
                CityGeneratedUndo.Destroy(child.gameObject);
                removed = true;
            }
        }
        return removed;
    }

    private static List<Component> FindGeneratedSplines(CityManager manager)
    {
        var result = new List<Component>();
        if (manager == null)
        {
            return result;
        }
        Type splineType = FindType(SplineTypeNames);
        if (splineType == null)
        {
            return result;
        }
        for (int i = 0; i < manager.transform.childCount; i++)
        {
            Transform child = manager.transform.GetChild(i);
            RoadMeshGeneratedOutput marker = child.GetComponent<RoadMeshGeneratedOutput>();
            if (marker != null &&
                string.Equals(marker.EngineId, EngineId, StringComparison.OrdinalIgnoreCase))
            {
                result.AddRange(FindSplinesInRoot(child.gameObject));
            }
        }
        return result;
    }

    private static List<Component> FindSplinesInRoot(GameObject root)
    {
        var result = new List<Component>();
        Type splineType = FindType(SplineTypeNames);
        if (root == null || splineType == null)
        {
            return result;
        }
        Component[] components = root.GetComponentsInChildren<Component>(true);
        for (int i = 0; i < components.Length; i++)
        {
            if (components[i] != null && splineType.IsInstanceOfType(components[i]))
            {
                result.Add(components[i]);
            }
        }
        return result;
    }

    private static object GetRoadExtension(Component spline)
    {
        Type extensionType = FindType("GeNa.Core.GeNaRoadExtension");
        if (spline == null || extensionType == null)
        {
            return null;
        }
        MethodInfo method = spline.GetType()
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(candidate =>
                candidate.Name == "GetExtension" &&
                candidate.IsGenericMethodDefinition &&
                candidate.GetGenericArguments().Length == 1 &&
                candidate.GetParameters().Length == 0);
        return method?.MakeGenericMethod(extensionType).Invoke(spline, null);
    }

    private static void BakeGeneratedRoad(Component spline)
    {
        try
        {
            object extension = GetRoadExtension(spline);
            if (extension == null)
            {
                EditorUtility.DisplayDialog(
                    "Bake GeNa", "Road Extension non trovata sulla spline.", "OK");
                return;
            }
            MethodInfo bake = extension.GetType().GetMethod(
                "Bake",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(bool) },
                null);
            if (bake == null)
            {
                EditorUtility.DisplayDialog(
                    "Bake GeNa", "Questa versione di GeNa non supporta Bake(bool).", "OK");
                return;
            }
            bake.Invoke(extension, new object[] { true });
            EditorSceneManager.MarkSceneDirty(spline.gameObject.scene);
        }
        catch (Exception exception)
        {
            Debug.LogException(Unwrap(exception));
            EditorUtility.DisplayDialog(
                "Bake GeNa", "Bake non riuscito: " + Unwrap(exception).Message, "OK");
        }
    }

    private static void DeleteBakedRoads(Component spline, bool reactivateSpline)
    {
        try
        {
            object extension = GetRoadExtension(spline);
            MethodInfo delete = extension?.GetType().GetMethod(
                "DeleteBakedRoad",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(bool) },
                null);
            delete?.Invoke(extension, new object[] { reactivateSpline });
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[GeNa Roads] Rimozione bake non riuscita: " +
                             Unwrap(exception).Message);
        }
        if (reactivateSpline && spline != null)
        {
            spline.gameObject.SetActive(true);
            EditorSceneManager.MarkSceneDirty(spline.gameObject.scene);
        }
    }

    private static MethodInfo FindMethodWithRequiredPrefix(
        Type type,
        string name,
        params Type[] requiredTypes)
    {
        return type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method =>
            {
                if (method.Name != name)
                {
                    return false;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length < requiredTypes.Length)
                {
                    return false;
                }

                for (int i = 0; i < requiredTypes.Length; i++)
                {
                    Type requiredType = requiredTypes[i];
                    if (requiredType != null && parameters[i].ParameterType != requiredType)
                    {
                        return false;
                    }
                }

                for (int i = requiredTypes.Length; i < parameters.Length; i++)
                {
                    if (!parameters[i].IsOptional)
                    {
                        return false;
                    }
                }
                return true;
            });
    }

    private static MethodInfo FindParameterlessMethod(Type type, string name)
    {
        return type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(method => method.Name == name && method.GetParameters().Length == 0);
    }

    private static bool SetProperty(object target, string name, object value)
    {
        if (target == null)
        {
            return false;
        }
        PropertyInfo property = target.GetType().GetProperty(
            name, BindingFlags.Instance | BindingFlags.Public);
        if (property != null && property.CanWrite)
        {
            property.SetValue(target, value, null);
            return true;
        }
        return false;
    }

    private static bool SetEnumProperty(object target, string name, string enumValue)
    {
        if (target == null)
        {
            return false;
        }
        PropertyInfo property = target.GetType().GetProperty(
            name, BindingFlags.Instance | BindingFlags.Public);
        if (property == null || !property.CanWrite || !property.PropertyType.IsEnum)
        {
            return false;
        }
        object value = Enum.Parse(property.PropertyType, enumValue, true);
        property.SetValue(target, value, null);
        return true;
    }

    private static object InvokeWithOptionalArguments(
        MethodInfo method,
        object target,
        params object[] requiredArguments)
    {
        ParameterInfo[] parameters = method.GetParameters();
        var arguments = new object[parameters.Length];
        for (int i = 0; i < requiredArguments.Length; i++)
        {
            arguments[i] = requiredArguments[i];
        }
        for (int i = requiredArguments.Length; i < parameters.Length; i++)
        {
            arguments[i] = Type.Missing;
        }
        return method.Invoke(target, arguments);
    }

    private static float GetRepresentativeWidth(IReadOnlyList<RoadPathBuildData> paths)
    {
        if (paths == null || paths.Count == 0)
        {
            return 6.2f;
        }
        var widths = paths
            .Where(path => path != null && path.width > 0.01f)
            .Select(path => path.width)
            .OrderBy(value => value)
            .ToArray();
        return widths.Length == 0 ? 6.2f : widths[widths.Length / 2];
    }

    private static int CountJunctions(RoadNetworkBuildRequest request)
    {
        return request.junctions == null
            ? 0
            : request.junctions.Count(junction =>
                junction != null &&
                junction.connectedSegmentIds != null &&
                junction.connectedSegmentIds.Count > 1);
    }

    private static bool HasRoundabouts(RoadNetworkBuildRequest request)
    {
        if (request.junctions == null)
        {
            return false;
        }
        return request.junctions.Any(junction =>
            junction != null &&
            junction.IsRoundabout(
                junction.connectedSegmentIds == null ? 0 : junction.connectedSegmentIds.Count));
    }

    private static void AddWidthWarning(
        IReadOnlyList<RoadPathBuildData> paths,
        float selectedWidth,
        RoadMeshBuildResult result)
    {
        if (paths == null)
        {
            return;
        }
        bool varies = paths.Any(path =>
            path != null && Mathf.Abs(path.width - selectedWidth) > 0.05f);
        if (varies)
        {
            result.messages.Add(
                "Larghezze multiple rilevate: GeNa usa la larghezza mediana " +
                selectedWidth.ToString("0.##") + " m per questa spline.");
        }
    }

    private static void AddProfileWarning(
        IReadOnlyList<RoadPathBuildData> paths,
        RoadMeshBuildResult result)
    {
        if (paths == null)
        {
            return;
        }
        int distinctProfiles = paths
            .Where(path => path != null && path.profile != null)
            .Select(path => path.profile)
            .Distinct()
            .Count();
        if (distinctProfiles > 1)
        {
            result.messages.Add(
                "La rete usa " + distinctProfiles +
                " RoadProfile City Builder; la singola spline usa il profilo GeNa selezionato per tutte le strade.");
        }
    }

    private static Exception Unwrap(Exception exception)
    {
        while (exception is TargetInvocationException && exception.InnerException != null)
        {
            exception = exception.InnerException;
        }
        return exception;
    }

}
}
