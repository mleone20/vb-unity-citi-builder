using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace BSCCityBuilder.Editor.Streaming.Tests
{
/// <summary>
/// Scene per i test dello streaming. Unity rifiuta di creare scene additive ("untitled scene unsaved") quando
/// è aperta una scena senza file, come quella che il test runner usa durante la suite completa. Qui non resta
/// aperta nessuna scena senza file: la scena del runner viene sostituita da una scena di appoggio salvata in una
/// cartella temporanea, e anche le scene dei test hanno un file. <see cref="Cleanup"/> toglie tutto.
/// Le scene dell'utente non si toccano: se ce n'è una aperta insieme a una senza file, il test è inconcludente.
/// </summary>
internal static class StreamingTestScenes
{
    public const string Folder = "Assets/__BSCTestScenes";
    private const string HostPath = Folder + "/Host.unity";

    /// <summary>Crea una scena di prova additiva salvata in <c>Folder/name.unity</c> e la rende attiva.</summary>
    public static Scene NewAdditive(string name)
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", Folder.Substring("Assets/".Length));

        bool untitled = false, onlyUntitled = true;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (string.IsNullOrEmpty(scene.path)) untitled = true;
            else if (scene.path != HostPath && !scene.path.StartsWith(Folder + "/")) onlyUntitled = false;
        }
        if (untitled)
        {
            if (!onlyUntitled)
                Assert.Inconclusive("È aperta una scena senza file insieme alle tue: salvala o chiudila prima dei test dello streaming.");
            Scene host = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(host, HostPath);
        }

        Scene created = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        EditorSceneManager.SaveScene(created, Folder + "/" + name + ".unity");
        // Attiva: gli oggetti creati dal test nascono qui.
        SceneManager.SetActiveScene(created);
        return created;
    }

    /// <summary>Chiude la scena di prova (se non è l'ultima aperta).</summary>
    public static void Close(Scene scene)
    {
        if (scene.IsValid() && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
    }

    /// <summary>Fine suite: via la scena di appoggio (sostituita da una vuota) e la cartella temporanea.</summary>
    public static void Cleanup()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            if (SceneManager.GetSceneAt(i).path != HostPath) continue;
            if (SceneManager.sceneCount == 1) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            else EditorSceneManager.CloseScene(SceneManager.GetSceneAt(i), true);
            break;
        }
        AssetDatabase.DeleteAsset(Folder);
    }
}
}
