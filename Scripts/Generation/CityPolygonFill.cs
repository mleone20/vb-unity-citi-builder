using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Generation
{
/// <summary>Triangolazione e punto interno di poligoni qualsiasi (anche concavi o a ferro di cavallo) sul piano XZ.</summary>
public static class CityPolygonFill
{
    /// <summary>Triangoli (3 vertici ciascuno) che coprono il poligono senza uscirne.</summary>
    public static Vector3[] Triangles(IList<Vector3> vertices)
    {
        List<Vector3> points = Clean(vertices);
        if (points.Count < 3) return new Vector3[0];
        var flat = new List<Vector2>(points.Count);
        foreach (Vector3 p in points) flat.Add(new Vector2(p.x, p.z));
        if (CityPolygon2D.SignedArea(flat) < 0f)
        {
            flat.Reverse();
            points.Reverse();
        }
        List<int> indices = OpenSpacePlanner.Triangulate(flat);
        var result = new Vector3[indices.Count];
        for (int i = 0; i < indices.Count; i++) result[i] = points[indices[i]];
        return result;
    }

    /// <summary>
    /// Punto sicuramente dentro il poligono: il baricentro dell'area se cade dentro, altrimenti
    /// il baricentro del triangolo più grande (per gli isolati a C o a ferro di cavallo).
    /// </summary>
    public static Vector3 InteriorPoint(IList<Vector3> vertices)
    {
        List<Vector3> points = Clean(vertices);
        if (points.Count == 0) return Vector3.zero;
        float y = 0f;
        var flat = new List<Vector2>(points.Count);
        foreach (Vector3 p in points)
        {
            flat.Add(new Vector2(p.x, p.z));
            y += p.y;
        }
        y /= points.Count;
        if (points.Count < 3) return new Vector3(flat[0].x, y, flat[0].y);

        float area2 = 0f, cx = 0f, cz = 0f;
        for (int i = 0; i < flat.Count; i++)
        {
            Vector2 a = flat[i], b = flat[(i + 1) % flat.Count];
            float cross = a.x * b.y - b.x * a.y;
            area2 += cross;
            cx += (a.x + b.x) * cross;
            cz += (a.y + b.y) * cross;
        }
        if (Mathf.Abs(area2) > 1e-4f)
        {
            var centroid = new Vector2(cx / (3f * area2), cz / (3f * area2));
            if (CityPolygon2D.ContainsPoint(flat, centroid)) return new Vector3(centroid.x, y, centroid.y);
        }

        Vector3[] triangles = Triangles(points);
        float best = -1f;
        Vector3 point = points[0];
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            Vector3 a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            float area = Mathf.Abs((b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x));
            if (area <= best) continue;
            best = area;
            point = (a + b + c) / 3f;
        }
        return point;
    }

    private static List<Vector3> Clean(IList<Vector3> vertices)
    {
        var points = new List<Vector3>(vertices != null ? vertices.Count : 0);
        if (vertices == null) return points;
        foreach (Vector3 v in vertices)
            if (points.Count == 0 || (points[points.Count - 1] - v).sqrMagnitude > 1e-6f) points.Add(v);
        while (points.Count > 1 && (points[0] - points[points.Count - 1]).sqrMagnitude <= 1e-6f) points.RemoveAt(points.Count - 1);
        return points;
    }
}
}
