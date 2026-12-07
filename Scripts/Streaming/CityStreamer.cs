using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using BSCCityBuilder.Config;
using BSCCityBuilder.Management;

namespace BSCCityBuilder.Streaming
{
/// <summary>
/// Carica e scarica le scene di cella della città attorno a un punto (il giocatore o la camera, da collegare
/// in <see cref="target"/>). Le distanze sono quelle della config della città (<see cref="CityConfig.streaming"/>);
/// l'indice lo scrive la cottura dello streaming nell'Editor.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("City Builder/City Streamer")]
public sealed class CityStreamer : MonoBehaviour
{
    [Tooltip("Il punto attorno a cui caricare la città (giocatore o camera). Vuoto = la camera principale.")]
    public Transform target;
    [Tooltip("Celle della città. Vuoto = quelle del CityManager su questo oggetto.")]
    public CityStreamingIndex index;
    [Tooltip("Scene caricate o scaricate nello stesso momento: più alto carica prima ma può dare scatti.")]
    [Min(1)] public int maxConcurrentOperations = 2;
    [Tooltip("Ogni quanto ricalcolare le celle necessarie (s).")]
    [Min(0f)] public float refreshInterval = 0.25f;
    [Tooltip("Libera mesh e texture non più usate dopo un certo numero di celle scaricate.")]
    public bool unloadUnusedAssets = true;
    [Min(1)] public int unloadUnusedAssetsEvery = 16;
    [Tooltip("Quando le celle attorno al punto di partenza sono tutte caricate (es. per lasciare cadere il giocatore).")]
    public UnityEvent onReady = new UnityEvent();

    public event Action<CityStreamingCell> CellLoaded;
    public event Action<CityStreamingCell> CellUnloaded;

    /// <summary>Le celle entro la distanza di carico sono tutte caricate (diventa vero una volta e resta).</summary>
    public bool IsReady { get; private set; }
    public CityStreamingSettings Settings => settings;
    public float AverageLoadSeconds => loadsCompleted > 0 ? (float)(loadSeconds / loadsCompleted) : 0f;
    public float MaxLoadSeconds { get; private set; }

    private sealed class Entry
    {
        public CityStreamingCellState state;
        public Scene scene;
        public bool unloadWhenLoaded;
        public bool failed;
        public float startTime;
    }

    private readonly Dictionary<CityStreamingCell, Entry> entries = new Dictionary<CityStreamingCell, Entry>();
    private readonly List<CityStreamingRequest> toLoad = new List<CityStreamingRequest>();
    private readonly List<CityStreamingCell> toUnload = new List<CityStreamingCell>();
    private CityStreamingSettings settings;
    private CityHlod hlod;
    private Func<CityStreamingCell, CityStreamingCellState> stateOf;
    private int operations;
    private int unloadsSinceCleanup;
    private float nextRefresh;
    private double loadSeconds;
    private int loadsCompleted;

    private void OnEnable()
    {
        stateOf = StateOf;
        CityManager manager = GetComponent<CityManager>();
        if (index == null && manager != null) index = manager.GetStreamingIndex();
        CityConfig config = manager != null ? manager.GetCityConfig() : null;
        settings = config != null && config.streaming != null ? config.streaming : new CityStreamingSettings();
        hlod = GetComponentInChildren<CityHlod>(true);

        entries.Clear();
        if (index == null || index.Count == 0) return;
        foreach (CityStreamingCell cell in index.cells)
        {
            if (cell == null || string.IsNullOrEmpty(cell.scenePath)) continue;
            // Celle già aperte (es. aperte nell'Editor prima di Play): contano come caricate.
            Scene scene = SceneManager.GetSceneByPath(cell.scenePath);
            bool loaded = scene.IsValid() && scene.isLoaded;
            entries[cell] = new Entry
            {
                state = loaded ? CityStreamingCellState.Loaded : CityStreamingCellState.Unloaded,
                scene = scene
            };
        }
        nextRefresh = 0f;
    }

