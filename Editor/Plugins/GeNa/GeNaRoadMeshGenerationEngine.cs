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

    private sealed class MixedJunctionArm
    {
        public RoadPathBuildData path;
        public Vector3 direction;
        public float width;
    }

    private sealed class EffectiveRoadSettings
    {
        public UnityEngine.Object roadProfile;
        public float width;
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
            Undo.RegisterCreatedObjectUndo(outputRoot, "Generate GeNa Roads");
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
            Undo.RegisterCreatedObjectUndo(splineObject, "Create GeNa Road Spline");
            Undo.SetTransformParent(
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

            MethodInfo createNode = FindMethodWithRequiredPrefix(
                splineType, "CreateNewNode", typeof(Vector3));
            MethodInfo addCurve = FindMethodWithRequiredPrefix(
                splineType, "AddCurve", null, null);
            MethodInfo smoothSpline = FindMethodWithRequiredPrefix(splineType, "Smooth");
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
            foreach (RoadPathBuildData path in validPaths)
            {
                object previous = GetOrCreateEndpoint(
                    endpointNodes, path.startNodeId, path.points[0], spline, createNode);

                if (path.hasBezierControls)
                {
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
                    for (int i = 1; i < path.points.Count; i++)
                    {
                        bool isLast = i == path.points.Count - 1;
                        object next = isLast
                            ? GetOrCreateEndpoint(
                                endpointNodes, path.endNodeId, path.points[i], spline, createNode)
                            : InvokeWithOptionalArguments(createNode, spline, path.points[i]);
                        InvokeWithOptionalArguments(addCurve, spline, previous, next);
                        previous = next;
                        curvesCreated++;
                    }
                }
                result.roadsGenerated++;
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

            if (effective.smoothSpline)
            {
                if (smoothSpline == null)
                {
                    throw new MissingMethodException(
                        "Lo smoothing è attivo ma la versione installata di GeNa non espone Smooth.");
                }

                float smoothStrength = effective.smoothStrength;
                SetProperty(spline, "SmoothStrength", smoothStrength);
                InvokeWithOptionalArguments(smoothSpline, spline);
            }

            // Global smoothing makes chains continuous, but City Builder's
            // explicit cubic Bezier handles are authoritative for curved roads.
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
                AddWidthWarning(validPaths, width, result);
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
                ClearExistingOutput(request, outputRoot);
            }
            outputRoot.name = isProfileGroupBuild ? profileGroupOutputName : OutputName;
            result.outputRoot = outputRoot;
            EditorUtility.SetDirty(splineObject);
            if (request.sourceManager != null)
            {
                EditorUtility.SetDirty(request.sourceManager);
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
                Undo.DestroyObjectImmediate(splineObject);
            }
            if (outputRoot != null)
            {
                Undo.DestroyObjectImmediate(outputRoot);
            }
            result.outputRoot = null;
            result.succeeded = false;
            result.messages.Add("Errore GeNa: " + Unwrap(exception).Message);
            Undo.CollapseUndoOperations(undoGroup);
            return result;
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
        var groups = new List<RoadProfileGroup>();
        for (int i = 0; i < validPaths.Count; i++)
        {
            RoadPathBuildData path = validPaths[i];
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
            Undo.RegisterCreatedObjectUndo(outputRoot, "Generate GeNa Roads By Profile");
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

            int mixedJunctionCount = BuildMixedProfileJunctionSurfaces(
                request, validPaths, settings, outputRoot.transform, result);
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
                    " incroci tra profili diversi coperti con una superficie di giunzione senza interrompere le spline.");
            }
            if (request.sourceManager != null)
            {
                EditorUtility.SetDirty(request.sourceManager);
            }
            Undo.CollapseUndoOperations(undoGroup);
            return result;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (outputRoot != null)
            {
                Undo.DestroyObjectImmediate(outputRoot);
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
                Undo.RecordObject(manager, "Add GeNa Road Profile Mappings");
            }
            settings.profileMappings.Add(CreateProfileMapping(profile, settings));
            changed = true;
        }
        if (changed && manager != null)
        {
            EditorUtility.SetDirty(manager);
        }
    }

    private static GeNaRoadProfileMapping CreateProfileMapping(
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
                    Undo.RecordObject(manager, "Synchronize GeNa Road Profile Mappings");
                }
                settings.profileMappings.Add(CreateProfileMapping(profiles[i], settings));
                changed = true;
            }
        }
        if (changed)
        {
            EditorUtility.SetDirty(manager);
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

    private static int BuildMixedProfileJunctionSurfaces(
        RoadNetworkBuildRequest request,
        IReadOnlyList<RoadPathBuildData> paths,
        GeNaRoadMeshSettings settings,
        Transform parent,
        RoadMeshBuildResult result)
    {
        if (request == null || request.junctions == null || paths == null || parent == null)
        {
            return 0;
        }

        var pathsById = new Dictionary<int, RoadPathBuildData>();
        for (int i = 0; i < paths.Count; i++)
        {
            if (paths[i] != null) pathsById[paths[i].segmentId] = paths[i];
        }

        GameObject patchRoot = null;
        int generated = 0;
        for (int junctionIndex = 0; junctionIndex < request.junctions.Count; junctionIndex++)
        {
            RoadJunctionBuildData junction = request.junctions[junctionIndex];
            if (junction == null || junction.connectedSegmentIds == null ||
                junction.connectedSegmentIds.Count < 3 ||
                junction.IsRoundabout(junction.connectedSegmentIds.Count))
            {
                continue;
            }

            var arms = new List<MixedJunctionArm>();
            var profiles = new List<RoadProfile>();
            RoadPathBuildData dominant = null;
            for (int i = 0; i < junction.connectedSegmentIds.Count; i++)
            {
                if (!pathsById.TryGetValue(junction.connectedSegmentIds[i], out RoadPathBuildData path) ||
                    !TryGetJunctionDirection(path, junction.nodeId, out Vector3 direction))
                {
                    continue;
                }

                GeNaRoadProfileMapping mapping = FindProfileMapping(settings, path.profile);
                EffectiveRoadSettings effective = ResolveRoadSettings(
                    settings, mapping, new[] { path });
                arms.Add(new MixedJunctionArm
                {
                    path = path,
                    direction = direction,
                    width = Mathf.Max(0.5f, effective.width)
                });
                if (!profiles.Any(profile => ReferenceEquals(profile, path.profile)))
                {
                    profiles.Add(path.profile);
                }
                if (dominant == null || IsHigherPriority(path, dominant))
                {
                    dominant = path;
                }
            }

            if (arms.Count < 3 || profiles.Count < 2 || dominant == null)
            {
                continue;
            }

            GeNaRoadProfileMapping dominantMapping = FindProfileMapping(settings, dominant.profile);
            EffectiveRoadSettings dominantSettings = ResolveRoadSettings(
                settings, dominantMapping, new[] { dominant });
            Material material = GetGeNaIntersectionMaterial(dominantSettings.roadProfile) ??
                                dominant.material;
            if (material == null)
            {
                result.messages.Add(
                    "Incrocio misto al nodo " + junction.nodeId +
                    " non coperto: il profilo dominante non fornisce un materiale d'intersezione.");
                continue;
            }

            if (patchRoot == null)
            {
                patchRoot = new GameObject("Mixed Profile Junctions");
                Undo.RegisterCreatedObjectUndo(patchRoot, "Generate Mixed Road Junctions");
                patchRoot.transform.SetParent(parent, false);
            }
            if (BuildMixedJunctionSurface(
                junction, arms, dominantSettings, material,
                patchRoot.transform, junctionIndex))
            {
                generated++;
            }
        }

        if (patchRoot != null && patchRoot.transform.childCount == 0)
        {
            Undo.DestroyObjectImmediate(patchRoot);
        }
        return generated;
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

    private static bool BuildMixedJunctionSurface(
        RoadJunctionBuildData junction,
        IReadOnlyList<MixedJunctionArm> arms,
        EffectiveRoadSettings dominantSettings,
        Material material,
        Transform parent,
        int index)
    {
        float extension = 0.25f;
        for (int i = 0; i < arms.Count; i++)
        {
            extension = Mathf.Max(
                extension,
                Mathf.Max(arms[i].width * 0.8f, arms[i].path.intersectionClearance));
        }
        extension *= Mathf.Clamp(dominantSettings.intersectionSize, 0.8f, 1.2f);

        var corners = new List<Vector3>(arms.Count * 2);
        for (int i = 0; i < arms.Count; i++)
        {
            MixedJunctionArm arm = arms[i];
            Vector3 normal = Vector3.Cross(Vector3.up, arm.direction).normalized;
            Vector3 end = junction.position + arm.direction * extension;
            float halfWidth = arm.width * 0.5f;
            corners.Add(end - normal * halfWidth);
            corners.Add(end + normal * halfWidth);
        }

        List<Vector3> hull = ConvexHullXZ(corners);
        if (hull.Count < 3)
        {
            return false;
        }

        const float surfaceOffset = 0.035f;
        var vertices = new Vector3[hull.Count + 1];
        var uvs = new Vector2[vertices.Length];
        var triangles = new int[hull.Count * 3];
        vertices[0] = junction.position + Vector3.up * surfaceOffset;
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < hull.Count; i++)
        {
            vertices[i + 1] = hull[i] + Vector3.up * surfaceOffset;
            Vector3 local = hull[i] - junction.position;
            uvs[i + 1] = new Vector2(
                0.5f + local.x / (extension * 2f),
                0.5f + local.z / (extension * 2f));
            int next = (i + 1) % hull.Count;
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = next + 1;
            triangles[i * 3 + 2] = i + 1;
        }

        var mesh = new Mesh
        {
            name = "GeNaMixedJunction_" + junction.nodeId,
            vertices = vertices,
            triangles = triangles,
            uv = uvs
        };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        GameObject surface = new GameObject("Mixed Junction " + junction.nodeId);
        surface.transform.SetParent(parent, true);
        surface.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = surface.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = dominantSettings.castShadows
            ? UnityEngine.Rendering.ShadowCastingMode.On
            : UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = dominantSettings.receiveShadows;
        // La superficie copre soltanto la cucitura visiva. I collider delle
        // strade GeNa sottostanti restano continui e non vanno duplicati.
        Undo.RegisterCreatedObjectUndo(surface, "Generate Mixed Road Junction");
        return true;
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


    private static List<Vector3> ConvexHullXZ(List<Vector3> points)
    {
        points.Sort((left, right) =>
        {
            int x = left.x.CompareTo(right.x);
            return x != 0 ? x : left.z.CompareTo(right.z);
        });
        var hull = new List<Vector3>();
        for (int i = 0; i < points.Count; i++)
        {
            while (hull.Count >= 2 &&
                   HullCross(hull[hull.Count - 2], hull[hull.Count - 1], points[i]) <= 0f)
            {
                hull.RemoveAt(hull.Count - 1);
            }
            hull.Add(points[i]);
        }
        int lowerCount = hull.Count;
        for (int i = points.Count - 2; i >= 0; i--)
        {
            while (hull.Count > lowerCount &&
                   HullCross(hull[hull.Count - 2], hull[hull.Count - 1], points[i]) <= 0f)
            {
                hull.RemoveAt(hull.Count - 1);
            }
            hull.Add(points[i]);
        }
        if (hull.Count > 1) hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    private static float HullCross(Vector3 a, Vector3 b, Vector3 c)
    {
        return (b.x - a.x) * (c.z - a.z) -
               (b.z - a.z) * (c.x - a.x);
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
            Undo.RecordObject(manager, "Change GeNa Road Settings");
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
            EditorUtility.SetDirty(manager);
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
                Undo.RecordObject(manager, "Change GeNa Road Profile Mapping");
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
                EditorUtility.SetDirty(manager);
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
                Undo.RecordObject(manager, "Copy GeNa Fallback Settings");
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
                EditorUtility.SetDirty(manager);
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

    private static Type FindType(params string[] fullNames)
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
                Undo.DestroyObjectImmediate(child.gameObject);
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
