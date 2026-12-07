using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Rendering;
using BSCCityBuilder.Editor.Roads.GeNa;
using Object = UnityEngine.Object;

namespace BSCCityBuilder.Editor.Windows
{
/// <summary>
/// Categoria Strade della tavolozza: per ogni tipo di strada i materiali (carreggiata, marciapiede,
/// cordolo, segnaletica, mezzeria) e il profilo GeNa, più le superfici dello stile (suolo degli isolati,
/// isola delle rotonde, profilo GeNa predefinito). Un riquadro per ruolo, su cui trascinare il materiale.
/// </summary>
public sealed partial class CityStylePaletteWindow
{
    private const string SurfacesKey = "BSCCityBuilder.Palette.Surfaces";

    /// <summary>Un riquadro della categoria Strade: un ruolo con un solo asset.</summary>
    private sealed class RoleTile
    {
        public string role;
        public string tooltip;
        public Object value;
        public Type type = typeof(Material);
        public Object owner;
        public Action<Object> assign;
        /// <summary>Testo nel riquadro vuoto (per es. "come il marciapiede").</summary>
        public string emptyHint = "Trascina qui un materiale";
        /// <summary>Asset usato quando il riquadro è vuoto, mostrato attenuato.</summary>
        public Object fallback;
        public bool dimmed;
    }

    private void AddRoadSlots(List<Slot> list)
    {
        foreach (RoadProfile road in style.RoadProfiles)
            if (road != null) list.Add(RoadSlot(road));
        list.Add(new Slot
        {
            category = Category.Roads,
            section = "Superfici",
            title = "Suolo e rotonde",
            key = SurfacesKey,
            owner = style,
            get = () => NonNull(SurfaceTiles()),
            set = _ => { },
            accepts = item => item is Material,
            countUnit = "materiali",
            drawBody = () => DrawTiles(SurfaceTiles(), DrawSurfaceOptions)
        });
    }

    private Slot RoadSlot(RoadProfile road)
    {
        return new Slot
        {
            category = Category.Roads,
            section = "Tipi di strada",
            title = road.GetDisplayName(),
            key = road,
            owner = road,
            color = road.debugColor,
            get = () => NonNull(RoadTiles(road)),
            set = _ => { },
            accepts = item => item is Material,
            countUnit = "materiali",
            drawBody = () => DrawTiles(RoadTiles(road), () => DrawRoadNotes(road))
        };
    }

    private static List<Object> NonNull(List<RoleTile> tiles)
    {
        var items = new List<Object>();
        foreach (RoleTile tile in tiles) if (tile.value != null) items.Add(tile.value);
        return items;
    }

    // ── Riquadri ─────────────────────────────────────────────────────────────

    private bool UsesGeNa => style.roadMeshes != null && style.roadMeshes.defined &&
                             style.roadMeshes.engineId == GeNaRoadMeshGenerationEngine.EngineId;

    private static Type GeNaProfileType =>
        GeNaRoadMeshGenerationEngine.FindType("GeNa.Core.GeNaRoadProfile") ?? typeof(ScriptableObject);

