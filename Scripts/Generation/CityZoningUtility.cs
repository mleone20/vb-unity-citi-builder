using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>Isolato confinante e lunghezza del lato in comune (m).</summary>
public struct CityBlockNeighbour
{
    public int index;
    public float sharedLength;
}

/// <summary>
/// "Se un isolato con zona <see cref="zone"/> confina con <see cref="neighbour"/>,
/// diventa <see cref="replaceWith"/>". Esempio: residenziale accanto a industriale → verde.
/// </summary>
[Serializable]
public class ZoneConflictRule
{
    public ZoneType zone;
    public ZoneType neighbour;
    [Tooltip("Zona sostitutiva. Vuota = la zona prevalente tra gli altri vicini.")]
    public ZoneType replaceWith;
}

/// <summary>
/// Operazioni di zoning indipendenti dal plugin: adiacenza tra isolati,
/// smussatura per maggioranza e regole di conflitto tra zone confinanti.
/// </summary>
public static class CityZoningUtility
{
    private const float KeyResolution = 0.1f;

    /// <summary>
    /// Due isolati sono vicini se hanno almeno un lato in comune (stesso
    /// segmento stradale, percorso in verso opposto). O(lati totali).
    /// </summary>
    public static List<List<CityBlockNeighbour>> BuildAdjacency(IList<CityBlock> blocks)
    {
        var result = new List<List<CityBlockNeighbour>>(blocks.Count);
        var edgeOwners = new Dictionary<EdgeKey, List<int>>();
        var edgeLengths = new Dictionary<EdgeKey, float>();
        for (int b = 0; b < blocks.Count; b++)
        {
            result.Add(new List<CityBlockNeighbour>());
            List<Vector3> vertices = blocks[b] != null ? blocks[b].vertices : null;
            if (vertices == null || vertices.Count < 3) continue;
            for (int i = 0; i < vertices.Count; i++)
            {
                Vector3 a = vertices[i];
                Vector3 c = vertices[(i + 1) % vertices.Count];
                EdgeKey key = EdgeKey.Create(a, c);
                if (key.IsDegenerate) continue;
                if (!edgeOwners.TryGetValue(key, out List<int> owners))
                {
                    owners = new List<int>(2);
                    edgeOwners[key] = owners;
                    edgeLengths[key] = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(c.x, c.z));
                }
                if (!owners.Contains(b)) owners.Add(b);
            }
        }

        var accumulated = new List<Dictionary<int, float>>(blocks.Count);
        for (int b = 0; b < blocks.Count; b++) accumulated.Add(new Dictionary<int, float>());
        foreach (KeyValuePair<EdgeKey, List<int>> entry in edgeOwners)
        {
            List<int> owners = entry.Value;
            if (owners.Count < 2) continue;
            float length = edgeLengths[entry.Key];
            for (int i = 0; i < owners.Count; i++)
            for (int j = 0; j < owners.Count; j++)
            {
                if (i == j) continue;
                accumulated[owners[i]].TryGetValue(owners[j], out float current);
                accumulated[owners[i]][owners[j]] = current + length;
            }
        }

