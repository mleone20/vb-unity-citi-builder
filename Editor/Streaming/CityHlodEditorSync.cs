using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using BSCCityBuilder.Streaming;

namespace BSCCityBuilder.Editor.Streaming
{
/// <summary>
/// Nell'Editor le scene di cella si aprono e chiudono senza gli eventi di gioco: qui le sagome HLOD si
/// nascondono quando la loro cella è aperta e ricompaiono quando si chiude.
/// </summary>
[InitializeOnLoad]
internal static class CityHlodEditorSync
{
    private static bool pending;

    static CityHlodEditorSync()
    {
        EditorSceneManager.sceneOpened += (scene, mode) => Schedule();
        EditorSceneManager.sceneClosed += scene => Schedule();
    }

    private static void Schedule()
    {
        if (pending || Application.isPlaying) return;
        pending = true;
        // Dopo la chiusura: solo allora la scena non risulta più caricata.
        EditorApplication.delayCall += () =>
        {
            pending = false;
            foreach (CityHlod hlod in Object.FindObjectsByType<CityHlod>(FindObjectsInactive.Include))
                hlod.RefreshFromScenes();
        };
    }
}
}
