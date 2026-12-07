using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>
/// Costruisce nella scena un edificio modulare a partire da un lotto con kit
/// (<see cref="CityLot.IsModular"/>). I pezzi composti solo da mesh vengono uniti per materiale
/// senza istanziarli (pochi oggetti per edificio); quelli con altri componenti (LODGroup, luci,
/// script) vengono istanziati come prefab.
/// </summary>
public static class ModularBuildingBuilder
{
    internal sealed class MeshPart
    {
        public Mesh mesh;
        public Material[] materials;
        public Matrix4x4 matrix;   // nello spazio della radice del prefab
    }

    internal sealed class PieceCache
    {
        public bool combinable;
        public readonly List<MeshPart> parts = new List<MeshPart>();
    }

    public sealed class BuildStats
    {
        public int buildings;
        public int pieces;
        public int missingPieces;
        public int combinedMeshes;
    }

    /// <summary>Cache dei prefab analizzati: valida per una sessione di spawn.</summary>
    public sealed class Session
    {
        private readonly Dictionary<GameObject, PieceCache> cache = new Dictionary<GameObject, PieceCache>();
        public readonly BuildStats stats = new BuildStats();

        internal bool TryGet(GameObject prefab, out PieceCache value) => cache.TryGetValue(prefab, out value);
        internal void Store(GameObject prefab, PieceCache value) => cache[prefab] = value;
    }

    /// <summary>Seme dell'edificio: stabile per lotto e isolato.</summary>
    public static int SeedFor(CityLot lot)
    {
        unchecked { return lot.id * 73856093 ^ lot.blockID * 19349663 ^ 0x2C1B3C6D; }
    }

    public static ModularBuildingPlan PlanFor(CityLot lot, out ModularBuildingStyle style)
    {
        style = null;
        if (lot == null || !lot.IsModular) return null;
        ModularBuildingKit kit = lot.modularKit;
        float target = lot.targetHeight > 0f ? lot.targetHeight : lot.buildingHeight;
        target = Mathf.Min(target, ModularBuildingPlanner.MaxHeightFor(kit, lot.modularFrontModules, lot.modularDepthModules));
        int seed = SeedFor(lot);
        int styleIndex = ModularBuildingPlanner.PickStyle(kit.styles, target, seed);
        if (styleIndex < 0) return null;
        style = kit.styles[styleIndex];
        ModularBuildingPlan plan = ModularBuildingPlanner.Plan(
            ModularGrid.From(kit), style, lot.modularFrontModules, lot.modularDepthModules, target, seed);
        plan.styleIndex = styleIndex;
        return plan;
    }

