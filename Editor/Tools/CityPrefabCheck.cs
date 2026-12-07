using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;

namespace BSCCityBuilder.Editor.Tools
{
/// <summary>Che uso fa la città di un prefab: cambia cosa conviene controllare.</summary>
public enum CityPrefabRole
{
    Building,
    Furniture,
    Vehicle,
    ParkObject
}

/// <summary>Un problema di un prefab. <see cref="severe"/>: dà errori o avvisi in console, o si vede sbagliato.</summary>
public readonly struct CityPrefabIssue
{
    public readonly string message;
    public readonly bool severe;

    public CityPrefabIssue(string message, bool severe)
    {
        this.message = message;
        this.severe = severe;
    }

    public override string ToString() => message;
}

/// <summary>
/// Controllo dei prefab prima di usarli nella città: collider che danno avvisi a ogni costruzione, script mancanti,
/// Rigidbody che in Play fanno cadere gli oggetti, pivot non a terra, misure strane per il ruolo, asse del davanti.
/// </summary>
public static class CityPrefabCheck
{
    /// <summary>Limite di poligoni di un collider convesso in PhysX.</summary>
    public const int ConvexPolygonLimit = 256;

    // Esito della cottura per mesh: cuocere costa, e la stessa mesh compare in molti prefab.
    private static readonly Dictionary<UnityEngine.Mesh, bool> convexOk = new Dictionary<UnityEngine.Mesh, bool>();

    public static List<CityPrefabIssue> Check(GameObject prefab, CityPrefabRole role, PrefabForward forward = PrefabForward.PlusZ)
    {
        var issues = new List<CityPrefabIssue>();
        if (prefab == null) return issues;

        int missing = 0;
        foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
        if (missing > 0)
            issues.Add(new CityPrefabIssue($"{missing} script mancant{(missing == 1 ? "e" : "i")}: avvisi in console a ogni costruzione.", true));

        bool hasCollider = false;
        foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true))
        {
            hasCollider = true;
            if (!(collider is MeshCollider meshCollider)) continue;
            if (meshCollider.sharedMesh == null)
            {
                issues.Add(new CityPrefabIssue($"MeshCollider '{collider.name}' senza mesh: non blocca niente.", true));
                continue;
            }
            if (meshCollider.convex && !ConvexHullFits(meshCollider))
                issues.Add(new CityPrefabIssue($"Collider convesso '{collider.name}' oltre {ConvexPolygonLimit} poligoni: Unity avvisa " +
                                               "a ogni costruzione e usa una forma parziale. Usa un altro prefab o semplifica il collider.", true));
        }

        foreach (Rigidbody body in prefab.GetComponentsInChildren<Rigidbody>(true))
        {
            if (body.isKinematic) continue;
            issues.Add(new CityPrefabIssue($"Rigidbody non cinematico su '{body.name}': in Play l'oggetto cade o viene spinto via.", true));
            break;
        }

        if (!CityStylePrefabUtility.TryMeasure(prefab, out Bounds bounds))
        {
            issues.Add(new CityPrefabIssue("Nessuna mesh visibile: nella città non si vede niente.", true));
            return issues;
        }

        if (bounds.min.y > 0.25f)
            issues.Add(new CityPrefabIssue($"Il pivot non è alla base: l'oggetto galleggia di {bounds.min.y:0.##} m.", true));
        else if (bounds.min.y < -0.25f && role != CityPrefabRole.Building)
            issues.Add(new CityPrefabIssue($"Il pivot non è alla base: l'oggetto affonda di {-bounds.min.y:0.##} m.", false));

        float footprint = Mathf.Max(bounds.size.x, bounds.size.z);
        switch (role)
        {
            case CityPrefabRole.Vehicle:
            {
                if (footprint < 2f || footprint > 25f)
                    issues.Add(new CityPrefabIssue($"Lungo {footprint:0.#} m: non sembra un veicolo (scala del prefab?).", true));
                string mismatch = ForwardMismatch(bounds, forward, "il muso");
                if (mismatch != null) issues.Add(new CityPrefabIssue(mismatch, true));
                break;
            }
            case CityPrefabRole.Furniture:
                if (bounds.size.y > 15f)
                    issues.Add(new CityPrefabIssue($"Alto {bounds.size.y:0.#} m: tanto per un oggetto di arredo (scala del prefab?).", false));
                if (footprint > 6f)
                    issues.Add(new CityPrefabIssue($"Largo {footprint:0.#} m: occupa tutto il marciapiede.", false));
                break;
        }

        if (!hasCollider && role != CityPrefabRole.ParkObject)
            issues.Add(new CityPrefabIssue("Nessun collider: in gioco ci si passa attraverso.", false));
        return issues;
    }

    /// <summary>
    /// Avviso se il prefab è chiaramente più lungo sull'altro asse orizzontale rispetto a quello del davanti
    /// (es. auto lunga su X con il muso dichiarato su +Z). Null se va bene.
    /// </summary>
    public static string ForwardMismatch(Bounds bounds, PrefabForward forward, string front)
    {
        bool alongX = PrefabForwardUtility.AlongX(forward);
        float length = alongX ? bounds.size.x : bounds.size.z;
        float width = alongX ? bounds.size.z : bounds.size.x;
        if (width <= length * 1.3f) return null;
        string axes = alongX ? "+Z o −Z" : "+X o −X";
        return $"È più lungo su {(alongX ? "Z" : "X")} ({width:0.#} m) che su {(alongX ? "X" : "Z")} ({length:0.#} m): " +
               $"{front} è probabilmente verso {axes}. Cambia \"verso\" nelle impostazioni del gruppo.";
    }

    /// <summary>
    /// Cuoce il collider come fa la fisica: se il guscio convesso supera il limite, Unity lo segnala (lo stesso avviso
    /// che darebbe a ogni costruzione). Il risultato è in cache per mesh.
    /// </summary>
    public static bool ConvexHullFits(MeshCollider collider)
    {
        UnityEngine.Mesh mesh = collider.sharedMesh;
        if (mesh == null) return true;
        if (convexOk.TryGetValue(mesh, out bool ok)) return ok;
        ok = true;
        void Listen(string message, string stack, LogType type)
        {
            if (type == LogType.Warning && message.Contains("maximum polygons limit")) ok = false;
        }
        Application.logMessageReceived += Listen;
        try { Physics.BakeMesh(mesh.GetEntityId(), true, collider.cookingOptions); }
        catch (System.Exception) { /* la mesh non si può cuocere qui: nessun giudizio */ }
        finally { Application.logMessageReceived -= Listen; }
        convexOk[mesh] = ok;
        return ok;
    }

    /// <summary>Riassunto per una lista di prefab: "Nome: problema", i gravi prima.</summary>
    public static List<string> Summarize(IEnumerable<GameObject> prefabs, CityPrefabRole role, PrefabForward forward, bool severeOnly)
    {
        var severe = new List<string>();
        var minor = new List<string>();
        var seen = new HashSet<GameObject>();
        if (prefabs == null) return severe;
        foreach (GameObject prefab in prefabs)
        {
            if (prefab == null || !seen.Add(prefab)) continue;
            foreach (CityPrefabIssue issue in Check(prefab, role, forward))
            {
                if (issue.severe) severe.Add(prefab.name + ": " + issue.message);
                else if (!severeOnly) minor.Add(prefab.name + ": " + issue.message);
            }
        }
        severe.AddRange(minor);
        return severe;
    }

    /// <summary>Dimentica gli esiti in cache (dopo una reimportazione delle mesh).</summary>
    public static void ClearCache() => convexOk.Clear();
}
}
