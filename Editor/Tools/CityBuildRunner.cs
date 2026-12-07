using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Editor.Streaming;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>Fasi di "Costruisci città", nell'ordine in cui vengono eseguite.</summary>
[Flags]
public enum CityBuildStage
{
    None = 0,
    RepairJunctions = 1 << 0,
    RoadMeshes = 1 << 1,
    Blocks = 1 << 2,
    Zoning = 1 << 3,
    Lots = 1 << 4,
    Buildings = 1 << 5,
    OpenSpace = 1 << 6,
    Furniture = 1 << 7,
    Traffic = 1 << 8,
    OuterGround = 1 << 9,
    /// <summary>Adatta il Terrain alla città (solo se la città usa il terreno): spiana, toglie alberi ed erba.</summary>
    Terrain = 1 << 10,
    /// <summary>Divide la città in scene di cella (solo se lo streaming è attivo nella config). Sempre ultima.</summary>
    Streaming = 1 << 11,
    All = RepairJunctions | RoadMeshes | Blocks | Zoning | Lots | Terrain | Buildings | OpenSpace | OuterGround | Furniture | Traffic | Streaming,
    /// <summary>Dopo una generazione procedurale: rete, isolati, zone e lotti li ha già fatti il generatore.</summary>
    AfterGeneration = RoadMeshes | Terrain | Buildings | OpenSpace | OuterGround | Furniture | Traffic | Streaming
}

/// <summary>
/// Esegue in sequenza tutto ciò che trasforma una rete stradale (disegnata o generata) in una città:
/// incroci → mesh stradali → isolati → zone dello stile → lotti → edifici → spazi aperti → arredo → traffico.
/// </summary>
public static class CityBuildRunner
{
    public static readonly CityBuildStage[] Order =
    {
        CityBuildStage.RepairJunctions, CityBuildStage.RoadMeshes, CityBuildStage.Blocks, CityBuildStage.Zoning,
        CityBuildStage.Lots, CityBuildStage.Terrain, CityBuildStage.Buildings, CityBuildStage.OpenSpace, CityBuildStage.OuterGround,
        CityBuildStage.Furniture, CityBuildStage.Traffic, CityBuildStage.Streaming
    };

    public static string Label(CityBuildStage stage)
    {
        switch (stage)
        {
            case CityBuildStage.RepairJunctions: return "Incroci";
            case CityBuildStage.RoadMeshes: return "Strade";
            case CityBuildStage.Blocks: return "Isolati";
            case CityBuildStage.Zoning: return "Zone";
            case CityBuildStage.Lots: return "Lotti";
            case CityBuildStage.Terrain: return "Terreno";
            case CityBuildStage.Buildings: return "Edifici";
            case CityBuildStage.OpenSpace: return "Parchi";
            case CityBuildStage.OuterGround: return "Suolo esterno";
            case CityBuildStage.Furniture: return "Arredo";
            case CityBuildStage.Traffic: return "Traffico";
            case CityBuildStage.Streaming: return "Streaming";
            default: return stage.ToString();
        }
    }

    public static string Tooltip(CityBuildStage stage)
    {
        switch (stage)
        {
            case CityBuildStage.RepairJunctions: return "Crea un incrocio dove due strade disegnate si attraversano (serve per trovare gli isolati).";
            case CityBuildStage.RoadMeshes: return "Carreggiate, marciapiedi, segnaletica e incroci.";
            case CityBuildStage.Blocks: return "Trova gli isolati chiusi dalle strade. Gli isolati che restano al loro posto conservano zona e lotti bloccati.";
            case CityBuildStage.Zoning: return "Assegna le zone con le regole dello stile. Gli isolati bloccati mantengono la zona scelta a mano.";
            case CityBuildStage.Lots: return "Divide gli isolati in lotti secondo la zona.";
            case CityBuildStage.Terrain: return "Se la città usa il terreno: spiana il Terrain (tutti i tile) sotto isolati, lotti e strade alla loro quota e toglie alberi ed erba da isolati e strade.";
            case CityBuildStage.Buildings: return "Sostituisce gli edifici con quelli delle zone (prefab o kit modulare).";
            case CityBuildStage.OpenSpace: return "Parchi, cortili e suolo degli isolati (set Spazi aperti dello stile).";
            case CityBuildStage.OuterGround: return "Suolo con collider sotto e attorno alla città, oltre le strade più esterne (Tavolozza › Strade).";
            case CityBuildStage.Furniture: return "Lampioni, alberi, semafori... lungo i marciapiedi (set Arredo dello stile).";
            case CityBuildStage.Traffic: return "Auto in marcia, in coda e in sosta (set Traffico dello stile).";
            case CityBuildStage.Streaming: return "Se lo streaming è attivo nella config: sposta la città in scene di cella caricate attorno al giocatore.";
            default: return string.Empty;
        }
    }