        for (int b = 0; b < blocks.Count; b++)
        {
            foreach (KeyValuePair<int, float> entry in accumulated[b])
                result[b].Add(new CityBlockNeighbour { index = entry.Key, sharedLength = entry.Value });
            // Ordine stabile: il risultato non dipende dall'ordine del dizionario.
            result[b].Sort((x, y) => x.index.CompareTo(y.index));
        }
        return result;
    }

    /// <summary>
    /// Smussatura per maggioranza: un isolato prende la zona che occupa almeno
    /// <paramref name="threshold"/> del suo perimetro condiviso, se la propria ne
    /// occupa meno. Aggiornamento sincrono, quindi indipendente dall'ordine.
    /// <paramref name="pinned"/> (può essere null) indica gli isolati da non modificare.
    /// Restituisce il numero di isolati cambiati.
    /// </summary>
    public static int Smooth(
        ZoneType[] zones,
        List<List<CityBlockNeighbour>> adjacency,
        bool[] pinned,
        float threshold,
        int iterations)
    {
        int changedTotal = 0;
        threshold = Mathf.Clamp(threshold, 0.5f, 1f);
        var weights = new Dictionary<ZoneType, float>();
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            var next = (ZoneType[])zones.Clone();
            int changed = 0;
            for (int b = 0; b < zones.Length; b++)
            {
                if (zones[b] == null || (pinned != null && pinned[b])) continue;
                List<CityBlockNeighbour> neighbours = adjacency[b];
                if (neighbours.Count == 0) continue;

                weights.Clear();
                float total = 0f;
                for (int n = 0; n < neighbours.Count; n++)
                {
                    ZoneType zone = zones[neighbours[n].index];
                    if (zone == null) continue;
                    weights.TryGetValue(zone, out float current);
                    weights[zone] = current + neighbours[n].sharedLength;
                    total += neighbours[n].sharedLength;
                }
                if (total <= 0f) continue;

                ZoneType dominant = Dominant(weights, null);
                weights.TryGetValue(zones[b], out float own);
                if (dominant != null && dominant != zones[b] &&
                    weights[dominant] / total >= threshold && own / total < 1f - threshold)
                {
                    next[b] = dominant;
                    changed++;
                }
            }
            Array.Copy(next, zones, zones.Length);
            changedTotal += changed;
            if (changed == 0) break;
        }
        return changedTotal;
    }

    /// <summary>
    /// Applica le regole di conflitto una volta, sui valori di partenza
    /// (nessun effetto a catena). Restituisce il numero di isolati cambiati.
    /// </summary>
    public static int ApplyConflictRules(
        ZoneType[] zones,
        List<List<CityBlockNeighbour>> adjacency,
        bool[] pinned,
        IList<ZoneConflictRule> rules)
    {
        if (rules == null || rules.Count == 0) return 0;
        var next = (ZoneType[])zones.Clone();
        var weights = new Dictionary<ZoneType, float>();
        int changed = 0;
        for (int b = 0; b < zones.Length; b++)
        {
            if (zones[b] == null || (pinned != null && pinned[b])) continue;
            for (int r = 0; r < rules.Count; r++)
            {
                ZoneConflictRule rule = rules[r];
                if (rule == null || rule.zone != zones[b] || rule.neighbour == null) continue;
                bool conflict = false;
                for (int n = 0; n < adjacency[b].Count && !conflict; n++)
                    conflict = zones[adjacency[b][n].index] == rule.neighbour;
                if (!conflict) continue;

                ZoneType replacement = rule.replaceWith;
                if (replacement == null)
                {
                    weights.Clear();
                    for (int n = 0; n < adjacency[b].Count; n++)
                    {
                        ZoneType zone = zones[adjacency[b][n].index];
                        if (zone == null || zone == rule.neighbour || zone == rule.zone) continue;
                        weights.TryGetValue(zone, out float current);
                        weights[zone] = current + adjacency[b][n].sharedLength;
                    }
                    replacement = Dominant(weights, null);
                }
                if (replacement != null && replacement != zones[b])
                {
                    next[b] = replacement;
                    changed++;
                }
                break;
            }
        }
        Array.Copy(next, zones, zones.Length);
        return changed;
    }

    private static ZoneType Dominant(Dictionary<ZoneType, float> weights, ZoneType fallback)
    {
        ZoneType best = fallback;
        float bestWeight = 0f;
        foreach (KeyValuePair<ZoneType, float> entry in weights)
        {
            // A parità di peso vince il nome minore: risultato deterministico.
            if (entry.Value > bestWeight + 1e-4f ||
                (Mathf.Abs(entry.Value - bestWeight) <= 1e-4f && best != null &&
                 string.CompareOrdinal(entry.Key.name, best.name) < 0))
            {
                best = entry.Key;
                bestWeight = entry.Value;
            }
        }
        return best;
    }

    private struct EdgeKey : IEquatable<EdgeKey>
    {
        private long ax, az, bx, bz;

        public bool IsDegenerate => ax == bx && az == bz;

        public static EdgeKey Create(Vector3 a, Vector3 b)
        {
            long x0 = (long)Math.Round(a.x / KeyResolution), z0 = (long)Math.Round(a.z / KeyResolution);
            long x1 = (long)Math.Round(b.x / KeyResolution), z1 = (long)Math.Round(b.z / KeyResolution);
            bool swap = x0 > x1 || (x0 == x1 && z0 > z1);
            return swap
                ? new EdgeKey { ax = x1, az = z1, bx = x0, bz = z0 }
                : new EdgeKey { ax = x0, az = z0, bx = x1, bz = z1 };
        }

        public bool Equals(EdgeKey other) => ax == other.ax && az == other.az && bx == other.bx && bz == other.bz;
        public override bool Equals(object obj) => obj is EdgeKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                long hash = ax * 73856093L ^ az * 19349663L ^ bx * 83492791L ^ bz * 2654435761L;
                return (int)(hash ^ (hash >> 32));
            }
        }
    }
}
}