    private List<RoleTile> RoadTiles(RoadProfile road)
    {
        bool gena = UsesGeNa;
        bool sidewalks = road.HasSidewalks;
        var tiles = new List<RoleTile>
        {
            new RoleTile
            {
                role = "Carreggiata", owner = road, value = road.meshMaterial, dimmed = gena,
                tooltip = gena ? "Con GeNa la carreggiata usa il profilo GeNa: questo materiale vale solo con il motore City Builder."
                               : "Asfalto della carreggiata.",
                assign = m => road.meshMaterial = (Material)m
            },
            new RoleTile
            {
                role = "Marciapiede", owner = road, value = road.sidewalkMaterial, dimmed = !sidewalks,
                tooltip = sidewalks ? "Piano del marciapiede." : "Questo tipo di strada non ha marciapiedi (larghezza 0 nella pagina Sezioni stradali).",
                assign = m => road.sidewalkMaterial = (Material)m
            },
            new RoleTile
            {
                role = "Cordolo", owner = road, value = road.curbMaterial, fallback = road.sidewalkMaterial, dimmed = !sidewalks,
                emptyHint = "Come il marciapiede", tooltip = "Bordo rialzato tra carreggiata e marciapiede.",
                assign = m => road.curbMaterial = (Material)m
            },
            new RoleTile
            {
                role = "Segnaletica", owner = road, value = road.markingMaterial,
                tooltip = "Linee delle corsie e strisce pedonali.", assign = m => road.markingMaterial = (Material)m
            },
            new RoleTile
            {
                role = "Mezzeria", owner = road, value = road.centerLineMaterial, fallback = road.markingMaterial,
                emptyHint = "Come la segnaletica", tooltip = "Linea di mezzeria (per es. gialla).",
                assign = m => road.centerLineMaterial = (Material)m
            }
        };
        if (gena)
        {
            GeNaRoadMeshSettings settings = style.roadMeshes.geNa;
            GeNaRoadProfileMapping mapping = settings?.profileMappings?.Find(m => m != null && m.cityRoadProfile == road);
            tiles.Add(new RoleTile
            {
                role = "Profilo GeNa", owner = style, type = GeNaProfileType,
                value = mapping != null ? mapping.geNaRoadProfile : null,
                fallback = settings != null ? settings.roadProfile : null,
                emptyHint = "Profilo predefinito",
                tooltip = "Profilo GeNa (GeNaRoadProfile) con cui GeNa costruisce questo tipo di strada: asfalto e sezione.",
                assign = p => SetGeNaProfile(road, p)
            });
        }
        return tiles;
    }

    private List<RoleTile> SurfaceTiles()
    {
        CityBlockGroundSettings ground = style.blockGround ??= new CityBlockGroundSettings();
        CityOuterGroundSettings outer = style.outerGround ??= new CityOuterGroundSettings();
        var tiles = new List<RoleTile>
        {
            new RoleTile
            {
                role = "Suolo degli isolati", owner = style, value = ground.material, dimmed = !ground.enabled,
                tooltip = "Riempie gli isolati fino al marciapiede (terra, mattoni, lastricato...).",
                assign = m =>
                {
                    ground.material = (Material)m;
                    if (m != null) ground.enabled = true;
                }
            },
            new RoleTile
            {
                role = "Suolo attorno alla città", owner = style, value = outer.material, dimmed = !outer.enabled,
                tooltip = "Piano con collider sotto e attorno alla città, oltre le strade più esterne (prato, terra...). " +
                          "Si costruisce con la fase \"Suolo esterno\" dello Studio.",
                assign = m =>
                {
                    outer.material = (Material)m;
                    if (m != null) outer.enabled = true;
                }
            },
            new RoleTile
            {
                role = "Isola delle rotonde", owner = style, value = style.roundaboutIslandMaterial,
                tooltip = "Isola centrale delle rotonde che non hanno un materiale proprio.",
                assign = m => style.roundaboutIslandMaterial = (Material)m
            }
        };
        if (UsesGeNa)
        {
            GeNaRoadMeshSettings settings = style.roadMeshes.geNa ??= new GeNaRoadMeshSettings();
            tiles.Add(new RoleTile
            {
                role = "Profilo GeNa predefinito", owner = style, type = GeNaProfileType, value = settings.roadProfile,
                emptyHint = "Trascina qui un GeNaRoadProfile",
                tooltip = "Profilo GeNa per i tipi di strada che non ne hanno uno proprio.",
                assign = p => settings.roadProfile = p
            });
        }
        return tiles;
    }

    private void SetGeNaProfile(RoadProfile road, Object profile)
    {
        GeNaRoadMeshSettings settings = style.roadMeshes.geNa ??= new GeNaRoadMeshSettings();
        settings.profileMappings ??= new List<GeNaRoadProfileMapping>();
        GeNaRoadProfileMapping mapping = settings.profileMappings.Find(m => m != null && m.cityRoadProfile == road);
        if (mapping == null)
        {
            if (profile == null) return;
            mapping = GeNaRoadMeshGenerationEngine.CreateProfileMapping(road, settings);
            settings.profileMappings.Add(mapping);
        }
        mapping.geNaRoadProfile = profile;
    }

