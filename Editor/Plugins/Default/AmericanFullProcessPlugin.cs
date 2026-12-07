using UnityEditor;
using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Config;
using BSCCityBuilder.Generation;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;

namespace BSCCityBuilder.Editor.Plugins.Default
{
[CityPlugin("bsc.process.american-full", "American Full Process", CityPluginCategory.Process, "Preset completo: road network + planarization + block detection + zoning + lot generation.")]
public class AmericanFullProcessPlugin : ICityProcessPlugin, ICityProcessPluginEditorUI, ICityProcessCapabilities, ICityPipelineContributor
{
    public CityProcessCapabilities Capabilities => CityProcessCapabilities.All;
    public string ConfigurationLabel => "American City Config";
    public System.Type ConfigurationType => typeof(AmericanCityConfig);

    public CityConfig CreateDefaultConfigurationAsset()
    {
        AmericanCityConfig config = ScriptableObject.CreateInstance<AmericanCityConfig>();
        config.ResetToAmericanDefaults();
        CityBuilderAssetPaths.CreateUniqueAsset(config, "AmericanCityConfig.asset");
        Selection.activeObject = config;
        return config;
    }

    public void DrawConfigurationGUI(CityConfig config)
    {
        AmericanCityConfig american = config as AmericanCityConfig;
        if (american == null)
        {
            EditorGUILayout.HelpBox("Config non valida per il plugin American Full Process.", MessageType.Warning);
            return;
        }

        UnityEditor.Editor editor = UnityEditor.Editor.CreateEditor(american);
        if (editor != null)
        {
            editor.OnInspectorGUI();
        }
    }

    public CityGenerationReport GenerateAll(CityGenerationContext context)
    {
        CityGenerationReport total = new CityGenerationReport { warnings = new List<string>() };
        AmericanCityConfig cfg = context.GetConfig<AmericanCityConfig>();
        if (cfg == null)
        {
            total.warnings.Add("AmericanCityConfig non assegnato o non compatibile con American Full Process.");
            return total;
        }

        if (context.manager == null)
        {
            total.warnings.Add("CityManager non assegnato.");
            return total;
        }

        CityData cityData = context.cityData != null ? context.cityData : context.manager.GetCityData();
        if (cityData == null)
        {
            total.warnings.Add("CityData non assegnato.");
            return total;
        }

        // La generazione sostituisce la rete: senza svuotare, nodi e strade si sommerebbero a quelli di prima.
        // (Da CityGenerationPipelineHost.GenerateAll la città è già vuota; questo copre le chiamate dirette.)
        if (context.manager.GetCityData() == cityData) context.manager.ClearForRegeneration();
        else
        {
            Undo.RecordObject(cityData, "American Full Process Generate All");
            cityData.Clear();
        }
        EditorUtility.SetDirty(cityData);

        context.config = cfg;
        context.cityData = cityData;
        total.Merge(CityGenerationPipelineHost.ExecutePipeline(context, CreatePipelineSteps(context)));
        SceneView.RepaintAll();
        return total;
    }

    /// <summary>
    /// Passi della pipeline americana: rete a griglia e zoning ad anelli del
    /// plugin, gli altri passi dai plugin attivi nelle impostazioni.
    /// </summary>
    public IEnumerable<ICityPipelineStep> CreatePipelineSteps(CityGenerationContext context)
    {
        CityPluginSettings settings = CityPluginSettingsEditorUtility.GetOrCreateSettings();
        return CityStandardPipeline.CreateSteps(
            settings,
            settings.runPlanarizationInFullGeneration,
            () => new AmericanRoadNetworkPlugin(),
            () => new AmericanZoningPlugin());
    }
}

}
