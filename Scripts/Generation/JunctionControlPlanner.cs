using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Rendering;

namespace BSCCityBuilder.Generation
{
/// <summary>Tipo di ogni incrocio della rete e quali rami si fermano.</summary>
public sealed class JunctionControlMap
{
    private readonly Dictionary<int, JunctionControl> controls = new Dictionary<int, JunctionControl>();
    private readonly Dictionary<long, bool> armStops = new Dictionary<long, bool>();

    /// <summary>Incroci regolati (almeno tre rami).</summary>
    public IReadOnlyDictionary<int, JunctionControl> Controls => controls;

    public bool TryGetControl(int nodeId, out JunctionControl control) => controls.TryGetValue(nodeId, out control);

    /// <summary>
    /// Vero se il ramo (la strada <paramref name="segmentId"/> nel nodo) ha la linea di stop: con il semaforo e con
    /// lo stop su tutti i rami sempre, con stop e precedenza solo i rami della strada secondaria.
    /// </summary>
    public bool ArmStops(int nodeId, int segmentId) => armStops.TryGetValue(Key(nodeId, segmentId), out bool stops) && stops;

    public int Count(JunctionControl control)
    {
        int count = 0;
        foreach (JunctionControl value in controls.Values) if (value == control) count++;
        return count;
    }

    internal void Set(int nodeId, JunctionControl control) => controls[nodeId] = control;
    internal void SetArm(int nodeId, int segmentId, bool stops) => armStops[Key(nodeId, segmentId)] = stops;

    private static long Key(int nodeId, int segmentId) => ((long)nodeId << 32) ^ (uint)segmentId;
}

/// <summary>
/// Sceglie il tipo di ogni incrocio con almeno tre rami dalla <see cref="JunctionControlTable"/>: la coppia
/// formata dalla strada più importante e dalla seconda dà la riga, la quota alternativa sceglie (in modo
/// deterministico per nodo) tra il tipo principale e quello alternativo.
/// <para>
/// La strada principale che attraversa l'incrocio sono i due rami più importanti e più allineati: con stop
/// e precedenza si fermano solo gli altri rami.
/// </para>
/// </summary>
public static class JunctionControlPlanner
{
    private struct ArmInfo
    {
        public int segmentId;
        public RoadHierarchyLevel level;
        public Vector3 direction;
    }

    public static JunctionControlMap Plan(RoadDetailResult details, JunctionControlTable table, int seed)
    {
        var map = new JunctionControlMap();
        if (details == null) return map;

        var nodes = new Dictionary<int, List<ArmInfo>>();
        var order = new List<int>();
        foreach (RoadJunctionApproach approach in details.approaches)
        {
            if (approach == null || approach.nodeDegree < 3) continue;
            if (!nodes.TryGetValue(approach.nodeId, out List<ArmInfo> arms))
            {
                nodes[approach.nodeId] = arms = new List<ArmInfo>();
                order.Add(approach.nodeId);
            }
            arms.Add(new ArmInfo { segmentId = approach.segmentId, level = approach.level, direction = approach.awayFromNode });
        }

        foreach (int nodeId in order)
        {
            List<ArmInfo> arms = nodes[nodeId];
            Through(arms, out int a, out int b);
            JunctionControl control = Choose(table, arms, a, b, seed, nodeId);
            map.Set(nodeId, control);
            for (int i = 0; i < arms.Count; i++)
                map.SetArm(nodeId, arms[i].segmentId, Stops(control, i == a || i == b));
        }
        return map;
    }

    /// <summary>Se un ramo si ferma con questo tipo d'incrocio (<paramref name="onThroughRoad"/>: ramo della principale).</summary>
    public static bool Stops(JunctionControl control, bool onThroughRoad)
    {
        switch (control)
        {
            case JunctionControl.Signal:
            case JunctionControl.AllWayStop:
                return true;
            case JunctionControl.Stop:
            case JunctionControl.Yield:
                return !onThroughRoad;
            default:
                return false;
        }
    }

    /// <summary>
    /// Coppia di strade: la principale è quella che attraversa (rami <paramref name="a"/> e <paramref name="b"/>),
    /// la seconda è la più importante tra gli altri rami. Così una Avenue che attraversa una Street è
    /// "principale × locale", non "principale × principale" per via dei suoi due rami.
    /// </summary>
    private static JunctionControl Choose(JunctionControlTable table, List<ArmInfo> arms, int a, int b, int seed, int nodeId)
    {
        if (table == null || table.IsEmpty) return JunctionControl.Signal;
        RoadHierarchyLevel first = arms[a].level > arms[b].level ? arms[a].level : arms[b].level;
        RoadHierarchyLevel second = arms[a].level > arms[b].level ? arms[b].level : arms[a].level;
        bool hasOther = false;
        for (int i = 0; i < arms.Count; i++)
        {
            if (i == a || i == b) continue;
            if (!hasOther || arms[i].level > second) second = arms[i].level;
            hasOther = true;
        }
        if (second > first)
        {
            RoadHierarchyLevel swap = first;
            first = second;
            second = swap;
        }

        JunctionControlEntry entry = table.Find(first, second);
        if (entry == null) return table.fallback;
        if (entry.alternativeShare > 0f && Random01(seed, nodeId) < entry.alternativeShare) return entry.alternative;
        return entry.control;
    }

    /// <summary>I due rami della strada che attraversa: i più importanti, e tra questi i più allineati.</summary>
    private static void Through(List<ArmInfo> arms, out int a, out int b)
    {
        a = b = -1;
        float best = float.MinValue;
        for (int i = 0; i < arms.Count; i++)
        for (int j = i + 1; j < arms.Count; j++)
        {
            int levels = Mathf.Min((int)arms[i].level, (int)arms[j].level) * 10 + Mathf.Max((int)arms[i].level, (int)arms[j].level);
            float straight = -Vector3.Dot(arms[i].direction, arms[j].direction); // 1 = opposti (rettilineo)
            float score = levels * 4f + straight;
            if (score > best)
            {
                best = score;
                a = i;
                b = j;
            }
        }
    }

    private static float Random01(int seed, int nodeId)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)seed) * 16777619u;
            h = (h ^ (uint)nodeId) * 16777619u;
            h = (h ^ 0x9E3779B9u) * 16777619u;
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }
}
}
