using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;

namespace BSCCityBuilder.Rendering
{
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class RoadMeshEngineAttribute : Attribute
{
    public string Id { get; }
    public string DisplayName { get; }
    public string Description { get; }
    public int Order { get; set; }

    public RoadMeshEngineAttribute(string id, string displayName, string description = "")
    {
        Id = id;
        DisplayName = displayName;
        Description = description;
    }
}

public sealed class RoadPathBuildData
{
    public int segmentId;
    public int startNodeId;
    public int endNodeId;
    public float width;
    public float intersectionClearance;
    public RoadProfile profile;
    public Material material;
    public IReadOnlyList<Vector3> points;
    public bool hasBezierControls;
    public Vector3 controlPointA;
    public Vector3 controlPointB;
}

[Serializable]
public sealed class GeNaRoadProfileMapping
{
    [Tooltip("Tipo di strada del City Builder associato a queste impostazioni GeNa.")]
    public RoadProfile cityRoadProfile;
    [Tooltip("GeNaRoadProfile usato per generare i segmenti di questo tipo.")]
    public UnityEngine.Object geNaRoadProfile;
    public bool overrideRoadWidth;
    [Min(0.5f)] public float roadWidth = 6.2f;
    public bool smoothSpline = true;
    [Range(0f, 1f)] public float smoothStrength = 0.8f;
    public bool levelIntersectionTangents = true;
    [Range(0.8f, 1.2f)] public float intersectionSize = 1f;
    public bool useSlopedCrossSection;
    public bool conformToGround;
    [Range(0f, 20f)] public float groundAttractDistance;
    public bool addCollider = true;
    public bool raycastTerrainOnly = true;
    public bool splitAtTerrains = true;
    public bool castShadows;
    public bool receiveShadows = true;
    public bool attachCarveExtension;
    [Min(0f)] public float carveShoulder = 3f;
    public bool attachClearTreesExtension;
    public bool attachClearDetailsExtension;
    public bool attachClearCollidersExtension;
    public bool attachTerrainTextureExtension;
    [Min(0)] public int terrainTexturePrototypeIndex;
}

[Serializable]
public sealed class GeNaRoadMeshSettings
{
    public bool overrideRoadWidth;
    [Min(0.5f)] public float roadWidth = 6.2f;
    public bool smoothSpline = true;
    [Range(0f, 1f)] public float smoothStrength = 0.8f;
    public bool levelIntersectionTangents = true;
    [Range(0.8f, 1.2f)] public float intersectionSize = 1f;
    public bool useSlopedCrossSection;
    public bool conformToGround;
    [Range(0f, 20f)] public float groundAttractDistance;
    public bool addCollider = true;
    public bool raycastTerrainOnly = true;
    public bool splitAtTerrains = true;
    public bool castShadows;
    public bool receiveShadows = true;
    [Tooltip("Profilo GeNa opzionale. Rimane UnityEngine.Object per non creare una dipendenza hard da GeNa.")]
    public UnityEngine.Object roadProfile;
    public bool attachCarveExtension;
    [Min(0f)] public float carveShoulder = 3f;
    public bool attachClearTreesExtension;
    public bool attachClearDetailsExtension;
    public bool attachClearCollidersExtension;
    public bool attachTerrainTextureExtension;
    [Min(0)] public int terrainTexturePrototypeIndex;
    [Tooltip("Associazione tra RoadProfile City Builder e profilo/proprietà GeNa.")]
    public List<GeNaRoadProfileMapping> profileMappings = new List<GeNaRoadProfileMapping>();
    [Tooltip("GeNa genera solo la carreggiata: aggiunge marciapiedi e cordoli dei tipi di strada " +
             "(larghezza e materiali del marciapiede nel tipo di strada).")]
    public bool generateSidewalks = true;
    [Tooltip("Aggiunge anche la segnaletica del City Builder (corsie, strisce pedonali). " +
             "Di solito il profilo GeNa ha già la sua.")]
    public bool generateMarkings;
    [Tooltip("Metri per lato di cui la carreggiata GeNa si allarga sotto il marciapiede (solo per i tipi di strada " +
             "con marciapiede e senza larghezza sovrascritta): nasconde il bordo della texture GeNa sotto il cordolo. " +
             "Marciapiedi, lotti e arredo restano dove sono.")]
    [Range(0f, 1.5f)] public float sidewalkOverlap = 0.5f;
}

public sealed class RoadJunctionBuildData
{
    public int nodeId;
    public Vector3 position;
    public IReadOnlyList<int> connectedSegmentIds;
    public CityJunctionType junctionType;
    public float roundaboutIslandRadius;
    public float roundaboutCarriagewayWidth;
    public int roundaboutResolution;
    public Material roundaboutIslandMaterial;
    public bool generateRoundaboutIsland;

    public float RoundaboutOuterRadius =>
        Mathf.Max(1f, roundaboutIslandRadius) + Mathf.Max(2f, roundaboutCarriagewayWidth);

    public float GetRoundaboutConnectionRadius(float roadWidth)
    {
        float innerRadius = Mathf.Max(1f, roundaboutIslandRadius);
        float laneWidth = Mathf.Max(2f, roundaboutCarriagewayWidth);
        return Mathf.Min(
            innerRadius + laneWidth,
            innerRadius + Mathf.Max(laneWidth * 0.5f, Mathf.Max(0.1f, roadWidth) * 0.5f));
    }

    public bool IsRoundabout(int validArmCount)
    {
        return validArmCount >= 3 &&
               (junctionType == CityJunctionType.Roundabout ||
                junctionType == CityJunctionType.Auto);
    }
}

public sealed class RoadNetworkBuildRequest
{
    public string cityName;
    public string outputRootName;
    public Transform outputParent;
    public CityManager sourceManager;
    public IReadOnlyList<RoadPathBuildData> paths;
    public IReadOnlyList<RoadJunctionBuildData> junctions;
}

public sealed class RoadMeshBuildResult
{
    public bool succeeded;
    public GameObject outputRoot;
    public int roadsGenerated;
    public int junctionsGenerated;
    public int roundaboutsGenerated;
    /// <summary>Oggetti di dettaglio (marciapiedi, cordoli, segnaletica).</summary>
    public int detailMeshesGenerated;
    public int sidewalkCornersGenerated;
    public int crosswalksGenerated;
    public readonly List<string> messages = new List<string>();

    public string ToMultilineString()
    {
        var lines = new List<string>
        {
            succeeded ? "Generazione completata." : "Generazione non completata.",
            "Strade: " + roadsGenerated,
            "Giunzioni: " + junctionsGenerated,
            "Rotonde: " + roundaboutsGenerated
        };
        if (detailMeshesGenerated > 0)
        {
            lines.Add("Dettagli: " + detailMeshesGenerated + " mesh, " + sidewalkCornersGenerated +
                " angoli di marciapiede, " + crosswalksGenerated + " strisce pedonali");
        }
        lines.AddRange(messages);
        return string.Join("\n", lines);
    }
}

public interface IRoadMeshGenerationEngine
{
    RoadMeshBuildResult Build(RoadNetworkBuildRequest request);
    bool Clear(RoadNetworkBuildRequest request);
}

[DisallowMultipleComponent]
public sealed class RoadMeshGeneratedOutput : MonoBehaviour
{
    [SerializeField] private string engineId;

    public string EngineId => engineId;

    public void Initialize(string value)
    {
        engineId = value;
    }
}
}
