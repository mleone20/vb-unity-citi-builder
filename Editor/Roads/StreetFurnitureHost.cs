using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Components;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Editor.Roads
{
/// <summary>
/// Istanzia l'arredo urbano del <see cref="StreetFurnitureSet"/> assegnato al CityManager
/// lungo i marciapiedi della rete (stessa geometria del motore stradale predefinito).
/// </summary>
public static class StreetFurnitureHost
{
    public const string OutputRootName = "Generated Street Furniture";

    public sealed class Result
    {
        public int placed;
        public int missingPrefab;
        public int rejectedByClearance;
        public readonly List<string> messages = new List<string>();

        public string ToMultilineString()
        {
            var text = new StringBuilder();
            text.Append("Arredo urbano: ").Append(placed).Append(" oggetti");
            if (rejectedByClearance > 0) text.Append(", ").Append(rejectedByClearance).Append(" scartati per mancanza di spazio");
            if (missingPrefab > 0) text.Append(", ").Append(missingPrefab).Append(" senza prefab");
            foreach (string message in messages) text.Append('\n').Append(message);
            return text.ToString();
        }
    }

    public static Result Build(CityManager manager)
    {
        var result = new Result();
        StreetFurnitureSet set = manager != null ? manager.GetStreetFurnitureSet() : null;
        if (set == null)
        {
            result.messages.Add("Nessun Street Furniture Set assegnato al CityManager.");
            return result;
        }

        RoadNetworkBuildRequest request = CityRoadMeshGenerationHost.CreateRequest(manager);
        if (request == null)
        {
            result.messages.Add("CityManager o CityData non validi.");
            return result;
        }

        RoadDetailResult details = DefaultRoadMeshGenerationEngine.ComputeDetailGeometry(request);
        if (details.sidewalkSpans.Count == 0 && details.approaches.Count == 0)
        {
            result.messages.Add("Nessun marciapiede: imposta sidewalkWidth nei RoadProfile (sezione stradale).");
        }
        JunctionControlMap junctions = Junctions(set, details);
        StreetFurniturePlan plan = StreetFurniturePlanner.Plan(details, set.rules, set.seed,
            ZoneLookup(manager.GetCityData()), junctions);
        if (junctions != null) result.messages.Add(DescribeJunctions(junctions));
        result.rejectedByClearance = plan.rejectedByClearance;

        Clear(manager);
        var root = new GameObject(OutputRootName);
        root.transform.SetParent(manager.transform, false);
        CityGeneratedUndo.RegisterCreated(root, "Generate Street Furniture");

        var groups = new Dictionary<int, Transform>();
        foreach (StreetFurnitureInstance instance in plan.placements)
        {
            StreetFurnitureRule rule = set.rules[instance.ruleIndex];
            GameObject prefab = instance.prefabIndex >= 0 ? rule.prefabs[instance.prefabIndex] : null;
            if (prefab == null)
            {
                result.missingPrefab++;
                continue;
            }

            if (!groups.TryGetValue(instance.ruleIndex, out Transform group))
            {
                var groupObject = new GameObject(string.IsNullOrWhiteSpace(rule.name) ? "Regola " + instance.ruleIndex : rule.name);
                groupObject.transform.SetParent(root.transform, false);
                groups[instance.ruleIndex] = group = groupObject.transform;
            }

            GameObject spawned = PrefabUtility.IsPartOfPrefabAsset(prefab)
                ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, group)
                : Object.Instantiate(prefab, group);
            if (spawned == null)
            {
                result.missingPrefab++;
                continue;
            }
            spawned.transform.SetPositionAndRotation(instance.position, instance.rotation * prefab.transform.rotation);
            spawned.transform.localScale = prefab.transform.localScale * instance.scale;
            CityGeneratedUndo.RecordPrefabInstance(spawned);
            result.placed++;
        }

        for (int i = 0; i < set.rules.Count; i++)
        {
            StreetFurnitureRule rule = set.rules[i];
            if (rule != null && rule.enabled && i < plan.placedPerRule.Length && plan.placedPerRule[i] == 0)
                result.messages.Add("La regola '" + rule.name + "' non ha piazzato nulla (filtri, marciapiedi o spazio).");
        }

        int removed = RemoveBlockedVehicles(manager, ParkingBlockers(manager));
        if (removed > 0) result.messages.Add(removed + " veicoli tolti dai cantieri e dalle aree chiuse.");
        return result;
    }

    /// <summary>Volumi senza veicoli dell'arredo generato (cantieri in carreggiata...).</summary>
    public static List<ParkingBlocker> ParkingBlockers(CityManager manager)
    {
        var list = new List<ParkingBlocker>();
        Transform root = manager != null ? manager.transform.Find(OutputRootName) : null;
        if (root != null) root.GetComponentsInChildren(true, list);
        return list;
    }

    /// <summary>Distrugge i veicoli del traffico generato che cadono nei volumi.</summary>
    public static int RemoveBlockedVehicles(CityManager manager, List<ParkingBlocker> blockers)
    {
        if (blockers.Count == 0 || manager == null) return 0;
        Transform traffic = manager.transform.Find(TrafficHost.OutputRootName);
        if (traffic == null) return 0;
        var doomed = new List<GameObject>();
        foreach (Transform group in traffic)
            foreach (Transform vehicle in group)
                if (ParkingBlocker.AnyContains(blockers, vehicle.position)) doomed.Add(vehicle.gameObject);
        foreach (GameObject go in doomed) CityGeneratedUndo.Destroy(go);
        return doomed.Count;
    }

    /// <summary>Tipo di ogni incrocio secondo la tabella dell'arredo; null se la tabella è vuota (tutto come prima).</summary>
    public static JunctionControlMap Junctions(StreetFurnitureSet set, RoadDetailResult details)
    {
        if (set == null || set.junctions == null || set.junctions.IsEmpty) return null;
        return JunctionControlPlanner.Plan(details, set.junctions, set.seed);
    }

    private static readonly string[] ControlNames = { "liberi", "con precedenza", "con stop", "con stop su tutti i rami", "con semaforo" };

    public static string DescribeJunctions(JunctionControlMap junctions)
    {
        var text = new StringBuilder("Incroci:");
        bool any = false;
        for (int c = ControlNames.Length - 1; c >= 0; c--)
        {
            int count = junctions.Count((JunctionControl)c);
            if (count == 0) continue;
            text.Append(any ? ", " : " ").Append(count).Append(' ').Append(ControlNames[c]);
            any = true;
        }
        if (!any) text.Append(" nessuno");
        return text.ToString();
    }

    /// <summary>Zona dell'isolato che contiene un punto (in pianta), null fuori dagli isolati.</summary>
    public static System.Func<Vector3, ZoneType> ZoneLookup(CityData data)
    {
        var polygons = new List<KeyValuePair<List<Vector2>, ZoneType>>();
        var bounds = new List<Rect>();
        if (data != null)
        {
            foreach (CityBlock block in data.blocks)
            {
                if (block == null || block.zoning == null || block.vertices == null || block.vertices.Count < 3) continue;
                var polygon = new List<Vector2>(block.vertices.Count);
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                foreach (Vector3 v in block.vertices)
                {
                    polygon.Add(new Vector2(v.x, v.z));
                    minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
                    minY = Mathf.Min(minY, v.z); maxY = Mathf.Max(maxY, v.z);
                }
                polygons.Add(new KeyValuePair<List<Vector2>, ZoneType>(polygon, block.zoning));
                bounds.Add(Rect.MinMaxRect(minX, minY, maxX, maxY));
            }
        }
        return point =>
        {
            var p = new Vector2(point.x, point.z);
            for (int i = 0; i < polygons.Count; i++)
                if (bounds[i].Contains(p) && CityPolygon2D.ContainsPoint(polygons[i].Key, p))
                    return polygons[i].Value;
            return null;
        };
    }

    /// <summary>Profili usati dai segmenti della città (incluso quello predefinito per i segmenti senza profilo).</summary>
    public static List<RoadProfile> GetUsedProfiles(CityManager manager)
    {
        var result = new List<RoadProfile>();
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null) return result;
        foreach (CitySegment segment in data.segments)
        {
            if (segment == null) continue;
            RoadProfile profile = segment.roadProfile != null ? segment.roadProfile : data.GetDefaultRoadProfile();
            if (profile != null && !result.Contains(profile)) result.Add(profile);
        }
        return result;
    }

    /// <summary>Vero se almeno un profilo usato ha un marciapiede.</summary>
    public static bool HasSidewalks(CityManager manager)
    {
        foreach (RoadProfile profile in GetUsedProfiles(manager))
            if (profile.HasSidewalks) return true;
        return false;
    }

    public static bool Clear(CityManager manager)
    {
        if (manager == null) return false;
        Transform existing = manager.transform.Find(OutputRootName);
        if (existing == null) return false;
        CityGeneratedUndo.Destroy(existing.gameObject);
        return true;
    }
}
}
