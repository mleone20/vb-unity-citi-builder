using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor
{
/// <summary>
/// Undo per gli oggetti generati (strade, edifici, arredo, traffico...). Unity non riesce a registrare nell'Undo
/// la distruzione di gerarchie con migliaia di oggetti ("Action caused undo stack overflow"), quindi:
/// <list type="bullet">
/// <item>dentro <see cref="Suspend"/> (es. "Costruisci città") gli oggetti generati non passano dall'Undo:
/// per tornare indietro si rigenera;</item>
/// <item>fuori, le gerarchie oltre <see cref="MaxUndoableObjects"/> oggetti si distruggono senza Undo.</item>
/// </list>
/// In entrambi i casi la scena viene segnata come modificata.
/// </summary>
public static class CityGeneratedUndo
{
    /// <summary>Oltre questo numero di oggetti una gerarchia si distrugge senza Undo.</summary>
    public const int MaxUndoableObjects = 2000;

    private static int suspended;

    /// <summary>True mentre gli oggetti generati non passano dall'Undo.</summary>
    public static bool IsSuspended => suspended > 0;

    /// <summary>Sospende l'Undo degli oggetti generati fino al Dispose (annidabile).</summary>
    public static IDisposable Suspend() => new Scope();

    public static void RegisterCreated(Object created, string name)
    {
        if (created == null) return;
        if (IsSuspended) MarkDirty(created);
        else Undo.RegisterCreatedObjectUndo(created, name);
    }

    /// <summary>
    /// Registra come override nome e trasformazione di un'istanza di prefab modificati da script.
    /// Senza, alla prossima modifica del prefab Unity li ripristina: l'istanza torna all'origine.
    /// </summary>
    public static void RecordPrefabInstance(GameObject instance)
    {
        if (instance == null || !PrefabUtility.IsPartOfPrefabInstance(instance)) return;
        PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
        PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
    }

    public static void Destroy(Object target)
    {
        if (target == null) return;
        if (IsSuspended || CountObjects(target) > MaxUndoableObjects)
        {
            MarkDirty(target);
            Object.DestroyImmediate(target);
        }
        else
        {
            Undo.DestroyObjectImmediate(target);
        }
    }

    public static void SetParent(Transform child, Transform parent, string name)
    {
        if (child == null) return;
        if (IsSuspended) child.SetParent(parent, true);
        else Undo.SetTransformParent(child, parent, name);
    }

    private static int CountObjects(Object target)
    {
        GameObject go = target as GameObject;
        if (go == null) return 1;
        // GetComponentsInChildren alloca, ma è molto più veloce di una visita in C# su gerarchie grandi.
        return go.GetComponentsInChildren<Transform>(true).Length;
    }

    private static void MarkDirty(Object target)
    {
        GameObject go = target as GameObject ?? (target as Component)?.gameObject;
        if (go != null && go.scene.IsValid() && !Application.isPlaying) EditorSceneManager.MarkSceneDirty(go.scene);
    }

    private sealed class Scope : IDisposable
    {
        private bool disposed;
        public Scope() { suspended++; }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            suspended = Mathf.Max(0, suspended - 1);
        }
    }
}
}
