using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using BSCCityBuilder.Config;
using BSCCityBuilder.Management;
using BSCCityBuilder.Streaming;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Editor.Tools;

namespace BSCCityBuilder.Editor.Streaming
{
/// <summary>
/// Quale parte degli oggetti generati va in quale livello. <see cref="path"/> è il nome di una radice
/// generata ("Generated Traffic"), eventualmente seguito da figli ("Generated Open Space/Suolo").
/// </summary>
public sealed class CityStreamingRule
{
    public string path;
    /// <summary>Il primo nome del percorso è un prefisso ("Generated Roads" vale anche per "Generated Roads (GeNa Pro)").</summary>
    public bool prefix;
    public CityStreamingLayer layer;
    /// <summary>
    /// Profondità degli oggetti da spostare sotto la radice (2 = nipoti, es. Blocco/Edificio).
    /// 0 = automatica: la prima istanza di prefab o il primo oggetto con renderer o collider lungo ogni ramo.
    /// </summary>
    public int unitDepth;

    public CityStreamingRule(string path, CityStreamingLayer layer, int unitDepth = 0, bool prefix = false)
    {
        this.path = path;
        this.layer = layer;
        this.unitDepth = unitDepth;
        this.prefix = prefix;
    }
}

/// <summary>Un oggetto che va in una cella, intero (un edificio, un lampione, un pezzo di strada).</summary>
public sealed class CityStreamingUnit
{
    public GameObject gameObject;
    public CityStreamingLayer layer;
    public Bounds bounds;
    public Vector2Int cell;
}

/// <summary>Contenuto di una cella di un livello.</summary>
public sealed class CityStreamingCellContent
{
    public CityStreamingLayer layer;
    public Vector2Int coord;
    public Bounds bounds;
    public readonly List<CityStreamingUnit> units = new List<CityStreamingUnit>();
}

/// <summary>Risultato della divisione in celle: non sposta niente, dice soltanto dove andrebbe ogni oggetto.</summary>
public sealed class CityStreamingPartition
{
    public float cellSize;
    public readonly List<CityStreamingUnit> units = new List<CityStreamingUnit>();
    public readonly Dictionary<(CityStreamingLayer, Vector2Int), CityStreamingCellContent> cells =
        new Dictionary<(CityStreamingLayer, Vector2Int), CityStreamingCellContent>();
    /// <summary>Regole senza radice nella scena (es. città senza traffico).</summary>
    public readonly List<string> missingRoots = new List<string>();
    /// <summary>Oggetti lasciati nella scena principale per i loro riferimenti (vedi <see cref="CityStreamingReferences"/>).</summary>
    public readonly List<CityStreamingPinned> pinned = new List<CityStreamingPinned>();
    /// <summary>Gruppi di oggetti collegati tra loro messi nella stessa cella.</summary>
    public int linkedGroups;

    private const int MaxPinnedListed = 20;

    public CityStreamingCellContent GetCell(CityStreamingLayer layer, Vector2Int coord)
    {
        cells.TryGetValue((layer, coord), out CityStreamingCellContent cell);
        return cell;
    }

    public int UnitCount(CityStreamingLayer layer)
    {
        int count = 0;
        foreach (CityStreamingUnit unit in units) if (unit.layer == layer) count++;
        return count;
    }

    internal void Add(CityStreamingUnit unit)
    {
        units.Add(unit);
        if (!cells.TryGetValue((unit.layer, unit.cell), out CityStreamingCellContent cell))
        {
            cell = new CityStreamingCellContent { layer = unit.layer, coord = unit.cell, bounds = unit.bounds };
            cells.Add((unit.layer, unit.cell), cell);
        }
        else
        {
            cell.bounds.Encapsulate(unit.bounds);
        }
        cell.units.Add(unit);
    }

    /// <summary>Indice (non salvato) con le celle trovate, senza scene.</summary>
    public CityStreamingIndex ToIndex()
    {
        var index = ScriptableObject.CreateInstance<CityStreamingIndex>();
        index.cellSize = cellSize;
        foreach (CityStreamingCellContent content in cells.Values)
        {
            index.cells.Add(new CityStreamingCell
            {
                layer = content.layer, coord = content.coord, bounds = content.bounds, objectCount = content.units.Count
            });
        }
        index.SortCells();
        return index;
    }

