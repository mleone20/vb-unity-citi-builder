using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Management;
using BSCCityBuilder.Editor.Tools;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Pagina Zone della tavolozza: le regole con cui lo stile assegna le zone agli isolati, in forma visiva.
/// Fasce dal centro al bordo come barra con i confini trascinabili, e una scheda per ogni regola
/// (parchi, strade principali, confini, vicinato, conflitti) con una frase che ne dice l'effetto.
/// </summary>
public sealed partial class CityStylePaletteWindow
{
    private int draggingBoundary = -1;

    private CityZoningRules Zoning => style.zoning ??= new CityZoningRules();

    private void DrawZoningPage()
    {
        CityZoningRules rules = Zoning;
        EditorGUILayout.Space(4);
        EditorGUI.BeginChangeCheck();
        bool enabled = EditorGUILayout.ToggleLeft(new GUIContent("Assegna le zone automaticamente",
            "Durante 'Costruisci città' le zone vengono scelte con queste regole. Spento: solo le zone dipinte a mano."),
            rules.enabled, EditorStyles.boldLabel);
        if (EditorGUI.EndChangeCheck())
        {
            RecordStyle("Zone automatiche");
            rules.enabled = enabled;
        }

        using (new EditorGUI.DisabledScope(!rules.enabled))
        {
            ZoningCard("Dal centro al bordo", DrawBandsCard);
            ZoningCard("Sulla città", DrawZoningPreviewCard);
            float width = position.width - SidebarWidth - 36f;
            bool twoColumns = width > 620f;
            float column = twoColumns ? (width - 8f) * 0.5f : width;
            CardRow(twoColumns, column, ("Parchi", DrawParksCard), ("Strade principali", DrawArterialCard));
            CardRow(twoColumns, column, ("Confini delle fasce", DrawNoiseCard), ("Vicinato", DrawSmoothingCard));
            ZoningCard("Zone che non possono confinare", DrawConflictsCard);
        }
        DrawApplyToCity();
    }

    private static void CardRow(bool twoColumns, float column, (string title, Action draw) left, (string title, Action draw) right)
    {
        if (!twoColumns)
        {
            ZoningCard(left.title, left.draw);
            ZoningCard(right.title, right.draw);
            return;
        }
        EditorGUILayout.BeginHorizontal();
        ZoningCard(left.title, left.draw, GUILayout.Width(column));
        GUILayout.Space(8f);
        ZoningCard(right.title, right.draw, GUILayout.Width(column));
        EditorGUILayout.EndHorizontal();
    }

