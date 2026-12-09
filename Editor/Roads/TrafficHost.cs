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
/// Istanzia il traffico statico del <see cref="TrafficSet"/> assegnato al CityManager sulle corsie
/// della rete (stessa geometria del motore stradale predefinito).
/// </summary>
public static class TrafficHost
{
    public const string OutputRootName = "Generated Traffic";

    public sealed class Result
    {
        public int moving;
        public int parked;
        public int blocked;
        public int missingPrefab;
        public readonly List<string> messages = new List<string>();

        public string ToMultilineString()
        {
            var text = new StringBuilder();
            text.Append("Traffico: ").Append(moving).Append(" veicoli in marcia, ").Append(parked).Append(" in sosta");
            if (missingPrefab > 0) text.Append(", ").Append(missingPrefab).Append(" senza prefab");
            foreach (string message in messages) text.Append('\n').Append(message);
            return text.ToString();
        }
    }

    public static Result Build(CityManager manager)
    {
        var result = new Result();
        TrafficSet set = manager != null ? manager.GetTrafficSet() : null;
        if (set == null)
        {
            result.messages.Add("Nessun Traffic Set assegnato al CityManager.");
            return result;
        }

        RoadNetworkBuildRequest request = CityRoadMeshGenerationHost.CreateRequest(manager);
        if (request == null)
        {
            result.messages.Add("CityManager o CityData non validi.");
            return result;
        }

        RoadDetailResult details = DefaultRoadMeshGenerationEngine.ComputeDetailGeometry(request);
        // Le code seguono i tipi d'incrocio dell'arredo (semafori, stop...), se la tabella è impostata.
        JunctionControlMap junctions = StreetFurnitureHost.Junctions(manager.GetStreetFurnitureSet(), details);
        TrafficPlan plan = TrafficPlanner.Plan(details, set.rules, set.seed, junctions);
        if (plan.parkingLanes == 0 && HasRule(set, TrafficPlacement.ParkingLanes))
            result.messages.Add("Nessuna corsia di sosta: imposta parkingLaneWidth nei RoadProfile per le auto parcheggiate.");

        Clear(manager);
        var root = new GameObject(OutputRootName);
        root.transform.SetParent(manager.transform, false);
        CityGeneratedUndo.RegisterCreated(root, "Generate Traffic");

        // niente veicoli nei cantieri e nelle aree chiuse dell'arredo già generato
        var blockers = StreetFurnitureHost.ParkingBlockers(manager);
        var groups = new Dictionary<int, Transform>();
        foreach (TrafficInstance vehicle in plan.vehicles)
        {
            if (blockers.Count > 0 && ParkingBlocker.AnyContains(blockers, vehicle.position))
            {
                result.blocked++;
                continue;
            }
            TrafficRule rule = set.rules[vehicle.ruleIndex];
            GameObject prefab = vehicle.prefabIndex >= 0 ? rule.prefabs[vehicle.prefabIndex] : null;
            if (prefab == null)
            {
                result.missingPrefab++;
                continue;
            }
            if (!groups.TryGetValue(vehicle.ruleIndex, out Transform group))
            {
                var groupObject = new GameObject(string.IsNullOrWhiteSpace(rule.name) ? "Regola " + vehicle.ruleIndex : rule.name);
                groupObject.transform.SetParent(root.transform, false);
                groups[vehicle.ruleIndex] = group = groupObject.transform;
            }
            GameObject spawned = PrefabUtility.IsPartOfPrefabAsset(prefab)
                ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, group)
                : Object.Instantiate(prefab, group);
            if (spawned == null)
            {
                result.missingPrefab++;
                continue;
            }
            spawned.transform.SetPositionAndRotation(vehicle.position,
                vehicle.rotation * PrefabForwardUtility.Correction(rule.forward) * prefab.transform.rotation);
            spawned.transform.localScale = prefab.transform.localScale;
            CityGeneratedUndo.RecordPrefabInstance(spawned);
            if (vehicle.parked) result.parked++; else result.moving++;
        }

        for (int i = 0; i < set.rules.Count; i++)
        {
            TrafficRule rule = set.rules[i];
            if (rule != null && rule.enabled && i < plan.placedPerRule.Length && plan.placedPerRule[i] == 0)
                result.messages.Add("La regola '" + rule.name + "' non ha piazzato nulla (livelli stradali, corsie o densità).");
        }
        return result;
    }

    private static bool HasRule(TrafficSet set, TrafficPlacement placement)
    {
        foreach (TrafficRule rule in set.rules)
            if (rule != null && rule.enabled && rule.placement == placement) return true;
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
