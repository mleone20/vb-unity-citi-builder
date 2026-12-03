using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Generation
{
public enum CityRoadGrowthLevel
{
    Highway,
    Major,
    Local
}

/// <summary>Parametri della rete a crescita (indipendenti da qualunque config).</summary>
[Serializable]
public class CityRoadGrowthSettings
{
    public Vector3 center = Vector3.zero;
    [Min(10f)] public float radius = 1500f;
    public int seed = 42;
    [Tooltip("Direzione della prima autostrada (gradi, 0 = +Z).")]
    public float rotationDegrees = 0f;
    [Range(0, 4)] public int highwayCount = 2;

    [Tooltip("Distanza tra due diramazioni di strade principali lungo autostrade e strade principali.")]
    [Min(20f)] public float majorBranchInterval = 450f;
    [Tooltip("Lato tipico dell'isolato (lunghezza di un tratto di strada locale o principale).")]
    [Min(10f)] public float blockLength = 100f;
    [Range(0.3f, 2f)] public float centerBlockScale = 0.75f;
    [Range(0.5f, 3f)] public float edgeBlockScale = 1.6f;
    [Tooltip("Probabilità che una strada locale prosegua dopo un incrocio.")]
    [Range(0f, 1f)] public float localContinuity = 0.92f;
    [Tooltip("Un estremo entro questa distanza da un nodo o una strada esistente si aggancia.")]
    [Min(0.5f)] public float snapRadius = 20f;

    [Range(1f, 45f)] public float maxLocalGradeDegrees = 10f;
    [Range(1f, 45f)] public float maxMainGradeDegrees = 7f;

    public CityRoadGrowthTuning tuning = new CityRoadGrowthTuning();
}

/// <summary>Regolazioni fini della crescita.</summary>
[Serializable]
public class CityRoadGrowthTuning
{
    [Min(10f)] public float highwaySegmentLength = 120f;
    [Tooltip("Deviazione massima per tratto delle autostrade verso le zone più dense.")]
    [Range(0f, 45f)] public float highwayMaxTurnDegrees = 10f;
    [Range(0f, 1f)] public float majorBranchProbability = 0.8f;
    [Range(0f, 30f)] public float majorMaxTurnDegrees = 6f;
    [Range(0f, 1f)] public float localBranchProbability = 0.85f;
    [Tooltip("Densità minima (0–1) sotto cui le strade locali smettono di crescere.")]
    [Range(0f, 1f)] public float minLocalDensity = 0.08f;
    [Range(0f, 15f)] public float localAngleJitterDegrees = 2f;
    [Range(10f, 80f)] public float minIntersectionAngleDegrees = 30f;
    [Tooltip("Distanza minima tra due strade quasi parallele, in frazione del lato dell'isolato. Evita isolati sottili.")]
    [Range(0f, 0.9f)] public float minParallelSpacing = 0.45f;
    [Tooltip("Rimuove strade locali e principali senza uscita (le autostrade restano).")]
    public bool removeDeadEnds = true;
    [Tooltip("Limite di tratti: abbassalo nell'anteprima dal vivo per vedere la città crescere.")]
    [Min(10)] public int maxSegments = 6000;
}

/// <summary>Rete prodotta dalla crescita: nodi nel piano XZ e tratti con livello.</summary>
public sealed class CityRoadGrowthResult
{
    public struct Edge
    {
        public int a;
        public int b;
        public CityRoadGrowthLevel level;
    }

    public readonly List<Vector3> nodes = new List<Vector3>();
    public readonly List<Edge> edges = new List<Edge>();
    public int droppedSteep;
    public int droppedWater;
    public int steepMain;
    public float steepestMain;
    public int prunedDeadEnds;
    public bool reachedSegmentLimit;

    public int Count(CityRoadGrowthLevel level)
    {
        int count = 0;
        for (int i = 0; i < edges.Count; i++) if (edges[i].level == level) count++;
        return count;
    }
}

/// <summary>
/// Rete stradale che cresce da un centro (Parish &amp; Müller semplificato).
/// Una coda di proposte di tratti viene consumata in ordine di "tempo":
/// <list type="bullet">
/// <item>obiettivi globali: le autostrade deviano verso le zone più dense, le
/// strade principali si diramano a intervalli regolari, le locali a ogni isolato;
/// la densità scala la dimensione degli isolati e ferma la crescita in periferia;</item>
/// <item>vincoli locali: un tratto che incrocia una strada si ferma all'incrocio,
/// un estremo vicino a un nodo o a una strada si aggancia, angoli troppo acuti
/// vengono scartati;</item>
/// <item>terreno: sui pendii i tratti ruotano verso le curve di livello, quelli
/// impossibili si fermano; sull'acqua passano solo le autostrade.</item>
/// </list>
/// Il risultato è deterministico per seme e non dipende dall'editor.
/// </summary>
public static class CityRoadGrowth
{
    private static readonly float[] TerrainTurns = { 15f, -15f, 30f, -30f, 45f, -45f, 60f, -60f };

    private struct Proposal
    {
        public int from;
        public Vector2 direction;
        public float length;
        public CityRoadGrowthLevel level;
        public float time;
        public float sinceBranch;
        public long order;
    }

    public static CityRoadGrowthResult Generate(
        CityRoadGrowthSettings settings,
        IList<CityDensityCenter> densityCenters = null,
        ICityTerrainSampler terrain = null,
        CityData waterData = null)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));
        if (settings.tuning == null) settings.tuning = new CityRoadGrowthTuning();
        var state = new State(settings, densityCenters, terrain, waterData);
        state.Run();
        return state.result;
    }

    /// <summary>Densità 0–1 (1 = centro) nel punto, dai centri di densità o dal solo raggio.</summary>
    public static float Density(CityRoadGrowthSettings settings, IList<CityDensityCenter> centers, Vector3 point)
    {
        float equivalent;
        if (centers != null && centers.Count > 0)
        {
            equivalent = 1f;
            for (int i = 0; i < centers.Count; i++) equivalent = Mathf.Min(equivalent, centers[i].Evaluate(point));
        }
        else
        {
            float dx = point.x - settings.center.x;
            float dz = point.z - settings.center.z;
            equivalent = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dz * dz) / Mathf.Max(1f, settings.radius));
        }
        return 1f - equivalent;
    }

    private sealed class State
    {
        private readonly CityRoadGrowthSettings s;
        private readonly IList<CityDensityCenter> centers;
        private readonly ICityTerrainSampler terrain;
        private readonly CityData waterData;
        private readonly System.Random random;
        public readonly CityRoadGrowthResult result = new CityRoadGrowthResult();

        private readonly List<Vector2> points = new List<Vector2>();
        private readonly List<List<int>> incident = new List<List<int>>();
        private readonly Dictionary<long, List<int>> edgeCells = new Dictionary<long, List<int>>();
        private readonly Dictionary<long, List<int>> nodeCells = new Dictionary<long, List<int>>();
        private readonly List<Proposal> heap = new List<Proposal>();
        private readonly float cellSize;
        private readonly Vector2 center;
        private long sequence;

        public State(CityRoadGrowthSettings settings, IList<CityDensityCenter> centers, ICityTerrainSampler terrain, CityData waterData)
        {
            s = settings;
            this.centers = centers;
            this.terrain = terrain;
            this.waterData = waterData;
            random = new System.Random(settings.seed);
            center = new Vector2(settings.center.x, settings.center.z);
            cellSize = Mathf.Max(20f, Mathf.Max(settings.tuning.highwaySegmentLength, settings.blockLength * settings.edgeBlockScale));
        }

        public void Run()
        {
            int origin = AddNode(center);
            int arms = Mathf.Clamp(s.highwayCount, 0, 4) * 2;
            if (arms == 0)
            {
                // Senza autostrade la città nasce da un incrocio di strade principali.
                for (int i = 0; i < 4; i++)
                    Push(origin, Direction(s.rotationDegrees + i * 90f), BlockLength(center), CityRoadGrowthLevel.Major, 0f, 0f);
            }
            else
            {
                for (int i = 0; i < arms; i++)
                    Push(origin, Direction(s.rotationDegrees + i * 360f / arms), s.tuning.highwaySegmentLength,
                        CityRoadGrowthLevel.Highway, 0f, 0f);
            }

            int guard = Mathf.Max(100, s.tuning.maxSegments * 12);
            while (heap.Count > 0 && guard-- > 0)
            {
                if (result.edges.Count >= s.tuning.maxSegments)
                {
                    result.reachedSegmentLimit = true;
                    break;
                }
                Process(Pop());
            }

            if (s.tuning.removeDeadEnds) PruneDeadEnds();
            Compact();
        }

        // ── Proposta ─────────────────────────────────────────────────────────

        private void Process(Proposal p)
        {
            Vector2 origin = points[p.from];
            Vector2 direction = p.direction;
            float length = p.length;
            bool main = p.level != CityRoadGrowthLevel.Local;

            if (p.level != CityRoadGrowthLevel.Local) direction = SteerTowardDensity(origin, direction, length, p.level);
            if (!ApplyTerrain(origin, ref direction, length, p.level)) return;

            Vector2 end = origin + direction * length;
            bool terminal = false;
            float fromCenter = (end - center).magnitude;
            if (fromCenter > s.radius)
            {
                if (p.level != CityRoadGrowthLevel.Highway) return;
                // L'autostrada arriva fino al bordo della città.
                if (!ClipToRadius(origin, direction, out end)) return;
                terminal = true;
            }
            if (p.level == CityRoadGrowthLevel.Local && Density(end) < s.tuning.minLocalDensity) return;

            if (!Resolve(p.from, ref end, out int target, out int splitEdge, ref terminal)) return;
            // L'aggancio può spostare l'estremo: il tratto finale deve restare percorribile.
            if (!FinalTerrainOk(origin, end, p.level)) return;

            // La strada incrociata viene spezzata solo ora che il tratto è accettato.
            int to = target >= 0 ? target : splitEdge >= 0 ? SplitEdge(splitEdge, end) : AddNode(end);
            AddEdge(p.from, to, p.level);
            if (terminal) return;

            Spawn(p, to, (end - origin).normalized, (end - origin).magnitude);
        }

        private void Spawn(Proposal p, int node, Vector2 direction, float length)
        {
            Vector2 at = points[node];
            float since = p.sinceBranch + length;
            float time = p.time + 1f;
            Vector2 left = new Vector2(-direction.y, direction.x);

            switch (p.level)
            {
                case CityRoadGrowthLevel.Highway:
                    if (since >= s.majorBranchInterval)
                    {
                        since = 0f;
                        BranchMajor(node, left, time);
                        BranchMajor(node, -left, time);
                    }
                    Push(node, direction, s.tuning.highwaySegmentLength, CityRoadGrowthLevel.Highway, time, since);
                    break;

                case CityRoadGrowthLevel.Major:
                    if (since >= s.majorBranchInterval * 0.999f)
                    {
                        since = 0f;
                        BranchMajor(node, left, time);
                        BranchMajor(node, -left, time);
                    }
                    else
                    {
                        BranchLocal(node, left, time + 4f);
                        BranchLocal(node, -left, time + 4f);
                    }
                    Push(node, direction, BlockLength(at), CityRoadGrowthLevel.Major, time, since);
                    break;

                default:
                    if (Chance(s.localContinuity))
                        Push(node, Jitter(direction, s.tuning.localAngleJitterDegrees), BlockLength(at), CityRoadGrowthLevel.Local, time, 0f);
                    BranchLocal(node, left, time + 1f);
                    BranchLocal(node, -left, time + 1f);
                    break;
            }
        }

        private void BranchMajor(int node, Vector2 direction, float time)
        {
            if (!Chance(s.tuning.majorBranchProbability)) return;
            Push(node, Jitter(direction, s.tuning.majorMaxTurnDegrees), BlockLength(points[node]), CityRoadGrowthLevel.Major, time + 1f, 0f);
        }

        private void BranchLocal(int node, Vector2 direction, float time)
        {
            float density = Density(points[node]);
            if (density < s.tuning.minLocalDensity) return;
            // In periferia le diramazioni si diradano.
            float probability = s.tuning.localBranchProbability * Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(density * 2f));
            if (!Chance(probability)) return;
            Push(node, Jitter(direction, s.tuning.localAngleJitterDegrees), BlockLength(points[node]), CityRoadGrowthLevel.Local, time, 0f);
        }

        // ── Obiettivi globali ────────────────────────────────────────────────

        private Vector2 SteerTowardDensity(Vector2 origin, Vector2 direction, float length, CityRoadGrowthLevel level)
        {
            float maxTurn = level == CityRoadGrowthLevel.Highway ? s.tuning.highwayMaxTurnDegrees : s.tuning.majorMaxTurnDegrees;
            if (maxTurn <= 0.01f) return direction;
            Vector2 best = direction;
            float bestScore = float.MinValue;
            const int samples = 5;
            for (int i = 0; i < samples; i++)
            {
                float angle = Mathf.Lerp(-maxTurn, maxTurn, i / (float)(samples - 1));
                Vector2 candidate = Rotate(direction, angle);
                Vector2 end = origin + candidate * length;
                // Densità, preferenza per la linea dritta e una piccola variazione.
                float score = Density(end) - Mathf.Abs(angle) / 180f + (float)random.NextDouble() * 0.02f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
            return best;
        }

        // ── Terreno ──────────────────────────────────────────────────────────

        private bool ApplyTerrain(Vector2 origin, ref Vector2 direction, float length, CityRoadGrowthLevel level)
        {
            if (terrain == null) return true;
            bool highway = level == CityRoadGrowthLevel.Highway;
            float limit = level == CityRoadGrowthLevel.Local ? s.maxLocalGradeDegrees : s.maxMainGradeDegrees;

            float grade = Grade(origin, direction, length);
            bool water = !highway && Water(origin, direction, length);
            if (grade <= limit && !water) return true;

            // Ruota verso la curva di livello o lontano dall'acqua.
            Vector2 bestDirection = direction;
            float bestGrade = water ? float.MaxValue : grade;
            bool found = false;
            for (int i = 0; i < TerrainTurns.Length; i++)
            {
                if (level != CityRoadGrowthLevel.Local && Mathf.Abs(TerrainTurns[i]) > 45f) break;
                Vector2 candidate = Rotate(direction, TerrainTurns[i]);
                if (!highway && Water(origin, candidate, length)) continue;
                float g = Grade(origin, candidate, length);
                if (g <= limit)
                {
                    direction = candidate;
                    return true;
                }
                if (g < bestGrade)
                {
                    bestGrade = g;
                    bestDirection = candidate;
                    found = true;
                }
            }

            if (level == CityRoadGrowthLevel.Local || (water && !found))
            {
                if (water && bestGrade == float.MaxValue) result.droppedWater++;
                else result.droppedSteep++;
                return false;
            }

            // Strade principali e autostrade proseguono lungo il tracciato meno ripido.
            if (found) direction = bestDirection;
            result.steepMain++;
            result.steepestMain = Mathf.Max(result.steepestMain, found ? bestGrade : grade);
            return true;
        }

        private bool FinalTerrainOk(Vector2 origin, Vector2 end, CityRoadGrowthLevel level)
        {
            if (terrain == null || level == CityRoadGrowthLevel.Highway) return true;
            Vector2 delta = end - origin;
            float length = delta.magnitude;
            if (length < 1e-3f) return true;
            Vector2 direction = delta / length;
            if (Water(origin, direction, length))
            {
                result.droppedWater++;
                return false;
            }
            if (level == CityRoadGrowthLevel.Local && Grade(origin, direction, length) > s.maxLocalGradeDegrees)
            {
                result.droppedSteep++;
                return false;
            }
            return true;
        }

        private float Grade(Vector2 origin, Vector2 direction, float length)
        {
            Vector2 end = origin + direction * length;
            return CityTerrain.MaxGradeDegrees(terrain, new Vector3(origin.x, 0f, origin.y), new Vector3(end.x, 0f, end.y));
        }

        private bool Water(Vector2 origin, Vector2 direction, float length)
        {
            Vector2 end = origin + direction * length;
            return CityTerrain.CrossesWater(waterData, terrain, new Vector3(origin.x, 0f, origin.y), new Vector3(end.x, 0f, end.y));
        }

        // ── Vincoli locali ───────────────────────────────────────────────────

        /// <summary>
        /// Incroci, agganci e angoli minimi. <paramref name="target"/> è il nodo
        /// esistente a cui arriva il tratto, <paramref name="splitEdge"/> la strada
        /// da spezzare in <paramref name="end"/>; entrambi -1 per un nodo nuovo.
        /// Non modifica il grafo.
        /// </summary>
        private bool Resolve(int from, ref Vector2 end, out int target, out int splitEdge, ref bool terminal)
        {
            target = -1;
            splitEdge = -1;
            Vector2 origin = points[from];
            float snap = s.snapRadius;

            // 1. Incrocio con una strada esistente: il tratto si ferma lì.
            if (FirstCrossing(from, origin, end, out int crossedEdge, out Vector2 crossing))
            {
                Attach(crossedEdge, crossing, snap, out target, out splitEdge);
                end = crossing;
                terminal = true;
            }
            else
            {
                // 2. Aggancio a un nodo vicino all'estremo.
                int near = NearestNode(end, snap, from);
                if (near >= 0)
                {
                    target = near;
                    terminal = true;
                }
                else if (NearestEdge(end, snap, from, out int nearEdge, out Vector2 projected))
                {
                    // 3. Estensione fino a una strada che passa vicino.
                    Attach(nearEdge, projected, snap, out target, out splitEdge);
                    end = projected;
                    terminal = true;
                }
            }
            if (target >= 0) end = points[target];

            if (target == from) return false;
            if ((end - origin).magnitude < Mathf.Max(1f, snap * 0.5f)) return false;
            if (!AngleOk(from, end - origin)) return false;
            if (TooCloseToParallel(from, target, splitEdge, origin, end)) return false;

            if (target >= 0)
            {
                if (Connected(from, target)) return false;
                // Il tratto agganciato non deve tagliare altre strade.
                if (FirstCrossing(from, origin, end, out _, out _, target)) return false;
                return AngleOk(target, origin - end);
            }
            if (splitEdge >= 0)
            {
                CityRoadGrowthResult.Edge e = result.edges[splitEdge];
                if (FirstCrossing(from, origin, end, out _, out _, -1, splitEdge)) return false;
                // Angolo con i due mezzi della strada spezzata.
                Vector2 incoming = (origin - end).normalized;
                Vector2 along = (points[e.b] - points[e.a]).normalized;
                float cosLimit = Mathf.Cos(s.tuning.minIntersectionAngleDegrees * Mathf.Deg2Rad);
                return Mathf.Abs(Vector2.Dot(incoming, along)) <= cosLimit;
            }
            return true;
        }

        /// <summary>Una strada quasi parallela troppo vicina creerebbe un isolato sottile.</summary>
        private bool TooCloseToParallel(int from, int target, int splitEdge, Vector2 origin, Vector2 end)
        {
            if (s.tuning.minParallelSpacing <= 0f) return false;
            Vector2 delta = end - origin;
            float length = delta.magnitude;
            if (length < 1e-3f) return false;
            Vector2 dir = delta / length;
            Vector2 middle = (origin + end) * 0.5f;
            float spacing = s.tuning.minParallelSpacing * BlockLength(middle);
            float cosParallel = Mathf.Cos(25f * Mathf.Deg2Rad);
            foreach (int index in EdgesNear(origin, end, spacing))
            {
                if (index == splitEdge) continue;
                CityRoadGrowthResult.Edge e = result.edges[index];
                if (e.a == from || e.b == from || (target >= 0 && (e.a == target || e.b == target))) continue;
                Vector2 a = points[e.a], b = points[e.b];
                Vector2 ab = b - a;
                float abLength = ab.magnitude;
                if (abLength < 1e-3f || Mathf.Abs(Vector2.Dot(dir, ab / abLength)) < cosParallel) continue;
                if (DistanceToSegment(middle, a, b) < spacing) return true;
            }
            return false;
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return (p - (a + ab * t)).magnitude;
        }

        private void Attach(int edge, Vector2 point, float snap, out int node, out int split)
        {
            CityRoadGrowthResult.Edge e = result.edges[edge];
            node = -1;
            split = -1;
            if ((points[e.a] - point).magnitude <= snap) node = e.a;
            else if ((points[e.b] - point).magnitude <= snap) node = e.b;
            else split = edge;
        }

        private bool AngleOk(int node, Vector2 direction)
        {
            if (direction.sqrMagnitude < 1e-6f) return false;
            float cosLimit = Mathf.Cos(s.tuning.minIntersectionAngleDegrees * Mathf.Deg2Rad);
            Vector2 dir = direction.normalized;
            List<int> list = incident[node];
            for (int i = 0; i < list.Count; i++)
            {
                CityRoadGrowthResult.Edge e = result.edges[list[i]];
                int other = e.a == node ? e.b : e.a;
                Vector2 existing = (points[other] - points[node]).normalized;
                if (Vector2.Dot(dir, existing) > cosLimit) return false;
            }
            return true;
        }

        private bool FirstCrossing(int from, Vector2 a, Vector2 b, out int edge, out Vector2 point, int ignoreNode = -1, int ignoreEdge = -1)
        {
            edge = -1;
            point = default;
            float bestT = float.MaxValue;
            foreach (int index in EdgesNear(a, b, 0f))
            {
                CityRoadGrowthResult.Edge e = result.edges[index];
                if (e.a == from || e.b == from || e.a == ignoreNode || e.b == ignoreNode) continue;
                if (index == ignoreEdge) continue;
                if (!SegmentIntersection(a, b, points[e.a], points[e.b], out float t, out float u)) continue;
                if (t <= 1e-4f || t >= 1f + 1e-4f || u < -1e-4f || u > 1f + 1e-4f) continue;
                if (t < bestT)
                {
                    bestT = t;
                    edge = index;
                }
            }
            if (edge < 0) return false;
            point = a + (b - a) * bestT;
            return true;
        }

        private bool NearestEdge(Vector2 p, float radius, int from, out int edge, out Vector2 projected)
        {
            edge = -1;
            projected = default;
            float best = radius;
            foreach (int index in EdgesNear(p, p, radius))
            {
                CityRoadGrowthResult.Edge e = result.edges[index];
                if (e.a == from || e.b == from) continue;
                Vector2 a = points[e.a], b = points[e.b];
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                Vector2 q = a + ab * t;
                float d = (p - q).magnitude;
                if (d < best)
                {
                    best = d;
                    edge = index;
                    projected = q;
                }
            }
            return edge >= 0;
        }

        private int NearestNode(Vector2 p, float radius, int exclude)
        {
            int best = -1;
            float bestDistance = radius;
            int cx = Cell(p.x), cz = Cell(p.y);
            int reach = Mathf.CeilToInt(radius / cellSize);
            for (int x = cx - reach; x <= cx + reach; x++)
            for (int z = cz - reach; z <= cz + reach; z++)
            {
                if (!nodeCells.TryGetValue(Key(x, z), out List<int> list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    int node = list[i];
                    if (node == exclude) continue;
                    float d = (points[node] - p).magnitude;
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = node;
                    }
                }
            }
            return best;
        }

        private bool Connected(int a, int b)
        {
            List<int> list = incident[a];
            for (int i = 0; i < list.Count; i++)
            {
                CityRoadGrowthResult.Edge e = result.edges[list[i]];
                if (e.a == b || e.b == b) return true;
            }
            return false;
        }

        // ── Grafo e indice spaziale ──────────────────────────────────────────

        private int AddNode(Vector2 p)
        {
            int index = points.Count;
            points.Add(p);
            incident.Add(new List<int>());
            long key = Key(Cell(p.x), Cell(p.y));
            if (!nodeCells.TryGetValue(key, out List<int> list)) nodeCells[key] = list = new List<int>();
            list.Add(index);
            return index;
        }

        private int AddEdge(int a, int b, CityRoadGrowthLevel level)
        {
            int index = result.edges.Count;
            result.edges.Add(new CityRoadGrowthResult.Edge { a = a, b = b, level = level });
            incident[a].Add(index);
            incident[b].Add(index);
            IndexEdge(index);
            return index;
        }

        private int SplitEdge(int edge, Vector2 point)
        {
            CityRoadGrowthResult.Edge e = result.edges[edge];
            int middle = AddNode(point);
            incident[e.b].Remove(edge);
            result.edges[edge] = new CityRoadGrowthResult.Edge { a = e.a, b = middle, level = e.level };
            incident[middle].Add(edge);
            AddEdge(middle, e.b, e.level);
            return middle;
        }

        private void IndexEdge(int index)
        {
            CityRoadGrowthResult.Edge e = result.edges[index];
            Vector2 a = points[e.a], b = points[e.b];
            int x0 = Cell(Mathf.Min(a.x, b.x)), x1 = Cell(Mathf.Max(a.x, b.x));
            int z0 = Cell(Mathf.Min(a.y, b.y)), z1 = Cell(Mathf.Max(a.y, b.y));
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                long key = Key(x, z);
                if (!edgeCells.TryGetValue(key, out List<int> list)) edgeCells[key] = list = new List<int>();
                list.Add(index);
            }
        }

        private readonly HashSet<int> nearScratch = new HashSet<int>();
        private readonly List<int> nearList = new List<int>();

        private List<int> EdgesNear(Vector2 a, Vector2 b, float margin)
        {
            nearScratch.Clear();
            nearList.Clear();
            int x0 = Cell(Mathf.Min(a.x, b.x) - margin), x1 = Cell(Mathf.Max(a.x, b.x) + margin);
            int z0 = Cell(Mathf.Min(a.y, b.y) - margin), z1 = Cell(Mathf.Max(a.y, b.y) + margin);
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                if (!edgeCells.TryGetValue(Key(x, z), out List<int> list)) continue;
                for (int i = 0; i < list.Count; i++)
                    if (nearScratch.Add(list[i])) nearList.Add(list[i]);
            }
            // Ordine stabile: il risultato non dipende dall'iterazione delle celle.
            nearList.Sort();
            return nearList;
        }

        private int Cell(float v) => Mathf.FloorToInt(v / cellSize);
        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        // ── Pulizia finale ───────────────────────────────────────────────────

        private void PruneDeadEnds()
        {
            var removed = new bool[result.edges.Count];
            var degree = new int[points.Count];
            for (int i = 0; i < result.edges.Count; i++)
            {
                degree[result.edges[i].a]++;
                degree[result.edges[i].b]++;
            }

            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < result.edges.Count; i++)
                {
                    if (removed[i] || result.edges[i].level == CityRoadGrowthLevel.Highway) continue;
                    CityRoadGrowthResult.Edge e = result.edges[i];
                    if (degree[e.a] > 1 && degree[e.b] > 1) continue;
                    removed[i] = true;
                    degree[e.a]--;
                    degree[e.b]--;
                    result.prunedDeadEnds++;
                    changed = true;
                }
            }

            var kept = new List<CityRoadGrowthResult.Edge>(result.edges.Count);
            for (int i = 0; i < result.edges.Count; i++) if (!removed[i]) kept.Add(result.edges[i]);
            result.edges.Clear();
            result.edges.AddRange(kept);
        }

        /// <summary>Scrive i nodi usati nel risultato, rinumerando i lati.</summary>
        private void Compact()
        {
            var remap = new int[points.Count];
            for (int i = 0; i < remap.Length; i++) remap[i] = -1;
            for (int i = 0; i < result.edges.Count; i++)
            {
                CityRoadGrowthResult.Edge e = result.edges[i];
                e.a = Map(e.a, remap);
                e.b = Map(e.b, remap);
                result.edges[i] = e;
            }
        }

        private int Map(int node, int[] remap)
        {
            if (remap[node] < 0)
            {
                remap[node] = result.nodes.Count;
                Vector2 p = points[node];
                result.nodes.Add(new Vector3(p.x, s.center.y, p.y));
            }
            return remap[node];
        }

        // ── Coda di priorità (heap binario, stabile) ─────────────────────────

        private void Push(int from, Vector2 direction, float length, CityRoadGrowthLevel level, float time, float sinceBranch)
        {
            heap.Add(new Proposal
            {
                from = from,
                direction = direction.normalized,
                length = length,
                level = level,
                time = time,
                sinceBranch = sinceBranch,
                order = sequence++
            });
            int i = heap.Count - 1;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (!Less(heap[i], heap[parent])) break;
                (heap[i], heap[parent]) = (heap[parent], heap[i]);
                i = parent;
            }
        }

        private Proposal Pop()
        {
            Proposal top = heap[0];
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, smallest = i;
                if (l < heap.Count && Less(heap[l], heap[smallest])) smallest = l;
                if (r < heap.Count && Less(heap[r], heap[smallest])) smallest = r;
                if (smallest == i) break;
                (heap[i], heap[smallest]) = (heap[smallest], heap[i]);
                i = smallest;
            }
            return top;
        }

        private static bool Less(Proposal a, Proposal b) => a.time < b.time || (a.time == b.time && a.order < b.order);

        // ── Utilità ──────────────────────────────────────────────────────────

        private float Density(Vector2 p) => CityRoadGrowth.Density(s, centers, new Vector3(p.x, 0f, p.y));

        private float BlockLength(Vector2 p)
        {
            float scale = Mathf.Lerp(s.edgeBlockScale, s.centerBlockScale, Mathf.SmoothStep(0f, 1f, Density(p)));
            return Mathf.Max(10f, s.blockLength * scale);
        }

        private bool Chance(float probability) => random.NextDouble() < probability;

        private Vector2 Jitter(Vector2 direction, float maxDegrees)
        {
            if (maxDegrees <= 0f) return direction;
            return Rotate(direction, ((float)random.NextDouble() * 2f - 1f) * maxDegrees);
        }

        private bool ClipToRadius(Vector2 origin, Vector2 direction, out Vector2 end)
        {
            // |origin + d*t - center| = radius, t > 0.
            Vector2 o = origin - center;
            float b = Vector2.Dot(o, direction);
            float c = o.sqrMagnitude - s.radius * s.radius;
            float disc = b * b - c;
            end = origin;
            if (disc < 0f) return false;
            float t = -b + Mathf.Sqrt(disc);
            if (t < Mathf.Max(1f, s.snapRadius)) return false;
            end = origin + direction * t;
            return true;
        }

        private static Vector2 Direction(float degrees)
        {
            float r = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(r), Mathf.Cos(r));
        }

        private static Vector2 Rotate(Vector2 v, float degrees)
        {
            float r = degrees * Mathf.Deg2Rad;
            float c = Mathf.Cos(r), sn = Mathf.Sin(r);
            return new Vector2(v.x * c - v.y * sn, v.x * sn + v.y * c);
        }

        private static bool SegmentIntersection(Vector2 p, Vector2 p2, Vector2 q, Vector2 q2, out float t, out float u)
        {
            Vector2 r = p2 - p, d = q2 - q;
            float denom = r.x * d.y - r.y * d.x;
            t = u = 0f;
            if (Mathf.Abs(denom) < 1e-8f) return false;
            Vector2 qp = q - p;
            t = (qp.x * d.y - qp.y * d.x) / denom;
            u = (qp.x * r.y - qp.y * r.x) / denom;
            return true;
        }
    }
}
}
