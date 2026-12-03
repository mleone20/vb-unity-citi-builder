using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Config;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using Debug = UnityEngine.Debug;

namespace BSCCityBuilder.Editor.Plugins
{
public enum CityPipelineStepStatus
{
    NotRun,
    Done,
    /// <summary>Eseguito, ma un passo precedente o la configurazione sono cambiati dopo.</summary>
    Stale,
    Skipped,
    Failed
}

/// <summary>Esito dell'ultima esecuzione di un passo.</summary>
[Serializable]
public class CityPipelineStepRecord
{
    public string id;
    public string displayName;
    public CityPipelineStepStatus status;
    public double durationMs;
    public int nodes;
    public int segments;
    public int blocks;
    public int lots;
    public string error;
    public List<string> warnings = new List<string>();
    public bool expanded;
}

/// <summary>
/// Stato della pipeline mostrato dalla finestra: un record per passo, l'impronta
/// della configurazione usata e i problemi di qualità dell'ultima esecuzione.
/// </summary>
[Serializable]
public class CityPipelineSession
{
    public List<CityPipelineStepRecord> records = new List<CityPipelineStepRecord>();
    public string pipelineKey;
    public int configHash;
    public bool configHashValid;
    public List<CityValidationIssue> issues = new List<CityValidationIssue>();
    public bool hasValidated;

    /// <summary>Allinea i record ai passi, conservando gli esiti dei passi con lo stesso id.</summary>
    public void Sync(IList<ICityPipelineStep> steps, string key)
    {
        if (key != pipelineKey)
        {
            pipelineKey = key;
            configHashValid = false;
        }
        var previous = new Dictionary<string, CityPipelineStepRecord>();
        for (int i = 0; i < records.Count; i++)
            if (records[i] != null && !string.IsNullOrEmpty(records[i].id)) previous[records[i].id] = records[i];

        var synced = new List<CityPipelineStepRecord>(steps.Count);
        for (int i = 0; i < steps.Count; i++)
        {
            CityPipelineStepRecord record;
            if (!previous.TryGetValue(steps[i].Id, out record))
                record = new CityPipelineStepRecord { id = steps[i].Id };
            record.displayName = steps[i].DisplayName;
            synced.Add(record);
        }
        records = synced;
    }

    public int IndexOf(string stepId)
    {
        for (int i = 0; i < records.Count; i++)
            if (records[i].id == stepId) return i;
        return -1;
    }

    /// <summary>Segna come da rifare i passi già eseguiti a partire da <paramref name="index"/>.</summary>
    public void MarkStaleFrom(int index)
    {
        for (int i = Mathf.Max(0, index); i < records.Count; i++)
        {
            if (records[i].status == CityPipelineStepStatus.Done ||
                records[i].status == CityPipelineStepStatus.Skipped)
            {
                records[i].status = CityPipelineStepStatus.Stale;
            }
        }
    }

