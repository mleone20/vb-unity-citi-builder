using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Costruisce nella scena l'edificio procedurale di un lotto (<see cref="CityLot.IsProcedural"/>):
/// una mesh con un submesh per materiale, nella posa del lotto, e un BoxCollider con l'ingombro.
/// La mesh vive nella scena, come quelle unite degli edifici modulari.
/// </summary>
public static class ProceduralBuildingBuilder
{
    public sealed class BuildStats
    {
        public int buildings;
        public int vertices;
        public int missingMaterials;
    }

    public static GameObject Build(CityLot lot, CityBuildingRules rules, ZoneBuildingRule rule, Transform parent, BuildStats stats = null)
    {
        if (lot == null || lot.vertices == null || lot.vertices.Count < 4) return null;
        ProceduralBuildingSpec spec = CityBuildingLotPlanner.SpecFor(lot, rules, rule);
        if (rule != null && rule.facadeKit != null)
        {
            GameObject kitBuilding = BuildWithKit(lot, spec, rule, parent, stats);
            if (kitBuilding != null) return kitBuilding;
        }
        ProceduralBuildingMeshData data = ProceduralBuildingMesher.Build(spec);
        if (data.vertices.Count == 0) return null;

        string zoneName = rule != null && rule.zone != null ? rule.zone.name : "Edificio";
        string name = zoneName + "_" + spec.floors + "p_B" + lot.blockID + "_L" + lot.id;
        Mesh mesh = ProceduralBuildingMesher.ToMesh(data, name, out List<ProceduralSlot> slots);

        var materials = new Material[slots.Count];
        Material wall = rules != null ? rules.WallMaterialFor(rule, CitySeed.Value01(spec.seed, 5, 0, 1)) : null;
        for (int i = 0; i < slots.Count; i++)
        {
            materials[i] = MaterialFor(rules, slots[i], wall, spec.roof);
            if (materials[i] == null && stats != null) stats.missingMaterials++;
        }

        ModularBuildingBuilder.GetPose(lot, out Vector3 center, out Quaternion rotation);
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(center, rotation);
        root.AddComponent<MeshFilter>().sharedMesh = mesh;
        root.AddComponent<MeshRenderer>().sharedMaterials = materials;

        BoxCollider box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, spec.WallHeight * 0.5f, 0f);
        box.size = new Vector3(spec.width, spec.WallHeight, spec.depth);

        if (stats != null)
        {
            stats.buildings++;
            stats.vertices += data.vertices.Count;
        }
        return root;
    }

    /// <summary>Edificio costruito dal kit di facciata della zona, nella posa del lotto, con il collider dell'ingombro.</summary>
    private static GameObject BuildWithKit(CityLot lot, ProceduralBuildingSpec spec, ZoneBuildingRule rule, Transform parent, BuildStats stats)
    {
        string zoneName = rule.zone != null ? rule.zone.name : "Edificio";
        string name = zoneName + "_" + rule.facadeKit.name + "_" + spec.floors + "p_B" + lot.blockID + "_L" + lot.id;
        GameObject root = rule.facadeKit.Build(spec, name, parent, out float height, out int vertices);
        if (root == null) return null;

        ModularBuildingBuilder.GetPose(lot, out Vector3 center, out Quaternion rotation);
        root.transform.SetPositionAndRotation(center, rotation);
        BoxCollider box = root.GetComponent<BoxCollider>();
        if (box == null) box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, height * 0.5f, 0f);
        box.size = new Vector3(spec.width, height, spec.depth);

        if (stats != null)
        {
            stats.buildings++;
            stats.vertices += vertices;
        }
        return root;
    }

    public static Material MaterialFor(CityBuildingRules rules, ProceduralSlot slot, Material wall, ProceduralRoof roof = ProceduralRoof.Flat)
    {
        if (rules == null) return null;
        switch (slot)
        {
            case ProceduralSlot.Glass: return rules.glassMaterial;
            case ProceduralSlot.Trim: return rules.trimMaterial != null ? rules.trimMaterial : wall;
            case ProceduralSlot.Roof: return RoofMaterial(rules, roof);
            case ProceduralSlot.Door: return rules.doorMaterial != null ? rules.doorMaterial : rules.glassMaterial;
            default: return wall;
        }
    }

    /// <summary>Materiale del tetto: piano o a falde secondo la forma.</summary>
    public static Material RoofMaterial(CityBuildingRules rules, ProceduralRoof roof)
    {
        if (rules == null) return null;
        return roof == ProceduralRoof.Flat || rules.pitchedRoofMaterial == null ? rules.flatRoofMaterial : rules.pitchedRoofMaterial;
    }
}
}