    public sealed class Report
    {
        public readonly List<string> lines = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public bool cancelled;
        public double seconds;

        public string ToMultilineString()
        {
            var text = new System.Text.StringBuilder();
            foreach (string line in lines) text.Append("• ").Append(line).Append('\n');
            if (warnings.Count > 0)
            {
                text.Append('\n');
                foreach (string warning in warnings) text.Append("⚠ ").Append(warning).Append('\n');
            }
            text.Append(cancelled ? "\nInterrotto." : $"\nFatto in {seconds:0.0} s.");
            return text.ToString();
        }
    }

    public static Report Run(CityManager manager, CityBuildStage stages)
    {
        var report = new Report();
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null)
        {
            report.warnings.Add("Nessuna città selezionata.");
            return report;
        }
        CityStyle style = manager.GetStyle();
        var clock = Stopwatch.StartNew();

        int total = 0, done = 0;
        foreach (CityBuildStage stage in Order) if ((stages & stage) != 0) total++;
        // Il suolo degli isolati dipende da isolati e zone, che arrivano dopo le strade.
        bool groundDirty = false;

        // Migliaia di oggetti generati non stanno nell'Undo di Unity: per tornare indietro si ricostruisce.
        // Una città cotta sta nelle scene di cella: torna nella scena principale prima di ricostruire.
        bool wasBaked = CityStreamingBaker.IsBaked(manager);

        using (CityGeneratedUndo.Suspend())
        try
        {
            if (wasBaked)
            {
                CityStreamingBaker.Report unbaked = CityStreamingBaker.Unbake(manager);
                report.lines.Add($"Streaming: {unbaked.objects} oggetti riportati nella scena principale");
                report.warnings.AddRange(unbaked.warnings);
            }
            foreach (CityBuildStage stage in Order)
            {
                if ((stages & stage) == 0) continue;
                if (stage == CityBuildStage.Streaming)
                {
                    done++;
                    continue; // In fondo, dopo suolo e terreno.
                }
                if (EditorUtility.DisplayCancelableProgressBar("Costruisci città",
                        $"{Label(stage)} ({done + 1}/{total})…", (float)done / Mathf.Max(1, total)))
                {
                    report.cancelled = true;
                    break;
                }
                RunStage(manager, data, style, stage, report);
                if (stage == CityBuildStage.Blocks || stage == CityBuildStage.Zoning || stage == CityBuildStage.Lots)
                {
                    groundDirty = true;
                }
                done++;
            }
            if (groundDirty && !report.cancelled)
            {
                var messages = new List<string>();
                BlockGroundBuilder.Rebuild(manager, messages);
                foreach (string message in messages)
                {
                    if (message.StartsWith("Suolo degli isolati:")) report.lines.Add(message);
                    else report.warnings.Add(message);
                }
            }
            // Ultimo: il terreno scende sotto strade, marciapiedi e suolo degli isolati, che a questo punto
            // esistono tutti (il suolo degli isolati si ricostruisce solo qui sopra).
            if ((stages & CityBuildStage.Terrain) != 0 && data.terrainAwareGeneration && !report.cancelled)
            {
                CityBuildingSpawner.LowerTerrainUnderCitySurfaces(manager);
            }
            if (!report.cancelled && ((stages & CityBuildStage.Streaming) != 0 || wasBaked))
            {
                RunStreaming(manager, wasBaked, report);
            }
        }
        catch (Exception exception)
        {
            report.warnings.Add("Errore: " + exception.Message);
            UnityEngine.Debug.LogException(exception);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            EditorUtility.SetDirty(data);
            SceneView.RepaintAll();
        }

