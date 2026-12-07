using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Editor.Roads.GeNa
{
/// <summary>Un ramo di un incrocio tra profili diversi (coordinate XZ relative al nodo).</summary>
public sealed class MixedJunctionArmInput
{
    /// <summary>Direzione del ramo, dal nodo verso l'esterno (normalizzata).</summary>
    public Vector2 direction;
    /// <summary>Metà della carreggiata fino al cordolo (larghezza del tipo di strada / 2).</summary>
    public float curbHalfWidth;
    /// <summary>Allargamento dell'asfalto sotto il marciapiede, per lato.</summary>
    public float overlap;
    public float curbRadius;
    public float sidewalkWidth;
    /// <summary>Lunghezza del tratto: i raccordi troppo grandi per il tratto diventano angoli vivi.</summary>
    public float length;
}

/// <summary>Contorno dell'asfalto di un incrocio e distanza a cui fermare la strada di ogni ramo.</summary>
public sealed class MixedJunctionOutlineResult
{
    /// <summary>Contorno in senso antiorario, relativo al nodo; stellato rispetto al nodo.</summary>
    public readonly List<Vector2> outline = new List<Vector2>();
    /// <summary>Per ogni ramo (stesso indice dell'input): distanza dal nodo dove finisce la superficie.</summary>
    public float[] armExtent;
    /// <summary>Rami in ordine di angolo, come sono percorsi dal contorno.</summary>
    public int[] sortedArms;
    /// <summary>
    /// Per ogni ramo in ordine (<see cref="sortedArms"/>): indice nel contorno del suo estremo destro;
    /// il successivo è l'estremo sinistro, poi i punti dell'angolo verso il ramo seguente.
    /// </summary>
    public int[] armOutlineIndex;
}

/// <summary>
/// Superficie degli incroci in cui si incontrano tipi di strada diversi (GeNa li genera come spline
/// separate e non costruisce l'incrocio). Il contorno segue la stessa geometria degli angoli dei
/// marciapiedi del City Builder (<see cref="BSCCityBuilder.Rendering.RoadDetailGeometry"/>): linee dei
/// cordoli raccordate con il raggio del cordolo, allargate di <see cref="MixedJunctionArmInput.overlap"/>
/// così l'asfalto passa sotto il marciapiede invece di lasciare toppe sugli angoli.
/// </summary>
public static class MixedJunctionOutline
{
    private const float StraightToleranceDegrees = 15f;
    private const float MinCornerDegrees = 15f;
    private const float ArcStepDegrees = 10f;
    /// <summary>Margine oltre la fine del raccordo prima che riprenda la strada GeNa.</summary>
    public const float ExtentMargin = 1f;

    public static MixedJunctionOutlineResult Build(IReadOnlyList<MixedJunctionArmInput> arms)
    {
        var result = new MixedJunctionOutlineResult();
        int count = arms != null ? arms.Count : 0;
        result.armExtent = new float[count];
        if (count < 2) return result;

        var order = new List<int>(count);
        for (int i = 0; i < count; i++) order.Add(i);
        order.Sort((x, y) => Angle(arms[x].direction).CompareTo(Angle(arms[y].direction)));

        var extent = new float[count];
        var corners = new List<Vector2>[count];
        for (int k = 0; k < count; k++)
        {
            int ia = order[k], ib = order[(k + 1) % count];
            MixedJunctionArmInput a = arms[ia], b = arms[ib];
            float theta = Angle(b.direction) - Angle(a.direction);
            if (theta <= 0f) theta += 360f;
            corners[k] = Corner(a, b, theta, out float tA, out float uB);
            extent[ia] = Mathf.Max(extent[ia], tA);
            extent[ib] = Mathf.Max(extent[ib], uB);
        }

        for (int i = 0; i < count; i++)
        {
            MixedJunctionArmInput arm = arms[i];
            float e = Mathf.Max(extent[i], arm.curbHalfWidth * 0.5f) + ExtentMargin;
            // Su tratti corti non oltre il 90% del tratto, ma mai prima della fine dell'angolo.
            if (arm.length > 0f) e = Mathf.Min(e, Mathf.Max(arm.length * 0.9f, extent[i]));
            result.armExtent[i] = Mathf.Max(0.5f, e);
        }

        result.sortedArms = order.ToArray();
        result.armOutlineIndex = new int[count];
        for (int k = 0; k < count; k++)
        {
            int index = order[k];
            MixedJunctionArmInput arm = arms[index];
            float w = arm.curbHalfWidth + arm.overlap;
            Vector2 end = arm.direction * result.armExtent[index];
            result.armOutlineIndex[k] = result.outline.Count;
            result.outline.Add(end + Right(arm.direction) * w);
            result.outline.Add(end + Left(arm.direction) * w);
            result.outline.AddRange(corners[k]);
        }
        return result;
    }

    /// <summary>
    /// Punti del contorno tra il lato sinistro di <paramref name="a"/> e il lato destro del ramo
    /// successivo in senso antiorario <paramref name="b"/>; <paramref name="tA"/> e <paramref name="uB"/>
    /// sono le distanze lungo i rami fin dove arriva l'angolo.
    /// </summary>
    private static List<Vector2> Corner(MixedJunctionArmInput a, MixedJunctionArmInput b, float theta,
        out float tA, out float uB)
    {
        var points = new List<Vector2>();
        tA = uB = 0f;
        Vector2 nA = Left(a.direction), nB = Right(b.direction);
        float wA = a.curbHalfWidth + a.overlap, wB = b.curbHalfWidth + b.overlap;

        if (theta < MinCornerDegrees) return points;
        if (Mathf.Abs(theta - 180f) <= StraightToleranceDegrees)
        {
            points.Add(nA * wA);
            points.Add(nB * wB);
            return points;
        }
        if (theta > 180f)
        {
            // Lato esterno di una curva: arco attorno al nodo, come il settore del marciapiede.
            float from = Mathf.Atan2(nA.y, nA.x);
            float sweep = (theta - 180f) * Mathf.Deg2Rad;
            int steps = Mathf.Max(2, Mathf.CeilToInt((theta - 180f) / ArcStepDegrees));
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                float angle = from + sweep * t;
                points.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * Mathf.Lerp(wA, wB, t));
            }
            return points;
        }

        // Stesso raccordo dei cordoli (RoadDetailGeometry.BuildCorner), centro q fuori dall'asfalto.
        float r = Mathf.Min(a.curbRadius, b.curbRadius);
        float maxSidewalk = Mathf.Max(a.sidewalkWidth, b.sidewalkWidth);
        if (maxSidewalk > 0f) r = Mathf.Min(r, maxSidewalk * 3f);
        // Stessa riduzione del raggio dei cordoli (RoadDetailGeometry.BuildCorner), così asfalto e cordolo coincidono.
        r = BSCCityBuilder.Rendering.RoadDetailGeometry.FitCurbRadius(nA, nB, a.direction, b.direction,
            a.curbHalfWidth, b.curbHalfWidth, a.length, b.length, r);
        bool solved = Solve(nA, nB, a.curbHalfWidth + r, b.curbHalfWidth + r, out Vector2 q);
        if (solved)
        {
            float curbT = Vector2.Dot(q - nA * r, a.direction);
            float curbU = Vector2.Dot(q - nB * r, b.direction);
            if (Mathf.Abs(curbT) > a.length * 0.45f || Mathf.Abs(curbU) > b.length * 0.45f) r = 0f;
        }
        else r = 0f;

        // L'asfalto è il cordolo spostato di 'overlap' verso l'isolato: stesso centro, raggio minore.
        float overlap = Mathf.Min(a.overlap, b.overlap);
        float asphaltRadius = r - overlap;
        if (r <= 0.01f || asphaltRadius <= 0.05f)
        {
            if (!Solve(nA, nB, wA, wB, out Vector2 sharp)) return points;
            points.Add(sharp);
            tA = Vector2.Dot(sharp, a.direction);
            uB = Vector2.Dot(sharp, b.direction);
            return points;
        }

        Vector2 tangentA = q - nA * asphaltRadius;
        Vector2 tangentB = q - nB * asphaltRadius;
        // Rami con allargamenti diversi: il bordo del ramo più largo raggiunge il raccordo.
        float edgeA = Vector2.Dot(tangentA, a.direction);
        if (a.overlap > overlap + 0.01f) points.Add(a.direction * edgeA + nA * wA);
        points.Add(tangentA);
        Vector2 v0 = tangentA - q, v1 = tangentB - q;
        float arc = Vector2.SignedAngle(v0, v1);
        int arcSteps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(arc) / ArcStepDegrees));
        for (int i = 1; i < arcSteps; i++) points.Add(q + Rotate(v0, arc * i / arcSteps));
        points.Add(tangentB);
        float edgeB = Vector2.Dot(tangentB, b.direction);
        if (b.overlap > overlap + 0.01f) points.Add(b.direction * edgeB + nB * wB);
        tA = edgeA;
        uB = edgeB;
        return points;
    }

    private static float Angle(Vector2 d) => Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
    private static Vector2 Left(Vector2 d) => new Vector2(-d.y, d.x);
    private static Vector2 Right(Vector2 d) => new Vector2(d.y, -d.x);

    private static Vector2 Rotate(Vector2 v, float degrees)
    {
        float r = degrees * Mathf.Deg2Rad, cs = Mathf.Cos(r), sn = Mathf.Sin(r);
        return new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs);
    }

    private static bool Solve(Vector2 n1, Vector2 n2, float d1, float d2, out Vector2 x)
    {
        float det = n1.x * n2.y - n1.y * n2.x;
        x = default;
        if (Mathf.Abs(det) < 1e-4f) return false;
        x = new Vector2((d1 * n2.y - n1.y * d2) / det, (n1.x * d2 - d1 * n2.x) / det);
        return true;
    }
}
}
