using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Pagina Sezioni stradali della tavolozza: quale tipo di strada usa ogni ruolo della rete generata e,
/// per ogni tipo, la sezione disegnata (marciapiedi, sosta, ciclabile, corsie, spartitraffico) con le misure.
/// </summary>
public sealed partial class CityStylePaletteWindow
{
    private static readonly string[] HierarchyLabels = { "Vicolo", "Strada locale", "Strada principale", "Autostrada" };

    private static readonly Color AsphaltColor = new Color(0.22f, 0.22f, 0.23f);
    private static readonly Color ParkingColor = new Color(0.3f, 0.3f, 0.32f);
    private static readonly Color BikeColor = new Color(0.55f, 0.27f, 0.22f);
    private static readonly Color MedianColor = new Color(0.33f, 0.5f, 0.3f);
    private static readonly Color SidewalkColor = new Color(0.62f, 0.6f, 0.57f);
    private static readonly Color CurbColor = new Color(0.8f, 0.79f, 0.76f);
    private static readonly Color MarkingColor = new Color(0.95f, 0.95f, 0.95f);
    private static readonly Color CenterLineColor = new Color(0.95f, 0.78f, 0.2f);

    private string SectionsBadge() => style.RoadProfiles.Count.ToString();

    private void DrawSectionsPage()
    {
        ZoningCard("Ruoli nella rete generata", DrawRolesCard);
        foreach (RoadProfile road in style.RoadProfiles)
            if (road != null) DrawProfileCard(road);
        EditorGUILayout.Space(6);
        if (GUILayout.Button(new GUIContent("+ Nuovo tipo di strada", "Crea un tipo di strada nella cartella dello stile, " +
                "copiando le misure dell'ultimo."), GUILayout.Width(170)))
            CreateRoadProfile();
        DrawRebuildRoads();
    }

    // ── Ruoli ────────────────────────────────────────────────────────────────

    private void DrawRolesCard()
    {
        CityStyleRoadRoles roles = style.roadRoles ??= new CityStyleRoadRoles();
        float previous = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 150f;
        roles.highway = RolePopup("Autostrade", roles.highway, style.RoadFor(RoadHierarchyLevel.Highway), "assi veloci");
        roles.mainRoad = RolePopup("Strade principali", roles.mainRoad, style.RoadFor(RoadHierarchyLevel.MainRoad), "griglia principale, arterie");
        roles.localStreet = RolePopup("Strade locali", roles.localStreet, style.RoadFor(RoadHierarchyLevel.LocalStreet), "strade di quartiere");
        roles.localAvenue = RolePopup("Strade locali trasversali", roles.localAvenue,
            roles.localStreet != null ? roles.localStreet : style.RoadFor(RoadHierarchyLevel.LocalStreet),
            "l'altra direzione della griglia (avenue)");
        roles.alley = RolePopup("Vicoli", roles.alley, style.RoadFor(RoadHierarchyLevel.Alley), "strade di servizio");
        EditorGUIUtility.labelWidth = previous;
        Sentence("Valgono quando il City Builder genera la rete (città americana). Le strade disegnate a mano tengono il loro tipo. " +
                 "\"Automatico\" usa il primo tipo con quel livello.");
    }

    private RoadProfile RolePopup(string label, RoadProfile current, RoadProfile automatic, string tooltip)
    {
        var options = new List<RoadProfile> { null };
        var names = new List<string> { "Automatico" + (automatic != null ? $" ({automatic.GetDisplayName()})" : string.Empty) };
        foreach (RoadProfile road in style.RoadProfiles)
        {
            if (road == null) continue;
            options.Add(road);
            names.Add(road.GetDisplayName());
        }
        Rect line = EditorGUILayout.GetControlRect();
        RoadProfile shown = current != null ? current : automatic;
        Rect swatch = new Rect(line.x, line.y + 4f, 10f, 10f);
        if (shown != null) EditorGUI.DrawRect(swatch, shown.debugColor);
        line.xMin += 14f;
        int index = Mathf.Max(0, options.IndexOf(current));
        EditorGUI.BeginChangeCheck();
        int chosen = EditorGUI.Popup(line, new GUIContent(label, tooltip), index,
            names.ConvertAll(n => new GUIContent(n)).ToArray());
        if (!EditorGUI.EndChangeCheck()) return current;
        RecordStyle("Ruolo strada");
        SaveStyle();
        return options[chosen];
    }

