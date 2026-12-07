using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.Management;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Finestra "Verifica città": esegue <see cref="CityVerifier"/> sulla città scelta ed elenca cosa sistemare.
/// Ogni voce porta all'oggetto, all'asset o al punto della scena.
/// </summary>
public sealed class CityVerifyWindow : EditorWindow
{
    private CityManager city;
    private CityCheckReport report;
    private Vector2 scroll;
    private bool showInfo = true;

    [MenuItem("Tools/City Builder/Verifica città", false, 1)]
    public static void Open() => Open(null);

    /// <summary>Apre la finestra sulla città indicata e la verifica subito.</summary>
    public static void Open(CityManager manager)
    {
        var window = GetWindow<CityVerifyWindow>("Verifica città");
        window.minSize = new Vector2(420f, 260f);
        if (manager != null)
        {
            window.city = manager;
            window.Verify();
        }
        window.Show();
    }

    private void OnEnable()
    {
        if (city == null) city = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<CityManager>() : null;
        if (city == null) city = FindAnyObjectByType<CityManager>();
    }

    private void Verify()
    {
        if (city == null) return;
        report = CityVerifier.Run(city);
        scroll = Vector2.zero;
        Repaint();
    }

    private void OnGUI()
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        city = (CityManager)EditorGUILayout.ObjectField("Città", city, typeof(CityManager), true);
        if (EditorGUI.EndChangeCheck()) report = null;
        using (new EditorGUI.DisabledScope(city == null))
            if (GUILayout.Button(report == null ? "Verifica" : "Verifica di nuovo", GUILayout.Width(120))) Verify();
        EditorGUILayout.EndHorizontal();

        if (report == null)
        {
            EditorGUILayout.HelpBox("Controlla la città costruita: strade aperte, isolati vuoti, prefab che danno avvisi, buchi senza " +
                                    "collider, oggetti in mezzo alla strada, script mancanti. Non cambia niente nella scena.", MessageType.None);
            return;
        }

        int errors = report.Count(CityCheckSeverity.Error), warnings = report.Count(CityCheckSeverity.Warning);
        EditorGUILayout.BeginHorizontal();
        string summary = errors + warnings == 0
            ? $"'{report.cityName}' è a posto."
            : $"'{report.cityName}': {errors} da sistemare, {warnings} da controllare.";
        EditorGUILayout.LabelField(summary + $"  ({report.seconds:0.0} s)", EditorStyles.boldLabel);
        showInfo = GUILayout.Toggle(showInfo, new GUIContent("Dettagli", "Mostra anche i singoli punti (strade cieche, buchi…)"),
            EditorStyles.miniButton, GUILayout.Width(64));
        EditorGUILayout.EndHorizontal();
        if (errors + warnings == 0)
            EditorGUILayout.HelpBox("Nessun problema trovato.", MessageType.Info);

        scroll = EditorGUILayout.BeginScrollView(scroll);
        string area = null;
        foreach (CityCheckItem item in report.items)
        {
            if (item.severity == CityCheckSeverity.Info && !showInfo) continue;
            if (item.area != area)
            {
                area = item.area;
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField(area, EditorStyles.miniBoldLabel);
            }
            DrawItem(item);
        }
        EditorGUILayout.EndScrollView();
    }

    private static void DrawItem(CityCheckItem item)
    {
        EditorGUILayout.BeginHorizontal();
        string icon = item.severity == CityCheckSeverity.Error ? "console.erroricon.sml"
            : item.severity == CityCheckSeverity.Warning ? "console.warnicon.sml" : "console.infoicon.sml";
        GUILayout.Label(EditorGUIUtility.IconContent(icon), GUILayout.Width(18), GUILayout.Height(18));
        GUILayout.Label(item.message, EditorStyles.wordWrappedLabel);
        if ((item.target != null || item.hasPosition) &&
            GUILayout.Button(new GUIContent("Mostra", item.target != null && EditorUtility.IsPersistent(item.target)
                ? "Evidenzia l'asset nel Project" : "Seleziona e inquadra nella scena"), EditorStyles.miniButton, GUILayout.Width(56)))
            Show(item);
        EditorGUILayout.EndHorizontal();
    }

    private static void Show(CityCheckItem item)
    {
        if (item.target != null && EditorUtility.IsPersistent(item.target))
        {
            Selection.activeObject = item.target;
            EditorGUIUtility.PingObject(item.target);
            return;
        }
        if (item.target != null) Selection.activeObject = item.target;
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null) return;
        if (item.hasPosition) view.LookAt(item.position + Vector3.up * 2f, Quaternion.Euler(40f, view.rotation.eulerAngles.y, 0f), 25f);
        else if (item.target is GameObject) view.FrameSelected();
        view.Repaint();
    }
}
}