        report.seconds = clock.Elapsed.TotalSeconds;
        return report;
    }

    /// <summary>
    /// Dopo un cambio di lotti (variante o seed di un isolato, seed di una zona): se la città era già
    /// costruita, ricostruisce gli edifici degli isolati toccati e gli spazi aperti, così il nuovo seed
    /// si vede subito. Una città cotta in scene di cella si ricostruisce per intero.
    /// </summary>
    /// <returns>Riepilogo da mostrare, o null se non c'era niente da ricostruire.</returns>
    public static string RebuildAfterLotsChanged(CityManager manager, Func<CityBlock, bool> blockFilter)
    {
        if (manager == null || manager.GetCityData() == null) return null;
        bool baked = CityStreamingBaker.IsBaked(manager);
        bool buildings = CityBuildingSpawner.HasSpawnedBuildings();
        bool openSpace = manager.GetOpenSpaceSet() != null && manager.transform.Find(OpenSpaceHost.OutputRootName) != null;
        if (!baked && !buildings && !openSpace) return null;

        if (baked || blockFilter == null)
        {
            CityBuildStage stages = CityBuildStage.Buildings | CityBuildStage.OpenSpace;
            if (baked) stages |= CityBuildStage.Streaming;
            return Run(manager, stages).ToMultilineString();
        }

        var lines = new List<string>();
        using (CityGeneratedUndo.Suspend())
        {
            if (buildings)
            {
                CityBuildingSpawner.SpawnReport spawn = CityBuildingSpawner.SpawnBuildings(
                    manager, CityBuildingSpawner.ExistingBuildingsHandling.ClearExisting, blockFilter);
                lines.Add($"Edifici ricostruiti: {spawn.spawnedBuildings}");
            }
            if (openSpace)
            {
                OpenSpaceHost.Result open = OpenSpaceHost.Build(manager);
                lines.Add($"Parchi e spazi aperti: {open.areas} aree, {open.items} oggetti");
            }
        }
        SceneView.RepaintAll();
        return string.Join("\n", lines);
    }

    /// <summary>Ricuoce lo streaming se è attivo (anche se la fase non era spuntata, quando la città era già cotta).</summary>
    private static void RunStreaming(CityManager manager, bool wasBaked, Report report)
    {
        CityConfig config = manager.GetCityConfig();
        if (config == null || config.streaming == null || !config.streaming.enabled)
        {
            report.lines.Add(wasBaked
                ? "Streaming: spento nella config, la città resta nella scena principale"
                : "Streaming: spento nella config, saltato");
            return;
        }
        CityStreamingBaker.Report baked = CityStreamingBaker.Bake(manager);
        report.lines.Add($"Streaming: {baked.objects} oggetti in {baked.cells} scene di cella (salva la scena principale)");
        report.warnings.AddRange(baked.warnings);
        if (baked.cancelled) report.cancelled = true;
    }

    private static void RunStage(CityManager manager, CityData data, CityStyle style, CityBuildStage stage, Report report)
    {
        switch (stage)
        {
            case CityBuildStage.RepairJunctions:
            {
                int segments = data.segments.Count;
                CityGenerationReport planar = CityGenerationPipelineHost.PlanarizeRoads(manager, manager.GetCityConfig());
                int added = data.segments.Count - segments;
                report.lines.Add(added > 0 ? $"Incroci: {added} tratti divisi agli attraversamenti" : "Incroci: rete già connessa");
                AddWarnings(report, planar);
                break;
            }
            case CityBuildStage.RoadMeshes:
            {
                if (data.segments.Count == 0) { report.warnings.Add("Nessuna strada: disegnane qualcuna o usa un generatore."); break; }
                RoadMeshBuildResult roads = CityRoadMeshGenerationHost.Build(manager);
                report.lines.Add($"Strade: {roads.roadsGenerated} tratti, {roads.junctionsGenerated} incroci, " +
                                 $"{roads.crosswalksGenerated} attraversamenti");
                if (!roads.succeeded) report.warnings.AddRange(roads.messages);
                break;
            }
            case CityBuildStage.Blocks:
            {
                List<List<Vector3>> polygons = CityGenerationPipelineHost.DetectBlocks(manager, manager.GetCityConfig());
                if (polygons.Count == 0)
                {
                    report.warnings.Add("Nessun isolato chiuso: le strade devono formare anelli collegati agli incroci.");
                    break;
                }
                manager.BeginBulkEdit("Costruisci città: isolati");
                try { manager.ReplaceBlocks(polygons); }
                finally { manager.EndBulkEdit(); }
                report.lines.Add($"Isolati: {data.blocks.Count}");
                break;
            }
            case CityBuildStage.Zoning:
                AssignZones(manager, data, style, report);
                break;
            case CityBuildStage.Lots:
            {
                int lots = CityGenerationPipelineHost.GenerateLots(manager, manager.GetCityConfig());
                report.lines.Add($"Lotti: {lots}");
                break;
            }
            case CityBuildStage.Terrain:
            {
                if (!data.terrainAwareGeneration)
                {
                    report.lines.Add("Terreno: la città non usa il terreno, saltato");
                    break;
                }
                report.lines.Add(CityBuildingSpawner.ShapeTerrainForCity(manager, out _));
                break;
            }
            case CityBuildStage.Buildings:
            {
                CityBuildingSpawner.SpawnReport spawn = CityBuildingSpawner.SpawnBuildings(
                    manager, CityBuildingSpawner.ExistingBuildingsHandling.ClearExisting);
                report.lines.Add($"Edifici: {spawn.spawnedBuildings}" +
                                 (spawn.modularBuildings > 0 ? $" ({spawn.modularBuildings} modulari)" : string.Empty));
                if (spawn.blocksWithoutPrefabs > 0)
                    report.warnings.Add($"{spawn.blocksWithoutPrefabs} isolati hanno una zona senza edifici (né prefab né kit).");
                if (spawn.blocksWithoutZoning > 0)
                    report.warnings.Add($"{spawn.blocksWithoutZoning} isolati senza zona.");
                break;
            }
            case CityBuildStage.OpenSpace:
            {
                if (manager.GetOpenSpaceSet() == null) { report.lines.Add("Parchi: nessun set nello stile, saltato"); break; }
                OpenSpaceHost.Result open = OpenSpaceHost.Build(manager);
                report.lines.Add($"Parchi e spazi aperti: {open.areas} aree, {open.items} oggetti");
                break;
            }
            case CityBuildStage.OuterGround:
            {
                OuterGroundBuilder.Result ground = OuterGroundBuilder.Rebuild(manager);
                report.lines.Add(ground.message);
                break;
            }
            case CityBuildStage.Furniture:
            {
                if (manager.GetStreetFurnitureSet() == null) { report.lines.Add("Arredo: nessun set nello stile, saltato"); break; }
                if (!StreetFurnitureHost.HasSidewalks(manager))
                {
                    report.warnings.Add("Arredo: le strade non hanno marciapiedi (allarga 'Marciapiede' nei tipi di strada dello stile).");
                    break;
                }
                StreetFurnitureHost.Result furniture = StreetFurnitureHost.Build(manager);
                report.lines.Add($"Arredo: {furniture.placed} oggetti");
                break;
            }
            case CityBuildStage.Traffic:
            {
                if (manager.GetTrafficSet() == null) { report.lines.Add("Traffico: nessun set nello stile, saltato"); break; }
                TrafficHost.Result traffic = TrafficHost.Build(manager);
                report.lines.Add($"Traffico: {traffic.moving} in marcia, {traffic.parked} in sosta");
                break;
            }
        }
    }

    /// <summary>
    /// Zone con le regole dello stile. Senza stile o con le regole disattivate, gli isolati senza zona
    /// ricevono la prima zona disponibile, così che lotti ed edifici abbiano sempre qualcosa da usare.
    /// </summary>
    public static void AssignZones(CityManager manager, CityData data, CityStyle style, Report report)
    {
        Undo.RecordObject(data, "Costruisci città: zone");
        if (style != null && style.zoning != null && style.zoning.enabled && style.zoning.bands.Count > 0)
        {
            CityZoningContext context = CityZoningEngine.ContextFor(data, manager != null ? manager.GetCityConfig() : null);
            CityZoningResult result = CityZoningEngine.Assign(data, style.zoning, context);
            report.lines.Add(result.ToString().Replace("\n", " — "));
            return;
        }

        ZoneType fallback = null;
        if (style != null)
            foreach (ZoneType zone in style.ZoneTypes)
                if (zone != null && !zone.IsOpenSpace) { fallback = zone; break; }
        if (fallback == null)
        {
            List<ZoneType> zones = ZoneTypeEditorUtility.LoadZoneTypes(data);
            if (zones.Count > 0) fallback = zones[0];
        }
        int filled = 0;
        foreach (CityBlock block in data.blocks)
        {
            if (block == null || block.zoning != null || fallback == null) continue;
            block.zoning = fallback;
            filled++;
        }
        report.lines.Add(filled > 0
            ? $"Zone: {filled} isolati senza zona → {fallback.GetDisplayName()} (regole dello stile disattivate)"
            : "Zone: mantenute quelle dipinte a mano");
    }

    private static void AddWarnings(Report report, CityGenerationReport generation)
    {
        if (generation.warnings == null) return;
        foreach (string warning in generation.warnings)
            if (!string.IsNullOrWhiteSpace(warning)) report.warnings.Add(warning);
    }
}
}