    // ── Tipo di strada ───────────────────────────────────────────────────────

    private void DrawProfileCard(RoadProfile road)
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        DrawProfileHeader(road);
        DrawCrossSection(road);

        float width = position.width - SidebarWidth - 70f;
        bool twoColumns = width > 620f;
        float column = twoColumns ? (width - 12f) * 0.5f : width;
        float previous = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 140f;
        EditorGUI.BeginChangeCheck();
        if (twoColumns) EditorGUILayout.BeginHorizontal();
        EditorGUILayout.BeginVertical(GUILayout.Width(column));
        EditorGUILayout.LabelField("Carreggiata", EditorStyles.miniBoldLabel);
        DrawCarriagewayFields(road);
        EditorGUILayout.EndVertical();
        if (twoColumns) GUILayout.Space(12f);
        EditorGUILayout.BeginVertical(GUILayout.Width(column));
        EditorGUILayout.LabelField("Bordi e segnaletica", EditorStyles.miniBoldLabel);
        DrawEdgeFields(road);
        EditorGUILayout.EndVertical();
        if (twoColumns) EditorGUILayout.EndHorizontal();
        if (EditorGUI.EndChangeCheck())
        {
            road.ApplyCrossSection();
            EditorUtility.SetDirty(road);
        }
        EditorGUIUtility.labelWidth = previous;

