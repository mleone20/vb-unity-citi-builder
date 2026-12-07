using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Rendering
{
/// <summary>
/// Quota del suolo stradale attorno a un nodo. Le strade scendono o salgono dal nodo ognuna con la sua
/// pendenza: un incrocio piano alla quota del nodo resterebbe sopra (o sotto) la fine delle strade.
/// Vicino a un ramo la quota è quella della strada alla stessa distanza dal nodo; tra due rami si passa
/// dall'una all'altra; al centro è la quota del nodo.
/// Usata sia dalla superficie d'incrocio sia dagli angoli dei marciapiedi, così stanno alla stessa quota.
/// </summary>
public sealed class JunctionHeightField
{
    /// <summary>Più alto: vicino a un ramo conta solo quel ramo (il marciapiede dritto e l'angolo combaciano).</summary>
    private const int Sharpness = 8;

    private readonly Vector2 centre;
    private readonly float centreHeight;
    private readonly List<Vector2> directions = new List<Vector2>();
    private readonly List<List<Vector3>> polylines = new List<List<Vector3>>();
    private readonly List<float> lengths = new List<float>();

    public JunctionHeightField(Vector3 centre)
    {
        this.centre = new Vector2(centre.x, centre.z);
        centreHeight = centre.y;
    }

    public float CentreHeight => centreHeight;

    /// <summary>Aggiunge un ramo: la polilinea della strada, orientata dal nodo verso l'esterno.</summary>
    public void AddArm(IReadOnlyList<Vector3> pointsFromNode)
    {
        if (pointsFromNode == null || pointsFromNode.Count < 2) return;
        var copy = new List<Vector3>(pointsFromNode);
        float length = 0f;
        for (int i = 1; i < copy.Count; i++)
            length += Vector2.Distance(new Vector2(copy[i - 1].x, copy[i - 1].z), new Vector2(copy[i].x, copy[i].z));
        Vector3 d = copy[1] - copy[0];
        var direction = new Vector2(d.x, d.z);
        if (length < 1e-3f || direction.sqrMagnitude < 1e-8f) return;
        directions.Add(direction.normalized);
        polylines.Add(copy);
        lengths.Add(length);
    }

    /// <summary>Aggiunge un ramo dato un percorso che inizia (<paramref name="atStart"/>) o finisce nel nodo.</summary>
    public void AddArm(IReadOnlyList<Vector3> path, bool atStart)
    {
        if (path == null || path.Count < 2) return;
        if (atStart)
        {
            AddArm(path);
            return;
        }
        var reversed = new List<Vector3>(path.Count);
        for (int i = path.Count - 1; i >= 0; i--) reversed.Add(path[i]);
        AddArm(reversed);
    }

    /// <summary>Quota nel punto (x, z) del mondo.</summary>
    public float At(Vector2 world)
    {
        Vector2 p = world - centre;
        float distance = p.magnitude;
        if (directions.Count == 0 || distance < 1e-3f) return centreHeight;
        Vector2 unit = p / distance;
        float sum = 0f, weights = 0f;
        for (int i = 0; i < directions.Count; i++)
        {
            float cos = Vector2.Dot(unit, directions[i]);
            if (cos <= 0f) continue;
            float w = Mathf.Pow(cos, Sharpness);
            float along = Mathf.Clamp(Vector2.Dot(p, directions[i]), 0f, lengths[i]);
            sum += w * HeightAt(polylines[i], along);
            weights += w;
        }
        return weights > 1e-6f ? sum / weights : centreHeight;
    }

    public float At(Vector3 world) => At(new Vector2(world.x, world.z));

    /// <summary>Quota del percorso a <paramref name="distance"/> dal suo inizio (o dalla fine).</summary>
    public static float HeightAlong(IReadOnlyList<Vector3> path, bool fromStart, float distance)
    {
        if (path == null || path.Count == 0) return 0f;
        if (path.Count == 1) return path[0].y;
        distance = Mathf.Max(0f, distance);
        int count = path.Count;
        for (int k = 1; k < count; k++)
        {
            Vector3 a = path[fromStart ? k - 1 : count - k], b = path[fromStart ? k : count - 1 - k];
            float step = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
            if (distance <= step || k == count - 1)
                return step > 1e-5f ? Mathf.Lerp(a.y, b.y, Mathf.Clamp01(distance / step)) : b.y;
            distance -= step;
        }
        return path[fromStart ? count - 1 : 0].y;
    }

    private static float HeightAt(List<Vector3> points, float distance)
    {
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 a = points[i - 1], b = points[i];
            float step = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
            if (distance <= step || i == points.Count - 1)
                return step > 1e-5f ? Mathf.Lerp(a.y, b.y, Mathf.Clamp01(distance / step)) : b.y;
            distance -= step;
        }
        return points[points.Count - 1].y;
    }
}
}
