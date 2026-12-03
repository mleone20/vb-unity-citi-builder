using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Anteprima leggera della generazione: esegue la pipeline fino a isolati e
/// zoning (opzionalmente lotti) su un CityData temporaneo, mai salvato, e la
/// disegna nella Scene View. La città reale non viene toccata.
/// </summary>
public sealed class CityLivePreview : IDisposable
{
    private GameObject host;
    private CityManager manager;
    private CityData data;
    private Vector3[] roadLines = new Vector3[0];
    private readonly List<KeyValuePair<Color, Vector3[]>> blockLines = new List<KeyValuePair<Color, Vector3[]>>();
    private Vector3[] lotLines = new Vector3[0];

    public CityPipelineSession Session { get; } = new CityPipelineSession();
    public CityData Data => data;
    public bool HasResult { get; private set; }
    public double DurationMs { get; private set; }
    public string Error { get; private set; }
    public int ConfigHash { get; private set; }

    /// <summary>
    /// Rigenera l'anteprima partendo da una città vuota con le impostazioni di
    /// <paramref name="source"/>. Restituisce false se la pipeline non lo consente.
    /// </summary>
    public bool Generate(CityManager source, CityConfig config, bool includeLots)
    {
        Error = null;
        CityData sourceData = source != null ? source.GetCityData() : null;
        if (sourceData == null || config == null)
        {
            Error = "Servono un CityManager con CityData e una configurazione.";
            return false;
        }

        EnsureHost();
        if (data != null) Object.DestroyImmediate(data);
        data = sourceData.Clone();
        data.Clear();
        data.name = "City Preview Data";
        data.hideFlags = HideFlags.HideAndDontSave;
        manager.SetCityData(data);
        manager.SetCityConfig(config);

        CityGenerationContext context = CityGenerationPipelineHost.CreateContext(manager, config);
        List<ICityPipelineStep> steps = CityPipelineRunner.ResolveSteps(context, out string key, out bool monolithic);
        Session.Sync(steps, key);
        if (monolithic)
        {
            Error = "Il plugin process attivo non dichiara i suoi passi: l'anteprima non è disponibile.";
            HasResult = false;
            return false;
        }

        int stopIndex = Session.IndexOf(includeLots ? CityStandardPipeline.LotsId : CityStandardPipeline.ZoningId);
        if (stopIndex < 0) stopIndex = Session.IndexOf(CityStandardPipeline.BlocksId);
        if (stopIndex < 0)
        {
            Error = "La pipeline non ha un passo di rilevamento isolati: l'anteprima non è disponibile.";
            HasResult = false;
            return false;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        CityGenerationReport report = CityPipelineRunner.Run(manager, config, Session, 0, stopIndex,
            new CityPipelineRunOptions { showProgress = false, recordUndo = false, undoName = "City Preview" });
        DurationMs = watch.Elapsed.TotalMilliseconds;
        ConfigHash = CityPipelineRunner.ComputeConfigHash(config);

        for (int i = 0; i <= stopIndex; i++)
        {
            if (Session.records[i].status == CityPipelineStepStatus.Failed)
            {
                Error = Session.records[i].displayName + ": " + Session.records[i].error;
                break;
            }
        }

        BuildCache();
        HasResult = true;
        return Error == null;
    }

    /// <summary>Indice del primo passo che lavora sugli isolati (quello da cui riparte "Applica").</summary>
    public int BlocksStepIndex => Session.IndexOf(CityStandardPipeline.BlocksId);

    public string Summary
    {
        get
        {
            if (!HasResult || data == null) return "Nessuna anteprima.";
            return data.nodes.Count + " nodi · " + data.segments.Count + " segmenti · " +
                   data.blocks.Count + " isolati" + (data.lots.Count > 0 ? " · " + data.lots.Count + " lotti" : "") +
                   "  —  " + DurationMs.ToString("F0") + " ms";
        }
    }

    public void Draw()
    {
        if (!HasResult) return;
        var previousZTest = Handles.zTest;
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;

        for (int i = 0; i < blockLines.Count; i++)
        {
            Color zone = blockLines[i].Key;
            Handles.color = new Color(zone.r, zone.g, zone.b, 0.9f);
            Handles.DrawLines(blockLines[i].Value);
        }
        if (lotLines.Length > 0)
        {
            Handles.color = new Color(1f, 1f, 1f, 0.45f);
            Handles.DrawLines(lotLines);
        }
        Handles.color = new Color(0.2f, 0.85f, 1f, 1f);
        Handles.DrawLines(roadLines);

        Handles.zTest = previousZTest;
    }

    private void BuildCache()
    {
        var roads = new List<Vector3>();
        Vector3 lift = Vector3.up * 0.1f;
        for (int i = 0; i < data.segments.Count; i++)
        {
            CitySegment segment = data.segments[i];
            if (segment == null) continue;
            List<Vector3> points = CityRoadGeometry.SampleSegment(data, segment, 8);
            for (int p = 0; p + 1 < points.Count; p++)
            {
                roads.Add(points[p] + lift);
                roads.Add(points[p + 1] + lift);
            }
        }
        roadLines = roads.ToArray();

        blockLines.Clear();
        var byColor = new Dictionary<Color, List<Vector3>>();
        Vector3 blockLift = Vector3.up * 0.05f;
        for (int i = 0; i < data.blocks.Count; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null) continue;
            List<Vector3> outline = block.buildableVertices != null && block.buildableVertices.Count >= 3
                ? block.buildableVertices
                : block.vertices;
            if (outline == null || outline.Count < 3) continue;
            Color color = block.zoning != null ? block.zoning.zoneColor : new Color(0.7f, 0.7f, 0.7f);
            if (!byColor.TryGetValue(color, out List<Vector3> lines))
            {
                lines = new List<Vector3>();
                byColor[color] = lines;
            }
            for (int v = 0; v < outline.Count; v++)
            {
                lines.Add(outline[v] + blockLift);
                lines.Add(outline[(v + 1) % outline.Count] + blockLift);
            }
        }
        foreach (KeyValuePair<Color, List<Vector3>> entry in byColor)
            blockLines.Add(new KeyValuePair<Color, Vector3[]>(entry.Key, entry.Value.ToArray()));

        var lots = new List<Vector3>();
        for (int i = 0; i < data.lots.Count; i++)
        {
            CityLot lot = data.lots[i];
            if (lot == null || lot.vertices == null || lot.vertices.Count < 3) continue;
            for (int v = 0; v < lot.vertices.Count; v++)
            {
                lots.Add(lot.vertices[v] + blockLift);
                lots.Add(lot.vertices[(v + 1) % lot.vertices.Count] + blockLift);
            }
        }
        lotLines = lots.ToArray();
    }

    private void EnsureHost()
    {
        if (host != null && manager != null) return;
        host = new GameObject("City Builder Preview") { hideFlags = HideFlags.HideAndDontSave };
        // Inattivo: niente OnEnable/OnDrawGizmos, la vista la disegna Draw().
        host.SetActive(false);
        manager = host.AddComponent<CityManager>();
        manager.SetSceneVisualization(false, false, false);
    }

    public void Dispose()
    {
        HasResult = false;
        if (host != null) Object.DestroyImmediate(host);
        if (data != null) Object.DestroyImmediate(data);
        host = null;
        manager = null;
        data = null;
    }
}
}
