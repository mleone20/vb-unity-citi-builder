using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Kit
{
/// <summary>Scheda "Pezzo del kit": facciate, piano terra, ingressi, parapetti e tetti di un kit modulare.</summary>
public sealed partial class CityKitWindow
{
    private ModularBuildingKit kit;
    private int kitStyleIndex;
    private string newKitName = "Kit";
    private bool creatingKit;
    private ModularPieceRole pieceRole = ModularPieceRole.Facade;
    private Vector3 outward = Vector3.forward;
    private bool outwardFromScene = true;
    private string pieceName = "";
    private int kitZoneIndex;
    private Vector2Int span = Vector2Int.one;
    private bool spanGuessed;

    // Palazzo intorno al pezzo, per capire il lato esterno (calcolato una volta per selezione).
    private GameObject buildingFor;
    private Bounds buildingBounds;
    private bool hasBuildingBounds;

    private void ResetKitPiece()
    {
        buildingFor = null;
        hasBuildingBounds = false;
        outwardFromScene = true;
        spanGuessed = false;
        pieceName = active != null ? active.name : "";
    }

    private void UpdateOutward()
    {
        if (active == null || !hasSelectionBounds) return;
        if (buildingFor != active)
        {
            buildingFor = active;
            hasBuildingBounds = CityKitModularActions.TryBounds(CityKitActions.ProposeBuilding(active), out buildingBounds);
        }
        if (outwardFromScene && hasBuildingBounds)
            outward = CityKitModularActions.OutwardAxis(selectionBounds, buildingBounds);
    }

    private void DrawKitPiece()
    {
        if (!hasSelectionBounds) return;
        Card("È un pezzo del kit modulare", () =>
        {
            DrawKitPicker();
            if (kit == null) return;

            ModularPieceRole previousRole = pieceRole;
            pieceRole = CityKitModularActions.Roles[EditorGUILayout.Popup("Ruolo", System.Array.IndexOf(CityKitModularActions.Roles, pieceRole),
                PieceRoleLabels())];
            if (pieceRole != previousRole) spanGuessed = false;
            bool face = CityKitModularActions.IsFaceRole(pieceRole);
            if (face)
            {
                UpdateOutward();
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PrefixLabel(new GUIContent("Lato esterno", "Il lato che guarda fuori dal palazzo. Ricavato da dove sta il pezzo " +
                                                                          "nel palazzo; la freccia verde nella scena."));
                OutwardButton("↑ N", Vector3.forward);
                OutwardButton("→ E", Vector3.right);
                OutwardButton("↓ S", Vector3.back);
                OutwardButton("← O", Vector3.left);
                EditorGUILayout.EndHorizontal();
            }

            KitPieceMeasure measure = CityKitModularActions.Measure(selectionBounds, face ? outward : Vector3.forward);
            Sentence(measure + ".");
            bool emptyKit = CityKitModularActions.PieceCount(kit) == 0;
            if (!spanGuessed)
            {
                span = CityKitModularActions.GuessSpan(kit, pieceRole, measure, active.name, !emptyKit);
                spanGuessed = true;
            }
            if (CityKitModularActions.SpansModules(pieceRole))
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PrefixLabel(new GUIContent("Occupa", "Moduli della griglia in larghezza e piani in altezza. " +
                                                                     "Proposto dal nome (es. \"2X2\") o dalle misure."));
                span.x = Mathf.Clamp(EditorGUILayout.IntField(span.x, GUILayout.Width(36)), 1, 9);
                GUILayout.Label(span.x == 1 ? "modulo" : "moduli", GUILayout.Width(48));
                using (new EditorGUI.DisabledScope(!CityKitModularActions.SpansFloors(pieceRole)))
                {
                    span.y = Mathf.Clamp(EditorGUILayout.IntField(CityKitModularActions.SpansFloors(pieceRole) ? span.y : 1, GUILayout.Width(36)), 1, 9);
                    GUILayout.Label(span.y == 1 ? "piano" : "piani", GUILayout.Width(40));
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }
            string mismatch = emptyKit ? string.Empty : CityKitModularActions.GridMismatch(kit, pieceRole, measure, span);
            if (!string.IsNullOrEmpty(mismatch))
            {
                EditorGUILayout.HelpBox("Non sta nella griglia del kit: " + mismatch + ".", MessageType.Warning);
                if (GUILayout.Button("Adatta la griglia del kit a questo pezzo", EditorStyles.miniButton))
                    Log("Griglia del kit: " + CityKitModularActions.AdoptGrid(kit, pieceRole, measure, span), kit, selectionBounds.center);
            }
            else if (emptyKit)
            {
                Sentence("È il primo pezzo: la griglia del kit (modulo e altezza dei piani) si prende dalle sue misure, " +
                         "divise per i moduli e i piani che occupa.");
            }

            pieceName = EditorGUILayout.TextField("Nome", pieceName);
            if (GUILayout.Button(new GUIContent($"Aggiungi al kit come {CityKitModularActions.RoleLabel(pieceRole).ToLowerInvariant()}",
                    "Copia i pezzi selezionati in un prefab del kit con il pivot giusto. La scena non cambia.")))
            {
                if (emptyKit) CityKitModularActions.AdoptGrid(kit, pieceRole, measure, span);
                GameObject prefab = CityKitModularActions.CreateKitPiece(kit, kitStyleIndex, selected, pieceRole, outward, pieceName, span);
                if (prefab != null)
                    Log($"{CityKitModularActions.RoleLabel(pieceRole)} '{prefab.name}' ({span.x}×{span.y}) → kit {kit.name}", prefab, selectionBounds.center);
                GUIUtility.ExitGUI();
            }

            DrawKitZone();
        });
    }

    private void DrawKitPicker()
    {
        List<ModularBuildingKit> kits = CityKitModularActions.KitsOf(style);
        if (kit != null && !kits.Contains(kit)) kits.Add(kit);
        if (kit == null && kits.Count > 0) kit = kits[0];

        EditorGUILayout.BeginHorizontal();
        var names = new string[kits.Count];
        for (int i = 0; i < kits.Count; i++) names[i] = kits[i].name;
        int index = kits.IndexOf(kit);
        int picked = EditorGUILayout.Popup("Kit", index, names);
        if (picked != index && picked >= 0) { kit = kits[picked]; kitStyleIndex = 0; }
        if (GUILayout.Button(new GUIContent("+", "Nuovo kit modulare nello stile"), EditorStyles.miniButton, GUILayout.Width(22)))
            creatingKit = !creatingKit;
        using (new EditorGUI.DisabledScope(kit == null))
            if (GUILayout.Button("•", EditorStyles.miniButton, GUILayout.Width(20))) EditorGUIUtility.PingObject(kit);
        EditorGUILayout.EndHorizontal();

        if (creatingKit || kits.Count == 0)
        {
            EditorGUILayout.BeginHorizontal();
            newKitName = EditorGUILayout.TextField("Nome del kit", newKitName);
            if (GUILayout.Button("Crea", GUILayout.Width(50)))
            {
                kit = CityKitModularActions.CreateKit(style, newKitName);
                kitStyleIndex = 0;
                creatingKit = false;
                if (kit != null) Log("Kit modulare " + kit.name, kit, selectionBounds.center);
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
        }
        if (kit == null) return;

        if (kit.styles.Count > 1)
        {
            var styleNames = new string[kit.styles.Count];
            for (int i = 0; i < kit.styles.Count; i++) styleNames[i] = kit.styles[i]?.name ?? "Stile " + (i + 1);
            kitStyleIndex = EditorGUILayout.Popup(new GUIContent("Variante", "Stile di edificio del kit in cui mettere il pezzo"),
                Mathf.Clamp(kitStyleIndex, 0, kit.styles.Count - 1), styleNames);
        }
        Sentence($"Griglia: modulo {kit.moduleWidth:0.##} m, piano terra {kit.groundFloorHeight:0.##} m, piani {kit.floorHeight:0.##} m · " +
                 $"{CityKitModularActions.PieceCount(kit)} pezzi.");
    }

    private void DrawKitZone()
    {
        List<ZoneType> zones = BuildingZones();
        if (zones.Count == 0) return;
        EditorGUILayout.BeginHorizontal();
        var names = new string[zones.Count];
        for (int i = 0; i < zones.Count; i++) names[i] = zones[i].GetDisplayName();
        kitZoneIndex = Mathf.Clamp(kitZoneIndex, 0, zones.Count - 1);
        kitZoneIndex = EditorGUILayout.Popup(new GUIContent("Usa il kit in", "Gli edifici della zona saranno anche composti con questo kit."),
            kitZoneIndex, names);
        if (GUILayout.Button("Aggiungi", GUILayout.Width(64)))
        {
            ZoneType zone = zones[kitZoneIndex];
            bool added = CityKitModularActions.AddKitToZone(zone, kit);
            if (added) Log($"Kit {kit.name} → {zone.GetDisplayName()}", zone, selectionBounds.center);
            else ShowNotification(new GUIContent("Il kit è già nella zona"));
        }
        EditorGUILayout.EndHorizontal();
    }

    private void OutwardButton(string label, Vector3 direction)
    {
        bool on = Vector3.Dot(outward, direction) > 0.9f;
        if (GUILayout.Toggle(on, label, EditorStyles.miniButton, GUILayout.Width(40)) && !on)
        {
            outward = direction;
            outwardFromScene = false;
            SceneView.RepaintAll();
        }
    }

    private static string[] roleLabels;
    private static string[] PieceRoleLabels()
    {
        if (roleLabels != null) return roleLabels;
        roleLabels = new string[CityKitModularActions.Roles.Length];
        for (int i = 0; i < roleLabels.Length; i++) roleLabels[i] = CityKitModularActions.RoleLabel(CityKitModularActions.Roles[i]);
        return roleLabels;
    }

    private void DrawOutwardInScene()
    {
        if (!hasSelectionBounds || !CityKitModularActions.IsFaceRole(pieceRole) || buildingFor != active) return;
        Vector3 pivot = CityKitModularActions.Pivot(selectionBounds, pieceRole, outward);
        Handles.color = new Color(0.3f, 0.9f, 0.4f);
        float size = Mathf.Clamp(selectionBounds.size.magnitude * 0.3f, 1f, 6f);
        Handles.ArrowHandleCap(0, pivot, Quaternion.LookRotation(outward), size, EventType.Repaint);
        Handles.SphereHandleCap(0, pivot, Quaternion.identity, size * 0.12f, EventType.Repaint);
    }
}
}