    /// <summary>Riepilogo per livello: oggetti, celle, cella più piena, oggetto più sporgente.</summary>
    public string ToReport()
    {
        var text = new StringBuilder();
        text.Append("Celle da ").Append(cellSize.ToString("0")).Append(" m, ").Append(units.Count).Append(" oggetti.\n");
        foreach (CityStreamingLayer layer in System.Enum.GetValues(typeof(CityStreamingLayer)))
        {
            int cellCount = 0, maxObjects = 0;
            float maxOverhang = 0f;
            foreach (CityStreamingCellContent cell in cells.Values)
            {
                if (cell.layer != layer) continue;
                cellCount++;
                maxObjects = Mathf.Max(maxObjects, cell.units.Count);
                maxOverhang = Mathf.Max(maxOverhang, Overhang(cell));
            }
            if (cellCount == 0) continue;
            text.Append("• ").Append(layer).Append(": ").Append(UnitCount(layer)).Append(" oggetti in ")
                .Append(cellCount).Append(" celle, al massimo ").Append(maxObjects).Append(" per cella");
            if (maxOverhang > 0.5f) text.Append(", contenuto che sporge fino a ").Append(maxOverhang.ToString("0")).Append(" m");
            text.Append(".\n");
        }
        if (Mathf.Abs(Mathf.Repeat(cellSize, CellMeshBuilder.DefaultCellSize)) > 0.01f)
        {
            text.Append("⚠ Il lato della cella non è multiplo di ").Append(CellMeshBuilder.DefaultCellSize.ToString("0"))
                .Append(" m: strade e suolo, già divisi in celle da ")
                .Append(CellMeshBuilder.DefaultCellSize.ToString("0")).Append(" m, finiranno a cavallo.\n");
        }
        foreach (string root in missingRoots) text.Append("Radice assente: ").Append(root).Append('\n');
        if (linkedGroups > 0)
            text.Append("Oggetti collegati tra loro messi nella stessa cella: ").Append(linkedGroups).Append(" gruppi.\n");
        if (pinned.Count > 0) text.Append(PinnedReport()).Append('\n');
        return text.ToString();
    }

    /// <summary>Oggetti lasciati nella scena principale, raggruppati per motivo (con un esempio per motivo).</summary>
    public string PinnedReport()
    {
        if (pinned.Count == 0) return string.Empty;
        var byReason = new Dictionary<string, List<CityStreamingPinned>>();
        var order = new List<string>();
        foreach (CityStreamingPinned p in pinned)
        {
            string reason = p.reason ?? string.Empty;
            if (!byReason.TryGetValue(reason, out List<CityStreamingPinned> list))
            {
                byReason[reason] = list = new List<CityStreamingPinned>();
                order.Add(reason);
            }
            list.Add(p);
        }
        var text = new StringBuilder();
        text.Append(pinned.Count).Append(" oggetti restano nella scena principale (Unity non salva i riferimenti tra scene diverse):");
        for (int i = 0; i < order.Count && i < MaxPinnedListed; i++)
        {
            List<CityStreamingPinned> list = byReason[order[i]];
            string name = list[0].gameObject != null ? list[0].gameObject.name : "?";
            text.Append("\n  • ").Append(list.Count == 1 ? name : $"{list.Count} oggetti (es. {name})").Append(": ").Append(order[i]);
        }
        if (order.Count > MaxPinnedListed) text.Append("\n  … e altri ").Append(order.Count - MaxPinnedListed).Append(" motivi.");
        return text.ToString();
    }

