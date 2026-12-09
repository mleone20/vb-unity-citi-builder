using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Rendering
{
public enum RoadDetailKind
{
    /// <summary>Piano di calpestio dei marciapiedi.</summary>
    Sidewalk,
    /// <summary>Facce verticali dei cordoli.</summary>
    Curb,
    /// <summary>Strisce bianche: corsie, sosta, ciclabile, attraversamenti, linee di stop.</summary>
    Marking,
    /// <summary>Mezzeria.</summary>
    CenterLine
}

/// <summary>Sezione trasversale di una strada, indipendente dagli asset.</summary>
[Serializable]
public struct RoadCrossSection
{
    public float roadWidth;
    public float sidewalkWidth;
    public float curbHeight;
    public float curbRadius;
    public int lanesPerDirection;
    public bool oneWay;
    public float laneWidth;
    public float parkingLaneWidth;
    public float bikeLaneWidth;
    public float medianWidth;
    public bool laneMarkings;
    public bool crosswalks;
    public float crosswalkWidth;

    public static RoadCrossSection FromProfile(RoadProfile profile, float roadWidth)
    {
        if (profile == null) return new RoadCrossSection { roadWidth = roadWidth, lanesPerDirection = 1, laneWidth = 3.25f };
        return new RoadCrossSection
        {
            roadWidth = roadWidth,
            sidewalkWidth = Mathf.Max(0f, profile.sidewalkWidth),
            curbHeight = Mathf.Max(0f, profile.curbHeight),
            curbRadius = Mathf.Max(0f, profile.curbRadius),
            lanesPerDirection = Mathf.Max(1, profile.lanesPerDirection),
            oneWay = profile.oneWay,
            laneWidth = Mathf.Max(2f, profile.laneWidth),
            parkingLaneWidth = Mathf.Max(0f, profile.parkingLaneWidth),
            bikeLaneWidth = Mathf.Max(0f, profile.bikeLaneWidth),
            medianWidth = Mathf.Max(0f, profile.medianWidth),
            laneMarkings = profile.laneMarkings,
            crosswalks = profile.crosswalks,
            crosswalkWidth = Mathf.Max(1f, profile.crosswalkWidth)
        };
    }
}

/// <summary>Un tratto di strada per la geometria di dettaglio.</summary>
public sealed class RoadDetailPath
{
    public int segmentId;
    public int startNodeId;
    public int endNodeId;
    public IReadOnlyList<Vector3> points;
    public RoadCrossSection section;
    /// <summary>Chiave libera (di solito il RoadProfile) usata per scegliere i materiali.</summary>
    public object key;
    /// <summary>Gerarchia della strada, usata dalle regole dell'arredo urbano.</summary>
    public RoadHierarchyLevel level = RoadHierarchyLevel.LocalStreet;
}

/// <summary>Tratto continuo di marciapiede lungo un lato di una strada (già accorciato agli incroci).</summary>
public sealed class RoadSidewalkSpan
{
    public int segmentId;
    /// <summary>0 = sinistra del verso del percorso, 1 = destra.</summary>
    public int side;
    public object key;
    public RoadHierarchyLevel level;
    public float width;
    /// <summary>Linea del cordolo alla quota del piano del marciapiede.</summary>
    public readonly List<Vector3> curb = new List<Vector3>();
    /// <summary>Direzione orizzontale dal cordolo verso l'isolato, per punto.</summary>
    public readonly List<Vector3> towardBlock = new List<Vector3>();
}

/// <summary>Angolo di marciapiede tra due rami consecutivi di un incrocio o di una curva.</summary>
public sealed class RoadCornerInfo
{
    public int nodeId;
    public int nodeDegree;
    /// <summary>Punto medio del raccordo del cordolo, alla quota del marciapiede.</summary>
    public Vector3 curbPoint;
    /// <summary>Direzione orizzontale dal cordolo verso l'isolato (bisettrice).</summary>
    public Vector3 towardBlock;
    public float sidewalkWidth;
    /// <summary>Profilo e gerarchia del ramo più importante dei due.</summary>
    public object key;
    public RoadHierarchyLevel level;
}

/// <summary>Ramo di un incrocio con almeno tre strade: linea di stop, attraversamento e cordoli.</summary>
public sealed class RoadJunctionApproach
{
    public int nodeId;
    public int nodeDegree;
    public int segmentId;
    public object key;
    public RoadHierarchyLevel level;
    /// <summary>Direzione orizzontale lungo la strada, in uscita dall'incrocio.</summary>
    public Vector3 awayFromNode;
    /// <summary>Asse stradale all'altezza della linea di stop.</summary>
    public Vector3 stopPoint;
    public float distanceFromNode;
    public float roadHalfWidth;
    public float sidewalkWidth;
    public bool hasCrosswalk;
    /// <summary>Falso sui sensi unici in uscita dall'incrocio.</summary>
    public bool hasIncomingTraffic;
    /// <summary>Cordolo sul lato del traffico in arrivo (circolazione a destra), alla linea di stop, quota marciapiede.</summary>
    public Vector3 incomingCurb;
    /// <summary>Cordolo opposto, alla linea di stop.</summary>
    public Vector3 outgoingCurb;
}

/// <summary>Geometria di un tipo di dettaglio per una chiave (profilo).</summary>
/// <summary>
/// Tratto di carreggiata percorribile di un percorso, tra le linee di stop (o i raccordi) dei due
/// estremi: le corsie di marcia e di sosta vivono tra <see cref="from"/> e <see cref="to"/>.
/// Laterale positivo = a sinistra del verso del percorso; circolazione a destra.
/// </summary>
public sealed class RoadLaneSpan
{
    public int segmentId;
    public int startNodeId;
    public int endNodeId;
    public int startDegree;
    public int endDegree;
    public object key;
    public RoadHierarchyLevel level;
    public RoadCrossSection section;
    public IReadOnlyList<Vector3> points;
    public float length;
    public float from;
    public float to;
}

public sealed class RoadDetailMesh
{
    public RoadDetailKind kind;
    public object key;
    public readonly List<Vector3> vertices = new List<Vector3>();
    public readonly List<int> triangles = new List<int>();
    public readonly List<Vector2> uvs = new List<Vector2>();
}

public sealed class RoadDetailResult
{
    public readonly List<RoadDetailMesh> meshes = new List<RoadDetailMesh>();
    /// <summary>Punti che la superficie dell'incrocio deve coprire (raccordi dei cordoli), per nodo.</summary>
    public readonly Dictionary<int, List<Vector3>> junctionCoverage = new Dictionary<int, List<Vector3>>();
    public int sidewalkCorners;
    public int crosswalks;
    public readonly List<RoadSidewalkSpan> sidewalkSpans = new List<RoadSidewalkSpan>();
    public readonly List<RoadCornerInfo> corners = new List<RoadCornerInfo>();
    public readonly List<RoadJunctionApproach> approaches = new List<RoadJunctionApproach>();
    public readonly List<RoadLaneSpan> laneSpans = new List<RoadLaneSpan>();

    public RoadDetailMesh Find(RoadDetailKind kind, object key)
    {
        for (int i = 0; i < meshes.Count; i++)
            if (meshes[i].kind == kind && Equals(meshes[i].key, key)) return meshes[i];
        return null;
    }
}

/// <summary>
/// Marciapiedi, cordoli e segnaletica di una rete stradale.
/// <para>
/// Ad ogni nodo i rami sono ordinati per angolo; per ogni coppia di rami
/// consecutivi le linee dei cordoli si intersecano nell'angolo dell'isolato:
/// il raccordo ha raggio <see cref="RoadCrossSection.curbRadius"/>, il marciapiede
/// di ciascun ramo si ferma dove inizia il pezzo d'angolo e il pezzo d'angolo
/// chiude il marciapiede attorno all'isolato. Sul lato esterno delle curve
/// (angolo oltre 180°) un settore di corona circolare riempie il vuoto.
/// </para>
/// <para>
/// Agli incroci con almeno tre rami vengono disegnate strisce pedonali dopo il
/// raccordo e, prima di esse, la linea di stop per le corsie in arrivo.
/// La circolazione è a destra.
/// </para>
/// </summary>
public static class RoadDetailGeometry
{
    private const float MarkingLift = 0.035f;
    private const float MinSidewalkLift = 0.05f;
    private const float WallDepth = 0.08f;
    private const float LineWidth = 0.15f;
    private const float StraightToleranceDegrees = 15f;
    private const float MinCornerDegrees = 15f;
    private const float ArcStepDegrees = 10f;

    private sealed class Arm
    {
        public int pathIndex;
        public bool atStart;
        public Vector2 direction;
        public float angle;
        public float halfWidth;
        public float sidewalk;
        public float length;
    }

    private sealed class PathState
    {
        public RoadDetailPath path;
        public float length;
        // [lato, estremo]: lato 0 = sinistra del verso del percorso, 1 = destra; estremo 0 = inizio, 1 = fine.
        public readonly float[,] sidewalkTrim = new float[2, 2];
        // Distanza dall'estremo a cui finisce il raccordo del cordolo (per le strisce).
        public readonly float[] curbTrim = new float[2];
        public readonly int[] nodeDegree = new int[2];
        // Per lato: carreggiate vicine (angoli stretti) in cui il marciapiede non deve entrare.
        public readonly List<SidewalkClip>[] clips = { new List<SidewalkClip>(), new List<SidewalkClip>() };
    }

    /// <summary>
    /// Il marciapiede resta dove dot(X - centre, normal) ≥ limit (fuori dalla carreggiata vicina); la sua parete
    /// interna resta solo dove dot ≥ coveredUpTo (fuori dal marciapiede dell'altra strada, che la coprirebbe).
    /// Vale fino a <see cref="maxDistance"/> dal nodo lungo <see cref="along"/>.
    /// </summary>
    private sealed class SidewalkClip
    {
        public Vector2 centre, normal, along;
        public float limit, coveredUpTo, maxDistance;
    }

    public static RoadDetailResult Build(IReadOnlyList<RoadDetailPath> paths, ICollection<int> roundaboutNodes = null)
    {
        var result = new RoadDetailResult();
        if (paths == null) return result;

        var states = new List<PathState>(paths.Count);
        var nodes = new Dictionary<int, List<Arm>>();
        var centres = new Dictionary<int, Vector3>();
        for (int i = 0; i < paths.Count; i++)
        {
            RoadDetailPath path = paths[i];
            var state = new PathState { path = path };
            states.Add(state);
            if (path == null || path.points == null || path.points.Count < 2) continue;
            state.length = Length(path.points);
            if (state.length < 0.01f) continue;
            AddArm(nodes, centres, path, i, true, state.length);
            AddArm(nodes, centres, path, i, false, state.length);
        }

        var nodeHalfWidth = new Dictionary<int, float>();
        foreach (KeyValuePair<int, List<Arm>> entry in nodes)
        {
            List<Arm> arms = entry.Value;
            float widest = 0f;
            foreach (Arm arm in arms)
            {
                states[arm.pathIndex].nodeDegree[arm.atStart ? 0 : 1] = arms.Count;
                widest = Mathf.Max(widest, states[arm.pathIndex].path.section.roadWidth * 0.5f);
            }
            nodeHalfWidth[entry.Key] = widest;
            if (arms.Count < 2 || (roundaboutNodes != null && roundaboutNodes.Contains(entry.Key))) continue;
            arms.Sort((a, b) => a.angle.CompareTo(b.angle));
            // Angoli alla quota delle strade che arrivano (non piani alla quota del nodo).
            var heights = new JunctionHeightField(centres[entry.Key]);
            foreach (Arm arm in arms) heights.AddArm(states[arm.pathIndex].path.points, arm.atStart);
            for (int i = 0; i < arms.Count; i++)
            {
                Arm a = arms[i];
                Arm b = arms[(i + 1) % arms.Count];
                float theta = b.angle - a.angle;
                if (theta <= 0f) theta += 360f;
                BuildCorner(result, states, entry.Key, centres[entry.Key], heights, a, b, theta);
            }
        }

        for (int i = 0; i < states.Count; i++)
        {
            PathState state = states[i];
            if (state.length < 0.01f) continue;
            BuildSidewalkStrips(result, state);
            BuildMarkings(result, state, nodeHalfWidth);
        }
        return result;
    }

    // ── Nodi e angoli ────────────────────────────────────────────────────────

    private static void AddArm(Dictionary<int, List<Arm>> nodes, Dictionary<int, Vector3> centres,
        RoadDetailPath path, int index, bool atStart, float length)
    {
        int node = atStart ? path.startNodeId : path.endNodeId;
        IReadOnlyList<Vector3> p = path.points;
        Vector3 from = atStart ? p[0] : p[p.Count - 1];
        Vector3 to = atStart ? p[1] : p[p.Count - 2];
        Vector2 direction = Flat(to - from);
        if (direction.sqrMagnitude < 1e-8f) return;
        direction.Normalize();
        if (!nodes.TryGetValue(node, out List<Arm> list))
        {
            nodes[node] = list = new List<Arm>();
            centres[node] = from;
        }
        list.Add(new Arm
        {
            pathIndex = index,
            atStart = atStart,
            direction = direction,
            angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg,
            halfWidth = Mathf.Max(0.05f, path.section.roadWidth * 0.5f),
            sidewalk = Mathf.Max(0f, path.section.sidewalkWidth),
            length = length
        });
    }

    /// <summary>Angolo tra il ramo <paramref name="a"/> (lato sinistro) e il successivo in senso antiorario <paramref name="b"/> (lato destro).</summary>
    private static void BuildCorner(RoadDetailResult result, List<PathState> states, int nodeId, Vector3 centre,
        JunctionHeightField heights, Arm a, Arm b, float theta)
    {
        PathState stateA = states[a.pathIndex], stateB = states[b.pathIndex];
        Vector2 c = Flat(centre);
        Vector2 nA = Left(a.direction);
        Vector2 nB = Right(b.direction);

        // Sotto MinCornerDegrees si prosegue comunque: è un'isola strettissima (BuildNarrowIsland) e senza
        // tagli i marciapiedi attraverserebbero l'altra strada fino al nodo.
        // Quasi dritto sul lato interno: le strisce si sovrappongono e basta. Sul lato esterno invece le due
        // strisce finiscono con tagli perpendicolari al nodo e tra loro resta uno spicchio: va sempre riempito.
        if (theta <= 180f && 180f - theta <= StraightToleranceDegrees)
            return;

        if (theta > 180f)
        {
            // Lato esterno di una curva: settore di corona tra i due marciapiedi.
            float s = Mathf.Min(a.sidewalk, b.sidewalk);
            if (s <= 0f) return;
            RoadCrossSection section = stateA.path.section;
            float w = (a.halfWidth + b.halfWidth) * 0.5f;
            float from = Mathf.Atan2(nA.y, nA.x);
            float sweep = (theta - 180f) * Mathf.Deg2Rad;
            var curb = new List<Vector2>();
            var inner = new List<Vector2>();
            if (theta - 180f < 0.5f) return;
            int steps = Mathf.Max(2, Mathf.CeilToInt((theta - 180f) / ArcStepDegrees));
            for (int i = 0; i <= steps; i++)
            {
                float angle = from + sweep * i / steps;
                var radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                curb.Add(c + radial * w);
                inner.Add(c + radial * (w + s));
            }
            AddSidewalkBand(result, stateA.path.key, section, new CornerHeights(c, stateA, a, stateB, b), curb, inner, c);
            result.sidewalkCorners++;
            return;
        }

        // Linee dei cordoli: dot(X - C, nA) = wA, dot(X - C, nB) = wB.
        float r = Mathf.Min(stateA.path.section.curbRadius, stateB.path.section.curbRadius);
        float maxSidewalk = Mathf.Max(a.sidewalk, b.sidewalk);
        if (maxSidewalk > 0f) r = Mathf.Min(r, maxSidewalk * 3f);
        // Raccordo troppo grande per i tratti: si dimezza finché ci sta (stessa regola di MixedJunctionOutline).
        r = FitCurbRadius(nA, nB, a.direction, b.direction, a.halfWidth, b.halfWidth, a.length, b.length, r);
        if (!Solve(nA, nB, a.halfWidth + r, b.halfWidth + r, out Vector2 q)) return;
        Vector2 tangentA = q - nA * r;
        Vector2 tangentB = q - nB * r;
        float tA = Vector2.Dot(tangentA, a.direction);
        float uB = Vector2.Dot(tangentB, b.direction);
        // Con strade di larghezza diversa e angoli ottusi il raccordo può cadere oltre il nodo
        // (t negativo): il pezzo d'angolo allunga allora il cordolo fino all'estremo del tratto.
        if (tA > a.length * 0.45f || uB > b.length * 0.45f || tA < -a.length * 0.45f || uB < -b.length * 0.45f)
        {
            // Raccordo troppo grande per i tratti disponibili: angolo vivo.
            r = 0f;
            if (!Solve(nA, nB, a.halfWidth, b.halfWidth, out q)) return;
            tangentA = tangentB = q;
            tA = Vector2.Dot(q, a.direction);
            uB = Vector2.Dot(q, b.direction);
        }

        SetCurbTrim(stateA, a, tA);
        SetCurbTrim(stateB, b, uB);

        // Copertura dell'incrocio: punti dei raccordi e angolo vivo dei cordoli.
        if (!result.junctionCoverage.TryGetValue(nodeId, out List<Vector3> coverage))
            result.junctionCoverage[nodeId] = coverage = new List<Vector3>();
        if (Solve(nA, nB, a.halfWidth, b.halfWidth, out Vector2 sharp)) coverage.Add(World(c + sharp, heights.At(c + sharp)));
        coverage.Add(World(c + tangentA, heights.At(c + tangentA)));
        coverage.Add(World(c + tangentB, heights.At(c + tangentB)));

        // Marciapiedi: il ramo senza marciapiede termina sul cordolo dell'altro.
        if (!Solve(nA, nB, a.halfWidth + a.sidewalk, b.halfWidth + b.sidewalk, out Vector2 k)) return;
        float tK = Vector2.Dot(k, a.direction);
        float uK = Vector2.Dot(k, b.direction);
        float startA = Mathf.Max(0f, Mathf.Max(tA, tK));
        float startB = Mathf.Max(0f, Mathf.Max(uB, uK));
        if (startA > a.length * 0.5f || startB > b.length * 0.5f)
        {
            // Angolo stretto: i marciapiedi interni si toccherebbero lontano dal nodo. Partono dalla punta
            // dell'isola e ognuno è tagliato lungo il cordolo dell'altra strada, senza attraversarla.
            BuildNarrowIsland(result, stateA, stateB, a, b, c, heights, nA, nB, r, q, tangentA, tangentB, tA, uB, tK, uK);
            return;
        }
        // Bordo interno tondo: raccordo delle linee interne con centro q' e raggio ri (con marciapiedi
        // uguali q' = q e ri = r - s, cioè il marciapiede resta largo uguale anche nella curva).
        bool roundInner = false;
        Vector2 innerQ = default, innerTanA = default, innerTanB = default;
        float innerRadius = 0f;
        if (r > 0.01f && a.sidewalk > 0f && b.sidewalk > 0f)
        {
            innerRadius = Mathf.Max(r - Mathf.Max(a.sidewalk, b.sidewalk), InnerCornerMinRadius);
            if (Solve(nA, nB, a.halfWidth + a.sidewalk + innerRadius, b.halfWidth + b.sidewalk + innerRadius, out innerQ))
            {
                innerTanA = innerQ - nA * innerRadius;
                innerTanB = innerQ - nB * innerRadius;
                float roundA = Mathf.Max(0f, Mathf.Max(tA, Vector2.Dot(innerTanA, a.direction)));
                float roundB = Mathf.Max(0f, Mathf.Max(uB, Vector2.Dot(innerTanB, b.direction)));
                if (roundA <= a.length * 0.5f && roundB <= b.length * 0.5f)
                {
                    roundInner = true;
                    startA = roundA;
                    startB = roundB;
                }
            }
        }

        SetSidewalkTrim(stateA, a, true, startA);
        SetSidewalkTrim(stateB, b, false, startB);
        if (a.sidewalk <= 0f || b.sidewalk <= 0f) return;

        if (roundInner)
        {
            BuildRoundCorner(result, stateA, a, b, c, new CornerHeights(c, stateA, a, stateB, b), nA, nB, r, q, tangentA, tangentB,
                innerRadius, innerQ, innerTanA, innerTanB, startA, startB);
            AddCornerInfo(result, states, nodeId, centre, heights, stateA, stateB, a, b, r, q, tangentA, tangentB, k);
            return;
        }

        // Pezzo d'angolo: dal marciapiede di A, lungo il raccordo, al marciapiede di B.
        var curbLine = new List<Vector2>();
        if (startA > tA + 0.01f) curbLine.Add(a.direction * startA + nA * a.halfWidth);
        curbLine.Add(tangentA);
        if (r > 0.01f)
        {
            Vector2 v0 = tangentA - q, v1 = tangentB - q;
            float sweep = Vector2.SignedAngle(v0, v1);
            int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(sweep) / ArcStepDegrees));
            for (int i = 1; i < steps; i++) curbLine.Add(q + Rotate(v0, sweep * i / steps));
            curbLine.Add(tangentB);
        }
        if (startB > uB + 0.01f) curbLine.Add(b.direction * startB + nB * b.halfWidth);

        Vector2 innerA = a.direction * startA + nA * (a.halfWidth + a.sidewalk);
        Vector2 innerB = b.direction * startB + nB * (b.halfWidth + b.sidewalk);
        var innerLine = new List<Vector2>();
        if ((innerA - k).sqrMagnitude > 1e-4f) innerLine.Add(innerA);
        innerLine.Add(k);
        if ((innerB - k).sqrMagnitude > 1e-4f) innerLine.Add(innerB);

        for (int i = 0; i < curbLine.Count; i++) curbLine[i] += c;
        for (int i = 0; i < innerLine.Count; i++) innerLine[i] += c;
        AddSidewalkCorner(result, stateA.path.key, stateA.path.section, new CornerHeights(c, stateA, a, stateB, b), curbLine, innerLine, c + k);
        result.sidewalkCorners++;
        AddCornerInfo(result, states, nodeId, centre, heights, stateA, stateB, a, b, r, q, tangentA, tangentB, k);
    }

    /// <summary>
    /// Raggio del raccordo che sta nei tratti: dimezzato finché i punti di tangenza restano entro il 45% di
    /// entrambi i tratti; sotto 0.3 m nessun raccordo. Usato anche dal contorno dell'asfalto degli incroci.
    /// </summary>
    public static float FitCurbRadius(Vector2 nA, Vector2 nB, Vector2 dirA, Vector2 dirB,
        float halfWidthA, float halfWidthB, float lengthA, float lengthB, float r)
    {
        for (int i = 0; i < 8 && r >= MinFitCurbRadius; i++, r *= 0.5f)
        {
            if (!Solve(nA, nB, halfWidthA + r, halfWidthB + r, out Vector2 q)) return r;
            float tA = Vector2.Dot(q - nA * r, dirA), uB = Vector2.Dot(q - nB * r, dirB);
            if (Mathf.Abs(tA) <= lengthA * 0.45f && Mathf.Abs(uB) <= lengthB * 0.45f) return r;
        }
        return 0f;
    }

    private const float MinFitCurbRadius = 0.3f;

    /// <summary>Raggio minimo del bordo interno degli angoli: anche con raccordi stretti resta tondo.</summary>
    private const float InnerCornerMinRadius = 1f;

    /// <summary>
    /// Angolo con il bordo interno tondo: striscia tra l'arco del cordolo e l'arco interno, a coppie di punti
    /// sugli stessi angoli (le tangenti dei due archi hanno le stesse normali nA, nB).
    /// </summary>
    private static void BuildRoundCorner(RoadDetailResult result, PathState stateA, Arm a, Arm b, Vector2 c, CornerHeights y,
        Vector2 nA, Vector2 nB, float r, Vector2 q, Vector2 tangentA, Vector2 tangentB,
        float innerRadius, Vector2 innerQ, Vector2 innerTanA, Vector2 innerTanB, float startA, float startB)
    {
        var curb = new List<Vector2>();
        var inner = new List<Vector2>();
        float tA = Vector2.Dot(tangentA, a.direction), tIA = Vector2.Dot(innerTanA, a.direction);
        float uB = Vector2.Dot(tangentB, b.direction), uIB = Vector2.Dot(innerTanB, b.direction);
        if (startA > Mathf.Min(tA, tIA) + 0.01f)
        {
            curb.Add(a.direction * startA + nA * a.halfWidth);
            inner.Add(a.direction * startA + nA * (a.halfWidth + a.sidewalk));
        }
        Vector2 v0 = tangentA - q, v1 = tangentB - q;
        float sweep = Vector2.SignedAngle(v0, v1);
        int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(sweep) / ArcStepDegrees));
        Vector2 w0 = innerTanA - innerQ;
        for (int i = 0; i <= steps; i++)
        {
            float angle = sweep * i / steps;
            curb.Add(i == 0 ? tangentA : i == steps ? tangentB : q + Rotate(v0, angle));
            inner.Add(i == 0 ? innerTanA : i == steps ? innerTanB : innerQ + Rotate(w0, angle));
        }
        if (startB > Mathf.Min(uB, uIB) + 0.01f)
        {
            curb.Add(b.direction * startB + nB * b.halfWidth);
            inner.Add(b.direction * startB + nB * (b.halfWidth + b.sidewalk));
        }
        for (int i = 0; i < curb.Count; i++)
        {
            curb[i] += c;
            inner[i] += c;
        }
        AddSidewalkBand(result, stateA.path.key, stateA.path.section, y, curb, inner, c);
        result.sidewalkCorners++;
    }

    private static void AddCornerInfo(RoadDetailResult result, List<PathState> states, int nodeId, Vector3 centre,
        JunctionHeightField heights, PathState stateA, PathState stateB, Arm a, Arm b, float r, Vector2 q, Vector2 tangentA, Vector2 tangentB, Vector2 k)
    {
        Vector2 c = Flat(centre);
        Vector2 apex = r > 0.01f
            ? q + Rotate(tangentA - q, Vector2.SignedAngle(tangentA - q, tangentB - q) * 0.5f)
            : tangentA;
        Vector2 inward = k - apex;
        if (inward.sqrMagnitude < 1e-6f) inward = -(Left(a.direction) + Right(b.direction));
        inward.Normalize();
        RoadDetailPath major = stateB.path.level > stateA.path.level ? stateB.path : stateA.path;
        result.corners.Add(new RoadCornerInfo
        {
            nodeId = nodeId,
            nodeDegree = stateA.nodeDegree[a.atStart ? 0 : 1],
            curbPoint = World(c + apex, heights.At(c + apex) + Lift(major.section)),
            towardBlock = new Vector3(inward.x, 0f, inward.y),
            sidewalkWidth = Mathf.Min(a.sidewalk, b.sidewalk),
            key = major.key,
            level = major.level
        });
    }

    /// <summary>
    /// Punta di un isolato stretto: ventaglio da k (incontro delle linee interne) all'arco interno tra le
    /// tangenti, più la parete dell'arco verso l'isolato. Coordinate relative al nodo <paramref name="c"/>.
    /// </summary>
    private static void BuildIslandTip(RoadDetailResult result, PathState state, Vector2 c, JunctionHeightField y, Vector2 k,
        Vector2 innerQ, Vector2 innerTanA, Vector2 innerTanB, float innerRadius)
    {
        Vector2 v0 = innerTanA - innerQ, v1 = innerTanB - innerQ;
        float sweep = Vector2.SignedAngle(v0, v1);
        int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(sweep) / ArcStepDegrees));
        var arc = new List<Vector2>(steps + 1);
        for (int i = 0; i <= steps; i++)
            arc.Add(i == 0 ? innerTanA : i == steps ? innerTanB : innerQ + Rotate(v0, sweep * i / steps));

        RoadDetailMesh top = Get(result, RoadDetailKind.Sidewalk, state.path.key);
        float lift = Lift(state.path.section);
        Vector3 apex = World(c + k, y.At(c + k) + lift);
        for (int i = 0; i < steps; i++)
            AddTriangle(top, apex, World(c + arc[i], y.At(c + arc[i]) + lift), World(c + arc[i + 1], y.At(c + arc[i + 1]) + lift), Vector3.up, true);
        for (int i = 0; i < steps; i++)
            AddWallQuad(result, state.path.key, c + arc[i], c + arc[i + 1], y.At(c + arc[i]), y.At(c + arc[i + 1]), lift,
                innerQ - (arc[i] + arc[i + 1]) * 0.5f);
    }

    private static void BuildNarrowIsland(RoadDetailResult result, PathState stateA, PathState stateB, Arm a, Arm b,
        Vector2 c, JunctionHeightField y, Vector2 nA, Vector2 nB, float r, Vector2 q, Vector2 tangentA, Vector2 tangentB,
        float tA, float uB, float tK, float uK)
    {
        float tipA = Mathf.Max(0f, tA), tipB = Mathf.Max(0f, uB);
        SetSidewalkTrim(stateA, a, true, tipA);
        SetSidewalkTrim(stateB, b, false, tipB);
        float coveredA = b.halfWidth + b.sidewalk, coveredB = a.halfWidth + a.sidewalk;
        float maxA = tK + 1f, maxB = uK + 1f;
        // Punta dell'isolato (dove le linee interne si incontrano, in k) arrotondata come gli altri angoli:
        // il marciapiede riempie la punta fino all'arco interno e le pareti interne partono dall'arco.
        if (a.sidewalk > 0f && b.sidewalk > 0f &&
            Solve(nA, nB, a.halfWidth + a.sidewalk, b.halfWidth + b.sidewalk, out Vector2 k))
        {
            float innerRadius = Mathf.Max(r - Mathf.Max(a.sidewalk, b.sidewalk), InnerCornerMinRadius);
            if (Solve(nA, nB, a.halfWidth + a.sidewalk + innerRadius, b.halfWidth + b.sidewalk + innerRadius,
                    out Vector2 innerQ))
            {
                Vector2 innerTanA = innerQ - nA * innerRadius, innerTanB = innerQ - nB * innerRadius;
                float tIA = Vector2.Dot(innerTanA, a.direction), uIB = Vector2.Dot(innerTanB, b.direction);
                if (tIA < a.length * 0.9f && uIB < b.length * 0.9f)
                {
                    coveredA = Vector2.Dot(innerTanA, nB);
                    coveredB = Vector2.Dot(innerTanB, nA);
                    maxA = Mathf.Max(maxA, tIA + 1f);
                    maxB = Mathf.Max(maxB, uIB + 1f);
                    BuildIslandTip(result, stateA, c, y, k, innerQ, innerTanA, innerTanB, innerRadius);
                }
            }
        }
        AddClip(stateA, a, true, new SidewalkClip
        {
            centre = c, normal = nB, along = a.direction, limit = b.halfWidth,
            coveredUpTo = coveredA, maxDistance = maxA
        });
        AddClip(stateB, b, false, new SidewalkClip
        {
            centre = c, normal = nA, along = b.direction, limit = a.halfWidth,
            coveredUpTo = coveredB, maxDistance = maxB
        });
        if (r <= 0.01f || (a.sidewalk <= 0f && b.sidewalk <= 0f)) return;

        // Punta raccordata: dal raccordo del cordolo all'inizio delle due strisce, dentro l'isola.
        var curbLine = new List<Vector2> { tangentA };
        Vector2 v0 = tangentA - q, v1 = tangentB - q;
        float sweep = Vector2.SignedAngle(v0, v1);
        int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(sweep) / ArcStepDegrees));
        for (int i = 1; i < steps; i++) curbLine.Add(q + Rotate(v0, sweep * i / steps));
        curbLine.Add(tangentB);
        var polygon = new List<Vector2>(curbLine)
        {
            b.direction * tipB + nB * (b.halfWidth + b.sidewalk),
            a.direction * tipA + nA * (a.halfWidth + a.sidewalk)
        };
        polygon = ClipPolygon(polygon, Vector2.zero, nA, a.halfWidth - 1e-3f);
        polygon = ClipPolygon(polygon, Vector2.zero, nB, b.halfWidth - 1e-3f);
        if (polygon.Count < 3) return;
        RoadDetailMesh top = Get(result, RoadDetailKind.Sidewalk, stateA.path.key);
        float lift = Lift(stateA.path.section);
        Vector2 middle = Mid(polygon);
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 p0 = c + polygon[i], p1 = c + polygon[(i + 1) % polygon.Count];
            AddTriangle(top, World(c + middle, y.At(c + middle) + lift), World(p0, y.At(p0) + lift),
                World(p1, y.At(p1) + lift), Vector3.up, true);
        }
        for (int i = 0; i < curbLine.Count - 1; i++)
            AddWallQuad(result, stateA.path.key, c + curbLine[i], c + curbLine[i + 1],
                y.At(c + curbLine[i]), y.At(c + curbLine[i + 1]), lift,
                Outward(curbLine[i], curbLine[i + 1], middle));
        result.sidewalkCorners++;
    }

    private static void AddClip(PathState state, Arm arm, bool armLeft, SidewalkClip clip)
    {
        int side = arm.atStart == armLeft ? 0 : 1;
        state.clips[side].Add(clip);
    }

    /// <summary>La parte del poligono con dot(X - origin, normal) ≥ limit (Sutherland–Hodgman).</summary>
    private static List<Vector2> ClipPolygon(List<Vector2> polygon, Vector2 origin, Vector2 normal, float limit)
    {
        var result = new List<Vector2>();
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 p = polygon[i], n = polygon[(i + 1) % polygon.Count];
            float dp = Vector2.Dot(p - origin, normal) - limit, dn = Vector2.Dot(n - origin, normal) - limit;
            if (dp >= 0f) result.Add(p);
            if ((dp >= 0f) != (dn >= 0f)) result.Add(Vector2.Lerp(p, n, dp / (dp - dn)));
        }
        return result;
    }

    /// <summary>Come <see cref="ClipPolygon"/>, in 3D sul piano XZ (le quote si interpolano).</summary>
    private static List<Vector3> ClipPolygon3(List<Vector3> polygon, Vector2 origin, Vector2 normal, float limit)
    {
        var result = new List<Vector3>();
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 p = polygon[i], n = polygon[(i + 1) % polygon.Count];
            float dp = Vector2.Dot(Flat(p) - origin, normal) - limit, dn = Vector2.Dot(Flat(n) - origin, normal) - limit;
            if (dp >= 0f) result.Add(p);
            if ((dp >= 0f) != (dn >= 0f)) result.Add(Vector3.Lerp(p, n, dp / (dp - dn)));
        }
        return result;
    }

    /// <summary>Il tratto a-b ristretto a dot(X - origin, normal) ≥ limit; false se non ne resta nulla.</summary>
    private static bool ClipSegment(ref Vector3 a, ref Vector3 b, Vector2 origin, Vector2 normal, float limit)
    {
        float da = Vector2.Dot(Flat(a) - origin, normal) - limit, db = Vector2.Dot(Flat(b) - origin, normal) - limit;
        if (da < 0f && db < 0f) return false;
        if (da < 0f) a = Vector3.Lerp(a, b, da / (da - db));
        else if (db < 0f) b = Vector3.Lerp(a, b, da / (da - db));
        return (Flat(a) - Flat(b)).sqrMagnitude > 1e-6f;
    }

    private static bool Applies(SidewalkClip clip, Vector3 p0, Vector3 p1) =>
        Vector2.Dot(Flat(p0) - clip.centre, clip.along) <= clip.maxDistance ||
        Vector2.Dot(Flat(p1) - clip.centre, clip.along) <= clip.maxDistance;

    private static void SetCurbTrim(PathState state, Arm arm, float value)
    {
        int end = arm.atStart ? 0 : 1;
        state.curbTrim[end] = Mathf.Max(state.curbTrim[end], value);
    }

    /// <summary>Il lato sinistro del ramo è il sinistro del percorso solo all'inizio del percorso.</summary>
    private static void SetSidewalkTrim(PathState state, Arm arm, bool armLeft, float value)
    {
        int end = arm.atStart ? 0 : 1;
        int side = arm.atStart == armLeft ? 0 : 1;
        state.sidewalkTrim[side, end] = Mathf.Max(state.sidewalkTrim[side, end], value);
    }

    // ── Marciapiedi lungo i tratti ───────────────────────────────────────────

    private static void BuildSidewalkStrips(RoadDetailResult result, PathState state)
    {
        RoadCrossSection section = state.path.section;
        if (section.sidewalkWidth <= 0f) return;
        float w = Mathf.Max(0.05f, section.roadWidth * 0.5f);
        float s = section.sidewalkWidth;
        for (int side = 0; side < 2; side++)
        {
            List<Vector3> line = Trim(state.path.points, state.sidewalkTrim[side, 0], state.sidewalkTrim[side, 1]);
            if (line.Count < 2) continue;
            float sign = side == 0 ? 1f : -1f;
            var curb = new List<Vector2>(line.Count);
            var inner = new List<Vector2>(line.Count);
            var heights = new List<float>(line.Count);
            for (int i = 0; i < line.Count; i++)
            {
                Vector2 miter = LeftMiter(line, i) * sign;
                Vector2 p = Flat(line[i]);
                curb.Add(p + miter * w);
                inner.Add(p + miter * (w + s));
                heights.Add(line[i].y);
            }
            AddStrip(result, state.path.key, section, curb, inner, heights, state.clips[side]);

            var span = new RoadSidewalkSpan
            {
                segmentId = state.path.segmentId, side = side, key = state.path.key,
                level = state.path.level, width = s
            };
            float spanLift = Lift(section);
            for (int i = 0; i < curb.Count; i++)
            {
                span.curb.Add(World(curb[i], heights[i] + spanLift));
                Vector2 toward = (inner[i] - curb[i]).normalized;
                span.towardBlock.Add(new Vector3(toward.x, 0f, toward.y));
            }
            result.sidewalkSpans.Add(span);

            // Testate nei vicoli ciechi.
            if (state.nodeDegree[0] <= 1 && state.sidewalkTrim[side, 0] <= 0.01f)
                AddWall(result, state.path.key, section, curb[0], inner[0], heights[0], Flat(line[0]) - Flat(line[1]));
            int last = line.Count - 1;
            if (state.nodeDegree[1] <= 1 && state.sidewalkTrim[side, 1] <= 0.01f)
                AddWall(result, state.path.key, section, curb[last], inner[last], heights[last], Flat(line[last]) - Flat(line[last - 1]));
        }
    }

    private static void AddStrip(RoadDetailResult result, object key, RoadCrossSection section,
        List<Vector2> curb, List<Vector2> inner, List<float> heights, List<SidewalkClip> clips = null,
        List<float> innerHeights = null)
    {
        RoadDetailMesh top = Get(result, RoadDetailKind.Sidewalk, key);
        float lift = Lift(section);
        // Senza quote proprie il bordo interno sta alla quota del cordolo (marciapiedi dritti).
        List<float> ih = innerHeights ?? heights;
        for (int i = 0; i < curb.Count - 1; i++)
        {
            Vector3 c0 = World(curb[i], heights[i] + lift), c1 = World(curb[i + 1], heights[i + 1] + lift);
            Vector3 i0 = World(inner[i], ih[i] + lift), i1 = World(inner[i + 1], ih[i + 1] + lift);
            Vector2 towardRoad = curb[i] - inner[i];
            bool clipped = false;
            if (clips != null)
                foreach (SidewalkClip clip in clips)
                    if (Applies(clip, c0, i1)) { clipped = true; break; }
            if (!clipped)
            {
                AddQuad(top, c0, c1, i1, i0, Vector3.up, true);
                // Cordolo verso la carreggiata, parete verso l'isolato.
                AddWallQuad(result, key, curb[i], curb[i + 1], heights[i], heights[i + 1], lift, towardRoad);
                AddWallQuad(result, key, inner[i], inner[i + 1], ih[i], ih[i + 1], lift, -towardRoad);
                continue;
            }

            // I tagli valgono solo vicino all'angolo stretto: un tratto lungo si divide in pezzi corti e
            // solo quelli entro maxDistance vengono tagliati (altrimenti il semipiano dell'altra strada,
            // prolungato, mangerebbe marciapiede e cordolo per tutta la via).
            int pieces = Mathf.Max(1, Mathf.CeilToInt(
                Mathf.Max(Vector3.Distance(c0, c1), Vector3.Distance(i0, i1)) / ClipPieceLength));
            for (int k = 0; k < pieces; k++)
            {
                float t0 = (float)k / pieces, t1 = (float)(k + 1) / pieces;
                AddStripPiece(result, top, key, lift, towardRoad, clips,
                    Vector3.Lerp(c0, c1, t0), Vector3.Lerp(c0, c1, t1),
                    Vector3.Lerp(i0, i1, t0), Vector3.Lerp(i0, i1, t1));
            }
        }
    }

    /// <summary>Passo dei pezzi di marciapiede vicino agli angoli stretti.</summary>
    private const float ClipPieceLength = 0.5f;

    private static void AddStripPiece(RoadDetailResult result, RoadDetailMesh top, object key, float lift,
        Vector2 towardRoad, List<SidewalkClip> clips, Vector3 c0, Vector3 c1, Vector3 i0, Vector3 i1)
    {
        // Vicino a un angolo stretto: niente marciapiede sulla carreggiata vicina, niente parete interna
        // dove il marciapiede dell'altra strada continua.
        var polygon = new List<Vector3> { c0, c1, i1, i0 };
        Vector3 ca = c0, cb = c1, ia = i0, ib = i1;
        bool curbWall = true, innerWall = true;
        foreach (SidewalkClip clip in clips)
        {
            if (!Applies(clip, c0, i1)) continue;
            polygon = ClipPolygon3(polygon, clip.centre, clip.normal, clip.limit);
            curbWall = curbWall && ClipSegment(ref ca, ref cb, clip.centre, clip.normal, clip.limit);
            innerWall = innerWall && ClipSegment(ref ia, ref ib, clip.centre, clip.normal, clip.coveredUpTo);
        }
        for (int k = 1; k < polygon.Count - 1; k++)
            AddTriangle(top, polygon[0], polygon[k], polygon[k + 1], Vector3.up, true);
        if (curbWall) AddWallQuad(result, key, Flat(ca), Flat(cb), ca.y - lift, cb.y - lift, lift, towardRoad);
        if (innerWall) AddWallQuad(result, key, Flat(ia), Flat(ib), ia.y - lift, ib.y - lift, lift, -towardRoad);
    }

    private static void AddSidewalkCorner(RoadDetailResult result, object key, RoadCrossSection section, CornerHeights y,
        List<Vector2> curbLine, List<Vector2> innerLine, Vector2 apex)
    {
        RoadDetailMesh top = Get(result, RoadDetailKind.Sidewalk, key);
        float lift = Lift(section);
        // Quote: dal ramo A (inizio delle linee) al ramo B (fine), lungo il cordolo e lungo il bordo interno.
        float[] curbT = Fractions(curbLine);
        var curbH = new float[curbLine.Count];
        for (int i = 0; i < curbLine.Count; i++) curbH[i] = y.At(curbLine[i], curbT[i]);
        var innerH = new float[innerLine.Count];
        float apexH = y.At(apex, 0.5f);
        for (int i = 0; i < innerLine.Count; i++)
        {
            innerH[i] = y.At(innerLine[i], innerLine.Count > 1 ? (float)i / (innerLine.Count - 1) : 0.5f);
            if ((innerLine[i] - apex).sqrMagnitude <= 1e-4f) apexH = innerH[i];
        }

        // Ventaglio dal vertice interno dell'isolato: il contorno è stellato rispetto ad esso.
        var ring = new List<Vector2>();
        var ringH = new List<float>();
        if (innerLine.Count > 1 && (innerLine[0] - apex).sqrMagnitude > 1e-4f) { ring.Add(innerLine[0]); ringH.Add(innerH[0]); }
        ring.AddRange(curbLine);
        ringH.AddRange(curbH);
        int last = innerLine.Count - 1;
        if (innerLine.Count > 1 && (innerLine[last] - apex).sqrMagnitude > 1e-4f) { ring.Add(innerLine[last]); ringH.Add(innerH[last]); }
        Vector3 apexWorld = World(apex, apexH + lift);
        for (int i = 0; i < ring.Count - 1; i++)
            AddTriangle(top, apexWorld, World(ring[i], ringH[i] + lift), World(ring[i + 1], ringH[i + 1] + lift), Vector3.up, true);

        for (int i = 0; i < curbLine.Count - 1; i++)
            AddWallQuad(result, key, curbLine[i], curbLine[i + 1], curbH[i], curbH[i + 1], lift,
                Outward(curbLine[i], curbLine[i + 1], apex));
        for (int i = 0; i < innerLine.Count - 1; i++)
            AddWallQuad(result, key, innerLine[i], innerLine[i + 1], innerH[i], innerH[i + 1], lift,
                -Outward(innerLine[i], innerLine[i + 1], Mid(curbLine)));
    }

    private static void AddSidewalkBand(RoadDetailResult result, object key, RoadCrossSection section, CornerHeights y,
        List<Vector2> curb, List<Vector2> inner, Vector2 centre)
    {
        // Cordolo e bordo interno hanno ognuno le sue quote: l'arco interno (raggio minimo 1 m) può stare più
        // avanti o più indietro lungo la strada di quello del cordolo, e con la quota del cordolo accanto il suo
        // estremo non combacerebbe con il marciapiede dritto (gradino sui pendii).
        float[] t = Fractions(curb);
        float[] tInner = Fractions(inner);
        var heights = new List<float>(curb.Count);
        var innerHeights = new List<float>(inner.Count);
        for (int i = 0; i < curb.Count; i++) heights.Add(y.At(curb[i], t[i]));
        for (int i = 0; i < inner.Count; i++) innerHeights.Add(y.At(inner[i], tInner[i]));
        AddStrip(result, key, section, curb, inner, heights, null, innerHeights);
    }

    /// <summary>Posizione di ogni punto lungo la polilinea, da 0 (primo) a 1 (ultimo).</summary>
    private static float[] Fractions(List<Vector2> line)
    {
        var t = new float[line.Count];
        float total = 0f;
        for (int i = 1; i < line.Count; i++) total += Vector2.Distance(line[i - 1], line[i]);
        float run = 0f;
        for (int i = 0; i < line.Count; i++)
        {
            if (i > 0) run += Vector2.Distance(line[i - 1], line[i]);
            t[i] = total > 1e-5f ? run / total : (line.Count > 1 ? (float)i / (line.Count - 1) : 0f);
        }
        return t;
    }

    /// <summary>
    /// Quote di un angolo tra il ramo A e il ramo B: all'estremo verso A la quota della strada A alla stessa
    /// distanza dal nodo (dove riparte il marciapiede dritto di A), all'estremo verso B quella di B, nel mezzo
    /// si passa dall'una all'altra. Così l'angolo e i marciapiedi dritti si incontrano senza gradini anche
    /// quando le strade salgono o scendono dal nodo con pendenze diverse.
    /// </summary>
    private sealed class CornerHeights
    {
        private readonly Vector2 centre;
        private readonly PathState stateA, stateB;
        private readonly Arm a, b;

        public CornerHeights(Vector2 centre, PathState stateA, Arm a, PathState stateB, Arm b)
        {
            this.centre = centre;
            this.stateA = stateA;
            this.stateB = stateB;
            this.a = a;
            this.b = b;
        }

        /// <param name="t">0 = estremo del ramo A, 1 = estremo del ramo B.</param>
        public float At(Vector2 world, float t)
        {
            Vector2 rel = world - centre;
            float hA = JunctionHeightField.HeightAlong(stateA.path.points, a.atStart,
                Mathf.Clamp(Vector2.Dot(rel, a.direction), 0f, a.length));
            float hB = JunctionHeightField.HeightAlong(stateB.path.points, b.atStart,
                Mathf.Clamp(Vector2.Dot(rel, b.direction), 0f, b.length));
            return Mathf.Lerp(hA, hB, Mathf.SmoothStep(0f, 1f, t));
        }
    }

    private static void AddWall(RoadDetailResult result, object key, RoadCrossSection section,
        Vector2 a, Vector2 b, float y, Vector2 outward)
    {
        AddWallQuad(result, key, a, b, y, y, Lift(section), outward);
    }

    private static void AddWallQuad(RoadDetailResult result, object key, Vector2 a, Vector2 b,
        float ya, float yb, float lift, Vector2 outward)
    {
        if ((a - b).sqrMagnitude < 1e-6f) return;
        RoadDetailMesh wall = Get(result, RoadDetailKind.Curb, key);
        Vector3 a0 = World(a, ya - WallDepth), b0 = World(b, yb - WallDepth);
        Vector3 a1 = World(a, ya + lift), b1 = World(b, yb + lift);
        AddQuad(wall, a0, b0, b1, a1, new Vector3(outward.x, 0f, outward.y), false);
    }

    // ── Segnaletica ──────────────────────────────────────────────────────────

    private static void BuildMarkings(RoadDetailResult result, PathState state, Dictionary<int, float> nodeHalfWidth)
    {
        RoadCrossSection section = state.path.section;
        float half = section.roadWidth * 0.5f;
        float[] startOf = new float[2];
        for (int end = 0; end < 2; end++)
        {
            float trim = state.curbTrim[end];
            if (state.nodeDegree[end] >= 3)
            {
                float crosswalkStart = Mathf.Max(trim, 0.5f) + 0.5f;
                float laneStart = crosswalkStart;
                if (section.crosswalks)
                {
                    AddCrosswalk(result, state, end, crosswalkStart, section);
                    laneStart += section.crosswalkWidth + 0.6f;
                }
                if (section.laneMarkings) AddStopLine(result, state, end, laneStart, section);
                AddApproach(result, state, end, laneStart + 0.2f, section);
                startOf[end] = laneStart + 0.5f;
            }
            else
            {
                startOf[end] = trim;
            }
        }
        AddLaneSpan(result, state, startOf, nodeHalfWidth);
        if (!section.laneMarkings) return;
        float from = startOf[0], to = state.length - startOf[1];
        if (to - from < 1f) return;

        float travel = half - section.parkingLaneWidth - section.bikeLaneWidth;
        if (travel <= 0.5f) return;
        RoadDetailMesh white = Get(result, RoadDetailKind.Marking, state.path.key);
        RoadDetailMesh centre = Get(result, RoadDetailKind.CenterLine, state.path.key);
        IReadOnlyList<Vector3> points = state.path.points;

        // Bordo delle corsie di marcia e separazione sosta/ciclabile.
        if (section.parkingLaneWidth > 0f || section.bikeLaneWidth > 0f)
        {
            AddLine(white, points, travel, from, to, 0f, 0f);
            AddLine(white, points, -travel, from, to, 0f, 0f);
        }
        if (section.parkingLaneWidth > 0f && section.bikeLaneWidth > 0f)
        {
            float edge = half - section.parkingLaneWidth;
            AddLine(white, points, edge, from, to, 0f, 0f);
            AddLine(white, points, -edge, from, to, 0f, 0f);
        }

        int lanes = Mathf.Max(1, section.lanesPerDirection);
        if (section.oneWay)
        {
            float lane = travel * 2f / lanes;
            for (int i = 1; i < lanes; i++) AddLine(white, points, -travel + lane * i, from, to, 3f, 9f);
            return;
        }

        float median = section.medianWidth;
        float inner = Mathf.Max(0f, median * 0.5f);
        if (median > 0.3f)
        {
            AddLine(centre, points, inner, from, to, 0f, 0f);
            AddLine(centre, points, -inner, from, to, 0f, 0f);
        }
        else if (lanes >= 2)
        {
            AddLine(centre, points, 0.12f, from, to, 0f, 0f);
            AddLine(centre, points, -0.12f, from, to, 0f, 0f);
        }
        else
        {
            AddLine(centre, points, 0f, from, to, 3f, 6f);
        }

        float laneWidth = (travel - inner) / lanes;
        for (int i = 1; i < lanes; i++)
        {
            AddLine(white, points, inner + laneWidth * i, from, to, 3f, 9f);
            AddLine(white, points, -(inner + laneWidth * i), from, to, 3f, 9f);
        }
    }

    private static void AddLaneSpan(RoadDetailResult result, PathState state, float[] startOf, Dictionary<int, float> nodeHalfWidth)
    {
        float[] clear = { startOf[0], startOf[1] };
        int[] nodeIds = { state.path.startNodeId, state.path.endNodeId };
        for (int end = 0; end < 2; end++)
        {
            // Senza marciapiedi il raccordo è nullo: si resta comunque fuori dal nodo.
            if (state.nodeDegree[end] >= 3 && nodeHalfWidth.TryGetValue(nodeIds[end], out float half))
                clear[end] = Mathf.Max(clear[end], half + 1f);
        }
        float from = clear[0], to = state.length - clear[1];
        if (to - from < 1f) return;
        result.laneSpans.Add(new RoadLaneSpan
        {
            segmentId = state.path.segmentId,
            startNodeId = state.path.startNodeId,
            endNodeId = state.path.endNodeId,
            startDegree = state.nodeDegree[0],
            endDegree = state.nodeDegree[1],
            key = state.path.key,
            level = state.path.level,
            section = state.path.section,
            points = state.path.points,
            length = state.length,
            from = from,
            to = to
        });
    }

    /// <summary>Punto e direzione (orizzontale) alla distanza data lungo la polilinea (pubblico per i planner).</summary>
    public static void SampleAt(IReadOnlyList<Vector3> points, float distance, out Vector3 point, out Vector2 direction)
    {
        PointAt(points, distance, out point, out direction);
    }

    private static void AddCrosswalk(RoadDetailResult result, PathState state, int end, float start, RoadCrossSection section)
    {
        float half = section.roadWidth * 0.5f - 0.4f;
        if (half <= 0.5f) return;
        RoadDetailMesh mesh = Get(result, RoadDetailKind.Marking, state.path.key);
        float from = end == 0 ? start : state.length - start - section.crosswalkWidth;
        float to = from + section.crosswalkWidth;
        if (from < 0f || to > state.length) return;
        // Barre parallele al traffico, larghe 0,6 m ogni 1,2 m, centrate sull'asse.
        int bars = Mathf.Max(1, Mathf.FloorToInt(half * 2f / 1.2f));
        float span = (bars - 1) * 1.2f;
        for (int i = 0; i < bars; i++)
        {
            float lateral = -span * 0.5f + i * 1.2f;
            AddBar(mesh, state.path.points, lateral, 0.6f, from, to);
        }
        result.crosswalks++;
    }

    private static void AddApproach(RoadDetailResult result, PathState state, int end, float distance, RoadCrossSection section)
    {
        float at = Mathf.Clamp(end == 0 ? distance : state.length - distance, 0f, state.length);
        PointAt(state.path.points, at, out Vector3 point, out Vector2 direction);
        Vector2 away = end == 0 ? direction : -direction;
        // Chi arriva all'incrocio procede in -away e tiene la destra: Right(-away) = Left(away).
        Vector2 incomingSide = Left(away);
        float half = section.roadWidth * 0.5f;
        float y = point.y + Lift(section);
        result.approaches.Add(new RoadJunctionApproach
        {
            nodeId = end == 0 ? state.path.startNodeId : state.path.endNodeId,
            nodeDegree = state.nodeDegree[end],
            segmentId = state.path.segmentId,
            key = state.path.key,
            level = state.path.level,
            awayFromNode = new Vector3(away.x, 0f, away.y),
            stopPoint = point,
            distanceFromNode = distance,
            roadHalfWidth = half,
            sidewalkWidth = section.sidewalkWidth,
            hasCrosswalk = section.crosswalks,
            hasIncomingTraffic = !section.oneWay || end == 1,
            incomingCurb = World(Flat(point) + incomingSide * half, y),
            outgoingCurb = World(Flat(point) - incomingSide * half, y)
        });
    }

    /// <summary>Punto e direzione (orizzontale) alla distanza <paramref name="distance"/> lungo la polilinea.</summary>
    private static void PointAt(IReadOnlyList<Vector3> points, float distance, out Vector3 point, out Vector2 direction)
    {
        float travelled = 0f;
        for (int i = 0; i < points.Count - 1; i++)
        {
            float length = FlatLength(points[i + 1] - points[i]);
            if (length < 1e-5f) continue;
            if (travelled + length >= distance || i == points.Count - 2)
            {
                direction = Flat(points[i + 1] - points[i]) / length;
                point = Vector3.Lerp(points[i], points[i + 1], Mathf.Clamp01((distance - travelled) / length));
                return;
            }
            travelled += length;
        }
        point = points[0];
        direction = Vector2.up;
    }

    /// <summary>Linea di stop sulle corsie che arrivano all'incrocio (circolazione a destra).</summary>
    private static void AddStopLine(RoadDetailResult result, PathState state, int end, float distance, RoadCrossSection section)
    {
        float travel = section.roadWidth * 0.5f - section.parkingLaneWidth - section.bikeLaneWidth;
        if (travel <= 0.5f) return;
        float inner = section.oneWay ? -travel : Mathf.Max(0f, section.medianWidth * 0.5f);
        if (section.oneWay && end == 0) return;
        float at = end == 0 ? distance : state.length - distance - 0.4f;
        if (at < 0f || at + 0.4f > state.length) return;
        // Verso il nodo finale si arriva sulla destra (laterale negativo), verso il nodo iniziale sulla sinistra.
        float a = end == 1 ? -travel : inner, b = end == 1 ? -inner : travel;
        if (section.oneWay) { a = -travel; b = travel; }
        AddBar(Get(result, RoadDetailKind.Marking, state.path.key), state.path.points, (a + b) * 0.5f, b - a, at, at + 0.4f);
    }

    // ── Primitive lungo una polilinea ────────────────────────────────────────

    /// <summary>Linea larga <see cref="LineWidth"/> a distanza laterale fissa; dash = 0 per linea continua.</summary>
    private static void AddLine(RoadDetailMesh mesh, IReadOnlyList<Vector3> points, float lateral,
        float from, float to, float dash, float gap)
    {
        if (dash <= 0f)
        {
            AddBar(mesh, points, lateral, LineWidth, from, to);
            return;
        }
        float period = dash + gap;
        float first = Mathf.Ceil(from / period) * period;
        for (float s = first; s < to; s += period)
            AddBar(mesh, points, lateral, LineWidth, Mathf.Max(from, s), Mathf.Min(to, s + dash));
    }

    /// <summary>Striscia sul piano stradale tra le distanze <paramref name="from"/> e <paramref name="to"/>.</summary>
    private static void AddBar(RoadDetailMesh mesh, IReadOnlyList<Vector3> points, float lateral, float width,
        float from, float to)
    {
        if (to - from < 0.05f) return;
        float halfWidth = width * 0.5f;
        float travelled = 0f;
        for (int i = 0; i < points.Count - 1; i++)
        {
            Vector3 a = points[i], b = points[i + 1];
            float length = FlatLength(b - a);
            if (length < 1e-4f) continue;
            float s0 = Mathf.Max(from, travelled), s1 = Mathf.Min(to, travelled + length);
            if (s1 > s0)
            {
                Vector2 dir = Flat(b - a) / length;
                Vector2 left = Left(dir);
                Vector3 p0 = Vector3.Lerp(a, b, (s0 - travelled) / length);
                Vector3 p1 = Vector3.Lerp(a, b, (s1 - travelled) / length);
                Vector3 l0 = Offset(p0, left * (lateral + halfWidth)), r0 = Offset(p0, left * (lateral - halfWidth));
                Vector3 l1 = Offset(p1, left * (lateral + halfWidth)), r1 = Offset(p1, left * (lateral - halfWidth));
                AddQuad(mesh, l0, l1, r1, r0, Vector3.up, false, MarkingLift);
            }
            travelled += length;
            if (travelled >= to) break;
        }
    }

    // ── Mesh ─────────────────────────────────────────────────────────────────

    private static RoadDetailMesh Get(RoadDetailResult result, RoadDetailKind kind, object key)
    {
        RoadDetailMesh mesh = result.Find(kind, key);
        if (mesh != null) return mesh;
        mesh = new RoadDetailMesh { kind = kind, key = key };
        result.meshes.Add(mesh);
        return mesh;
    }

    /// <summary>Quadrilatero a-b-c-d con la faccia rivolta verso <paramref name="facing"/>.</summary>
    private static void AddQuad(RoadDetailMesh mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing,
        bool worldUv, float lift = 0f)
    {
        Vector3 up = Vector3.up * lift;
        AddTriangle(mesh, a + up, b + up, c + up, facing, worldUv);
        AddTriangle(mesh, a + up, c + up, d + up, facing, worldUv);
    }

    private static void AddTriangle(RoadDetailMesh mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 facing, bool worldUv)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        if (normal.sqrMagnitude < 1e-10f) return;
        if (Vector3.Dot(normal, facing) < 0f) (b, c) = (c, b);
        int index = mesh.vertices.Count;
        mesh.vertices.Add(a);
        mesh.vertices.Add(b);
        mesh.vertices.Add(c);
        mesh.uvs.Add(Uv(a, facing, worldUv));
        mesh.uvs.Add(Uv(b, facing, worldUv));
        mesh.uvs.Add(Uv(c, facing, worldUv));
        mesh.triangles.Add(index);
        mesh.triangles.Add(index + 1);
        mesh.triangles.Add(index + 2);
    }

    /// <summary>UV planari in metri: piano XZ per le superfici, piano verticale per le pareti.</summary>
    private static Vector2 Uv(Vector3 p, Vector3 facing, bool worldUv)
    {
        if (Mathf.Abs(facing.y) > 0.5f) return new Vector2(p.x, p.z) * 0.5f;
        return Mathf.Abs(facing.x) > Mathf.Abs(facing.z) ? new Vector2(p.z, p.y) : new Vector2(p.x, p.y);
    }

    // ── Geometria 2D ─────────────────────────────────────────────────────────

    private static float Lift(RoadCrossSection section) => Mathf.Max(MinSidewalkLift, section.curbHeight);

    private static Vector2 Flat(Vector3 v) => new Vector2(v.x, v.z);
    private static Vector3 World(Vector2 p, float y) => new Vector3(p.x, y, p.y);
    private static Vector3 Offset(Vector3 p, Vector2 o) => new Vector3(p.x + o.x, p.y, p.z + o.y);
    private static Vector2 Left(Vector2 d) => new Vector2(-d.y, d.x);
    private static Vector2 Right(Vector2 d) => new Vector2(d.y, -d.x);
    private static float FlatLength(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

    private static Vector2 Rotate(Vector2 v, float degrees)
    {
        float r = degrees * Mathf.Deg2Rad, cs = Mathf.Cos(r), sn = Mathf.Sin(r);
        return new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs);
    }

    private static Vector2 Outward(Vector2 a, Vector2 b, Vector2 inside)
    {
        Vector2 n = Left((b - a).normalized);
        return Vector2.Dot(n, inside - (a + b) * 0.5f) > 0f ? -n : n;
    }

    private static Vector2 Mid(List<Vector2> line)
    {
        Vector2 sum = Vector2.zero;
        for (int i = 0; i < line.Count; i++) sum += line[i];
        return line.Count > 0 ? sum / line.Count : sum;
    }

    /// <summary>Punto X (relativo al centro) con dot(X, n1) = d1 e dot(X, n2) = d2.</summary>
    private static bool Solve(Vector2 n1, Vector2 n2, float d1, float d2, out Vector2 x)
    {
        float det = n1.x * n2.y - n1.y * n2.x;
        x = default;
        if (Mathf.Abs(det) < 1e-4f) return false;
        x = new Vector2((d1 * n2.y - n1.y * d2) / det, (n1.x * d2 - d1 * n2.x) / det);
        return true;
    }

    /// <summary>Normale sinistra con giunto a mitra nel vertice i (lunghezza 1/cos dell'angolo, limitata).</summary>
    private static Vector2 LeftMiter(IReadOnlyList<Vector3> points, int i)
    {
        Vector2 next = i < points.Count - 1 ? Flat(points[i + 1] - points[i]) : Flat(points[i] - points[i - 1]);
        Vector2 prev = i > 0 ? Flat(points[i] - points[i - 1]) : next;
        Vector2 nNext = Left(next.normalized), nPrev = Left(prev.normalized);
        Vector2 miter = nPrev + nNext;
        if (miter.sqrMagnitude < 1e-6f) return nNext;
        miter.Normalize();
        float cos = Vector2.Dot(miter, nNext);
        return cos < 0.25f ? nNext : miter / cos;
    }

    private static float Length(IReadOnlyList<Vector3> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++) length += FlatLength(points[i] - points[i - 1]);
        return length;
    }

    private static List<Vector3> Trim(IReadOnlyList<Vector3> points, float fromStart, float fromEnd)
    {
        var result = new List<Vector3>();
        float total = Length(points);
        float a = Mathf.Max(0f, fromStart), b = total - Mathf.Max(0f, fromEnd);
        if (b - a < 0.05f) return result;
        float travelled = 0f;
        for (int i = 0; i < points.Count - 1; i++)
        {
            float length = FlatLength(points[i + 1] - points[i]);
            float s0 = travelled, s1 = travelled + length;
            if (length > 1e-5f)
            {
                if (result.Count == 0 && a >= s0 && a <= s1)
                    result.Add(Vector3.Lerp(points[i], points[i + 1], (a - s0) / length));
                if (result.Count > 0 && b > s1 && s1 > a)
                    result.Add(points[i + 1]);
                if (b >= s0 && b <= s1)
                {
                    result.Add(Vector3.Lerp(points[i], points[i + 1], (b - s0) / length));
                    break;
                }
            }
            travelled = s1;
        }
        return result;
    }
}
}
