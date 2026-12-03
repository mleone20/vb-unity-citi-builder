using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
/// <summary>
/// Calcola l'area edificabile di un blocco: il poligono delle mezzerie arretrato
/// di una distanza diversa per ogni lato (metà carreggiata + marciapiede e
/// blockInset del profilo + margine di sicurezza).
///
/// Algoritmo: ogni lato viene traslato verso l'interno della sua distanza e i
/// vertici diventano le intersezioni dei lati traslati consecutivi. Un lato che
/// si inverte (arretramento maggiore della sua lunghezza) viene eliminato e il
/// calcolo ripetuto, come negli eventi di collasso dello straight skeleton.
/// Se il risultato non è un poligono semplice (blocco che si dividerebbe in due
/// o sparisce) il metodo restituisce una lista vuota e i layout ricadono sulla
/// verifica per lato.
/// </summary>
public static class CityBlockInset
{
    private struct OffsetEdge
    {
        public Vector2 origin;
        public Vector2 direction;
        public Vector2 inward;
        public float distance;
        public float y;
    }

    /// <summary>Area edificabile del blocco, con le distanze ricavate dai segmenti stradali.</summary>
    public static List<Vector3> ComputeBuildablePolygon(CityData cityData, CityBlock block)
    {
        if (cityData == null || block == null || block.vertices == null || block.vertices.Count < 3)
            return new List<Vector3>();
        float[] clearances = CityLotGenerator.GetEdgeRoadClearances(cityData, block.vertices);
        return Inset(block.vertices, clearances);
    }

    /// <summary>
    /// Arretra il poligono: il lato i (da polygon[i] a polygon[i+1]) si sposta
    /// verso l'interno di distances[i]. Funziona con entrambi i versi.
    /// </summary>
    public static List<Vector3> Inset(IList<Vector3> polygon, IList<float> distances, float minimumArea = 1f)
    {
        var empty = new List<Vector3>();
        if (polygon == null || distances == null || polygon.Count < 3 || distances.Count != polygon.Count)
            return empty;

        var points = CityPolygon2D.ToXZ(polygon);
        float sign = CityPolygon2D.SignedArea(points) >= 0f ? 1f : -1f;

        var edges = new List<OffsetEdge>(polygon.Count);
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 a = points[i];
            Vector2 b = points[(i + 1) % points.Count];
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length < 1e-3f) continue;
            Vector2 direction = delta / length;
            edges.Add(new OffsetEdge
            {
                origin = a,
                direction = direction,
                inward = CityPolygon2D.LeftNormal(direction) * sign,
                distance = Mathf.Max(0f, distances[i]),
                y = polygon[i].y
            });
        }

        int guard = edges.Count + 1;
        while (guard-- > 0)
        {
            if (edges.Count < 3) return empty;
            int count = edges.Count;
            var starts = new Vector2[count];
            var ends = new Vector2[count];
            bool degenerate = false;

            for (int i = 0; i < count; i++)
            {
                OffsetEdge previous = edges[(i - 1 + count) % count];
                OffsetEdge current = edges[i];
                Vector2 previousPoint = previous.origin + previous.inward * previous.distance;
                Vector2 currentPoint = current.origin + current.inward * current.distance;
                Vector2 joint;
                if (CityPolygon2D.LineIntersection(previousPoint, previous.direction, currentPoint, current.direction, out joint))
                {
                    ends[(i - 1 + count) % count] = joint;
                    starts[i] = joint;
                }
                else if (Vector2.Dot(previous.direction, current.direction) > 0f)
                {
                    // Lati colineari consecutivi: se le distanze differiscono il
                    // contorno arretrato forma un gradino nel punto di giunzione.
                    ends[(i - 1 + count) % count] = current.origin + previous.inward * previous.distance;
                    starts[i] = currentPoint;
                }
                else
                {
                    // Lati antiparalleli consecutivi: il blocco si è ridotto a una striscia nulla.
                    degenerate = true;
                    break;
                }
            }
            if (degenerate) return empty;

            int collapsed = -1;
            float worst = -1e-3f;
            for (int i = 0; i < count; i++)
            {
                float length = Vector2.Dot(ends[i] - starts[i], edges[i].direction);
                if (length < worst)
                {
                    worst = length;
                    collapsed = i;
                }
            }

            if (collapsed < 0)
            {
                return BuildResult(edges, starts, ends, sign, minimumArea);
            }
            edges.RemoveAt(collapsed);
        }
        return empty;
    }

    private static List<Vector3> BuildResult(
        List<OffsetEdge> edges, Vector2[] starts, Vector2[] ends, float sign, float minimumArea)
    {
        var outline = new List<Vector2>(edges.Count * 2);
        var heights = new List<float>(edges.Count * 2);
        for (int i = 0; i < edges.Count; i++)
        {
            AppendPoint(outline, heights, starts[i], edges[i].y);
            AppendPoint(outline, heights, ends[i], edges[i].y);
        }
        while (outline.Count > 1 && (outline[0] - outline[outline.Count - 1]).sqrMagnitude < 1e-4f)
        {
            outline.RemoveAt(outline.Count - 1);
            heights.RemoveAt(heights.Count - 1);
        }

        if (outline.Count < 3) return new List<Vector3>();
        float area = CityPolygon2D.SignedArea(outline) * sign;
        if (area < minimumArea || !CityPolygon2D.IsSimple(outline)) return new List<Vector3>();

        var result = new List<Vector3>(outline.Count);
        for (int i = 0; i < outline.Count; i++)
            result.Add(new Vector3(outline[i].x, heights[i], outline[i].y));
        return result;
    }

    private static void AppendPoint(List<Vector2> outline, List<float> heights, Vector2 point, float y)
    {
        if (outline.Count > 0 && (outline[outline.Count - 1] - point).sqrMagnitude < 1e-4f) return;
        outline.Add(point);
        heights.Add(y);
    }
}
}
