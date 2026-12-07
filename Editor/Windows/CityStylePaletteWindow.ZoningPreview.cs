using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Scheda "Sulla città" della pagina Zone: quanti isolati prenderebbe ogni zona nella città aperta che usa lo stile
/// e tra quali altezze starebbero i suoi edifici, prima di costruire. Ricalcolata quando cambiano stile, zone o città.
/// </summary>
public sealed partial class CityStylePaletteWindow
{
    private sealed class ZonePreviewRow
    {
        public ZoneType zone;
        public int blocks;
        public float minHeight = float.MaxValue;
        public float maxHeight;
    }

    private int zoningPreviewKey;
    private CityManager zoningPreviewCity;
    private readonly List<ZonePreviewRow> zoningPreviewRows = new List<ZonePreviewRow>();
    private readonly List<string> zoningPreviewWarnings = new List<string>();
    private int zoningPreviewBlocks;

    private void DrawZoningPreviewCard()
    {
        CityManager city = PreviewCity();
        CityData data = city != null ? city.GetCityData() : null;
        if (data == null || data.blocks.Count == 0)
        {
            Sentence("Apri una città con questo stile e con isolati per vedere quanti ne prende ogni zona prima di costruire.");
            return;
        }

        if (draggingBoundary < 0 && Event.current.type == EventType.Layout)
        {
            int key = PreviewKey(city, data);
            if (key != zoningPreviewKey)
            {
                zoningPreviewKey = key;
                ComputeZoningPreview(city, data);
            }
        }

        Sentence($"'{city.name}': {zoningPreviewBlocks} isolati. Altezze indicative degli edifici, prima di strada di affaccio e area del lotto.");
        foreach (ZonePreviewRow row in zoningPreviewRows)
        {
            Rect line = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            Color color = row.zone != null ? row.zone.zoneColor : Color.gray;
            color.a = 1f;
            EditorGUI.DrawRect(new Rect(line.x, line.y + 3f, 10f, line.height - 6f), color);
            line.xMin += 16f;
            string name = row.zone != null ? row.zone.GetDisplayName() : "senza zona";
            string heights = row.zone == null || row.zone.IsOpenSpace || row.blocks == 0
                ? string.Empty
                : Mathf.Abs(row.maxHeight - row.minHeight) < 1f
                    ? $" · edifici circa {row.maxHeight:0} m"
                    : $" · edifici circa {row.minHeight:0}–{row.maxHeight:0} m";
            EditorGUI.LabelField(line, $"{name}: {row.blocks} isolat{(row.blocks == 1 ? "o" : "i")}{heights}", EditorStyles.miniLabel);
        }
        foreach (string warning in zoningPreviewWarnings) EditorGUILayout.HelpBox(warning, MessageType.Warning);

        DrawHeightMultipliers(data);
    }

