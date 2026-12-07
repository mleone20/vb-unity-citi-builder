using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Editor.Plugins
{
/// <summary>
/// Passi standard della generazione procedurale. I plugin process li compongono
/// (ICityPipelineContributor) così che la finestra possa mostrare stato, tempi
/// e risultati di ogni passo e rieseguire la pipeline da un punto qualsiasi.
/// </summary>
public static class CityStandardPipeline
{
    public const string RoadsId = "roads";
    public const string PlanarizationId = "planarization";
    public const string BlocksId = "blocks";
    public const string ZoningId = "zoning";
    public const string LotsId = "lots";
    public const string ValidationId = "validation";

    /// <summary>
    /// Pipeline con i plugin attivi nelle impostazioni. I factory permettono a un
    /// plugin process di imporre il proprio generatore stradale o di zoning.
    /// </summary>
    public static List<ICityPipelineStep> CreateSteps(
        CityPluginSettings settings,
        bool runPlanarization,
        Func<IRoadNetworkGenerationPlugin> roadFactory = null,
        Func<IZoningAssignmentPlugin> zoningFactory = null)
    {
        Func<IRoadNetworkGenerationPlugin> road = roadFactory ?? (() =>
            CityPluginRegistry.Create<IRoadNetworkGenerationPlugin>(
                CityPluginCategory.RoadNetwork, settings.GetActivePluginId(CityPluginCategory.RoadNetwork)));
        Func<IZoningAssignmentPlugin> zoning = zoningFactory ?? (() =>
            CityPluginRegistry.Create<IZoningAssignmentPlugin>(
                CityPluginCategory.Zoning, settings.GetActivePluginId(CityPluginCategory.Zoning)));

        return new List<ICityPipelineStep>
        {
            new RoadNetworkPipelineStep(road),
            new PlanarizationPipelineStep(runPlanarization, () =>
                CityPluginRegistry.Create<IRoadPlanarizationPlugin>(
                    CityPluginCategory.RoadPlanarization,
                    settings.GetActivePluginId(CityPluginCategory.RoadPlanarization))),
            new BlockDetectionPipelineStep(() =>
                CityPluginRegistry.Create<IBlockDetectionPlugin>(
                    CityPluginCategory.BlockDetection,
                    settings.GetActivePluginId(CityPluginCategory.BlockDetection))),
            new ZoningPipelineStep(zoning),
            new LotLayoutPipelineStep(() =>
                CityPluginRegistry.Create<ILotLayoutPlugin>(
                    CityPluginCategory.LotLayout, settings.GetActivePluginId(CityPluginCategory.LotLayout))),
            new ValidationPipelineStep()
        };
    }
}

public abstract class CityPipelineStepBase : ICityPipelineStep
{
    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public abstract int Order { get; }

    public virtual bool CanExecute(CityGenerationContext context)
    {
        return context != null && context.manager != null && context.cityData != null;
    }

    public abstract CityGenerationReport Execute(CityGenerationContext context);

    protected static CityGenerationReport Warning(string message)
    {
        var report = new CityGenerationReport { warnings = new List<string>() };
        report.warnings.Add(message);
        return report;
    }
}

public sealed class RoadNetworkPipelineStep : CityPipelineStepBase
{
    private readonly Func<IRoadNetworkGenerationPlugin> factory;
    public RoadNetworkPipelineStep(Func<IRoadNetworkGenerationPlugin> factory) { this.factory = factory; }

    public override string Id => CityStandardPipeline.RoadsId;
    public override string DisplayName => "Rete stradale";
    public override int Order => 100;

    public override CityGenerationReport Execute(CityGenerationContext context)
    {
        IRoadNetworkGenerationPlugin plugin = factory != null ? factory() : null;
        if (plugin == null) return Warning("Nessun plugin RoadNetwork attivo.");
        return plugin.GenerateRoadNetwork(context);
    }
}

public sealed class PlanarizationPipelineStep : CityPipelineStepBase
{
    private readonly bool enabled;
    private readonly Func<IRoadPlanarizationPlugin> factory;

    public PlanarizationPipelineStep(bool enabled, Func<IRoadPlanarizationPlugin> factory)
    {
        this.enabled = enabled;
        this.factory = factory;
    }

    public override string Id => CityStandardPipeline.PlanarizationId;
    public override string DisplayName => "Planarizzazione incroci";
    public override int Order => 200;
    public override bool CanExecute(CityGenerationContext context) => enabled && base.CanExecute(context);

    public override CityGenerationReport Execute(CityGenerationContext context)
    {
        IRoadPlanarizationPlugin plugin = factory != null ? factory() : null;
        if (plugin == null) return Warning("Nessun plugin RoadPlanarization attivo.");
        return plugin.PlanarizeRoads(context);
    }
}

public sealed class BlockDetectionPipelineStep : CityPipelineStepBase
{
    private readonly Func<IBlockDetectionPlugin> factory;
    public BlockDetectionPipelineStep(Func<IBlockDetectionPlugin> factory) { this.factory = factory; }

    public override string Id => CityStandardPipeline.BlocksId;
    public override string DisplayName => "Rilevamento isolati";
    public override int Order => 300;

    public override CityGenerationReport Execute(CityGenerationContext context)
    {
        IBlockDetectionPlugin plugin = factory != null ? factory() : null;
        if (plugin == null) return Warning("Nessun plugin BlockDetection attivo.");
        List<List<Vector3>> detected = plugin.DetectBlocks(context) ?? new List<List<Vector3>>();
        // Gli isolati nella stessa posizione conservano zoning, override, variante e blocco.
        context.manager.ReplaceBlocks(detected);
        return new CityGenerationReport { blocksDetected = detected.Count, warnings = new List<string>() };
    }
}

public sealed class ZoningPipelineStep : CityPipelineStepBase
{
    private readonly Func<IZoningAssignmentPlugin> factory;
    public ZoningPipelineStep(Func<IZoningAssignmentPlugin> factory) { this.factory = factory; }

    public override string Id => CityStandardPipeline.ZoningId;
    public override string DisplayName => "Zoning";
    public override int Order => 400;

    public override CityGenerationReport Execute(CityGenerationContext context)
    {
        IZoningAssignmentPlugin plugin = factory != null ? factory() : null;
        if (plugin == null) return Warning("Nessun plugin Zoning attivo.");
        CityGenerationReport report = plugin.AssignZoning(context);
        // Il suolo degli isolati segue isolati e zone (gli isolati-parco ne restano senza).
        BSCCityBuilder.Editor.Roads.BlockGroundBuilder.Rebuild(context.manager, null);
        return report;
    }
}

public sealed class LotLayoutPipelineStep : CityPipelineStepBase
{
    private readonly Func<ILotLayoutPlugin> factory;
    public LotLayoutPipelineStep(Func<ILotLayoutPlugin> factory) { this.factory = factory; }

    public override string Id => CityStandardPipeline.LotsId;
    public override string DisplayName => "Lotti";
    public override int Order => 500;

    public override CityGenerationReport Execute(CityGenerationContext context)
    {
        ILotLayoutPlugin plugin = factory != null ? factory() : null;
        if (plugin == null) return Warning("Nessun plugin LotLayout attivo.");
        int lots = CityGenerationPipelineHost.RegenerateLots(context, plugin, null, 0f, 1f);
        return new CityGenerationReport { lotsGenerated = lots, warnings = new List<string>() };
    }
}

public sealed class ValidationPipelineStep : CityPipelineStepBase
{
    public override string Id => CityStandardPipeline.ValidationId;
    public override string DisplayName => "Controlli di qualità";
    public override int Order => 900;

    public override CityGenerationReport Execute(CityGenerationContext context)
    {
        var report = new CityGenerationReport { warnings = new List<string>() };
        CityGenerationValidator.AppendWarnings(context.cityData, report);
        return report;
    }
}

/// <summary>Adatta un plugin process senza passi dichiarati a un passo unico.</summary>
public sealed class MonolithicProcessPipelineStep : CityPipelineStepBase
{
    private readonly ICityProcessPlugin plugin;
    private readonly string displayName;

    public MonolithicProcessPipelineStep(ICityProcessPlugin plugin, string displayName)
    {
        this.plugin = plugin;
        this.displayName = string.IsNullOrWhiteSpace(displayName) ? "Generazione completa" : displayName;
    }

    public override string Id => "process";
    public override string DisplayName => displayName;
    public override int Order => 100;

    public override CityGenerationReport Execute(CityGenerationContext context)
    {
        return plugin.GenerateAll(context);
    }
}
}