    /// <summary>Centro e rotazione (solo yaw) dell'edificio nel lotto.</summary>
    public static void GetPose(CityLot lot, out Vector3 center, out Quaternion rotation)
    {
        center = Vector3.zero;
        for (int i = 0; i < 4; i++) center += lot.vertices[i];
        center *= 0.25f;
        Vector3 forward = lot.assignedSpawnRotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f)
        {
            Vector3 front = (lot.vertices[0] + lot.vertices[1]) * 0.5f;
            forward = center - front;
            forward.y = 0f;
        }
        rotation = forward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(forward.normalized, Vector3.up) : Quaternion.identity;
    }

    public static GameObject Build(CityLot lot, Transform parent, Session session)
    {
        if (session == null) session = new Session();
        ModularBuildingPlan plan = PlanFor(lot, out ModularBuildingStyle style);
        if (plan == null || plan.pieces.Count == 0) return null;
        ModularBuildingKit kit = lot.modularKit;

        GetPose(lot, out Vector3 center, out Quaternion rotation);
        var root = new GameObject(kit.name + "_" + (string.IsNullOrWhiteSpace(style.name) ? "Stile" : style.name)
                                  + "_B" + lot.blockID + "_L" + lot.id);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(center, rotation);

        var combine = new Dictionary<Material, List<CombineInstance>>();
        foreach (ModularPiecePlacement placement in plan.pieces)
        {
            List<ModularPiece> list = ModularBuildingPlanner.ListFor(style, placement);
            GameObject prefab = placement.pieceIndex >= 0 && placement.pieceIndex < list.Count && list[placement.pieceIndex] != null
                ? list[placement.pieceIndex].prefab
                : null;
            if (prefab == null)
            {
                session.stats.missingPieces++;
                continue;
            }

            Quaternion pieceRotation = Quaternion.Euler(0f, placement.localYaw, 0f) * prefab.transform.localRotation;
            PieceCache cache = Analyse(prefab, session);
            if (kit.combineMeshes && cache.combinable)
            {
                Matrix4x4 pieceMatrix = Matrix4x4.TRS(placement.localPosition, pieceRotation, prefab.transform.localScale);
                foreach (MeshPart part in cache.parts)
                {
                    Matrix4x4 matrix = pieceMatrix * part.matrix;
                    for (int s = 0; s < part.mesh.subMeshCount; s++)
                    {
                        Material material = part.materials.Length > 0 ? part.materials[Mathf.Min(s, part.materials.Length - 1)] : null;
                        if (material == null) continue;
                        if (!combine.TryGetValue(material, out List<CombineInstance> instances))
                            combine[material] = instances = new List<CombineInstance>();
                        instances.Add(new CombineInstance { mesh = part.mesh, subMeshIndex = s, transform = matrix });
                    }
                }
            }
            else
            {
                GameObject instance = PrefabUtility.IsPartOfPrefabAsset(prefab)
                    ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform)
                    : Object.Instantiate(prefab, root.transform);
                if (instance == null) { session.stats.missingPieces++; continue; }
                instance.transform.localPosition = placement.localPosition;
                instance.transform.localRotation = pieceRotation;
                instance.transform.localScale = prefab.transform.localScale;
                CityGeneratedUndo.RecordPrefabInstance(instance);
            }
            session.stats.pieces++;
        }

        foreach (KeyValuePair<Material, List<CombineInstance>> group in combine)
        {
            int vertices = 0;
            foreach (CombineInstance instance in group.Value) vertices += instance.mesh.vertexCount;
            var mesh = new Mesh
            {
                name = root.name + "_" + group.Key.name,
                indexFormat = vertices > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.CombineMeshes(group.Value.ToArray(), true, true);
            mesh.RecalculateBounds();
            var child = new GameObject(group.Key.name);
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterial = group.Key;
            session.stats.combinedMeshes++;
        }

        if (combine.Count > 0)
        {
            // Le mesh unite non hanno collider: un box con l'ingombro dell'edificio.
            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, plan.height * 0.5f, 0f);
            box.size = new Vector3(plan.width, plan.height, plan.depth);
        }

        session.stats.buildings++;
        return root;
    }

    /// <summary>Impronta (XZ, mondo) dell'edificio, leggermente ristretta per tollerare lotti adiacenti.</summary>
    public static Vector2[] Footprint(CityLot lot, float shrink = 0.05f)
    {
        Vector3 center = Vector3.zero;
        for (int i = 0; i < 4; i++) center += lot.vertices[i];
        center *= 0.25f;
        var result = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            Vector3 v = lot.vertices[i];
            Vector3 toCenter = center - v;
            toCenter.y = 0f;
            float length = toCenter.magnitude;
            if (length > shrink) v += toCenter / length * shrink;
            result[i] = new Vector2(v.x, v.z);
        }
        return result;
    }

    private static PieceCache Analyse(GameObject prefab, Session session)
    {
        if (session.TryGet(prefab, out PieceCache cache)) return cache;
        cache = new PieceCache { combinable = true };
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
        foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
        {
            if (component == null) continue;
            if (component is Transform || component is MeshFilter || component is MeshRenderer || component is Collider) continue;
            cache.combinable = false;
            break;
        }
        if (cache.combinable)
        {
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(false))
            {
                var renderer = filter.GetComponent<MeshRenderer>();
                if (filter.sharedMesh == null || renderer == null || !renderer.enabled) continue;
                cache.parts.Add(new MeshPart
                {
                    mesh = filter.sharedMesh,
                    materials = renderer.sharedMaterials,
                    matrix = toRoot * filter.transform.localToWorldMatrix
                });
            }
            if (cache.parts.Count == 0) cache.combinable = false;
        }
        session.Store(prefab, cache);
        return cache;
    }
}
}