    /// <summary>Moltiplicatori dell'altezza della città: stanno nei dati della città, non nello stile.</summary>
    private void DrawHeightMultipliers(CityData data)
    {
        if (!data.variableBuildingHeights || data.densityCenters == null || data.densityCenters.Count == 0) return;
        EditorGUILayout.Space(2);
        EditorGUI.BeginChangeCheck();
        float centre = EditorGUILayout.Slider(new GUIContent("Altezza al centro ×",
            "Moltiplica l'altezza della zona vicino ai centri di densità (dati della città, non dello stile)."),
            data.centerHeightMultiplier, 0.5f, 6f);
        float edge = EditorGUILayout.Slider(new GUIContent("Altezza al bordo ×",
            "Moltiplica l'altezza della zona lontano dai centri di densità (dati della città, non dello stile)."),
            data.edgeHeightMultiplier, 0.2f, 2f);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(data, "Altezze della città");
            data.centerHeightMultiplier = centre;
            data.edgeHeightMultiplier = edge;
            EditorUtility.SetDirty(data);
        }
        Sentence("Valgono alla prossima generazione di lotti ed edifici.");
    }

    private CityManager PreviewCity()
    {
        if (zoningPreviewCity != null && zoningPreviewCity.GetStyle() == style) return zoningPreviewCity;
        zoningPreviewCity = null;
        foreach (CityManager manager in Object.FindObjectsByType<CityManager>(FindObjectsInactive.Exclude))
            if (manager != null && manager.GetStyle() == style) { zoningPreviewCity = manager; break; }
        return zoningPreviewCity;
    }

    private int PreviewKey(CityManager city, CityData data)
    {
        unchecked
        {
            int key = 17;
            key = key * 31 + city.GetHashCode();
            key = key * 31 + EditorUtility.GetDirtyCount(style);
            key = key * 31 + EditorUtility.GetDirtyCount(data);
            key = key * 31 + data.blocks.Count;
            foreach (ZoneType zone in style.ZoneTypes)
                if (zone != null) key = key * 31 + EditorUtility.GetDirtyCount(zone);
            return key == 0 ? 1 : key;
        }
    }

    private void ComputeZoningPreview(CityManager city, CityData data)
    {
        zoningPreviewRows.Clear();
        zoningPreviewWarnings.Clear();
        zoningPreviewBlocks = 0;

        CityZoningRules rules = Zoning;
        ZoneType[] zones;
        if (rules.enabled && rules.bands.Count > 0)
        {
            CityZoningContext context = CityZoningEngine.ContextFor(data, city.GetCityConfig());
            CityZoningEngine.Preview(data, rules, context, out zones);
        }
        else
        {
            zones = new ZoneType[data.blocks.Count];
            for (int i = 0; i < zones.Length; i++) zones[i] = data.blocks[i]?.zoning;
        }
        if (zones == null) return;

        var rows = new Dictionary<ZoneType, ZonePreviewRow>();
        ZonePreviewRow none = null;
        for (int i = 0; i < zones.Length; i++)
        {
            CityBlock block = data.blocks[i];
            if (block == null || block.vertices == null || block.vertices.Count < 3) continue;
            zoningPreviewBlocks++;
            ZoneType zone = zones[i];
            ZonePreviewRow row;
            if (zone == null) row = none ??= new ZonePreviewRow();
            else if (!rows.TryGetValue(zone, out row)) rows[zone] = row = new ZonePreviewRow { zone = zone };
            row.blocks++;
            if (zone == null || zone.IsOpenSpace) continue;
            float height = CityBuildingHeights.ComputeTarget(data, zone, block.GetLayoutSeed(data.lotLayoutSeed),
                CityPolygonFill.InteriorPoint(block.vertices), 0f, 0f);
            row.minHeight = Mathf.Min(row.minHeight, height);
            row.maxHeight = Mathf.Max(row.maxHeight, height);
        }

        // Nell'ordine delle fasce, poi parchi e il resto.
        foreach (CityZoneBand band in SortedBands(rules))
        {
            if (band?.zone == null) continue;
            if (rows.TryGetValue(band.zone, out ZonePreviewRow row))
            {
                if (!zoningPreviewRows.Contains(row)) zoningPreviewRows.Add(row);
            }
            else if (rules.enabled)
            {
                zoningPreviewWarnings.Add($"Nessun isolato diventa {band.zone.GetDisplayName()}: allarga la sua fascia.");
            }
        }
        foreach (ZonePreviewRow row in rows.Values) if (!zoningPreviewRows.Contains(row)) zoningPreviewRows.Add(row);
        if (none != null)
        {
            zoningPreviewRows.Add(none);
            zoningPreviewWarnings.Add($"{none.blocks} isolati restano senza zona: controlla che ogni fascia abbia una zona.");
        }
        if (rules.enabled && rules.parkZone != null && rules.parkBlockShare > 0f && !rows.ContainsKey(rules.parkZone))
            zoningPreviewWarnings.Add($"Nessun parco: nessun isolato ha l'area richiesta ({rules.parkMinBlockArea:0} m² o più).");
        Repaint();
    }
}
}