    // ── Disegno ──────────────────────────────────────────────────────────────

    private void DrawTiles(List<RoleTile> tiles, Action notes)
    {
        notes?.Invoke();
        float size = TileSize;
        float tileHeight = size + 36f;
        float width = Mathf.Max(size + 8f, position.width - SidebarWidth - 40f);
        int columns = Mathf.Max(1, Mathf.FloorToInt((width + 6f) / (size + 6f)));
        int rows = Mathf.CeilToInt(tiles.Count / (float)columns);
        Rect area = GUILayoutUtility.GetRect(width, rows * (tileHeight + 6f));
        for (int i = 0; i < tiles.Count; i++)
        {
            var rect = new Rect(area.x + (i % columns) * (size + 6f), area.y + (i / columns) * (tileHeight + 6f), size, tileHeight);
            DrawRoleTile(tiles[i], rect);
        }
    }

    private void DrawRoleTile(RoleTile tile, Rect rect)
    {
        Event current = Event.current;
        var image = new Rect(rect.x, rect.y, rect.width, rect.width);
        bool dragging = DragAndDrop.objectReferences.Length > 0 && image.Contains(current.mousePosition);
        Object shown = tile.value != null ? tile.value : tile.fallback;

        Color tint = GUI.color;
        if (tile.dimmed || tile.value == null) GUI.color = new Color(1f, 1f, 1f, 0.45f);
        if (shown == null) DrawDashed(image, dragging);
        else
        {
            EditorGUI.DrawRect(image, dragging ? Highlight : new Color(0f, 0f, 0f, 0.18f));
            Texture preview = AssetPreview.GetAssetPreview(shown);
            if (preview == null) preview = AssetPreview.GetMiniThumbnail(shown);
            if (preview != null) GUI.DrawTexture(new RectOffset(3, 3, 3, 3).Remove(image), preview, ScaleMode.ScaleToFit);
        }
        GUI.color = tint;
        if (tile.value == null && shown == null)
            GUI.Label(new RectOffset(4, 4, 4, 4).Remove(image), new GUIContent(tile.emptyHint, tile.tooltip), AddLabel);
        else if (tile.value == null)
        {
            var band = new Rect(image.x, image.yMax - 15f, image.width, 15f);
            EditorGUI.DrawRect(band, new Color(0.25f, 0.25f, 0.25f, 0.85f));
            GUI.Label(band, new GUIContent(tile.emptyHint.ToUpperInvariant(), tile.tooltip), RibbonLabel);
        }

        GUI.Label(new Rect(rect.x, image.yMax + 1f, rect.width, 16f), new GUIContent(tile.role, tile.tooltip), TileWeightStrong);
        EditorGUI.BeginChangeCheck();
        Object picked = EditorGUI.ObjectField(new Rect(rect.x, image.yMax + 17f, rect.width, 16f), tile.value, tile.type, false);
        if (EditorGUI.EndChangeCheck()) AssignTile(tile, picked);

        if (tile.value != null && (image.Contains(current.mousePosition)))
        {
            if (GUI.Button(new Rect(image.xMax - 18f, image.y + 2f, 16f, 16f), new GUIContent("×", "Togli (l'asset resta nel progetto)"), CloseButton))
            {
                AssignTile(tile, null);
                GUIUtility.ExitGUI();
            }
            if (current.type == EventType.MouseMove) Repaint();
        }

        switch (current.type)
        {
            case EventType.DragUpdated when image.Contains(current.mousePosition):
            case EventType.DragPerform when image.Contains(current.mousePosition):
            {
                Object dropped = null;
                foreach (Object item in DragAndDrop.objectReferences)
                    if (item != null && tile.type.IsInstanceOfType(item)) { dropped = item; break; }
                if (dropped == null) break;
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (current.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    AssignTile(tile, dropped);
                }
                current.Use();
                break;
            }
            case EventType.MouseDown when image.Contains(current.mousePosition) && current.button == 0 && shown != null:
                if (current.clickCount == 2) Selection.activeObject = shown;
                else EditorGUIUtility.PingObject(shown);
                current.Use();
                break;
            case EventType.MouseMove when image.Contains(current.mousePosition):
                Repaint();
                break;
        }
    }