    private void Update()
    {
        if (entries.Count == 0 || Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + refreshInterval;
        Refresh();
    }

    /// <summary>Punto seguito: il target, altrimenti la camera principale, altrimenti questo oggetto.</summary>
    public Transform Focus
    {
        get
        {
            if (target != null) return target;
            Camera main = Camera.main;
            return main != null ? main.transform : transform;
        }
    }

    /// <summary>Ricalcola subito le celle necessarie e avvia i caricamenti (normalmente lo fa Update).</summary>
    public void Refresh()
    {
        Transform focus = Focus;
        Vector3 position = focus.position;
        Camera main = Camera.main;
        Vector3 forward = main != null ? main.transform.forward : focus.forward;

        toLoad.Clear();
        toUnload.Clear();
        CityStreamingPlanner.Plan(index, settings, position, forward, stateOf, toLoad, toUnload);
        foreach (CityStreamingCell cell in toUnload) StartUnload(cell);
        foreach (CityStreamingRequest request in toLoad)
        {
            if (operations >= maxConcurrentOperations) break;
            StartLoad(request.cell);
        }

        if (!IsReady && operations == 0 && CityStreamingPlanner.IsAreaReady(index, settings, position, stateOf))
        {
            IsReady = true;
            onReady?.Invoke();
        }
    }

    /// <summary>Stato di una cella. Le celle che non si riescono a caricare contano come caricate (non bloccano).</summary>
    public CityStreamingCellState StateOf(CityStreamingCell cell)
    {
        if (cell == null || !entries.TryGetValue(cell, out Entry entry)) return CityStreamingCellState.Unloaded;
        return entry.failed ? CityStreamingCellState.Loaded : entry.state;
    }

    /// <summary>Quante celle per stato (per il monitor).</summary>
    public void Count(out int loaded, out int loading, out int unloading, out int failed)
    {
        loaded = loading = unloading = failed = 0;
        foreach (Entry entry in entries.Values)
        {
            if (entry.failed) failed++;
            else if (entry.state == CityStreamingCellState.Loaded) loaded++;
            else if (entry.state == CityStreamingCellState.Loading) loading++;
            else if (entry.state == CityStreamingCellState.Unloading) unloading++;
        }
    }

    /// <summary>Celle caricate di un livello (per il monitor).</summary>
    public int LoadedCount(CityStreamingLayer layer)
    {
        int count = 0;
        foreach (KeyValuePair<CityStreamingCell, Entry> pair in entries)
            if (pair.Key.layer == layer && !pair.Value.failed && pair.Value.state == CityStreamingCellState.Loaded) count++;
        return count;
    }

    public int CellCount(CityStreamingLayer layer)
    {
        int count = 0;
        foreach (CityStreamingCell cell in entries.Keys) if (cell.layer == layer) count++;
        return count;
    }

    private void StartLoad(CityStreamingCell cell)
    {
        Entry entry = entries[cell];
        AsyncOperation operation = SceneManager.LoadSceneAsync(cell.scenePath, LoadSceneMode.Additive);
        if (operation == null)
        {
            entry.failed = true;
            Debug.LogWarning("[CityStreamer] Impossibile caricare " + cell.scenePath +
                             ": la scena è nella lista delle scene di build?", this);
            return;
        }
        entry.state = CityStreamingCellState.Loading;
        entry.startTime = Time.realtimeSinceStartup;
        operations++;
        operation.completed += _ => OnLoaded(cell, entry);
    }

    private void OnLoaded(CityStreamingCell cell, Entry entry)
    {
        operations--;
        entry.scene = SceneManager.GetSceneByPath(cell.scenePath);
        entry.state = CityStreamingCellState.Loaded;
        float seconds = Time.realtimeSinceStartup - entry.startTime;
        loadSeconds += seconds;
        loadsCompleted++;
        MaxLoadSeconds = Mathf.Max(MaxLoadSeconds, seconds);
        CellLoaded?.Invoke(cell);
        // Diventata inutile mentre si caricava: si scarica subito.
        if (entry.unloadWhenLoaded && this != null)
        {
            entry.unloadWhenLoaded = false;
            StartUnload(cell);
        }
    }

    private void StartUnload(CityStreamingCell cell)
    {
        if (!entries.TryGetValue(cell, out Entry entry) || entry.failed) return;
        if (entry.state == CityStreamingCellState.Loading)
        {
            entry.unloadWhenLoaded = true;
            return;
        }
        if (entry.state != CityStreamingCellState.Loaded) return;
        if (!entry.scene.IsValid() || !entry.scene.isLoaded)
        {
            entry.state = CityStreamingCellState.Unloaded;
            return;
        }
        AsyncOperation operation = SceneManager.UnloadSceneAsync(entry.scene);
        if (operation == null)
        {
            entry.state = CityStreamingCellState.Unloaded;
            return;
        }
        entry.state = CityStreamingCellState.Unloading;
        operations++;
        // La sagoma torna subito: gli oggetti della cella spariscono solo a scaricamento finito.
        if (hlod != null) hlod.SetReplaced(cell.scenePath, false);
        operation.completed += _ =>
        {
            operations--;
            entry.state = CityStreamingCellState.Unloaded;
            entry.scene = default;
            CellUnloaded?.Invoke(cell);
            if (unloadUnusedAssets && ++unloadsSinceCleanup >= unloadUnusedAssetsEvery)
            {
                unloadsSinceCleanup = 0;
                Resources.UnloadUnusedAssets();
            }
        };
    }

    /// <summary>Scarica tutte le celle caricate (es. uscendo dalla città).</summary>
    public void UnloadAll()
    {
        foreach (CityStreamingCell cell in new List<CityStreamingCell>(entries.Keys)) StartUnload(cell);
    }

    private void OnDrawGizmosSelected()
    {
        CityStreamingIndex cells = index;
        if (cells == null)
        {
            CityManager manager = GetComponent<CityManager>();
            cells = manager != null ? manager.GetStreamingIndex() : null;
        }
        if (cells == null || cells.cells == null) return;
        foreach (CityStreamingCell cell in cells.cells)
        {
            if (cell == null) continue;
            CityStreamingCellState state = Application.isPlaying ? StateOf(cell) : CityStreamingCellState.Unloaded;
            Gizmos.color = !Application.isPlaying ? LayerColor(cell.layer)
                : state == CityStreamingCellState.Loaded ? new Color(0.2f, 0.9f, 0.3f, 0.6f)
                : state == CityStreamingCellState.Unloaded ? new Color(0.5f, 0.5f, 0.5f, 0.15f)
                : new Color(1f, 0.8f, 0.1f, 0.8f);
            Gizmos.DrawWireCube(cell.bounds.center, cell.bounds.size);
        }
    }

    private static Color LayerColor(CityStreamingLayer layer)
    {
        switch (layer)
        {
            case CityStreamingLayer.Base: return new Color(0.4f, 0.6f, 1f, 0.5f);
            case CityStreamingLayer.Buildings: return new Color(1f, 0.6f, 0.2f, 0.5f);
            case CityStreamingLayer.Detail: return new Color(0.3f, 0.9f, 0.4f, 0.5f);
            case CityStreamingLayer.Traffic: return new Color(1f, 0.3f, 0.3f, 0.5f);
            default: return new Color(0.8f, 0.8f, 0.8f, 0.5f);
        }
    }
}
}
