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

        context.cityData.lots.Clear();
        foreach (CityBlock block in context.cityData.blocks)
        {
            if (block != null)
            {
                block.lotIDs.Clear();
            }
        }

        int lotCount = 0;
        for (int i = 0; i < context.cityData.blocks.Count; i++)
        {
            CityGenerationProgress.Report(
                context.cityData.blocks.Count > 0 ? (float)i / context.cityData.blocks.Count : 1f,
                "Generazione lotti: blocco " + (i + 1) + " di " + context.cityData.blocks.Count);
            CityBlock block = context.cityData.blocks[i];
            if (block == null)
            {
                continue;
            }

            List<CityLot> generated = layoutPlugin.GenerateLotsForBlock(context, block, i);
            for (int l = 0; l < generated.Count; l++)
            {
                CityLot lot = generated[l];
                lot.id = context.cityData.GetNextLotID();
                context.cityData.lots.Add(lot);
                block.lotIDs.Add(lot.id);
                lotCount++;
            }
        }

        EditorUtility.SetDirty(context.cityData);
        SceneView.RepaintAll();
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
        CityGenerationReport total = new CityGenerationReport { warnings = new List<string>() };

        CityGenerationReport road = GenerateRoadNetwork(context.manager, context.config);
        total.Merge(road);

        if (!settings.runPlanarizationAfterRoadNetwork && settings.runPlanarizationInFullGeneration)
        {
            CityGenerationReport planarize = PlanarizeRoads(context.manager, context.config);
            total.Merge(planarize);
        }

        if (context.cityData == null)
        {
            total.EnsureWarnings();
            total.warnings.Add("CityData non assegnato.");
            return total;
        }

        Undo.RecordObject(context.cityData, "Generate All: Clear Blocks");
        foreach (CityBlock block in context.cityData.blocks)
        {
            if (block != null)
            {
                block.lotIDs.Clear();
            }
        }

        context.cityData.blocks.Clear();
        context.cityData.lots.Clear();
        EditorUtility.SetDirty(context.cityData);

        List<List<Vector3>> detected = DetectBlocks(context.manager, context.config);
        for (int i = 0; i < detected.Count; i++)
        {
            context.manager.AddBlock(detected[i]);
        }
        total.blocksDetected += detected.Count;

        CityGenerationReport zoning = AssignZoning(context.manager, context.config);
        total.Merge(zoning);

        int lots = GenerateLots(context.manager, context.config);
        total.lotsGenerated += lots;

        CityGenerationValidator.AppendWarnings(context.cityData, total);

        return total;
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

/// <summary>Controlli di qualità aggregati eseguiti al termine della pipeline.</summary>
public static class CityGenerationValidator
{
    public static void AppendWarnings(CityData data, CityGenerationReport report)
    {
        if (data == null) return;
        report.EnsureWarnings();
        var nodes = new Dictionary<int, CityNode>(data.nodes.Count);
        int isolated = 0;
        for (int i = 0; i < data.nodes.Count; i++)
        {
            CityNode node = data.nodes[i];
            if (node == null) continue;
            nodes[node.id] = node;
            if (node.connectedSegmentIDs == null || node.connectedSegmentIDs.Count == 0) isolated++;
        }

        int broken = 0;
        int tooShort = 0;
        for (int i = 0; i < data.segments.Count; i++)
        {
            CitySegment segment = data.segments[i];
            CityNode a;
            CityNode b;
            if (segment == null || !nodes.TryGetValue(segment.nodeA_ID, out a) ||
                !nodes.TryGetValue(segment.nodeB_ID, out b))
            {
                broken++;
                continue;
            }
            float dx = a.position.x - b.position.x;
            float dz = a.position.z - b.position.z;
            if (dx * dx + dz * dz < 0.25f) tooShort++;
        }

        int invalidBlocks = 0;
        int unzoned = 0;
        for (int i = 0; i < data.blocks.Count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null || block.vertices == null || block.vertices.Count < 3 ||
                Mathf.Abs(SignedArea(block.vertices)) < 1f || HasSelfIntersection(block.vertices)) invalidBlocks++;
            else if (block.zoning == null) unzoned++;
        }

        int invalidLots = 0;
        for (int i = 0; i < data.lots.Count; i++)
        {
            CityLot lot = data.lots[i];
            if (lot == null || lot.vertices == null || lot.vertices.Count < 3 ||
                Mathf.Abs(SignedArea(lot.vertices)) < 0.1f) invalidLots++;
        }

        if (isolated > 0) report.warnings.Add($"Qualità: {isolated} nodi isolati.");
        if (broken > 0) report.warnings.Add($"Qualità: {broken} segmenti con endpoint non valido.");
        if (tooShort > 0) report.warnings.Add($"Qualità: {tooShort} segmenti più corti di 0,5 m.");
        if (invalidBlocks > 0) report.warnings.Add($"Qualità: {invalidBlocks} blocchi degeneri o auto-intersecanti.");
        if (unzoned > 0) report.warnings.Add($"Qualità: {unzoned} blocchi senza zoning.");
        if (invalidLots > 0) report.warnings.Add($"Qualità: {invalidLots} lotti degeneri.");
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