    private void AssignTile(RoleTile tile, Object value)
    {
        if (tile.owner == null) return;
        Undo.RecordObject(tile.owner, "Tavolozza: " + tile.role);
        tile.assign(value);
        EditorUtility.SetDirty(tile.owner);
        AssetDatabase.SaveAssetIfDirty(tile.owner);
        Repaint();
    }

    private void DrawRoadNotes(RoadProfile road)
    {
        string engine = UsesGeNa ? "GeNa" : "City Builder";
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("Carreggiate costruite con il motore " + engine +
                                   (UsesGeNa ? ": asfalto dal profilo GeNa, marciapiedi e segnaletica dal City Builder." : "."),
            EditorStyles.wordWrappedMiniLabel);
        if (GUILayout.Button(new GUIContent("Motore…", "Apre la pagina Motore strade"), EditorStyles.miniButton, GUILayout.Width(60)))
        {
            category = Category.Engine;
            selectedKey = null;
            contentScroll = Vector2.zero;
            GUIUtility.ExitGUI();
        }
        EditorGUILayout.EndHorizontal();
        DrawSharedRoadNotice(road);
    }

    private void DrawSurfaceOptions()
    {
        CityBlockGroundSettings ground = style.blockGround ??= new CityBlockGroundSettings();
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        bool enabled = EditorGUILayout.ToggleLeft(new GUIContent("Suolo degli isolati attivo",
            "Genera il suolo che riempie gli isolati fino al marciapiede."), ground.enabled, GUILayout.Width(170));
        float tile = ground.tileSize;
        using (new EditorGUI.DisabledScope(!enabled))
        {
            EditorGUIUtility.labelWidth = 95f;
            tile = Mathf.Max(0.1f, EditorGUILayout.FloatField(new GUIContent("Ripetizione (m)",
                "Metri coperti da una ripetizione della texture."), tile, GUILayout.Width(150)));
            EditorGUIUtility.labelWidth = 0f;
        }
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(style, "Suolo degli isolati");
            ground.enabled = enabled;
            ground.tileSize = tile;
            EditorUtility.SetDirty(style);
        }
        EditorGUILayout.EndHorizontal();

        CityOuterGroundSettings outer = style.outerGround ??= new CityOuterGroundSettings();
        EditorGUILayout.BeginHorizontal();
        EditorGUI.BeginChangeCheck();
        bool outerEnabled = EditorGUILayout.ToggleLeft(new GUIContent("Suolo attorno alla città attivo",
            "Genera un piano con collider che copre la città e va oltre il bordo."), outer.enabled, GUILayout.Width(190));
        float margin = outer.margin, outerTile = outer.tileSize;
        using (new EditorGUI.DisabledScope(!outerEnabled))
        {
            EditorGUIUtility.labelWidth = 70f;
            margin = Mathf.Max(0f, EditorGUILayout.FloatField(new GUIContent("Oltre (m)",
                "Quanto il suolo va oltre le strade più esterne."), margin, GUILayout.Width(130)));
            EditorGUIUtility.labelWidth = 95f;
            outerTile = Mathf.Max(0.1f, EditorGUILayout.FloatField(new GUIContent("Ripetizione (m)",
                "Metri coperti da una ripetizione della texture."), outerTile, GUILayout.Width(150)));
            EditorGUIUtility.labelWidth = 0f;
        }
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(style, "Suolo attorno alla città");
            outer.enabled = outerEnabled;
            outer.margin = margin;
            outer.tileSize = outerTile;
            EditorUtility.SetDirty(style);
        }
        EditorGUILayout.EndHorizontal();
        if (outerEnabled && outer.material == null)
            EditorGUILayout.LabelField("Suolo attorno alla città: trascina un materiale sulla casella, altrimenti la fase lo salta.",
                EditorStyles.wordWrappedMiniLabel);
        if (style.roadMeshes != null && !style.roadMeshes.defined)
            EditorGUILayout.LabelField("Profili GeNa: lo stile riceverà motore e impostazioni dalla prima città che lo usa.",
                EditorStyles.wordWrappedMiniLabel);
    }
}
}