    /// <summary>Quanto il contenuto esce dal quadrato della cella (m, sul lato peggiore).</summary>
    public float Overhang(CityStreamingCellContent cell)
    {
        Rect rect = CityStreamingGrid.CellRect(cell.coord, cellSize);
        return Mathf.Max(0f, Mathf.Max(
            Mathf.Max(rect.xMin - cell.bounds.min.x, cell.bounds.max.x - rect.xMax),
            Mathf.Max(rect.yMin - cell.bounds.min.z, cell.bounds.max.z - rect.yMax)));
    }
}

/// <summary>
/// Divide gli oggetti generati della città in celle di streaming, per livello. Ogni oggetto va intero nella
/// cella del centro del suo ingombro (renderer, altrimenti collider, altrimenti posizione).
/// </summary>
public static class CityStreamingPartitioner
{
    /// <summary>Regole predefinite, dalle più specifiche: un ramo preso da una regola non lo riprende la successiva.</summary>
    public static List<CityStreamingRule> DefaultRules()
    {
        return new List<CityStreamingRule>
        {
            new CityStreamingRule(CityBuildingSpawner.SpawnRootName, CityStreamingLayer.Buildings, 2),
            new CityStreamingRule(OpenSpaceHost.OutputRootName + "/Suolo", CityStreamingLayer.Base),
            new CityStreamingRule("Generated Roads", CityStreamingLayer.Base, 0, true),
            new CityStreamingRule(BlockGroundBuilder.RootName, CityStreamingLayer.Base),
            new CityStreamingRule(OuterGroundBuilder.RootName, CityStreamingLayer.Base),
            new CityStreamingRule(OpenSpaceHost.OutputRootName, CityStreamingLayer.Detail),
            new CityStreamingRule(StreetFurnitureHost.OutputRootName, CityStreamingLayer.Detail),
            new CityStreamingRule(TrafficHost.OutputRootName, CityStreamingLayer.Traffic),
        };
    }

    /// <summary>Divisione della città del manager, con le impostazioni della sua config.</summary>
    public static CityStreamingPartition Partition(CityManager manager)
    {
        if (manager == null) return new CityStreamingPartition();
        CityConfig config = manager.GetCityConfig();
        float cellSize = config != null && config.streaming != null ? config.streaming.cellSize : 200f;
        return Partition(SearchRoots(manager), cellSize, DefaultRules());
    }

    /// <summary>Radici in cui cercare: gli oggetti in cima alla scena della città e i figli diretti del manager.</summary>
    public static List<Transform> SearchRoots(CityManager manager)
    {
        var roots = new List<Transform>();
        if (manager == null) return roots;
        foreach (GameObject root in manager.gameObject.scene.GetRootGameObjects()) roots.Add(root.transform);
        foreach (Transform child in manager.transform) roots.Add(child);
        return roots;
    }

    /// <summary>
    /// Divisione degli oggetti trovati con le regole. Con <paramref name="checkReferences"/> si guardano anche i
    /// riferimenti tra oggetti nelle scene delle radici (vedi <see cref="CityStreamingReferences"/>).
    /// </summary>
    public static CityStreamingPartition Partition(IList<Transform> searchRoots, float cellSize, IList<CityStreamingRule> rules,
        bool checkReferences = true)
    {
        var partition = new CityStreamingPartition { cellSize = Mathf.Max(CityStreamingSettings.MinCellSize, cellSize) };
        if (searchRoots == null || rules == null) return partition;

        // Prima si trovano le radici di tutte le regole, così una regola generica salta i rami delle specifiche.
        var claimed = new HashSet<Transform>();
        var matches = new List<List<Transform>>();
        foreach (CityStreamingRule rule in rules)
        {
            List<Transform> found = FindRuleRoots(searchRoots, rule);
            matches.Add(found);
            foreach (Transform root in found) claimed.Add(root);
            if (found.Count == 0) partition.missingRoots.Add(rule.path);
        }

        var assigned = new HashSet<GameObject>();
        var objects = new List<GameObject>();
        var units = new List<CityStreamingUnit>();
        for (int r = 0; r < rules.Count; r++)
        {
            foreach (Transform root in matches[r])
            {
                objects.Clear();
                if (rules[r].unitDepth > 0) CollectAtDepth(root, rules[r].unitDepth, claimed, objects);
                else CollectAuto(root, claimed, objects);
                foreach (GameObject unit in objects)
                {
                    if (!assigned.Add(unit)) continue;
                    Bounds bounds = BoundsOf(unit);
                    units.Add(new CityStreamingUnit
                    {
                        gameObject = unit, layer = rules[r].layer, bounds = bounds,
                        cell = CityStreamingGrid.CellOf(bounds.center, partition.cellSize)
                    });
                }
            }
        }

        if (checkReferences && units.Count > 0)
        {
            var scenes = new List<Scene>();
            foreach (Transform root in searchRoots)
                if (root != null && !scenes.Contains(root.gameObject.scene)) scenes.Add(root.gameObject.scene);
            partition.linkedGroups = CityStreamingReferences.Resolve(units, CityStreamingReferences.FindSceneLinks(scenes),
                partition.cellSize, partition.pinned);
        }
        foreach (CityStreamingUnit unit in units) partition.Add(unit);
        return partition;
    }

