using UnityEditor;
using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Config;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Editor.Plugins
{
public static class CityGenerationPipelineHost
{
    public static CityGenerationReport GenerateRoadNetwork(CityManager manager, CityConfig config)
    {
        return CityGenerationProgress.Run(
            "Generazione rete stradale",
            "Preparazione della rete...",
            () => GenerateRoadNetworkCore(manager, config));
    }

    private static CityGenerationReport GenerateRoadNetworkCore(CityManager manager, CityConfig config)
    {
        manager?.BeginBulkEdit("Generate Road Network");
        try
        {
            CityGenerationContext context = BuildContext(manager, config);
            CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
            IRoadNetworkGenerationPlugin roadPlugin = CityPluginRegistry.Create<IRoadNetworkGenerationPlugin>(CityPluginCategory.RoadNetwork, settings.GetActivePluginId(CityPluginCategory.RoadNetwork));
            if (roadPlugin == null)
            {
                return BuildMissingPluginReport("RoadNetwork");
            }

            CityGenerationReport report = roadPlugin.GenerateRoadNetwork(context);
            if (settings.runPlanarizationAfterRoadNetwork)
            {
                report.Merge(PlanarizeRoads(manager, config));
            }

            return report;
        }
        finally
        {
            manager?.EndBulkEdit();
        }
    }

    public static CityGenerationReport PlanarizeRoads(CityManager manager, CityConfig config)
    {
        return CityGenerationProgress.Run(
            "Planarizzazione rete stradale",
            "Analisi delle intersezioni...",
            () => PlanarizeRoadsCore(manager, config));
    }

    private static CityGenerationReport PlanarizeRoadsCore(CityManager manager, CityConfig config)
    {
        CityGenerationContext context = BuildContext(manager, config);
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();

        IRoadPlanarizationPlugin planarizer = CityPluginRegistry.Create<IRoadPlanarizationPlugin>(CityPluginCategory.RoadPlanarization, settings.GetActivePluginId(CityPluginCategory.RoadPlanarization));
        if (planarizer == null)
        {
            return BuildMissingPluginReport("RoadPlanarization");
        }

        return planarizer.PlanarizeRoads(context);
    }

    public static List<List<Vector3>> DetectBlocks(CityManager manager, CityConfig config)
    {
        return CityGenerationProgress.Run(
            "Rilevamento blocchi",
            "Ricerca dei perimetri chiusi...",
            () => DetectBlocksCore(manager, config));
    }

    private static List<List<Vector3>> DetectBlocksCore(CityManager manager, CityConfig config)
    {
        CityGenerationContext context = BuildContext(manager, config);
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();

        IBlockDetectionPlugin detector = CityPluginRegistry.Create<IBlockDetectionPlugin>(CityPluginCategory.BlockDetection, settings.GetActivePluginId(CityPluginCategory.BlockDetection));
        if (detector == null)
        {
            return new List<List<Vector3>>();
        }

        return detector.DetectBlocks(context);
    }

    public static CityGenerationReport AssignZoning(CityManager manager, CityConfig config)
    {
        return CityGenerationProgress.Run(
            "Assegnazione zoning",
            "Classificazione dei blocchi...",
            () => AssignZoningCore(manager, config));
    }

    private static CityGenerationReport AssignZoningCore(CityManager manager, CityConfig config)
    {
        CityGenerationContext context = BuildContext(manager, config);
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();

        IZoningAssignmentPlugin zoningPlugin = CityPluginRegistry.Create<IZoningAssignmentPlugin>(CityPluginCategory.Zoning, settings.GetActivePluginId(CityPluginCategory.Zoning));
        if (zoningPlugin == null)
        {
            return BuildMissingPluginReport("Zoning");
        }

        return zoningPlugin.AssignZoning(context);
    }

    public static int GenerateLots(CityManager manager, CityConfig config)
    {
        return CityGenerationProgress.Run(
            "Generazione lotti",
            "Preparazione dei blocchi...",
            () => GenerateLotsCore(manager, config));
    }

    private static int GenerateLotsCore(CityManager manager, CityConfig config)
    {
        CityGenerationContext context = BuildContext(manager, config);
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();

        ILotLayoutPlugin layoutPlugin = CityPluginRegistry.Create<ILotLayoutPlugin>(CityPluginCategory.LotLayout, settings.GetActivePluginId(CityPluginCategory.LotLayout));
        if (layoutPlugin == null || context.cityData == null)
        {
            return 0;
        }

        Undo.RecordObject(context.cityData, "Generate Lots");
        int lotCount = RegenerateLots(context, layoutPlugin, null, 0f, 1f);
        SceneView.RepaintAll();
        return lotCount;
    }

    /// <summary>
    /// Rigenera i lotti di un solo blocco, anche se bloccato (azione esplicita
    /// dell'utente). Gli altri blocchi non vengono toccati.
    /// </summary>
    public static int GenerateLotsForBlock(CityManager manager, CityConfig config, int blockId)
    {
        CityGenerationContext context = BuildContext(manager, config);
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
        ILotLayoutPlugin layoutPlugin = CityPluginRegistry.Create<ILotLayoutPlugin>(
            CityPluginCategory.LotLayout, settings.GetActivePluginId(CityPluginCategory.LotLayout));
        if (layoutPlugin == null || context.cityData == null || context.cityData.GetBlock(blockId) == null)
        {
            return 0;
        }

        Undo.RecordObject(context.cityData, "Regenerate Block Lots");
        int lotCount = RegenerateLots(context, layoutPlugin, block => block.id == blockId, 0f, 1f, true);
        SceneView.RepaintAll();
        return lotCount;
    }

    /// <summary>
    /// Rimuove e rigenera i lotti dei blocchi selezionati da <paramref name="filter"/>
    /// (tutti se null). I blocchi bloccati vengono saltati, salvo
    /// <paramref name="includeLocked"/>. Il seed di ogni blocco dipende dalla sua
    /// posizione, quindi il risultato non cambia se gli altri blocchi cambiano.
    /// </summary>
    public static int RegenerateLots(
        CityGenerationContext context,
        ILotLayoutPlugin layoutPlugin,
        System.Func<CityBlock, bool> filter,
        float progressFrom,
        float progressTo,
        bool includeLocked = false)
    {
        CityData data = context != null ? context.cityData : null;
        if (data == null || layoutPlugin == null) return 0;

        var targetBlockIds = new HashSet<int>();
        for (int i = 0; i < data.blocks.Count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null || (!includeLocked && block.layoutLocked)) continue;
            if (filter != null && !filter(block)) continue;
            targetBlockIds.Add(block.id);
        }

        // Rimuove i lotti dei blocchi interessati e quelli orfani (blocco inesistente).
        var existingBlockIds = new HashSet<int>();
        for (int i = 0; i < data.blocks.Count; i++)
            if (data.blocks[i] != null) existingBlockIds.Add(data.blocks[i].id);
        data.lots.RemoveAll(lot => lot == null ||
                                   targetBlockIds.Contains(lot.blockID) ||
                                   !existingBlockIds.Contains(lot.blockID));

        int lotCount = 0;
        int processed = 0;
        for (int i = 0; i < data.blocks.Count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null || !targetBlockIds.Contains(block.id)) continue;

            CityGenerationProgress.Report(
                Mathf.Lerp(progressFrom, progressTo, (float)processed / Mathf.Max(1, targetBlockIds.Count)),
                "Generazione lotti: blocco " + (processed + 1) + " di " + targetBlockIds.Count);
            processed++;

            block.lotIDs.Clear();
            List<CityLot> generated = layoutPlugin.GenerateLotsForBlock(context, block, i);
            if (generated == null) continue;
            for (int l = 0; l < generated.Count; l++)
            {
                CityLot lot = generated[l];
                if (lot == null) continue;
                lot.id = data.GetNextLotID();
                lot.blockID = block.id;
                data.lots.Add(lot);
                block.lotIDs.Add(lot.id);
                lotCount++;
            }
        }

        EditorUtility.SetDirty(data);
        return lotCount;
    }

    public static CityGenerationReport GenerateAll(CityManager manager, CityConfig processConfig)
    {
        manager?.BeginBulkEdit("Generate Complete City");
        try
        {
            return CityGenerationProgress.Run(
                "Generazione completa della città",
                "Preparazione della pipeline...",
                () => GenerateAllCore(manager, processConfig));
        }
        finally
        {
            manager?.EndBulkEdit();
        }
    }

    private static CityGenerationReport GenerateAllCore(CityManager manager, CityConfig processConfig)
    {
        CityGenerationContext context = BuildContext(manager, processConfig);
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();

        // La generazione completa sostituisce la città: senza svuotare, i generatori che passano dagli step
        // (es. American) riuserebbero i nodi di prima e sommerebbero le strade a quelle vecchie.
        if (manager != null && context.cityData != null && manager.GetCityData() == context.cityData)
            manager.ClearForRegeneration();

        ICityProcessPlugin processPlugin = CityPluginRegistry.Create<ICityProcessPlugin>(CityPluginCategory.Process, settings.GetActivePluginId(CityPluginCategory.Process));
        if (processPlugin != null)
        {
            ICityPlugin initializable = processPlugin as ICityPlugin;
            initializable?.Initialize(context);

            ICityPipelineContributor contributor = processPlugin as ICityPipelineContributor;
            if (contributor != null)
            {
                return ExecutePipeline(context, contributor.CreatePipelineSteps(context));
            }
            return processPlugin.GenerateAll(context);
        }

        return GenerateAllWithCurrentStepPlugins(context, settings);
    }

    public static CityGenerationReport GenerateAllWithCurrentStepPlugins(CityGenerationContext context, CityPluginSettings settings)
    {
        if (context == null || context.cityData == null)
        {
            CityGenerationReport missing = new CityGenerationReport { warnings = new List<string>() };
            missing.warnings.Add("CityData non assegnato.");
            return missing;
        }
        return ExecutePipeline(context, CreateDefaultSteps(settings));
    }

    /// <summary>Pipeline standard con i plugin attivi per ogni categoria.</summary>
    public static List<ICityPipelineStep> CreateDefaultSteps(CityPluginSettings settings)
    {
        return CityStandardPipeline.CreateSteps(
            settings,
            settings.runPlanarizationAfterRoadNetwork || settings.runPlanarizationInFullGeneration);
    }

    /// <summary>Contesto con CityData, config e plugin di selezione attivi del manager.</summary>
    public static CityGenerationContext CreateContext(CityManager manager, CityConfig processConfig)
    {
        return BuildContext(manager, processConfig);
    }

    private static CityGenerationContext BuildContext(CityManager manager, CityConfig processConfig)
    {
        CityData data = manager != null ? manager.GetCityData() : null;
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
        ILotSelectionPlugin lotSelection = CityPluginRegistry.Create<ILotSelectionPlugin>(
            CityPluginCategory.LotSelection,
            settings.GetActivePluginId(CityPluginCategory.LotSelection));
        return new CityGenerationContext
        {
            manager = manager,
            cityData = data,
            config = processConfig,
            lotSelectionPlugin = lotSelection
        };
    }

    private static CityGenerationReport BuildMissingPluginReport(string category)
    {
        CityGenerationReport report = new CityGenerationReport { warnings = new List<string>() };
        report.warnings.Add("Nessun plugin disponibile per categoria " + category + ".");
        return report;
    }

    public static CityGenerationReport ExecutePipeline(
        CityGenerationContext context,
        IEnumerable<ICityPipelineStep> steps)
    {
        CityGenerationReport total = new CityGenerationReport { warnings = new List<string>() };
        if (steps == null)
        {
            total.warnings.Add("La pipeline non contiene step.");
            return total;
        }

        var ordered = new List<ICityPipelineStep>(steps);
        ordered.RemoveAll(step => step == null);
        ordered.Sort((left, right) => left.Order.CompareTo(right.Order));

        for (int i = 0; i < ordered.Count; i++)
        {
            ICityPipelineStep step = ordered[i];
            CityGenerationProgress.Report(
                ordered.Count > 0 ? (float)i / ordered.Count : 1f,
                "Step " + (i + 1) + " di " + ordered.Count + ": " + step.DisplayName);
            if (!step.CanExecute(context))
            {
                total.warnings.Add("Step saltato: " + step.DisplayName + ".");
                continue;
            }

            try
            {
                total.Merge(step.Execute(context));
            }
            catch (System.Exception exception)
            {
                total.warnings.Add("Errore nello step '" + step.DisplayName + "': " + exception.Message);
                Debug.LogException(exception);
                break;
            }
        }

        return total;
    }
}

