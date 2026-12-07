using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Components;
using BSCCityBuilder.Config;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Tools;
using BSCCityBuilder.AI;

namespace BSCCityBuilder.Editor.Inspectors
{
[CustomEditor(typeof(ZoneType))]
public class ZoneTypeEditor : UnityEditor.Editor
{
    /// <summary>Rigenera lotti ed edifici degli isolati (non bloccati) di questa zona nelle città della scena.</summary>
    private static void ZoneSeedChanged(ZoneType zone)
    {
        foreach (CityManager manager in CityManagerSceneUtility.FindAll())
        {
            CityData data = manager != null ? manager.GetCityData() : null;
            if (data == null) continue;
            var blockIds = new System.Collections.Generic.List<int>();
            foreach (CityBlock block in data.blocks)
                if (block != null && block.zoning == zone && !block.layoutLocked) blockIds.Add(block.id);
            if (blockIds.Count == 0) continue;
            foreach (int id in blockIds)
                BSCCityBuilder.Editor.Plugins.CityGenerationPipelineHost.GenerateLotsForBlock(manager, manager.GetCityConfig(), id);
            string rebuilt = CityBuildRunner.RebuildAfterLotsChanged(manager, b => blockIds.Contains(b.id));
            Debug.Log($"[City Builder] Seed di '{zone.GetDisplayName()}' cambiato: {blockIds.Count} isolati rigenerati in {manager.name}." +
                      (rebuilt != null ? "\n" + rebuilt : string.Empty), manager);
        }
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        SerializedProperty displayName = serializedObject.FindProperty("displayName");
        SerializedProperty zoneColor = serializedObject.FindProperty("zoneColor");
        SerializedProperty buildingHeight = serializedObject.FindProperty("buildingHeight");
        SerializedProperty description = serializedObject.FindProperty("description");
        SerializedProperty buildingPrefabEntries = serializedObject.FindProperty("buildingPrefabEntries");
        SerializedProperty deterministicPrefabSelection = serializedObject.FindProperty("deterministicPrefabSelection");
        SerializedProperty prefabSelectionSeed = serializedObject.FindProperty("prefabSelectionSeed");
        SerializedProperty blockLayoutProfile = serializedObject.FindProperty("blockLayoutProfile");

        EditorGUILayout.LabelField("Zone Type", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(displayName, new GUIContent("Display Name"));
        EditorGUILayout.PropertyField(description, new GUIContent("Description"));

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Visual", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(zoneColor, new GUIContent("Zone Color"));
        EditorGUILayout.PropertyField(buildingHeight, new GUIContent("Building Height"));

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Building Spawn", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(buildingPrefabEntries, new GUIContent("Building Prefabs"), true);
        EditorGUILayout.PropertyField(deterministicPrefabSelection, new GUIContent("Deterministic Selection"));
        if (deterministicPrefabSelection.boolValue)
        {
            int previousSeed = prefabSelectionSeed.intValue;
            prefabSelectionSeed.intValue = EditorGUILayout.DelayedIntField(new GUIContent("Selection Seed",
                "Cambiandolo, i lotti delle città nella scena con questa zona si rigenerano e, se la città è già costruita, anche i loro edifici."),
                previousSeed);
            if (prefabSelectionSeed.intValue != previousSeed)
            {
                serializedObject.ApplyModifiedProperties();
                ZoneSeedChanged((ZoneType)target);
            }
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Layout blocchi", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "Profilo componibile di operazioni. Può essere sostituito sul singolo blocco.",
            MessageType.Info);
        EditorGUILayout.PropertyField(blockLayoutProfile, new GUIContent("Block Layout Profile"));

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Spazio aperto", EditorStyles.boldLabel);
        SerializedProperty openSpaceTypeId = serializedObject.FindProperty("openSpaceTypeId");
        EditorGUILayout.PropertyField(openSpaceTypeId, new GUIContent("Open Space Type Id",
            "Es. \"park\": gli isolati di questa zona diventano spazi aperti, senza lotti né edifici."));
        if (!string.IsNullOrWhiteSpace(openSpaceTypeId.stringValue))
            EditorGUILayout.HelpBox(
                "Zona di spazio aperto: rigenerando i lotti l'isolato diventa un'area '" + openSpaceTypeId.stringValue.Trim() +
                "', riempita da 'Genera Spazi Aperti' con lo stile corrispondente dell'Open Space Set.",
                MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Edifici modulari", EditorStyles.boldLabel);
        var zoneType = (ZoneType)target;
        EditorGUILayout.HelpBox(
            "I kit modulari sono edifici della zona come i prefab: si aggiungono nella tavolozza dello stile " +
            "(o in 'Building Prefabs', campo Modular Kit al posto del prefab). Il peso di ogni voce decide quanto spesso viene scelta.",
            MessageType.None);
        if (zoneType.HasModularKits && zoneType.TotalPrefabWeight > 0f)
            EditorGUILayout.LabelField($"Circa {zoneType.EstimatedModularShare:P0} dei lotti con edifici modulari (dai pesi).", EditorStyles.miniLabel);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Prefab Preview", EditorStyles.boldLabel);
        DrawPrefabThumbnails(buildingPrefabEntries);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Preset", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Residential"))
        {
            ApplyPreset(displayName, zoneColor, buildingHeight, description, "Residential", new Color(0.2f, 0.75f, 0.3f), 8f, "Low to medium density housing.");
        }
        if (GUILayout.Button("Commercial"))
        {
            ApplyPreset(displayName, zoneColor, buildingHeight, description, "Commercial", new Color(0.2f, 0.45f, 0.95f), 14f, "Retail and office frontage.");
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Industrial"))
        {
            ApplyPreset(displayName, zoneColor, buildingHeight, description, "Industrial", new Color(0.9f, 0.75f, 0.2f), 10f, "Warehouses, workshops, logistics.");
        }
        if (GUILayout.Button("Special"))
        {
            ApplyPreset(displayName, zoneColor, buildingHeight, description, "Special", new Color(0.45f, 0.45f, 0.45f), 18f, "Landmarks, civic or unique functions.");
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space();
        DrawPreview(zoneColor.colorValue, buildingHeight.floatValue);

        serializedObject.ApplyModifiedProperties();

        if (AssetPreview.IsLoadingAssetPreviews())
            Repaint();
    }

    private void DrawPrefabThumbnails(SerializedProperty buildingPrefabEntries)
    {
        int count = buildingPrefabEntries.arraySize;
        if (count == 0)
        {
            EditorGUILayout.HelpBox("Nessun prefab assegnato.", MessageType.None);
            return;
        }

        const float thumbnailSize = 64f;
        const float padding = 6f;
        float availableWidth = EditorGUIUtility.currentViewWidth - 28f;
        int columns = Mathf.Max(1, Mathf.FloorToInt(availableWidth / (thumbnailSize + padding)));

        int col = 0;
        EditorGUILayout.BeginHorizontal();

        for (int i = 0; i < count; i++)
        {
            SerializedProperty element = buildingPrefabEntries.GetArrayElementAtIndex(i);
            SerializedProperty prefabProperty = element.FindPropertyRelative("prefab");
            SerializedProperty probabilityProperty = element.FindPropertyRelative("spawnProbability");

            GameObject prefab = prefabProperty != null ? prefabProperty.objectReferenceValue as GameObject : null;
            SerializedProperty kitProperty = element.FindPropertyRelative("modularKit");
            ModularBuildingKit kit = prefab == null && kitProperty != null ? kitProperty.objectReferenceValue as ModularBuildingKit : null;
            float probability = probabilityProperty != null ? Mathf.Max(0f, probabilityProperty.floatValue) : 1f;

            EditorGUILayout.BeginVertical(GUILayout.Width(thumbnailSize));

            Texture2D preview = prefab != null ? AssetPreview.GetAssetPreview(prefab) : null;
            if (preview == null && prefab != null)
                preview = AssetPreview.GetMiniThumbnail(prefab);

            Rect rect = GUILayoutUtility.GetRect(thumbnailSize, thumbnailSize, GUILayout.Width(thumbnailSize), GUILayout.Height(thumbnailSize));
            if (preview != null)
                GUI.DrawTexture(rect, preview, ScaleMode.ScaleToFit);
            else
                EditorGUI.DrawRect(rect, new Color(0.18f, 0.18f, 0.18f));

            string label = prefab != null ? prefab.name : kit != null ? kit.name + " (modulare)" : "(None)";
            EditorGUILayout.LabelField(label, EditorStyles.centeredGreyMiniLabel, GUILayout.Width(thumbnailSize));
            EditorGUILayout.LabelField("peso " + probability.ToString("0.##"), EditorStyles.centeredGreyMiniLabel, GUILayout.Width(thumbnailSize));

            EditorGUILayout.EndVertical();

            col++;
            if (col >= columns && i < count - 1)
            {
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                col = 0;
            }
        }

        EditorGUILayout.EndHorizontal();
    }

    private static void ApplyPreset(SerializedProperty displayName, SerializedProperty zoneColor, SerializedProperty buildingHeight, SerializedProperty description, string presetName, Color color, float height, string presetDescription)
    {
        displayName.stringValue = presetName;
        zoneColor.colorValue = color;
        buildingHeight.floatValue = height;
        description.stringValue = presetDescription;
    }

    private static void DrawPreview(Color color, float height)
    {
        Rect rect = GUILayoutUtility.GetRect(1f, 96f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(rect, new Color(0.12f, 0.12f, 0.12f));

        float normalizedHeight = Mathf.Clamp01(height / 20f);
        float previewHeight = Mathf.Lerp(20f, rect.height - 16f, normalizedHeight);
        float previewWidth = Mathf.Min(80f, rect.width * 0.3f);
        Rect buildingRect = new Rect(rect.center.x - previewWidth * 0.5f, rect.yMax - previewHeight - 8f, previewWidth, previewHeight);

        EditorGUI.DrawRect(buildingRect, color);
        EditorGUI.DrawRect(new Rect(buildingRect.x, buildingRect.y, buildingRect.width, 1f), Color.white * 0.75f);
        EditorGUI.LabelField(new Rect(rect.x + 8f, rect.y + 8f, rect.width - 16f, 18f), $"Preview height: {height:0.0}m", EditorStyles.whiteLabel);
    }
}

}
