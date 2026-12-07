using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Editor.Roads;
using BSCCityBuilder.Management;

namespace BSCCityBuilder.Editor.Tools
{
public enum CityChecklistState
{
    /// <summary>Fatto.</summary>
    Done,
    /// <summary>Si può costruire, ma conviene guardarci.</summary>
    Warning,
    /// <summary>Manca qualcosa di necessario.</summary>
    Missing,
    /// <summary>Facoltativo e non usato.</summary>
    Off
}

/// <summary>Dove porta il pulsante di una riga della checklist.</summary>
public enum CityChecklistTarget
{
    None,
    Style,
    Draw,
    PaletteZoning,
    PaletteBuildings,
    PaletteParks,
    PaletteFurniture,
    PaletteTraffic,
    PaletteRoads,
    Build,
    Verify
}

public sealed class CityChecklistLine
{
    public CityChecklistState state;
    public string label;
    public string text;
    public string button;
    public CityChecklistTarget target;
}

/// <summary>
/// Stato della città in poche righe, per lo Studio: stile, rete, zone, edifici, parchi, arredo, traffico, suolo,
/// cosa è costruito e l'ultima verifica. Solo lettura e veloce: non genera e non costruisce niente.
/// </summary>
public static class CityChecklist
{
    public static List<CityChecklistLine> Build(CityManager manager)
    {
        var lines = new List<CityChecklistLine>();
        CityData data = manager != null ? manager.GetCityData() : null;
        if (data == null) return lines;
        CityStyle style = manager.GetStyle();

        // Stile
        lines.Add(style != null
            ? Line(CityChecklistState.Done, "Stile", style.name, "Modifica", CityChecklistTarget.Style)
            : Line(CityChecklistState.Missing, "Stile", "nessuno stile: zone, arredo e traffico non hanno da dove venire", "Scegli", CityChecklistTarget.Style));

        // Rete
        int segments = data.segments.Count, blocks = 0, lots = data.lots.Count;
        foreach (CityBlock block in data.blocks)
            if (block != null && block.vertices != null && block.vertices.Count >= 3) blocks++;
        if (segments == 0)
            lines.Add(Line(CityChecklistState.Missing, "Strade", "nessuna strada: disegnale o generale", "Disegna", CityChecklistTarget.Draw));
        else if (blocks == 0)
            lines.Add(Line(CityChecklistState.Warning, "Strade", $"{segments} strade ma nessun isolato chiuso: senza isolati non ci sono edifici",
                "Disegna", CityChecklistTarget.Draw));
        else
            lines.Add(Line(CityChecklistState.Done, "Strade", $"{segments} strade, {blocks} isolati, {lots} lotti", null, CityChecklistTarget.None));

        // Zone ed edifici, dagli isolati come sono adesso.
        var counts = new Dictionary<ZoneType, int>();
        int unzoned = 0, parks = 0;
        foreach (CityBlock block in data.blocks)
        {
            if (block == null || block.vertices == null || block.vertices.Count < 3) continue;
            if (block.zoning == null) { unzoned++; continue; }
            counts[block.zoning] = counts.TryGetValue(block.zoning, out int n) ? n + 1 : 1;
            if (block.zoning.IsOpenSpace) parks++;
        }
        if (blocks > 0)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<ZoneType, int> pair in counts) parts.Add($"{pair.Key.GetDisplayName()} {pair.Value}");
            string zonesText = parts.Count > 0 ? string.Join(", ", parts) : "nessuna";
            if (unzoned > 0) zonesText += $"; {unzoned} senza zona";
            lines.Add(Line(unzoned == 0 && counts.Count > 0 ? CityChecklistState.Done : CityChecklistState.Warning,
                "Zone", zonesText, "Zone", CityChecklistTarget.PaletteZoning));

            var empty = new List<string>();
            foreach (ZoneType zone in counts.Keys)
                if (!zone.IsOpenSpace && !CityVerifier.HasBuildings(zone)) empty.Add(zone.GetDisplayName());
            lines.Add(empty.Count == 0
                ? Line(CityChecklistState.Done, "Edifici", "ogni zona usata ha edifici o kit", "Edifici", CityChecklistTarget.PaletteBuildings)
                : Line(CityChecklistState.Missing, "Edifici", "senza edifici: " + string.Join(", ", empty) + " (i loro isolati restano vuoti)",
                    "Edifici", CityChecklistTarget.PaletteBuildings));
        }