public enum CityElementKind { Node, Segment, Block, Lot }

/// <summary>Problema di qualità con gli elementi coinvolti, per selezionarli nella Scene View.</summary>
[System.Serializable]
public class CityValidationIssue
{
    public string message;
    public CityElementKind kind;
    public List<int> ids = new List<int>();
}

/// <summary>Controlli di qualità aggregati eseguiti al termine della pipeline.</summary>
public static class CityGenerationValidator
{
    public static void AppendWarnings(CityData data, CityGenerationReport report)
    {
        if (data == null) return;
        report.EnsureWarnings();
        List<CityValidationIssue> issues = Collect(data);
        for (int i = 0; i < issues.Count; i++) report.warnings.Add("Qualità: " + issues[i].message + ".");
    }

    public static List<CityValidationIssue> Collect(CityData data)
    {
        var issues = new List<CityValidationIssue>();
        if (data == null) return issues;

        var nodes = new Dictionary<int, CityNode>(data.nodes.Count);
        var isolated = new List<int>();
        for (int i = 0; i < data.nodes.Count; i++)
        {
            CityNode node = data.nodes[i];
            if (node == null) continue;
            nodes[node.id] = node;
            if (node.connectedSegmentIDs == null || node.connectedSegmentIDs.Count == 0) isolated.Add(node.id);
        }

        var broken = new List<int>();
        var tooShort = new List<int>();
        for (int i = 0; i < data.segments.Count; i++)
        {
            CitySegment segment = data.segments[i];
            if (segment == null) continue;
            CityNode a;
            CityNode b;
            if (!nodes.TryGetValue(segment.nodeA_ID, out a) || !nodes.TryGetValue(segment.nodeB_ID, out b))
            {
                broken.Add(segment.id);
                continue;
            }
            float dx = a.position.x - b.position.x;
            float dz = a.position.z - b.position.z;
            if (dx * dx + dz * dz < 0.25f) tooShort.Add(segment.id);
        }

        var invalidBlocks = new List<int>();
        var unzoned = new List<int>();
        var emptyBlocks = new List<int>();
        for (int i = 0; i < data.blocks.Count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null) continue;
            if (block.vertices == null || block.vertices.Count < 3 ||
                Mathf.Abs(SignedArea(block.vertices)) < 1f || HasSelfIntersection(block.vertices)) invalidBlocks.Add(block.id);
            else if (block.zoning == null) unzoned.Add(block.id);
            else if (data.lots.Count > 0 && (block.lotIDs == null || block.lotIDs.Count == 0)) emptyBlocks.Add(block.id);
        }

