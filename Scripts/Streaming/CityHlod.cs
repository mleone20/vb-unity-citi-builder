using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BSCCityBuilder.Streaming
{
/// <summary>
/// Sagome semplificate degli edifici (HLOD), una mesh per cella, sempre nella scena principale. Ogni sagoma
/// si nasconde quando la scena di cella che sostituisce è caricata e ricompare quando viene scaricata.
/// La scrive la cottura dello streaming; nell'Editor segue anche le celle aperte a mano.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class CityHlod : MonoBehaviour
{
    [Serializable]
    public sealed class Proxy
    {
        /// <summary>Scena di cella sostituita da questa sagoma.</summary>
        public string scenePath;
        public Vector2Int coord;
        public Renderer renderer;
    }

    public List<Proxy> proxies = new List<Proxy>();

    private readonly Dictionary<string, Proxy> byPath = new Dictionary<string, Proxy>();

    private void OnEnable()
    {
        Rebuild();
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        RefreshFromScenes();
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => SetReplaced(scene.path, true);
    private void OnSceneUnloaded(Scene scene) => SetReplaced(scene.path, false);

    /// <summary>Rilegge l'elenco delle sagome (dopo averlo cambiato da codice).</summary>
    public void Rebuild()
    {
        byPath.Clear();
        foreach (Proxy proxy in proxies)
            if (proxy != null && !string.IsNullOrEmpty(proxy.scenePath)) byPath[proxy.scenePath] = proxy;
    }

    /// <summary>
    /// Nasconde la sagoma della cella <paramref name="scenePath"/> (la cella vera è caricata) o la mostra.
    /// Usa <see cref="Renderer.forceRenderingOff"/>: non finisce nella scena salvata.
    /// </summary>
    public void SetReplaced(string scenePath, bool replaced)
    {
        if (string.IsNullOrEmpty(scenePath) || !byPath.TryGetValue(scenePath, out Proxy proxy)) return;
        if (proxy.renderer != null) proxy.renderer.forceRenderingOff = replaced;
    }

    /// <summary>Allinea tutte le sagome alle scene di cella aperte in questo momento.</summary>
    public void RefreshFromScenes()
    {
        foreach (Proxy proxy in proxies)
        {
            if (proxy == null || proxy.renderer == null) continue;
            Scene scene = SceneManager.GetSceneByPath(proxy.scenePath);
            proxy.renderer.forceRenderingOff = scene.IsValid() && scene.isLoaded;
        }
    }

    public bool IsReplaced(string scenePath) =>
        byPath.TryGetValue(scenePath ?? string.Empty, out Proxy proxy) && proxy.renderer != null && proxy.renderer.forceRenderingOff;
}
}