    private static void ZoningCard(string title, Action draw, params GUILayoutOption[] options)
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox, options);
        EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        draw();
        EditorGUILayout.EndVertical();
    }

    private static void Sentence(string text) => EditorGUILayout.LabelField(text, SentenceStyle);

    // ── Fasce ────────────────────────────────────────────────────────────────

    private void DrawBandsCard()
    {
        CityZoningRules rules = Zoning;
        var bands = SortedBands(rules);
        if (bands.Count == 0)
        {
            Sentence("Nessuna fascia: tutti gli isolati restano senza zona automatica.");
            if (GUILayout.Button(new GUIContent("Crea le fasce dalle zone",
                    "Una fascia per zona: le zone più alte al centro, le più basse al bordo"), GUILayout.Width(180)))
                CreateBands();
            return;
        }

        Sentence("Gli isolati prendono la zona della fascia in cui cadono, misurata dal centro della città. " +
                 "Trascina i confini; clic su una fascia per cambiarne la zona, dividerla o toglierla; " +
                 "puoi anche trascinarci sopra una zona dal Project.");
        EditorGUILayout.Space(2);
        Rect bar = GUILayoutUtility.GetRect(10f, 38f, GUILayout.ExpandWidth(true));
        bar.xMin += 4f;
        bar.xMax -= 4f;
        DrawBandBar(bar, bands);
        Rect scale = GUILayoutUtility.GetRect(10f, 14f, GUILayout.ExpandWidth(true));
        scale.xMin += 4f;
        scale.xMax -= 4f;
        GUI.Label(scale, "centro", EditorStyles.miniLabel);
        GUI.Label(scale, "bordo della città", RightMini);
        for (int i = 0; i < bands.Count - 1; i++)
        {
            float x = scale.x + scale.width * bands[i].maxRadiusPercent / 100f;
            GUI.Label(new Rect(x - 20f, scale.y, 40f, 14f), Mathf.RoundToInt(bands[i].maxRadiusPercent) + "%", CenteredMini);
        }
    }

    private static List<CityZoneBand> SortedBands(CityZoningRules rules)
    {
        var bands = new List<CityZoneBand>();
        foreach (CityZoneBand band in rules.bands) if (band != null) bands.Add(band);
        bands.Sort((a, b) => a.maxRadiusPercent.CompareTo(b.maxRadiusPercent));
        return bands;
    }

    private void DrawBandBar(Rect bar, List<CityZoneBand> bands)
    {
        Event current = Event.current;
        EditorGUI.DrawRect(bar, new Color(0f, 0f, 0f, 0.2f));
        int control = GUIUtility.GetControlID(FocusType.Passive);

        float previous = 0f;
        for (int i = 0; i < bands.Count; i++)
        {
            CityZoneBand band = bands[i];
            float to = i == bands.Count - 1 ? 100f : Mathf.Clamp(band.maxRadiusPercent, previous, 100f);
            var cell = new Rect(bar.x + bar.width * previous / 100f, bar.y, bar.width * (to - previous) / 100f, bar.height);
            previous = to;
            if (cell.width < 0.5f) continue;
            Color color = band.zone != null ? band.zone.zoneColor : new Color(0.4f, 0.4f, 0.4f);
            color.a = 1f;
            bool hover = cell.Contains(current.mousePosition) && draggingBoundary < 0;
            EditorGUI.DrawRect(new Rect(cell.x, cell.y, Mathf.Max(1f, cell.width - 1f), cell.height),
                hover ? Color.Lerp(color, Color.white, 0.15f) : color);
            if (cell.width > 36f)
            {
                GUIStyle label = Luminance(color) > 0.55f ? BandDark : BandLight;
                GUI.Label(cell, new GUIContent(band.zone != null ? band.zone.GetDisplayName() : "nessuna zona",
                    "Clic per cambiare zona, dividere o togliere la fascia"), label);
            }

            if (current.type == EventType.MouseDown && current.button == 0 && cell.Contains(current.mousePosition) &&
                BoundaryAt(bar, bands, current.mousePosition.x) < 0)
            {
                BandMenu(band, bands);
                current.Use();
            }
            if ((current.type == EventType.DragUpdated || current.type == EventType.DragPerform) && cell.Contains(current.mousePosition))
            {
                ZoneType dropped = null;
                foreach (Object item in DragAndDrop.objectReferences)
                    if (item is ZoneType zone && !zone.IsOpenSpace) { dropped = zone; break; }
                if (dropped != null)
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Link;
                    if (current.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        SetBandZone(band, dropped);
                    }
                    current.Use();
                }
            }
        }

        for (int i = 0; i < bands.Count - 1; i++)
        {
            float x = bar.x + bar.width * bands[i].maxRadiusPercent / 100f;
            var handle = new Rect(x - 4f, bar.y - 2f, 8f, bar.height + 4f);
            EditorGUIUtility.AddCursorRect(handle, MouseCursor.ResizeHorizontal);
            EditorGUI.DrawRect(new Rect(x - 1f, bar.y - 2f, 2f, bar.height + 4f),
                draggingBoundary == i ? new Color(1f, 1f, 1f, 0.95f) : new Color(1f, 1f, 1f, 0.6f));
        }

        switch (current.GetTypeForControl(control))
        {
            case EventType.MouseDown when current.button == 0:
            {
                int boundary = BoundaryAt(bar, bands, current.mousePosition.x);
                if (boundary < 0 || !new RectOffset(0, 0, 3, 3).Add(bar).Contains(current.mousePosition)) break;
                RecordStyle("Confine della fascia");
                draggingBoundary = boundary;
                GUIUtility.hotControl = control;
                current.Use();
                break;
            }
            case EventType.MouseDrag when GUIUtility.hotControl == control && draggingBoundary >= 0 && draggingBoundary < bands.Count - 1:
            {
                float min = draggingBoundary > 0 ? bands[draggingBoundary - 1].maxRadiusPercent + 1f : 1f;
                float max = draggingBoundary + 1 < bands.Count - 1 ? bands[draggingBoundary + 1].maxRadiusPercent - 1f : 99f;
                float percent = (current.mousePosition.x - bar.x) / Mathf.Max(1f, bar.width) * 100f;
                bands[draggingBoundary].maxRadiusPercent = Mathf.Round(Mathf.Clamp(percent, min, max));
                EditorUtility.SetDirty(style);
                current.Use();
                Repaint();
                break;
            }
            case EventType.MouseUp when GUIUtility.hotControl == control:
                GUIUtility.hotControl = 0;
                draggingBoundary = -1;
                zoningPreviewKey = 0;
                EditorUtility.SetDirty(style);
                AssetDatabase.SaveAssetIfDirty(style);
                current.Use();
                break;
        }
        if (current.type == EventType.MouseMove && bar.Contains(current.mousePosition)) Repaint();
    }

    private static int BoundaryAt(Rect bar, List<CityZoneBand> bands, float mouseX)
    {
        for (int i = 0; i < bands.Count - 1; i++)
        {
            float x = bar.x + bar.width * bands[i].maxRadiusPercent / 100f;
            if (Mathf.Abs(mouseX - x) <= 5f) return i;
        }
        return -1;
    }

    private void BandMenu(CityZoneBand band, List<CityZoneBand> bands)
    {
        var menu = new GenericMenu();
        foreach (ZoneType zone in style.ZoneTypes)
        {
            if (zone == null || zone.IsOpenSpace) continue;
            ZoneType target = zone;
            menu.AddItem(new GUIContent("Zona/" + zone.GetDisplayName()), band.zone == zone, () => SetBandZone(band, target));
        }
        menu.AddSeparator(string.Empty);
        menu.AddItem(new GUIContent("Dividi in due"), false, () =>
        {
            int index = bands.IndexOf(band);
            float from = index > 0 ? bands[index - 1].maxRadiusPercent : 0f;
            float to = index == bands.Count - 1 ? 100f : band.maxRadiusPercent;
            if (to - from < 2f) return;
            RecordStyle("Dividi fascia");
            Zoning.bands.Add(new CityZoneBand
            {
                label = band.label, zone = band.zone, maxRadiusPercent = Mathf.Round((from + to) * 0.5f)
            });
            SaveStyle();
        });
        if (bands.Count > 1)
        {
            menu.AddItem(new GUIContent("Togli la fascia"), false, () =>
            {
                RecordStyle("Togli fascia");
                Zoning.bands.Remove(band);
                List<CityZoneBand> rest = SortedBands(Zoning);
                if (rest.Count > 0) rest[rest.Count - 1].maxRadiusPercent = 100f;
                SaveStyle();
            });
        }
        else menu.AddDisabledItem(new GUIContent("Togli la fascia"));
        menu.AddSeparator(string.Empty);
        menu.AddItem(new GUIContent("Rifai le fasce dalle zone"), false, () =>
        {
            if (EditorUtility.DisplayDialog("Rifai le fasce", "Sostituisco le fasce con una per zona, dalle più alte al centro alle più basse al bordo?",
                    "Rifai", "Annulla"))
                CreateBands();
        });
        menu.ShowAsContext();
    }

    private void SetBandZone(CityZoneBand band, ZoneType zone)
    {
        RecordStyle("Zona della fascia");
        band.zone = zone;
        band.label = zone != null ? zone.GetDisplayName() : band.label;
        SaveStyle();
    }

    private void CreateBands()
    {
        var zones = new List<ZoneType>();
        foreach (ZoneType zone in style.ZoneTypes)
            if (zone != null && !zone.IsOpenSpace) zones.Add(zone);
        if (zones.Count == 0) return;
        zones.Sort((a, b) => b.buildingHeight.CompareTo(a.buildingHeight));
        RecordStyle("Crea fasce");
        Zoning.bands.Clear();
        for (int i = 0; i < zones.Count; i++)
            Zoning.bands.Add(new CityZoneBand
            {
                label = zones[i].GetDisplayName(), maxRadiusPercent = Mathf.Round(100f * (i + 1) / zones.Count), zone = zones[i]
            });
        SaveStyle();
    }

    // ── Schede ───────────────────────────────────────────────────────────────

    private void DrawParksCard()
    {
        CityZoningRules rules = Zoning;
        EditorGUI.BeginChangeCheck();
        ZoneType park = ZonePopup("Zona parco", rules.parkZone, zone => zone.IsOpenSpace, "nessun parco");
        float share = rules.parkBlockShare, min = rules.parkMinBlockArea, max = rules.parkMaxBlockArea;
        int minCount = rules.parkMinCount;
        using (new EditorGUI.DisabledScope(park == null))
        {
            share = EditorGUILayout.Slider(new GUIContent("Quanti", "Quota degli isolati che diventano parco."), share, 0f, 0.5f);
            minCount = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("Almeno",
                "Parchi garantiti anche quando la quota, in una città piccola, non ne darebbe nessuno."), minCount));
            min = Mathf.Max(0f, EditorGUILayout.FloatField(new GUIContent("Area minima (m²)", "Isolati più piccoli non diventano parchi."), min));
            max = Mathf.Max(0f, EditorGUILayout.FloatField(new GUIContent("Area massima (m²)", "0 = nessun limite."), max));
        }
        if (EditorGUI.EndChangeCheck())
        {
            RecordStyle("Parchi");
            rules.parkZone = park;
            rules.parkBlockShare = share;
            rules.parkMinBlockArea = min;
            rules.parkMaxBlockArea = max;
            rules.parkMinCount = minCount;
        }
        if (rules.parkZone == null || rules.parkBlockShare <= 0f) Sentence("Nessun isolato diventa parco.");
        else
        {
            string size = rules.parkMaxBlockArea > 0f
                ? $"tra {rules.parkMinBlockArea:0} e {rules.parkMaxBlockArea:0} m²"
                : $"da almeno {rules.parkMinBlockArea:0} m²";
            string guaranteed = rules.parkMinCount > 0
                ? $" Almeno {rules.parkMinCount} parc{(rules.parkMinCount == 1 ? "o" : "hi")}, se ci sono isolati adatti."
                : string.Empty;
            Sentence($"Circa 1 isolato su {Mathf.Max(1, Mathf.RoundToInt(1f / rules.parkBlockShare))} diventa parco, " +
                     $"scelto tra quelli {size}.{guaranteed}");
        }
    }

    private void DrawArterialCard()
    {
        CityZoningRules rules = Zoning;
        EditorGUI.BeginChangeCheck();
        float pull = EditorGUILayout.Slider(new GUIContent("Spinta verso il centro",
            "Gli isolati sulle strade principali si comportano come se fossero più vicini al centro (punti % del raggio)."),
            rules.arterialPullPercent, 0f, 20f);
        ZoneType zone = ZonePopup("Zona dedicata", rules.arterialZone, z => !z.IsOpenSpace, "nessuna");
        float influence = rules.arterialMinInfluence, radius = rules.arterialMaxRadiusPercent;
        using (new EditorGUI.DisabledScope(zone == null))
        {
            influence = EditorGUILayout.Slider(new GUIContent("Quanto affacciati",
                "Quanto l'isolato deve essere vicino alla strada principale per prendere la zona dedicata."), influence, 0f, 1f);
            radius = EditorGUILayout.Slider(new GUIContent("Fino a (% del raggio)",
                "Oltre questa distanza dal centro la zona dedicata non si applica."), radius, 0f, 100f);
        }
        if (EditorGUI.EndChangeCheck())
        {
            RecordStyle("Strade principali");
            rules.arterialPullPercent = pull;
            rules.arterialZone = zone;
            rules.arterialMinInfluence = influence;
            rules.arterialMaxRadiusPercent = radius;
        }
        string text = rules.arterialPullPercent > 0.05f
            ? $"Lungo le strade principali le fasce si allungano di {rules.arterialPullPercent:0.#} punti verso il bordo."
            : "Le strade principali non spostano le fasce.";
        if (rules.arterialZone != null)
            text += $" Gli isolati molto affacciati (almeno {rules.arterialMinInfluence:P0}) entro il {rules.arterialMaxRadiusPercent:0}% " +
                    $"del raggio diventano {rules.arterialZone.GetDisplayName()}.";
        Sentence(text);
    }

    private void DrawNoiseCard()
    {
        CityZoningRules rules = Zoning;
        EditorGUI.BeginChangeCheck();
        float noise = EditorGUILayout.Slider(new GUIContent("Irregolarità", "Variazione casuale dei confini (punti % del raggio)."),
            rules.noisePercent, 0f, 20f);
        if (EditorGUI.EndChangeCheck())
        {
            RecordStyle("Confini delle fasce");
            rules.noisePercent = noise;
        }
        Sentence(rules.noisePercent < 0.05f
            ? "Confini netti: le fasce sono cerchi perfetti attorno al centro."
            : $"I confini ondeggiano di ±{rules.noisePercent:0.#} punti del raggio, così le zone si mescolano ai margini.");
    }

    private void DrawSmoothingCard()
    {
        CityZoningRules rules = Zoning;
        EditorGUI.BeginChangeCheck();
        int passes = EditorGUILayout.IntSlider(new GUIContent("Passate", "Quante volte gli isolati si adeguano ai vicini."),
            rules.smoothingIterations, 0, 5);
        float threshold = rules.smoothingThreshold;
        using (new EditorGUI.DisabledScope(passes == 0))
            threshold = EditorGUILayout.Slider(new GUIContent("Maggioranza", "Quota dei vicini con la stessa zona perché un isolato la prenda."),
                threshold, 0.5f, 1f);
        if (EditorGUI.EndChangeCheck())
        {
            RecordStyle("Vicinato");
            rules.smoothingIterations = passes;
            rules.smoothingThreshold = threshold;
        }
        Sentence(rules.smoothingIterations == 0
            ? "Ogni isolato tiene la zona della sua fascia, anche se è isolato tra zone diverse."
            : $"Un isolato prende la zona dei vicini quando almeno il {rules.smoothingThreshold:P0} di loro ce l'ha " +
              $"({rules.smoothingIterations} passat{(rules.smoothingIterations == 1 ? "a" : "e")}). Parchi e zone dedicate restano.");
    }

    private void DrawConflictsCard()
    {
        CityZoningRules rules = Zoning;
        rules.conflictRules ??= new List<ZoneConflictRule>();
        if (rules.conflictRules.Count == 0)
            Sentence("Nessun divieto: qualsiasi zona può confinare con qualsiasi altra.");
        ZoneConflictRule remove = null;
        foreach (ZoneConflictRule rule in rules.conflictRules)
        {
            if (rule == null) continue;
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            ZoneType zone = ZoneField(rule.zone, "zona", GUILayout.MinWidth(80));
            GUILayout.Label("accanto a", EditorStyles.miniLabel, GUILayout.Width(52));
            ZoneType neighbour = ZoneField(rule.neighbour, "vicino", GUILayout.MinWidth(80));
            GUILayout.Label("diventa", EditorStyles.miniLabel, GUILayout.Width(42));
            ZoneType replace = ZoneField(rule.replaceWith, "zona dei vicini", GUILayout.MinWidth(80));
            if (EditorGUI.EndChangeCheck())
            {
                RecordStyle("Conflitto tra zone");
                rule.zone = zone;
                rule.neighbour = neighbour;
                rule.replaceWith = replace;
            }
            if (GUILayout.Button(new GUIContent("×", "Togli la regola"), CloseButton, GUILayout.Width(18))) remove = rule;
            EditorGUILayout.EndHorizontal();
        }
        if (remove != null)
        {
            RecordStyle("Togli conflitto");
            rules.conflictRules.Remove(remove);
            SaveStyle();
        }
        if (GUILayout.Button(new GUIContent("+ Aggiungi divieto", "Per esempio: Industriale accanto a Residenziale diventa Commerciale"),
                GUILayout.Width(140)))
        {
            RecordStyle("Aggiungi conflitto");
            rules.conflictRules.Add(new ZoneConflictRule());
            SaveStyle();
        }
    }

    private void DrawApplyToCity()
    {
        var cities = new List<CityManager>();
        foreach (CityManager manager in Object.FindObjectsByType<CityManager>(FindObjectsInactive.Exclude))
            if (manager != null && manager.GetStyle() == style) cities.Add(manager);
        EditorGUILayout.Space(8);
        EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
        if (cities.Count == 0)
        {
            EditorGUILayout.LabelField("Nessuna città aperta usa questo stile: le regole valgono alla prossima 'Costruisci città'.",
                EditorStyles.wordWrappedMiniLabel);
        }
        else
        {
            EditorGUILayout.LabelField("Le regole si applicano con 'Costruisci città' (fase Zone). Gli edifici cambiano solo " +
                                       "rigenerando lotti ed edifici.", EditorStyles.wordWrappedMiniLabel);
            foreach (CityManager manager in cities)
            {
                if (!GUILayout.Button(new GUIContent("Riassegna le zone a '" + manager.name + "'",
                        "Esegue solo la fase Zone: gli isolati bloccati mantengono la loro zona"), GUILayout.Width(230)))
                    continue;
                CityBuildRunner.Report report = CityBuildRunner.Run(manager, CityBuildStage.Zoning);
                Debug.Log("[CityBuilder] " + string.Join(" — ", report.lines), manager);
                SceneView.RepaintAll();
                GUIUtility.ExitGUI();
            }
        }
        EditorGUILayout.EndHorizontal();
    }

    // ── Aiuti ────────────────────────────────────────────────────────────────

    private ZoneType ZonePopup(string label, ZoneType current, Func<ZoneType, bool> filter, string none)
    {
        var options = new List<ZoneType> { null };
        var names = new List<string> { "— " + none + " —" };
        foreach (ZoneType zone in style.ZoneTypes)
        {
            if (zone == null || !filter(zone)) continue;
            options.Add(zone);
            names.Add(zone.GetDisplayName());
        }
        if (current != null && !options.Contains(current))
        {
            options.Add(current);
            names.Add(current.GetDisplayName() + " (fuori dallo stile)");
        }
        int index = Mathf.Max(0, options.IndexOf(current));
        return options[EditorGUILayout.Popup(label, index, names.ToArray())];
    }

    private ZoneType ZoneField(ZoneType current, string none, params GUILayoutOption[] options)
    {
        var zones = new List<ZoneType> { null };
        var names = new List<string> { "(" + none + ")" };
        foreach (ZoneType zone in style.ZoneTypes)
        {
            if (zone == null) continue;
            zones.Add(zone);
            names.Add(zone.GetDisplayName());
        }
        if (current != null && !zones.Contains(current))
        {
            zones.Add(current);
            names.Add(current.GetDisplayName());
        }
        int index = Mathf.Max(0, zones.IndexOf(current));
        return zones[EditorGUILayout.Popup(index, names.ToArray(), options)];
    }

    private void RecordStyle(string action)
    {
        Undo.RecordObject(style, action);
        EditorUtility.SetDirty(style);
    }

    private void SaveStyle()
    {
        EditorUtility.SetDirty(style);
        AssetDatabase.SaveAssetIfDirty(style);
        Repaint();
    }

    private static float Luminance(Color c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

    private static GUIStyle bandDark, bandLight, centeredMini, sentenceStyle;
    private static GUIStyle BandDark => bandDark ??= new GUIStyle(EditorStyles.miniBoldLabel)
        { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, normal = { textColor = new Color(0.08f, 0.08f, 0.08f) } };
    private static GUIStyle BandLight => bandLight ??= new GUIStyle(EditorStyles.miniBoldLabel)
        { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, normal = { textColor = Color.white } };
    private static GUIStyle CenteredMini => centeredMini ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter };
    private static GUIStyle SentenceStyle => sentenceStyle ??= new GUIStyle(EditorStyles.wordWrappedMiniLabel)
        { normal = { textColor = EditorGUIUtility.isProSkin ? new Color(0.78f, 0.78f, 0.78f) : new Color(0.25f, 0.25f, 0.25f) } };
}
}