        var invalidLots = new List<int>();
        for (int i = 0; i < data.lots.Count; i++)
        {
            CityLot lot = data.lots[i];
            if (lot == null) continue;
            if (lot.vertices == null || lot.vertices.Count < 3 || Mathf.Abs(SignedArea(lot.vertices)) < 0.1f)
                invalidLots.Add(lot.id);
        }

        Add(issues, isolated, CityElementKind.Node, "{0} nodi isolati");
        Add(issues, broken, CityElementKind.Segment, "{0} segmenti con endpoint non valido");
        Add(issues, tooShort, CityElementKind.Segment, "{0} segmenti più corti di 0,5 m");
        Add(issues, invalidBlocks, CityElementKind.Block, "{0} blocchi degeneri o auto-intersecanti");
        Add(issues, unzoned, CityElementKind.Block, "{0} blocchi senza zoning");
        Add(issues, emptyBlocks, CityElementKind.Block, "{0} blocchi con zoning ma senza lotti");
        Add(issues, invalidLots, CityElementKind.Lot, "{0} lotti degeneri");
        return issues;
    }

    private static void Add(List<CityValidationIssue> issues, List<int> ids, CityElementKind kind, string format)
    {
        if (ids.Count == 0) return;
        issues.Add(new CityValidationIssue { message = string.Format(format, ids.Count), kind = kind, ids = ids });
    }

    private static float SignedArea(IReadOnlyList<Vector3> polygon)
    {
        float area = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 a = polygon[i];
            Vector3 b = polygon[(i + 1) % polygon.Count];
            area += a.x * b.z - b.x * a.z;
        }
        return area * 0.5f;
    }

    private static bool HasSelfIntersection(IReadOnlyList<Vector3> polygon)
    {
        for (int i = 0; i < polygon.Count; i++)
        for (int j = i + 2; j < polygon.Count; j++)
        {
            if (i == 0 && j == polygon.Count - 1) continue;
            Vector3 a = polygon[i];
            Vector3 b = polygon[(i + 1) % polygon.Count];
            Vector3 c = polygon[j];
            Vector3 d = polygon[(j + 1) % polygon.Count];
            float abC = Cross(a, b, c);
            float abD = Cross(a, b, d);
            float cdA = Cross(c, d, a);
            float cdB = Cross(c, d, b);
            if (abC * abD < -0.000001f && cdA * cdB < -0.000001f) return true;
        }
        return false;
    }

    private static float Cross(Vector3 a, Vector3 b, Vector3 point)
    {
        return (b.x - a.x) * (point.z - a.z) - (b.z - a.z) * (point.x - a.x);
    }
}

}
