using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Generation
{
/// <summary>
/// Geometria di poligoni semplici sul piano XZ (Vector2.x = X, Vector2.y = Z).
/// Area con segno positiva = verso antiorario: l'interno sta a sinistra di ogni lato.
/// </summary>
public static class CityPolygon2D
{
    public const float Epsilon = 1e-4f;

    public static Vector2 ToXZ(Vector3 point) => new Vector2(point.x, point.z);

    public static List<Vector2> ToXZ(IList<Vector3> points)
    {
        var result = new List<Vector2>(points != null ? points.Count : 0);
        if (points == null) return result;
        for (int i = 0; i < points.Count; i++) result.Add(ToXZ(points[i]));
        return result;
    }

    public static List<Vector3> ToWorld(IList<Vector2> points, float y)
    {
        var result = new List<Vector3>(points != null ? points.Count : 0);
        if (points == null) return result;
        for (int i = 0; i < points.Count; i++) result.Add(new Vector3(points[i].x, y, points[i].y));
        return result;
    }

    public static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    /// <summary>Normale sinistra: per un poligono antiorario punta verso l'interno.</summary>
    public static Vector2 LeftNormal(Vector2 direction) => new Vector2(-direction.y, direction.x);

    public static float SignedArea(IList<Vector2> polygon)
    {
        float area = 0f;
        int count = polygon.Count;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = polygon[i];
            Vector2 b = polygon[(i + 1) % count];
            area += a.x * b.y - b.x * a.y;
        }
        return area * 0.5f;
    }

    /// <summary>Copia del poligono in verso antiorario.</summary>
    public static List<Vector2> CounterClockwise(IList<Vector2> polygon)
    {
        var result = new List<Vector2>(polygon);
        if (SignedArea(result) < 0f) result.Reverse();
        return result;
    }

    public static bool ContainsPoint(IList<Vector2> polygon, Vector2 point)
    {
        bool inside = false;
        int count = polygon.Count;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            Vector2 pi = polygon[i];
            Vector2 pj = polygon[j];
            if ((pi.y > point.y) != (pj.y > point.y) &&
                point.x < (pj.x - pi.x) * (point.y - pi.y) / (pj.y - pi.y) + pi.x)
            {
                inside = !inside;
            }
        }
        return inside;
    }

    public static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 segment = b - a;
        float lengthSq = segment.sqrMagnitude;
        if (lengthSq <= Epsilon * Epsilon) return Vector2.Distance(point, a);
        float t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / lengthSq);
        return Vector2.Distance(point, a + segment * t);
    }

    /// <summary>Distanza minima del punto dal contorno del poligono.</summary>
    public static float DistanceToBoundary(IList<Vector2> polygon, Vector2 point)
    {
        float best = float.MaxValue;
        for (int i = 0; i < polygon.Count; i++)
            best = Mathf.Min(best, DistanceToSegment(point, polygon[i], polygon[(i + 1) % polygon.Count]));
        return best;
    }

    /// <summary>True se nessuna coppia di lati non adiacenti si interseca.</summary>
    public static bool IsSimple(IList<Vector2> polygon)
    {
        int count = polygon.Count;
        if (count < 3) return false;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = polygon[i];
            Vector2 b = polygon[(i + 1) % count];
            for (int j = i + 1; j < count; j++)
            {
                if (j == i || (j + 1) % count == i || (i + 1) % count == j) continue;
                if (SegmentsIntersect(a, b, polygon[j], polygon[(j + 1) % count])) return false;
            }
        }
        return true;
    }

    public static bool SegmentsIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float d1 = Cross(b - a, c - a);
        float d2 = Cross(b - a, d - a);
        float d3 = Cross(d - c, a - c);
        float d4 = Cross(d - c, b - c);
        if (((d1 > Epsilon && d2 < -Epsilon) || (d1 < -Epsilon && d2 > Epsilon)) &&
            ((d3 > Epsilon && d4 < -Epsilon) || (d3 < -Epsilon && d4 > Epsilon)))
        {
            return true;
        }
        // Contatti colineari o su un estremo.
        return (Mathf.Abs(d1) <= Epsilon && OnSegment(a, b, c)) ||
               (Mathf.Abs(d2) <= Epsilon && OnSegment(a, b, d)) ||
               (Mathf.Abs(d3) <= Epsilon && OnSegment(c, d, a)) ||
               (Mathf.Abs(d4) <= Epsilon && OnSegment(c, d, b));
    }

    private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p)
    {
        return p.x >= Mathf.Min(a.x, b.x) - Epsilon && p.x <= Mathf.Max(a.x, b.x) + Epsilon &&
               p.y >= Mathf.Min(a.y, b.y) - Epsilon && p.y <= Mathf.Max(a.y, b.y) + Epsilon;
    }

    public static bool LineIntersection(Vector2 p, Vector2 d1, Vector2 q, Vector2 d2, out Vector2 intersection)
    {
        float cross = Cross(d1, d2);
        if (Mathf.Abs(cross) < 1e-6f)
        {
            intersection = p;
            return false;
        }
        float t = Cross(q - p, d2) / cross;
        intersection = p + d1 * t;
        return true;
    }

    /// <summary>
    /// Divide il poligono con la retta (point, direction) solo se la retta ne
    /// attraversa il contorno esattamente due volte: in quel caso entrambi i
    /// pezzi sono poligoni semplici. Restituisce false per tagli ambigui (forme
    /// concave attraversate più volte) o pezzi più piccoli di <paramref name="minArea"/>.
    /// </summary>
    public static bool TrySplitByLine(
        IList<Vector2> polygon, Vector2 point, Vector2 direction, float minArea,
        out List<Vector2> left, out List<Vector2> right)
    {
        left = null;
        right = null;
        int count = polygon.Count;
        if (count < 3 || direction.sqrMagnitude < Epsilon) return false;
        direction.Normalize();

        var side = new float[count];
        int crossings = 0;
        for (int i = 0; i < count; i++)
        {
            float s = Cross(direction, polygon[i] - point);
            side[i] = Mathf.Abs(s) < 1e-3f ? 1e-3f : s;
        }
        for (int i = 0; i < count; i++)
        {
            if ((side[i] > 0f) != (side[(i + 1) % count] > 0f)) crossings++;
        }
        if (crossings != 2) return false;

        left = new List<Vector2>(count + 2);
        right = new List<Vector2>(count + 2);
        for (int i = 0; i < count; i++)
        {
            int next = (i + 1) % count;
            Vector2 a = polygon[i];
            Vector2 b = polygon[next];
            if (side[i] > 0f) left.Add(a); else right.Add(a);
            if ((side[i] > 0f) != (side[next] > 0f))
            {
                float t = side[i] / (side[i] - side[next]);
                Vector2 hit = a + (b - a) * t;
                left.Add(hit);
                right.Add(hit);
            }
        }
        RemoveNearDuplicates(left);
        RemoveNearDuplicates(right);
        return left.Count >= 3 && right.Count >= 3 &&
               Mathf.Abs(SignedArea(left)) >= minArea &&
               Mathf.Abs(SignedArea(right)) >= minArea;
    }

    public static void RemoveNearDuplicates(List<Vector2> polygon, float tolerance = 0.01f)
    {
        float toleranceSq = tolerance * tolerance;
        for (int i = polygon.Count - 1; i >= 0 && polygon.Count > 0; i--)
        {
            int next = (i + 1) % polygon.Count;
            if (next != i && (polygon[i] - polygon[next]).sqrMagnitude <= toleranceSq) polygon.RemoveAt(i);
        }
    }
}
}
