using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using BSCCityBuilder.Streaming;

namespace BSCCityBuilder.Editor.Streaming
{
/// <summary>Un oggetto lasciato nella scena principale perché collegato a qualcosa che non viene spostato.</summary>
public sealed class CityStreamingPinned
{
    public GameObject gameObject;
    public string reason;
}

/// <summary>
/// Riferimenti tra oggetti della scena e streaming. Unity non salva i riferimenti tra scene diverse: un campo
/// che punta a un oggetto finito in un'altra scena di cella (o rimasto nella scena principale) diventerebbe vuoto.
/// <list type="bullet">
/// <item>Oggetti che si riferiscono tra loro finiscono nella stessa cella (del livello più persistente, al
/// centro dell'ingombro del gruppo).</item>
/// <item>Oggetti collegati a qualcosa che resta nella scena principale (in un verso o nell'altro) restano anche
/// loro nella scena principale, con tutto il loro gruppo.</item>
/// </list>
/// Si guardano i campi serializzati di tutti i componenti delle scene indicate.
/// </summary>
public static class CityStreamingReferences
{
    /// <summary>Un riferimento trovato: da quale componente e campo, verso quale oggetto.</summary>
    public struct Link
    {
        public Component from;
        public string property;
        public Transform to;
    }

    /// <summary>Tutti i riferimenti dei componenti delle scene verso oggetti di scena (non asset).</summary>
    public static List<Link> FindSceneLinks(IEnumerable<Scene> scenes)
    {
        var links = new List<Link>();
        foreach (Scene scene in scenes)
        {
            if (!scene.IsValid() || !scene.isLoaded) continue;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Component component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component is Transform) continue;
                using (var serialized = new SerializedObject(component))
                {
                    SerializedProperty property = serialized.GetIterator();
                    while (property.Next(true))
                    {
                        if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        Object target = property.objectReferenceValue;
                        if (target == null || EditorUtility.IsPersistent(target)) continue;
                        Transform to = target is GameObject go ? go.transform : target is Component c ? c.transform : null;
                        if (to == null) continue;
                        links.Add(new Link { from = component, property = property.propertyPath, to = to });
                    }
                }
            }
        }
        return links;
    }

    /// <summary>
    /// Applica le regole ai riferimenti: unisce nella stessa cella gli oggetti collegati e toglie da
    /// <paramref name="units"/> quelli da lasciare nella scena principale (aggiunti a <paramref name="pinned"/>).
    /// Restituisce il numero di gruppi di più oggetti tenuti insieme.
    /// </summary>
    public static int Resolve(List<CityStreamingUnit> units, IList<Link> links, float cellSize, List<CityStreamingPinned> pinned)
    {
        if (units == null || units.Count == 0) return 0;
        links ??= new List<Link>();
        var indexOf = new Dictionary<Transform, int>();
        for (int i = 0; i < units.Count; i++)
            if (units[i].gameObject != null) indexOf[units[i].gameObject.transform] = i;
        var ownerCache = new Dictionary<Transform, int>();
        int Owner(Transform t)
        {
            if (ownerCache.TryGetValue(t, out int cached)) return cached;
            int owner = indexOf.TryGetValue(t, out int self) ? self : t.parent != null ? Owner(t.parent) : -1;
            ownerCache[t] = owner;
            return owner;
        }

        var parent = new int[units.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        var reasons = new string[units.Count];
        for (int i = 0; i < units.Count; i++)
        {
            Component generator = units[i].gameObject != null ? GeneratorOf(units[i].gameObject.transform) : null;
            if (generator != null)
                reasons[i] = $"è creato da \"{PathOf(generator.transform)}\" ({generator.GetType().Name}), che lo ricrea se manca";
        }
        foreach (Link link in links)
        {
            if (link.from == null || link.to == null) continue;
            int from = Owner(link.from.transform), to = Owner(link.to);
            if (from == to) continue;
            if (from >= 0 && to >= 0) parent[Find(from)] = Find(to);
            else if (from >= 0)
                reasons[from] ??= $"si riferisce a \"{PathOf(link.to)}\" ({link.from.GetType().Name}.{link.property}), che resta nella scena principale";
            else
                reasons[to] ??= $"è riferito da \"{PathOf(link.from.transform)}\" ({link.from.GetType().Name}.{link.property}), che resta nella scena principale";
        }

        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < units.Count; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out List<int> members)) groups[root] = members = new List<int>();
            members.Add(i);
        }

        var keep = new bool[units.Count];
        int merged = 0;
        foreach (List<int> members in groups.Values)
        {
            int pinnedAt = members.FindIndex(i => reasons[i] != null);
            if (pinnedAt >= 0)
            {
                int anchor = members[pinnedAt];
                foreach (int i in members)
                {
                    pinned?.Add(new CityStreamingPinned
                    {
                        gameObject = units[i].gameObject,
                        reason = reasons[i] ?? $"è collegato a \"{units[anchor].gameObject.name}\", che resta nella scena principale"
                    });
                }
                continue;
            }
            foreach (int i in members) keep[i] = true;
            if (members.Count < 2) continue;

            // Stessa cella per tutti: il livello che resta caricato più a lungo (il primo), al centro del gruppo.
            merged++;
            CityStreamingLayer layer = units[members[0]].layer;
            Bounds bounds = units[members[0]].bounds;
            foreach (int i in members)
            {
                if (units[i].layer < layer) layer = units[i].layer;
                bounds.Encapsulate(units[i].bounds);
            }
            Vector2Int cell = CityStreamingGrid.CellOf(bounds.center, cellSize);
            foreach (int i in members)
            {
                units[i].layer = layer;
                units[i].cell = cell;
            }
        }

        var remaining = new List<CityStreamingUnit>(units.Count);
        for (int i = 0; i < units.Count; i++) if (keep[i]) remaining.Add(units[i]);
        units.Clear();
        units.AddRange(remaining);
        return merged;
    }

    /// <summary>
    /// Componenti che tengono i loro oggetti generati come figli e li ricreano se non li trovano (per esempio le
    /// strade di una Spline di GeNa): quei figli devono restare nella scena del generatore, altrimenti dopo la
    /// cottura il generatore ne crea una seconda copia nella scena principale.
    /// </summary>
    public static readonly List<string> GeneratorTypes = new List<string> { "GeNa.Core.Spline" };

    /// <summary>Il generatore (vedi <see cref="GeneratorTypes"/>) tra gli antenati dell'oggetto, se c'è.</summary>
    public static Component GeneratorOf(Transform t)
    {
        for (Transform p = t != null ? t.parent : null; p != null; p = p.parent)
        foreach (Component component in p.GetComponents<Component>())
        {
            if (component == null) continue;
            string type = component.GetType().FullName;
            foreach (string generator in GeneratorTypes)
                if (type == generator) return component;
        }
        return null;
    }

    private static string PathOf(Transform t)
    {
        string path = t.name;
        for (Transform p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
        return path;
    }
}
}
