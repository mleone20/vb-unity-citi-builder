using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Management;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Tools
{
public enum CityCheckSeverity
{
    Error = 0,
    Warning = 1,
    Info = 2
}

/// <summary>Una voce della verifica: cosa non va, dove (oggetto, asset o punto della scena).</summary>
public sealed class CityCheckItem
{
    public CityCheckSeverity severity;
    public string area;
    public string message;
    public Object target;
    public Vector3 position;
    public bool hasPosition;
}

public sealed class CityCheckReport
{
    public readonly List<CityCheckItem> items = new List<CityCheckItem>();
    public double seconds;
    public string cityName;
    public System.DateTime when;

    public int Count(CityCheckSeverity severity)
    {
        int count = 0;
        foreach (CityCheckItem item in items) if (item.severity == severity) count++;
        return count;
    }

    internal void Add(CityCheckSeverity severity, string area, string message, Object target = null)
    {
        items.Add(new CityCheckItem { severity = severity, area = area, message = message, target = target });
    }

    internal void AddAt(CityCheckSeverity severity, string area, string message, Vector3 position, Object target = null)
    {
        items.Add(new CityCheckItem { severity = severity, area = area, message = message, target = target, position = position, hasPosition = true });
    }
}

/// <summary>
/// "Verifica città": controlla una città costruita e dice cosa sistemare prima di usarla in gioco. Strade aperte,
/// isolati senza zona o senza edifici, prefab che danno avvisi, buchi senza collider, oggetti in mezzo alla
/// carreggiata, script mancanti. Non cambia niente nella scena.
/// </summary>
public static class CityVerifier
{
    public const string AreaNetwork = "Rete";
    public const string AreaBlocks = "Isolati";
    public const string AreaPrefabs = "Prefab";
    public const string AreaColliders = "Collider";
    public const string AreaRoads = "Carreggiate";
    public const string AreaScene = "Scena";

    /// <summary>Passo della griglia di raggi per cercare i buchi senza collider (m).</summary>
    public const float ColliderProbeStep = 5f;
    /// <summary>Lato delle celle in cui si raggruppano i buchi trovati (m).</summary>
    private const float HoleCell = 30f;
    private const int MaxListed = 12;

    /// <summary>Ultima verifica di ogni città in questa sessione dell'editor (per la checklist dello Studio).</summary>
    public static readonly Dictionary<CityManager, CityCheckReport> LastReports = new Dictionary<CityManager, CityCheckReport>();

    public static CityCheckReport Run(CityManager manager)
    {
        var report = new CityCheckReport();
        double start = EditorApplication.timeSinceStartup;
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null)
        {
            report.Add(CityCheckSeverity.Error, AreaScene, "Nessuna città selezionata o senza dati.");
            return report;
        }
        report.cityName = manager.name;

        try
        {
            EditorUtility.DisplayProgressBar("Verifica città", "Rete e isolati…", 0.05f);
            CheckBuilt(manager, data, report);
            CheckNetwork(data, report);
            CheckBlocks(data, report);
            EditorUtility.DisplayProgressBar("Verifica città", "Prefab…", 0.25f);
            CheckPrefabs(manager, data, report);
            EditorUtility.DisplayProgressBar("Verifica città", "Script mancanti…", 0.45f);
            CheckMissingScripts(manager, report);
            EditorUtility.DisplayProgressBar("Verifica città", "Collider…", 0.6f);
            Physics.SyncTransforms();
            CheckColliderHoles(data, report);
            EditorUtility.DisplayProgressBar("Verifica città", "Carreggiate…", 0.85f);
            CheckCarriageways(manager, data, report);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        report.items.Sort((a, b) => a.severity != b.severity ? a.severity.CompareTo(b.severity) : string.CompareOrdinal(a.area, b.area));
        report.seconds = EditorApplication.timeSinceStartup - start;
        report.when = System.DateTime.Now;
        LastReports[manager] = report;
        return report;
    }

    // ── Costruito ────────────────────────────────────────────────────────────

    private static void CheckBuilt(CityManager manager, CityData data, CityCheckReport report)
    {
        if (data.segments.Count == 0)
        {
            report.Add(CityCheckSeverity.Error, AreaNetwork, "La città non ha strade: disegnale o generale.", manager);
            return;
        }
        bool roads = false;
        foreach (Transform child in manager.transform)
            if (child.name.StartsWith("Generated Roads") || child.name.StartsWith("Generated Road Surfaces")) roads = true;
        if (!roads) report.Add(CityCheckSeverity.Warning, AreaNetwork, "Le strade non sono costruite (manca la mesh): premi 'Costruisci città'.", manager);
        if (data.lots.Count > 0 && GameObject.Find(CityBuildingSpawner.SpawnRootName) == null)
            report.Add(CityCheckSeverity.Warning, AreaBlocks, "Ci sono lotti ma nessun edificio costruito: premi 'Costruisci città'.", manager);
        if (manager.GetStyle() == null)
            report.Add(CityCheckSeverity.Info, AreaScene, "La città non ha uno stile: zone, arredo e traffico vengono dalle impostazioni del manager.", manager);
    }

    // ── Rete ─────────────────────────────────────────────────────────────────

    private static void CheckNetwork(CityData data, CityCheckReport report)
    {
        var degree = new Dictionary<int, int>();
        foreach (CitySegment segment in data.segments)
        {
            if (segment == null) continue;
            degree[segment.nodeA_ID] = degree.TryGetValue(segment.nodeA_ID, out int a) ? a + 1 : 1;
            degree[segment.nodeB_ID] = degree.TryGetValue(segment.nodeB_ID, out int b) ? b + 1 : 1;
        }
        var dead = new List<CityNode>();
        foreach (KeyValuePair<int, int> pair in degree)
        {
            if (pair.Value != 1) continue;
            CityNode node = data.GetNode(pair.Key);
            if (node != null) dead.Add(node);
        }
        if (dead.Count == 0) return;
        report.Add(CityCheckSeverity.Warning, AreaNetwork,
            $"{dead.Count} strade finiscono nel vuoto (vicoli ciechi). Se non sono volute: chiudile, o nella rete americana attiva 'Solo celle chiuse'.");
        for (int i = 0; i < dead.Count && i < MaxListed; i++)
            report.AddAt(CityCheckSeverity.Info, AreaNetwork, $"Strada senza uscita al nodo {dead[i].id}.", dead[i].position);
    }

    // ── Isolati ──────────────────────────────────────────────────────────────

    private static void CheckBlocks(CityData data, CityCheckReport report)
    {
        var emptyZones = new HashSet<ZoneType>();
        int unzoned = 0, noLots = 0;
        Vector3 firstUnzoned = default, firstNoLots = default;
        foreach (CityBlock block in data.blocks)
        {
            if (block == null || block.vertices == null || block.vertices.Count < 3) continue;
            ZoneType zone = block.zoning;
            if (zone == null)
            {
                if (unzoned++ == 0) firstUnzoned = block.GetCenter();
                continue;
            }
            if (zone.IsOpenSpace) continue;
            if (!HasBuildings(zone)) emptyZones.Add(zone);
            else if (block.lotIDs == null || block.lotIDs.Count == 0)
            {
                if (noLots++ == 0) firstNoLots = block.GetCenter();
            }
        }
        if (unzoned > 0)
            report.AddAt(CityCheckSeverity.Warning, AreaBlocks,
                $"{unzoned} isolati senza zona: restano vuoti. Controlla le fasce delle zone dello stile.", firstUnzoned);
        foreach (ZoneType zone in emptyZones)
            report.Add(CityCheckSeverity.Error, AreaBlocks,
                $"La zona '{zone.GetDisplayName()}' non ha edifici né kit modulari: i suoi isolati restano vuoti.", zone);
        if (noLots > 0)
            report.AddAt(CityCheckSeverity.Warning, AreaBlocks,
                $"{noLots} isolati con zona ma senza lotti: restano senza edifici (isolati troppo piccoli per i lotti della zona?).", firstNoLots);
    }

    internal static bool HasBuildings(ZoneType zone)
    {
        if (zone.HasModularKits) return true;
        foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
            if (entry != null && entry.prefab != null && entry.spawnProbability > 0f) return true;
        return false;
    }

    // ── Prefab ───────────────────────────────────────────────────────────────

    private static void CheckPrefabs(CityManager manager, CityData data, CityCheckReport report)
    {
        var checkedPrefabs = new HashSet<(GameObject, CityPrefabRole, PrefabForward)>();

        void Check(IEnumerable<GameObject> prefabs, CityPrefabRole role, PrefabForward forward, string where)
        {
            if (prefabs == null) return;
            foreach (GameObject prefab in prefabs)
            {
                if (prefab == null || !checkedPrefabs.Add((prefab, role, forward))) continue;
                foreach (CityPrefabIssue issue in CityPrefabCheck.Check(prefab, role, forward))
                    if (issue.severe)
                        report.Add(CityCheckSeverity.Warning, AreaPrefabs, $"{where} · {prefab.name}: {issue.message}", prefab);
            }
        }

        StreetFurnitureSet furniture = manager.GetStreetFurnitureSet();
        if (furniture != null)
            foreach (StreetFurnitureRule rule in furniture.rules)
                if (rule != null && rule.enabled) Check(rule.prefabs, CityPrefabRole.Furniture, rule.forward, "Arredo '" + rule.name + "'");

        TrafficSet traffic = manager.GetTrafficSet();
        if (traffic != null)
            foreach (TrafficRule rule in traffic.rules)
                if (rule != null && rule.enabled) Check(rule.prefabs, CityPrefabRole.Vehicle, rule.forward, "Traffico '" + rule.name + "'");

        OpenSpaceSet open = manager.GetOpenSpaceSet();
        if (open != null)
            foreach (OpenSpaceStyle openStyle in open.styles)
            {
                if (openStyle == null || !openStyle.enabled) continue;
                Check(openStyle.centerpieces, CityPrefabRole.ParkObject, PrefabForward.PlusZ, "Parco '" + openStyle.name + "'");
                Check(openStyle.borderPrefabs, CityPrefabRole.ParkObject, PrefabForward.PlusZ, "Parco '" + openStyle.name + "'");
                foreach (OpenSpaceScatter scatter in openStyle.scatter)
                    if (scatter != null && scatter.enabled)
                        Check(scatter.prefabs, CityPrefabRole.ParkObject, scatter.forward, "Parco '" + openStyle.name + "'");
            }

        var zones = new HashSet<ZoneType>();
        foreach (CityBlock block in data.blocks) if (block?.zoning != null) zones.Add(block.zoning);
        foreach (ZoneType zone in zones)
        {
            var prefabs = new List<GameObject>();
            foreach (ZonePrefabSpawnEntry entry in zone.buildingPrefabEntries)
                if (entry != null && entry.prefab != null && entry.spawnProbability > 0f) prefabs.Add(entry.prefab);
            Check(prefabs, CityPrefabRole.Building, PrefabForward.PlusZ, "Zona '" + zone.GetDisplayName() + "'");
        }
    }

    // ── Script mancanti ──────────────────────────────────────────────────────

    private static void CheckMissingScripts(CityManager manager, CityCheckReport report)
    {
        int missing = 0;
        GameObject first = null;
        var roots = new List<Transform> { manager.transform };
        GameObject buildings = GameObject.Find(CityBuildingSpawner.SpawnRootName);
        if (buildings != null) roots.Add(buildings.transform);
        foreach (Transform root in roots)
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (count == 0) continue;
                missing += count;
                if (first == null) first = t.gameObject;
            }
        if (missing > 0)
            report.Add(CityCheckSeverity.Error, AreaScene,
                $"{missing} script mancanti negli oggetti della città: avvisi in console. Il primo è su '{first.name}'.", first);
    }

    // ── Collider ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Griglia di raggi dall'alto sull'area della rete: dove nessun raggio trova un collider, chi cammina cade nel vuoto.
    /// I buchi vengono raggruppati in celle per non elencare migliaia di punti.
    /// </summary>
    private static void CheckColliderHoles(CityData data, CityCheckReport report)
    {
        if (!TryNetworkBounds(data, out Bounds area)) return;
        float top = area.max.y + 500f;
        var holes = new Dictionary<Vector2Int, (int count, Vector3 point)>();
        int rays = 0, misses = 0;
        for (float x = area.min.x; x <= area.max.x; x += ColliderProbeStep)
        {
            for (float z = area.min.z; z <= area.max.z; z += ColliderProbeStep)
            {
                rays++;
                if (Physics.Raycast(new Vector3(x, top, z), Vector3.down, out _, 1500f, Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore)) continue;
                misses++;
                var cell = new Vector2Int(Mathf.FloorToInt(x / HoleCell), Mathf.FloorToInt(z / HoleCell));
                holes[cell] = holes.TryGetValue(cell, out var hole) ? (hole.count + 1, hole.point) : (1, new Vector3(x, area.min.y, z));
            }
        }
        if (misses == 0) return;
        report.Add(CityCheckSeverity.Error, AreaColliders,
            $"{misses} punti su {rays} senza collider sotto (zone da {HoleCell:0} m: {holes.Count}): chi cammina lì cade. " +
            "Aggiungi un suolo con collider o i collider ai prefab.");
        var sorted = new List<(int count, Vector3 point)>(holes.Values);
        sorted.Sort((a, b) => b.count.CompareTo(a.count));
        for (int i = 0; i < sorted.Count && i < MaxListed; i++)
            report.AddAt(CityCheckSeverity.Info, AreaColliders, $"Buco senza collider ({sorted[i].count} punti).", sorted[i].point);
    }

    private static bool TryNetworkBounds(CityData data, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (CityNode node in data.nodes)
        {
            if (node == null) continue;
            if (!any) { bounds = new Bounds(node.position, Vector3.zero); any = true; }
            else bounds.Encapsulate(node.position);
        }
        return any;
    }

    // ── Carreggiate ──────────────────────────────────────────────────────────

    /// <summary>
    /// Cerca collider all'altezza di un'auto (0,5–2 m) dentro le carreggiate, esclusi traffico e incroci: edifici o
    /// arredo finiti in strada, oggetti dimenticati in scena. Poi gli oggetti in scena estranei alla città con
    /// renderer sopra una carreggiata (anche senza collider).
    /// </summary>
    private static void CheckCarriageways(CityManager manager, CityData data, CityCheckReport report)
    {
        Transform traffic = manager.transform.Find(TrafficHost.OutputRootName);
        Transform furniture = manager.transform.Find(StreetFurnitureHost.OutputRootName);
        GameObject buildingsRoot = GameObject.Find(CityBuildingSpawner.SpawnRootName);
        var reported = new HashSet<GameObject>();
        var bands = new List<(Vector3 a, Vector3 b, float half)>();

        foreach (CitySegment segment in data.segments)
        {
            if (segment == null) continue;
            CityNode a = data.GetNode(segment.nodeA_ID), b = data.GetNode(segment.nodeB_ID);
            if (a == null || b == null) continue;
            float half = (segment.roadProfile != null ? segment.roadProfile.roadWidth : segment.width) * 0.5f;
            bands.Add((a.position, b.position, half));
            Vector3 direction = b.position - a.position;
            direction.y = 0f;
            float length = direction.magnitude;
            float trim = half + 2f; // incroci e attraversamenti: lì stanno pali e semafori
            float inner = length - 2f * trim;
            if (inner < 1f || half < 1f) continue;
            direction /= length;
            Vector3 center = (a.position + b.position) * 0.5f + Vector3.up * 1.25f;
            var halfExtents = new Vector3(half - 0.5f, 0.75f, inner * 0.5f);
            foreach (Collider hit in Physics.OverlapBox(center, halfExtents, Quaternion.LookRotation(direction, Vector3.up),
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                Transform t = hit.transform;
                if (traffic != null && t.IsChildOf(traffic)) continue;
                GameObject owner = OwnerOf(t, manager.transform, buildingsRoot != null ? buildingsRoot.transform : null);
                if (owner == null || !reported.Add(owner)) continue;
                bool building = buildingsRoot != null && t.IsChildOf(buildingsRoot.transform);
                bool city = t.IsChildOf(manager.transform);
                if (city && !building && (furniture == null || !t.IsChildOf(furniture)))
                    continue; // mesh stradali, suolo, parchi: fanno parte della strada o la toccano ai bordi
                string what = building ? "Edificio" : furniture != null && t.IsChildOf(furniture) ? "Arredo" : "Oggetto estraneo alla città";
                report.AddAt(building || !city ? CityCheckSeverity.Error : CityCheckSeverity.Warning, AreaRoads,
                    $"{what} '{owner.name}' in mezzo alla carreggiata: blocca le auto e chi cammina.", hit.bounds.center, owner);
            }
        }

        // Oggetti estranei senza collider: bastano i renderer.
        Scene scene = manager.gameObject.scene;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root == manager.gameObject || (buildingsRoot != null && root == buildingsRoot) || reported.Contains(root)) continue;
            if (!TryRendererBounds(root, out Bounds bounds)) continue;
            if (Mathf.Max(bounds.size.x, bounds.size.z) > 150f) continue; // suolo, terreno, cielo: grandi per natura
            Vector2 c = new Vector2(bounds.center.x, bounds.center.z);
            foreach (var band in bands)
            {
                float distance = DistanceToSegment(c, new Vector2(band.a.x, band.a.z), new Vector2(band.b.x, band.b.z));
                if (distance > band.half + Mathf.Min(bounds.extents.x, bounds.extents.z)) continue;
                float roadY = Mathf.Min(band.a.y, band.b.y);
                if (bounds.max.y < roadY + 0.3f || bounds.min.y > roadY + 4f) continue;
                report.AddAt(CityCheckSeverity.Warning, AreaScene,
                    $"'{root.name}' non fa parte della città ma sta sopra una strada: dimenticato in scena?", bounds.center, root);
                break;
            }
        }
    }

    /// <summary>L'oggetto da indicare per un collider: l'edificio, l'elemento d'arredo o la radice dell'oggetto estraneo.</summary>
    private static GameObject OwnerOf(Transform t, Transform city, Transform buildings)
    {
        Transform current = t;
        while (current.parent != null)
        {
            Transform parent = current.parent;
            // Edifici: figli di Block_N sotto la radice degli edifici. Arredo: figli dei gruppi sotto la radice dell'arredo.
            if (parent.parent != null && (parent.parent == buildings || (parent.parent.parent == city && parent.parent.name == StreetFurnitureHost.OutputRootName)))
                return current.gameObject;
            if (parent == city || parent == buildings) return current.gameObject;
            current = parent;
        }
        return current.gameObject;
    }

    private static bool TryRendererBounds(GameObject root, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled || renderer is ParticleSystemRenderer) continue;
            if (!any) { bounds = renderer.bounds; any = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return any;
    }

    public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }
}
}