    private static List<Transform> FindRuleRoots(IList<Transform> searchRoots, CityStreamingRule rule)
    {
        var found = new List<Transform>();
        if (string.IsNullOrEmpty(rule.path)) return found;
        string[] parts = rule.path.Split('/');
        var seen = new HashSet<Transform>();
        foreach (Transform candidate in searchRoots)
        {
            if (candidate == null || !seen.Add(candidate)) continue;
            bool head = rule.prefix ? candidate.name.StartsWith(parts[0]) : candidate.name == parts[0];
            if (!head) continue;
            Transform current = candidate;
            for (int i = 1; i < parts.Length && current != null; i++) current = current.Find(parts[i]);
            if (current != null && !found.Contains(current)) found.Add(current);
        }
        return found;
    }

    private static void CollectAtDepth(Transform parent, int depth, HashSet<Transform> claimed, List<GameObject> output)
    {
        foreach (Transform child in parent)
        {
            if (claimed.Contains(child)) continue;
            if (depth <= 1) output.Add(child.gameObject);
            else CollectAtDepth(child, depth - 1, claimed, output);
        }
    }

    /// <summary>Lungo ogni ramo, il primo oggetto che è un'istanza di prefab o ha renderer, collider o LOD.</summary>
    private static void CollectAuto(Transform parent, HashSet<Transform> claimed, List<GameObject> output)
    {
        foreach (Transform child in parent)
        {
            if (claimed.Contains(child)) continue;
            if (IsUnit(child.gameObject)) output.Add(child.gameObject);
            else CollectAuto(child, claimed, output);
        }
    }

    private static bool IsUnit(GameObject gameObject)
    {
        return PrefabUtility.IsOutermostPrefabInstanceRoot(gameObject)
               || gameObject.GetComponent<Renderer>() != null
               || gameObject.GetComponent<Collider>() != null
               || gameObject.GetComponent<LODGroup>() != null;
    }

    /// <summary>Ingombro dell'oggetto e dei figli: renderer, altrimenti collider, altrimenti la posizione.</summary>
    public static Bounds BoundsOf(GameObject gameObject)
    {
        bool any = false;
        var bounds = new Bounds(gameObject.transform.position, Vector3.zero);
        foreach (Renderer renderer in gameObject.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer is ParticleSystemRenderer) continue;
            if (!any) bounds = renderer.bounds;
            else bounds.Encapsulate(renderer.bounds);
            any = true;
        }
        if (any) return bounds;
        foreach (Collider collider in gameObject.GetComponentsInChildren<Collider>(true))
        {
            if (!any) bounds = collider.bounds;
            else bounds.Encapsulate(collider.bounds);
            any = true;
        }
        return bounds;
    }

    [MenuItem("Tools/City Builder/Avanzate/Streaming/Analizza celle", false, 320)]
    private static void AnalyzeMenu()
    {
        CityManager manager = Selection.activeGameObject != null
            ? Selection.activeGameObject.GetComponentInParent<CityManager>()
            : null;
        if (manager == null) manager = Object.FindAnyObjectByType<CityManager>();
        if (manager == null)
        {
            Debug.LogWarning("[CityStreaming] Nessuna città nella scena.");
            return;
        }
        Debug.Log("[CityStreaming] " + manager.name + "\n" + Partition(manager).ToReport(), manager);
    }
}
}