        if (style != null)
        {
            // Parchi
            int parkStyles = 0;
            if (style.openSpace != null)
                foreach (OpenSpaceStyle s in style.openSpace.styles) if (s != null && s.enabled) parkStyles++;
            if (parkStyles == 0)
                lines.Add(Line(parks > 0 ? CityChecklistState.Warning : CityChecklistState.Off, "Parchi",
                    parks > 0 ? $"{parks} isolati a parco ma lo stile non ha oggetti per i parchi" : "nessun oggetto per i parchi",
                    "Parchi", CityChecklistTarget.PaletteParks));
            else
                lines.Add(Line(CityChecklistState.Done, "Parchi", $"{parks} isolati a parco, {parkStyles} tipi di parco", "Parchi", CityChecklistTarget.PaletteParks));

            // Arredo
            int furniture = CountRules(style.streetFurniture);
            lines.Add(furniture > 0
                ? Line(CityChecklistState.Done, "Arredo", $"{furniture} regole", "Arredo", CityChecklistTarget.PaletteFurniture)
                : Line(CityChecklistState.Off, "Arredo", "nessun arredo (lampioni, alberi, semafori…)", "Arredo", CityChecklistTarget.PaletteFurniture));

            // Traffico
            int traffic = 0;
            if (style.traffic != null)
                foreach (TrafficRule rule in style.traffic.rules) if (rule != null && rule.enabled && HasAny(rule.prefabs)) traffic++;
            lines.Add(traffic > 0
                ? Line(CityChecklistState.Done, "Traffico", $"{traffic} regole", "Traffico", CityChecklistTarget.PaletteTraffic)
                : Line(CityChecklistState.Off, "Traffico", "nessun veicolo", "Traffico", CityChecklistTarget.PaletteTraffic));

            // Suolo
            CityBlockGroundSettings block = style.blockGround;
            CityOuterGroundSettings outer = style.outerGround;
            bool blockOn = block != null && block.enabled && block.material != null;
            bool outerOn = OuterGroundBuilder.IsActive(outer);
            bool outerBroken = outer != null && outer.enabled && outer.material == null;
            string groundText = (blockOn ? "isolati sì" : "isolati no") + ", " + (outerOn ? "attorno alla città sì" : "attorno alla città no");
            if (outerBroken) groundText += " (attivo ma senza materiale)";
            lines.Add(Line(outerBroken ? CityChecklistState.Warning : outerOn ? CityChecklistState.Done : CityChecklistState.Off,
                "Suolo", groundText, "Strade", CityChecklistTarget.PaletteRoads));
        }

        // Costruita
        if (segments > 0)
        {
            var built = new List<string>();
            var missing = new List<string>();
            bool roads = false;
            foreach (Transform child in manager.transform)
                if (child.name.StartsWith("Generated Roads") || child.name.StartsWith("Generated Road Surfaces")) roads = true;
            (roads ? built : missing).Add("strade");
            if (lots > 0) (GameObject.Find(CityBuildingSpawner.SpawnRootName) != null ? built : missing).Add("edifici");
            if (style != null)
            {
                if (parks > 0 && style.openSpace != null) (HasChild(manager, OpenSpaceHost.OutputRootName) ? built : missing).Add("parchi");
                if (CountRules(style.streetFurniture) > 0) (HasChild(manager, StreetFurnitureHost.OutputRootName) ? built : missing).Add("arredo");
                if (style.traffic != null && style.traffic.rules.Count > 0) (HasChild(manager, TrafficHost.OutputRootName) ? built : missing).Add("traffico");
                if (OuterGroundBuilder.IsActive(style.outerGround)) (HasChild(manager, OuterGroundBuilder.RootName) ? built : missing).Add("suolo esterno");
            }
            string text = missing.Count == 0 ? "costruito: " + string.Join(", ", built)
                : "da costruire: " + string.Join(", ", missing) + (built.Count > 0 ? "; già fatto: " + string.Join(", ", built) : "");
            lines.Add(Line(missing.Count == 0 ? CityChecklistState.Done : built.Count == 0 ? CityChecklistState.Missing : CityChecklistState.Warning,
                "Costruita", text, missing.Count > 0 ? "Costruisci" : null, missing.Count > 0 ? CityChecklistTarget.Build : CityChecklistTarget.None));
        }

        // Verifica
        if (CityVerifier.LastReports.TryGetValue(manager, out CityCheckReport report) && report != null)
        {
            int errors = report.Count(CityCheckSeverity.Error), warnings = report.Count(CityCheckSeverity.Warning);
            string when = report.when.ToString("HH:mm");
            lines.Add(Line(errors > 0 ? CityChecklistState.Missing : warnings > 0 ? CityChecklistState.Warning : CityChecklistState.Done,
                "Verifica", errors + warnings == 0 ? $"a posto (alle {when})" : $"{errors} da sistemare, {warnings} da controllare (alle {when})",
                "Verifica", CityChecklistTarget.Verify));
        }
        else
        {
            lines.Add(Line(CityChecklistState.Off, "Verifica", "non ancora verificata in questa sessione", "Verifica", CityChecklistTarget.Verify));
        }
        return lines;
    }

    private static CityChecklistLine Line(CityChecklistState state, string label, string text, string button, CityChecklistTarget target)
    {
        return new CityChecklistLine { state = state, label = label, text = text, button = button, target = target };
    }

    private static int CountRules(StreetFurnitureSet set)
    {
        int count = 0;
        if (set != null)
            foreach (StreetFurnitureRule rule in set.rules) if (rule != null && rule.enabled && HasAny(rule.prefabs)) count++;
        return count;
    }

    private static bool HasAny(List<GameObject> prefabs)
    {
        if (prefabs == null) return false;
        foreach (GameObject prefab in prefabs) if (prefab != null) return true;
        return false;
    }

    private static bool HasChild(CityManager manager, string name) => manager.transform.Find(name) != null;
}
}
