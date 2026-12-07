using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Streaming
{
/// <summary>
/// Livelli dello streaming: ogni livello ha le sue celle e le sue distanze, così l'arredo si carica
/// vicino al giocatore mentre edifici e strade si vedono da lontano.
/// </summary>
public enum CityStreamingLayer
{
    /// <summary>Strade, marciapiedi, suolo: ciò su cui si cammina (con i collider).</summary>
    Base = 0,
    Buildings = 1,
    /// <summary>Arredo urbano e oggetti dei parchi.</summary>
    Detail = 2,
    Traffic = 3,
    /// <summary>Versioni semplificate da lontano (HLOD): sempre caricate.</summary>
    Far = 4
}

[Serializable]
public sealed class CityStreamingLayerSettings
{
    public CityStreamingLayer layer;
    [Tooltip("Il livello resta sempre caricato (le distanze non contano).")]
    public bool alwaysLoaded;
    [Tooltip("Una cella si carica quando il punto seguito è più vicino di così al suo contenuto (m).")]
    [Min(0f)] public float loadDistance = 300f;
    [Tooltip("Una cella caricata si scarica quando il punto seguito è più lontano di così (m). " +
             "Più grande della distanza di carico, così sul bordo non si carica e scarica di continuo.")]
    [Min(0f)] public float unloadDistance = 350f;

    public CityStreamingLayerSettings() { }

    public CityStreamingLayerSettings(CityStreamingLayer layer, float loadDistance, float unloadDistance, bool alwaysLoaded = false)
    {
        this.layer = layer;
        this.loadDistance = loadDistance;
        this.unloadDistance = unloadDistance;
        this.alwaysLoaded = alwaysLoaded;
    }
}

/// <summary>
/// Impostazioni dello streaming della città: griglia delle celle e distanze di ogni livello.
/// </summary>
[Serializable]
public sealed class CityStreamingSettings
{
    /// <summary>Margine minimo tra distanza di scarico e di carico (m).</summary>
    public const float MinHysteresis = 10f;
    public const float MinCellSize = 25f;

    [Tooltip("Divide la città in scene di cella caricate attorno al giocatore.")]
    public bool enabled;
    [Tooltip("Lato della cella (m). Meglio un multiplo di 100: strade e suolo sono già divisi in celle da 100 m.")]
    [Min(MinCellSize)] public float cellSize = 200f;
    public List<CityStreamingLayerSettings> layers = DefaultLayers();
    [Tooltip("Sagome semplificate degli edifici (HLOD), sempre visibili: sostituiscono gli edifici delle celle non caricate.")]
    public bool buildingProxies = true;
    [Tooltip("Dettaglio delle sagome (m): più piccolo segue meglio la forma degli edifici ma fa mesh più pesanti.")]
    [Min(MinProxyResolution)] public float proxyResolution = 2f;

    [Tooltip("Strade, suolo e prati da lontano (HLOD): una mesh per cella con una foto dall'alto, sempre visibile " +
             "finché la cella vera non è caricata.")]
    public bool groundProxies = true;
    [Tooltip("Dettaglio della foto dall'alto (m per pixel). Più piccolo è più nitido ma occupa più memoria.")]
    [Min(MinGroundTexel)] public float groundProxyTexel = 0.5f;

    public const float MinProxyResolution = 0.5f;
    public const float MinGroundTexel = 0.1f;

    public static List<CityStreamingLayerSettings> DefaultLayers()
    {
        return new List<CityStreamingLayerSettings>
        {
            new CityStreamingLayerSettings(CityStreamingLayer.Base, 600f, 700f),
            new CityStreamingLayerSettings(CityStreamingLayer.Buildings, 500f, 600f),
            new CityStreamingLayerSettings(CityStreamingLayer.Detail, 250f, 300f),
            new CityStreamingLayerSettings(CityStreamingLayer.Traffic, 150f, 200f),
            new CityStreamingLayerSettings(CityStreamingLayer.Far, 0f, 0f, true),
        };
    }

    /// <summary>Impostazioni del livello; se mancano, quelle predefinite.</summary>
    public CityStreamingLayerSettings Get(CityStreamingLayer layer)
    {
        if (layers != null)
        {
            foreach (CityStreamingLayerSettings settings in layers)
                if (settings != null && settings.layer == layer) return settings;
        }
        foreach (CityStreamingLayerSettings settings in DefaultLayers())
            if (settings.layer == layer) return settings;
        return new CityStreamingLayerSettings(layer, 300f, 350f);
    }

    /// <summary>
    /// Riporta valori validi: cella non troppo piccola, un'impostazione per livello (aggiunge quelle mancanti,
    /// toglie i doppioni) e distanza di scarico almeno <see cref="MinHysteresis"/> oltre quella di carico.
    /// </summary>
    public void Validate()
    {
        if (float.IsNaN(cellSize) || cellSize < MinCellSize) cellSize = MinCellSize;
        if (float.IsNaN(proxyResolution) || proxyResolution < MinProxyResolution) proxyResolution = MinProxyResolution;
        if (float.IsNaN(groundProxyTexel) || groundProxyTexel < MinGroundTexel) groundProxyTexel = MinGroundTexel;
        if (layers == null) layers = new List<CityStreamingLayerSettings>();

        // A parità di livello resta la prima impostazione.
        var seen = new HashSet<CityStreamingLayer>();
        var kept = new List<CityStreamingLayerSettings>();
        foreach (CityStreamingLayerSettings settings in layers)
        {
            if (settings != null && Enum.IsDefined(typeof(CityStreamingLayer), settings.layer) && seen.Add(settings.layer))
                kept.Add(settings);
        }
        layers.Clear();
        layers.AddRange(kept);
        foreach (CityStreamingLayerSettings defaults in DefaultLayers())
        {
            if (!seen.Contains(defaults.layer)) layers.Add(defaults);
        }
        layers.Sort((a, b) => a.layer.CompareTo(b.layer));

        foreach (CityStreamingLayerSettings settings in layers)
        {
            if (float.IsNaN(settings.loadDistance) || settings.loadDistance < 0f) settings.loadDistance = 0f;
            if (float.IsNaN(settings.unloadDistance) || settings.unloadDistance < settings.loadDistance + MinHysteresis)
                settings.unloadDistance = settings.loadDistance + MinHysteresis;
        }
    }
}
}
