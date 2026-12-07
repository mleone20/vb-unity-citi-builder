using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Config;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Editor.Plugins.Default
{
[CityPlugin(
    "bsc.american.zoning",
    "American Zoning",
    CityPluginCategory.Zoning,
    "Zoning multicriterio per distanza, continuità spaziale e accesso alle arterie.")]
public class AmericanZoningPlugin : IZoningAssignmentPlugin
{
    public CityGenerationReport AssignZoning(CityGenerationContext context)
    {
        var report = new CityGenerationReport { warnings = new List<string>() };
        AmericanCityConfig config = context.GetConfig<AmericanCityConfig>();
        CityData data = context.cityData != null
            ? context.cityData
            : context.manager != null ? context.manager.GetCityData() : null;
        if (context.manager == null || config == null || data == null)
        {
            report.warnings.Add("CityManager, CityData o AmericanCityConfig non assegnato.");
            return report;
        }

        Undo.RecordObject(data, "Assign Procedural Zoning");
        data.densityCenters = config.BuildDensityCenters();

        // Le regole dello stile della città, se ne ha; altrimenti i campi della configurazione.
        CityStyle style = data.GetPalette() as CityStyle;
        CityZoningRules rules = style != null && style.zoning != null && style.zoning.bands.Count > 0
            ? style.zoning
            : CityZoningEngine.RulesFrom(config);
        CityZoningResult result = CityZoningEngine.Assign(data, rules, CityZoningEngine.ContextFrom(config));
        report.blocksZoned += result.zoned;

        if (result.unmapped > 0)
            report.warnings.Add($"{result.unmapped} blocchi non hanno trovato una ZoneType nelle fasce configurate.");
        if (result.poleZoned > 0 || result.arterialZoned > 0 || result.parkZoned > 0 || result.smoothed > 0 || result.conflicts > 0)
            report.warnings.Add($"Zoning: {result.poleZoned} isolati dai poli, {result.arterialZoned} lungo le arterie, " +
                                $"{result.parkZoned} parchi, {result.smoothed} smussati, {result.conflicts} corretti per conflitto.");
        EditorUtility.SetDirty(data);
        SceneView.RepaintAll();
        return report;
    }

}
}