    public bool AnyRun()
    {
        for (int i = 0; i < records.Count; i++)
            if (records[i].status != CityPipelineStepStatus.NotRun) return true;
        return false;
    }
}

public sealed class CityPipelineRunOptions
{
    /// <summary>Mostra la barra di avanzamento modale.</summary>
    public bool showProgress = true;
    /// <summary>False per i dati temporanei: la cronologia Undo del CityData viene svuotata.</summary>
    public bool recordUndo = true;
    public string undoName = "Run City Pipeline";
    /// <summary>Eseguito sul CityData prima del primo passo, nello stesso gruppo Undo.</summary>
    public Action<CityData> beforeSteps;
}

/// <summary>
/// Esegue la pipeline del plugin process attivo, intera o da un passo qualsiasi,
/// misurando tempi e conteggi di ogni passo.
/// </summary>
public static class CityPipelineRunner
{
    /// <summary>
    /// Passi del plugin process attivo: quelli dichiarati (ICityPipelineContributor),
    /// un passo unico per i plugin che non li dichiarano, oppure la pipeline standard.
    /// </summary>
    public static List<ICityPipelineStep> ResolveSteps(
        CityGenerationContext context, out string pipelineKey, out bool monolithic)
    {
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
        string processId = settings.GetActivePluginId(CityPluginCategory.Process);
        ICityProcessPlugin process = CityPluginRegistry.Create<ICityProcessPlugin>(CityPluginCategory.Process, processId);
        monolithic = false;

        List<ICityPipelineStep> steps;
        if (process == null)
        {
            processId = "standard";
            steps = CityGenerationPipelineHost.CreateDefaultSteps(settings);
        }
        else
        {
            (process as ICityPlugin)?.Initialize(context);
            ICityPipelineContributor contributor = process as ICityPipelineContributor;
            if (contributor != null)
            {
                steps = new List<ICityPipelineStep>(contributor.CreatePipelineSteps(context) ?? new ICityPipelineStep[0]);
            }
            else
            {
                monolithic = true;
                steps = new List<ICityPipelineStep>
                {
                    new MonolithicProcessPipelineStep(process, "Generazione completa (plugin)")
                };
            }
        }

        steps.RemoveAll(step => step == null);
        // Sort stabile: a parità di Order resta l'ordine dichiarato.
        var indexed = new List<KeyValuePair<int, ICityPipelineStep>>();
        for (int i = 0; i < steps.Count; i++) indexed.Add(new KeyValuePair<int, ICityPipelineStep>(i, steps[i]));
        indexed.Sort((a, b) =>
        {
            int order = a.Value.Order.CompareTo(b.Value.Order);
            return order != 0 ? order : a.Key.CompareTo(b.Key);
        });
        steps.Clear();
        for (int i = 0; i < indexed.Count; i++) steps.Add(indexed[i].Value);

        var ids = new List<string>(steps.Count);
        for (int i = 0; i < steps.Count; i++) ids.Add(steps[i].Id);
        pipelineKey = processId + ":" + string.Join(",", ids);
        return steps;
    }

    /// <summary>Allinea la sessione ai passi attuali senza eseguire nulla.</summary>
    public static bool SyncSession(CityManager manager, CityConfig config, CityPipelineSession session)
    {
        CityGenerationContext context = CityGenerationPipelineHost.CreateContext(manager, config);
        List<ICityPipelineStep> steps = ResolveSteps(context, out string key, out bool monolithic);
        session.Sync(steps, key);
        return monolithic;
    }

    /// <summary>
    /// Esegue i passi da <paramref name="fromIndex"/> a <paramref name="toIndex"/>
    /// (inclusi; -1 = fino alla fine). I passi successivi già eseguiti diventano "da rifare".
    /// </summary>
    public static CityGenerationReport Run(
        CityManager manager,
        CityConfig config,
        CityPipelineSession session,
        int fromIndex,
        int toIndex,
        CityPipelineRunOptions options = null)
    {
        CityGenerationContext context = CityGenerationPipelineHost.CreateContext(manager, config);
        List<ICityPipelineStep> steps = ResolveSteps(context, out string key, out _);
        return Run(context, steps, key, session, fromIndex, toIndex, options);
    }