        Sentence(SectionSentence(road));
        DrawSharedRoadNotice(road);
        EditorGUILayout.EndVertical();
    }

    private void DrawProfileHeader(RoadProfile road)
    {
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        Color color = EditorGUILayout.ColorField(GUIContent.none, road.debugColor, false, false, false, GUILayout.Width(28));
        string displayName = EditorGUILayout.DelayedTextField(road.GetDisplayName(), EditorStyles.boldLabel, GUILayout.MinWidth(120));
        int level = EditorGUILayout.Popup((int)road.hierarchyLevel, HierarchyLabels, GUILayout.Width(130));
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(road, "Tipo di strada");
            road.debugColor = color;
            road.displayName = displayName;
            road.hierarchyLevel = (RoadHierarchyLevel)level;
            EditorUtility.SetDirty(road);
        }
        GUILayout.FlexibleSpace();
        bool isDefault = style.DefaultRoadProfile == road;
        if (isDefault)
            GUILayout.Label(new GUIContent("predefinito", "Tipo usato quando non se ne sceglie uno"), EditorStyles.miniLabel, GUILayout.Width(62));
        else if (GUILayout.Button(new GUIContent("Predefinito", "Usa questo tipo quando non se ne sceglie uno"), EditorStyles.miniButton, GUILayout.Width(72)))
        {
            RecordStyle("Strada predefinita");
            style.SetDefaultRoadProfile(road);
            SaveStyle();
        }
        if (GUILayout.Button(new GUIContent("Duplica", "Nuovo tipo di strada nella cartella dello stile, partendo da questo"),
                EditorStyles.miniButton, GUILayout.Width(56)))
            DuplicateRoadProfile(road);
        if (GUILayout.Button(new GUIContent("Togli", "Toglie il tipo dallo stile (il file resta nel progetto)"), EditorStyles.miniButton, GUILayout.Width(40)))
            RemoveRoadProfile(road);
        if (GUILayout.Button(new GUIContent("Materiali…", "Apre il tipo di strada nella categoria Strade"), EditorStyles.miniButton, GUILayout.Width(80)))
        {
            category = Category.Roads;
            selectedKey = road;
            contentScroll = Vector2.zero;
            GUIUtility.ExitGUI();
        }
        if (GUILayout.Button(new GUIContent("•", "Mostra l'asset nel Project"), EditorStyles.miniButton, GUILayout.Width(22)))
            EditorGUIUtility.PingObject(road);
        EditorGUILayout.EndHorizontal();
    }

    private static void DrawCarriagewayFields(RoadProfile road)
    {
        bool lanes = EditorGUILayout.Toggle(new GUIContent("Dividi in corsie",
            "La larghezza si calcola da corsie, sosta, ciclabile e spartitraffico. Spento: una carreggiata unica."), road.useCrossSection);
        if (lanes != road.useCrossSection) Record(road, () => road.useCrossSection = lanes);
        if (!road.useCrossSection)
        {
            float width = EditorGUILayout.Slider(new GUIContent("Larghezza (m)", "Da cordolo a cordolo, marciapiedi esclusi."),
                road.roadWidth, 0.5f, 30f);
            if (!Mathf.Approximately(width, road.roadWidth)) Record(road, () => road.roadWidth = width);
            return;
        }
        bool oneWay = EditorGUILayout.Toggle(new GUIContent("Senso unico", "Tutte le corsie nella stessa direzione."), road.oneWay);
        if (oneWay != road.oneWay) Record(road, () => road.oneWay = oneWay);
        int count = EditorGUILayout.IntSlider(new GUIContent(road.oneWay ? "Corsie" : "Corsie per senso"), road.lanesPerDirection, 1, 5);
        if (count != road.lanesPerDirection) Record(road, () => road.lanesPerDirection = count);
        Measure(road, "Corsia (m)", "Larghezza di ogni corsia.", road.laneWidth, 2f, 5f, v => road.laneWidth = v);
        Measure(road, "Sosta (m)", "Corsia di sosta per lato. 0 = nessuna.", road.parkingLaneWidth, 0f, 3.5f, v => road.parkingLaneWidth = v);
        Measure(road, "Ciclabile (m)", "Pista ciclabile per lato. 0 = nessuna.", road.bikeLaneWidth, 0f, 3f, v => road.bikeLaneWidth = v);
        Measure(road, "Spartitraffico (m)", "Aiuola centrale. 0 = nessuno.", road.medianWidth, 0f, 8f, v => road.medianWidth = v);
    }

    private static void DrawEdgeFields(RoadProfile road)
    {
        Measure(road, "Marciapiede (m)", "Per lato. 0 = nessun marciapiede.", road.sidewalkWidth, 0f, 8f, v => road.sidewalkWidth = v);
        using (new EditorGUI.DisabledScope(!road.HasSidewalks))
        {
            Measure(road, "Altezza cordolo (m)", null, road.curbHeight, 0f, 0.5f, v => road.curbHeight = v);
            Measure(road, "Raggio agli incroci (m)", "Raggio del cordolo agli angoli.", road.curbRadius, 0f, 15f, v => road.curbRadius = v);
        }
        Measure(road, "Spazio agli incroci (m)", "Raggio libero intorno ai nodi di incrocio: lì finisce la strada e inizia l'incrocio.",
            road.intersectionClearanceRadius, 0f, 20f, v => road.intersectionClearanceRadius = v);
        Measure(road, "Arretramento edifici (m)", "Distanza degli edifici oltre il marciapiede.", road.blockInset, 0f, 10f, v => road.blockInset = v);
        bool lanes = EditorGUILayout.Toggle(new GUIContent("Strisce delle corsie", "Serve un materiale di segnaletica (categoria Strade)."),
            road.laneMarkings);
        if (lanes != road.laneMarkings) Record(road, () => road.laneMarkings = lanes);
        bool crosswalks = EditorGUILayout.Toggle(new GUIContent("Strisce pedonali", "Sui rami degli incroci con almeno 3 strade."), road.crosswalks);
        if (crosswalks != road.crosswalks) Record(road, () => road.crosswalks = crosswalks);
        using (new EditorGUI.DisabledScope(!road.crosswalks))
            Measure(road, "Profondità strisce (m)", "Profondità dell'attraversamento.", road.crosswalkWidth, 1f, 8f, v => road.crosswalkWidth = v);
    }

    private static void Measure(RoadProfile road, string label, string tooltip, float value, float min, float max, Action<float> assign)
    {
        float result = EditorGUILayout.Slider(new GUIContent(label, tooltip), value, min, Mathf.Max(max, value));
        if (!Mathf.Approximately(result, value)) Record(road, () => assign(Mathf.Round(result * 100f) / 100f));
    }

    private static void Record(RoadProfile road, Action change)
    {
        Undo.RecordObject(road, "Sezione stradale");
        change();
    }

    // ── Disegno della sezione ────────────────────────────────────────────────

    private struct SectionPart
    {
        public string label;
        public float width;
        public Color color;
        public bool raised;
        public int lane; // 0 = no, 1 = verso l'alto, -1 = verso il basso
    }

    private static List<SectionPart> SectionParts(RoadProfile road)
    {
        var parts = new List<SectionPart>();
        void Add(string label, float width, Color color, bool raised = false, int lane = 0)
        {
            if (width > 0.01f) parts.Add(new SectionPart { label = label, width = width, color = color, raised = raised, lane = lane });
        }

        Add("Marciapiede", road.sidewalkWidth, SidewalkColor, true);
        if (!road.useCrossSection)
        {
            Add("Carreggiata", road.roadWidth, AsphaltColor);
        }
        else
        {
            Add("Sosta", road.parkingLaneWidth, ParkingColor);
            Add("Ciclabile", road.bikeLaneWidth, BikeColor);
            int perSide = Mathf.Max(1, road.lanesPerDirection);
            float lane = Mathf.Max(2f, road.laneWidth);
            if (road.oneWay)
            {
                for (int i = 0; i < perSide; i++) Add("Corsia", lane, AsphaltColor, false, 1);
            }
            else
            {
                for (int i = 0; i < perSide; i++) Add("Corsia", lane, AsphaltColor, false, -1);
                Add("Spartitraffico", road.medianWidth, MedianColor, true);
                for (int i = 0; i < perSide; i++) Add("Corsia", lane, AsphaltColor, false, 1);
            }
            Add("Ciclabile", road.bikeLaneWidth, BikeColor);
            Add("Sosta", road.parkingLaneWidth, ParkingColor);
        }
        Add("Marciapiede", road.sidewalkWidth, SidewalkColor, true);
        return parts;
    }

    private static void DrawCrossSection(RoadProfile road)
    {
        List<SectionPart> parts = SectionParts(road);
        float total = 0f;
        foreach (SectionPart part in parts) total += part.width;
        if (total <= 0f) return;

        GUILayout.Space(4);
        Rect area = GUILayoutUtility.GetRect(100f, 64f, GUILayout.ExpandWidth(true));
        area.xMin += 4f;
        area.xMax -= 4f;
        EditorGUI.DrawRect(area, new Color(0f, 0f, 0f, 0.15f));
        float scale = area.width / total;
        float raise = road.HasSidewalks ? Mathf.Lerp(3f, 10f, road.curbHeight / 0.5f) : 0f;
        float groundY = area.y + 14f;
        float height = 30f;
        float x = area.x;

        for (int i = 0; i < parts.Count; i++)
        {
            SectionPart part = parts[i];
            float w = part.width * scale;
            float top = part.raised ? groundY - raise : groundY;
            var rect = new Rect(x, top, w, height + (groundY - top));
            EditorGUI.DrawRect(rect, part.color);

            if (part.raised && part.label == "Marciapiede")
            {
                bool roadOnRight = i == 0;
                EditorGUI.DrawRect(new Rect(roadOnRight ? rect.xMax - 2f : rect.x, top, 2f, rect.height), CurbColor);
            }
            if (part.lane != 0)
            {
                GUI.Label(new Rect(x, groundY + 6f, w, 18f), part.lane > 0 ? "▲" : "▼", BandLight);
                bool nextIsLane = i + 1 < parts.Count && parts[i + 1].lane != 0;
                if (nextIsLane && road.laneMarkings)
                {
                    bool center = parts[i + 1].lane != part.lane;
                    Color line = center ? CenterLineColor : MarkingColor;
                    float lx = x + w - 1f;
                    if (center)
                        EditorGUI.DrawRect(new Rect(lx, groundY, 2f, height), line);
                    else
                        for (float y = groundY + 2f; y < groundY + height; y += 8f)
                            EditorGUI.DrawRect(new Rect(lx, y, 2f, 4f), line);
                }
            }
            else if (w > 50f && !part.raised)
            {
                GUI.Label(new Rect(x, groundY + 7f, w, 16f), part.label, Luminance(part.color) > 0.5f ? BandDark : BandLight);
            }
            else if (w > 60f && part.raised)
            {
                GUI.Label(new Rect(x, top + 4f, w, 16f), part.label, BandDark);
            }

            if (w > 26f)
                GUI.Label(new Rect(x, groundY + height + 2f, w, 16f), part.width.ToString("0.##"), CenteredMini);
            x += w;
        }

        string caption = road.HasSidewalks
            ? $"{road.TotalWidth:0.##} m in tutto · carreggiata {road.roadWidth:0.##} m"
            : $"carreggiata {road.roadWidth:0.##} m";
        GUI.Label(new Rect(area.x, area.y, area.width, 14f), caption, CenteredMini);
    }

    private static string SectionSentence(RoadProfile road)
    {
        var parts = new List<string>();
        if (road.useCrossSection)
        {
            int perSide = Mathf.Max(1, road.lanesPerDirection);
            string lanes = road.oneWay
                ? $"senso unico a {Plural(perSide, "corsia", "corsie")}"
                : $"{Plural(perSide, "corsia", "corsie")} per senso";
            parts.Add($"{lanes} da {road.laneWidth:0.##} m");
            if (road.parkingLaneWidth > 0.01f) parts.Add("sosta ai lati");
            if (road.bikeLaneWidth > 0.01f) parts.Add("ciclabile ai lati");
            if (road.medianWidth > 0.01f && !road.oneWay) parts.Add($"spartitraffico di {road.medianWidth:0.##} m");
        }
        else
        {
            parts.Add($"carreggiata unica di {road.roadWidth:0.##} m");
        }
        parts.Add(road.HasSidewalks ? $"marciapiedi da {road.sidewalkWidth:0.##} m" : "senza marciapiedi");
        string text = char.ToUpper(parts[0][0]) + string.Join(", ", parts).Substring(1) + ".";
        if (road.markingMaterial == null && (road.laneMarkings || road.crosswalks))
            text += " Le strisce non si vedono finché il tipo non ha un materiale di segnaletica (Materiali…).";
        return text;
    }

    private static string Plural(int count, string one, string many) => count == 1 ? "una " + one : $"{count} {many}";

    /// <summary>Avviso per i tipi di strada fuori dalla cartella dello stile, con il pulsante per farne una copia.</summary>
    private void DrawSharedRoadNotice(RoadProfile road)
    {
        string shared = SharedNote(road);
        if (shared == null) return;
        EditorGUILayout.BeginHorizontal();
        Sentence(shared);
        if (GUILayout.Button(new GUIContent("Copia in questo stile",
                "Crea una copia nella cartella dello stile: lo stile e le sue città useranno la copia, gli altri stili l'originale."),
                EditorStyles.miniButton, GUILayout.Width(130)))
            CopyRoadIntoStyle(road);
        EditorGUILayout.EndHorizontal();
    }

    private void CopyRoadIntoStyle(RoadProfile road)
    {
        string folder = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(style))?.Replace('\\', '/');
        if (!EditorUtility.DisplayDialog("Copia in questo stile",
                $"Copio '{road.GetDisplayName()}' nella cartella dello stile ({folder}).\n\n" +
                $"Lo stile '{style.name}' e le città che lo usano (anche le strade già disegnate) useranno la copia; " +
                "gli altri stili e le loro città restano sull'originale.\n\nNon si annulla con Ctrl+Z.",
                "Copia", "Annulla"))
            GUIUtility.ExitGUI();
        var cities = new List<string>();
        RoadProfile copy = BSCCityBuilder.Editor.Tools.CityStyleUtility.LocalizeRoadProfile(style, road, cities);
        if (Equals(selectedKey, road)) selectedKey = copy;
        ShowNotification(new GUIContent(cities.Count > 0
            ? $"Copiato: lo usano lo stile e {string.Join(", ", cities)}"
            : "Copiato nello stile"));
        EditorGUIUtility.PingObject(copy);
        GUIUtility.ExitGUI();
    }

    private string SharedNote(RoadProfile road)
    {
        string stylePath = AssetDatabase.GetAssetPath(style);
        string roadPath = AssetDatabase.GetAssetPath(road);
        if (string.IsNullOrEmpty(stylePath) || string.IsNullOrEmpty(roadPath)) return null;
        string styleFolder = System.IO.Path.GetDirectoryName(stylePath)?.Replace('\\', '/');
        if (styleFolder != null && roadPath.StartsWith(styleFolder + "/", StringComparison.Ordinal)) return null;
        string roadFolder = System.IO.Path.GetDirectoryName(roadPath)?.Replace('\\', '/');
        return $"Tipo condiviso (in {roadFolder}): le modifiche valgono anche per gli altri stili che lo usano.";
    }

    private void DuplicateRoadProfile(RoadProfile road)
    {
        string path = BSCCityBuilder.Editor.Tools.CityStyleUtility.NewAssetPath(style, typeof(RoadProfile), road.GetDisplayName() + " copia");
        if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(road), path)) return;
        var copy = AssetDatabase.LoadAssetAtPath<RoadProfile>(path);
        copy.displayName = road.GetDisplayName() + " copia";
        EditorUtility.SetDirty(copy);
        RecordStyle("Duplica strada");
        style.AddRoadProfile(copy);
        SaveStyle();
        AssetDatabase.SaveAssets();
        GUIUtility.ExitGUI();
    }

    private void RemoveRoadProfile(RoadProfile road)
    {
        if (EditorUtility.DisplayDialog("Togli tipo di strada",
                $"Togliere '{road.GetDisplayName()}' dallo stile? Le strade già disegnate con questo tipo restano com'erano.", "Togli", "Annulla"))
        {
            RecordStyle("Togli strada");
            style.RemoveRoadProfile(road);
            SaveStyle();
        }
        GUIUtility.ExitGUI();
    }

    private void CreateRoadProfile()
    {
        string stylePath = AssetDatabase.GetAssetPath(style);
        if (string.IsNullOrEmpty(stylePath)) return;
        string folder = System.IO.Path.GetDirectoryName(stylePath).Replace('\\', '/');
        RoadProfile template = null;
        foreach (RoadProfile road in style.RoadProfiles) if (road != null) template = road;
        RoadProfile created = template != null ? Instantiate(template) : CreateInstance<RoadProfile>();
        created.displayName = "Nuovo tipo di strada";
        created.debugColor = Color.HSVToRGB(UnityEngine.Random.value, 0.5f, 0.9f);
        string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/Nuovo tipo di strada.asset");
        AssetDatabase.CreateAsset(created, path);
        RecordStyle("Nuovo tipo di strada");
        style.AddRoadProfile(created);
        SaveStyle();
        AssetDatabase.SaveAssets();
        EditorGUIUtility.PingObject(created);
        GUIUtility.ExitGUI();
    }
}
}