    /// <summary>Come sopra, con passi espliciti (pipeline personalizzate e test).</summary>
    public static CityGenerationReport Run(
        CityGenerationContext context,
        IList<ICityPipelineStep> stepList,
        string pipelineKey,
        CityPipelineSession session,
        int fromIndex,
        int toIndex,
        CityPipelineRunOptions options = null)
    {
        options = options ?? new CityPipelineRunOptions();
        var total = new CityGenerationReport { warnings = new List<string>() };
        CityManager manager = context != null ? context.manager : null;
        CityConfig config = context != null ? context.config : null;
        if (manager == null || context.cityData == null)
        {
            total.warnings.Add("CityManager o CityData non assegnati.");
            return total;
        }

        var steps = new List<ICityPipelineStep>(stepList ?? new ICityPipelineStep[0]);
        steps.RemoveAll(step => step == null);
        session.Sync(steps, pipelineKey);
        if (steps.Count == 0)
        {
            total.warnings.Add("La pipeline non contiene passi.");
            return total;
        }
        fromIndex = Mathf.Clamp(fromIndex, 0, steps.Count - 1);
        toIndex = toIndex < 0 ? steps.Count - 1 : Mathf.Clamp(toIndex, fromIndex, steps.Count - 1);

        Func<CityGenerationReport> body = () =>
            RunCore(manager, config, session, context, steps, fromIndex, toIndex, options, total);
        total = options.showProgress
            ? CityGenerationProgress.Run("Pipeline città", "Preparazione...", body)
            : body();

        if (!options.recordUndo) Undo.ClearUndo(context.cityData);
        SceneView.RepaintAll();
        return total;
    }

    private static CityGenerationReport RunCore(
        CityManager manager,
        CityConfig config,
        CityPipelineSession session,
        CityGenerationContext context,
        List<ICityPipelineStep> steps,
        int fromIndex,
        int toIndex,
        CityPipelineRunOptions options,
        CityGenerationReport total)
    {
        CityData data = context.cityData;
        int lastExecuted = fromIndex - 1;
        manager.BeginBulkEdit(options.undoName);
        try
        {
            options.beforeSteps?.Invoke(data);
            for (int i = fromIndex; i <= toIndex; i++)
            {
                ICityPipelineStep step = steps[i];
                CityPipelineStepRecord record = session.records[i];
                CityGenerationProgress.Report(
                    (float)(i - fromIndex) / (toIndex - fromIndex + 1),
                    "Passo " + (i + 1) + " di " + steps.Count + ": " + step.DisplayName);

                record.error = null;
                record.warnings = new List<string>();
                lastExecuted = i;
                Stopwatch watch = Stopwatch.StartNew();
                bool failed = false;
                if (!step.CanExecute(context))
                {
                    record.status = CityPipelineStepStatus.Skipped;
                    record.warnings.Add("Passo disattivato o non eseguibile con la configurazione attuale.");
                }
                else
                {
                    try
                    {
                        CityGenerationReport report = step.Execute(context);
                        total.Merge(report);
                        if (report.warnings != null) record.warnings.AddRange(report.warnings);
                        record.status = CityPipelineStepStatus.Done;
                    }
                    catch (Exception exception)
                    {
                        record.status = CityPipelineStepStatus.Failed;
                        record.error = exception.Message;
                        total.warnings.Add("Errore nel passo '" + step.DisplayName + "': " + exception.Message);
                        Debug.LogException(exception);
                        failed = true;
                    }
                }
                record.durationMs = watch.Elapsed.TotalMilliseconds;
                record.nodes = data.nodes.Count;
                record.segments = data.segments.Count;
                record.blocks = data.blocks.Count;
                record.lots = data.lots.Count;
                record.expanded = failed;
                if (failed) break;
            }
        }
        finally
        {
            manager.EndBulkEdit();
        }

        session.MarkStaleFrom(lastExecuted + 1);
        if (fromIndex == 0)
        {
            session.configHash = ComputeConfigHash(config);
            session.configHashValid = true;
        }
        session.issues = CityGenerationValidator.Collect(data);
        session.hasValidated = true;
        return total;
    }

    /// <summary>Impronta della configurazione, per accorgersi delle modifiche.</summary>
    public static int ComputeConfigHash(CityConfig config)
    {
        if (config == null) return 0;
        string json = EditorJsonUtility.ToJson(config);
        unchecked
        {
            // FNV-1a: stabile tra le sessioni, a differenza di string.GetHashCode.
            int hash = (int)2166136261;
            for (int i = 0; i < json.Length; i++) hash = (hash ^ json[i]) * 16777619;
            return hash;
        }
    }
}
}
