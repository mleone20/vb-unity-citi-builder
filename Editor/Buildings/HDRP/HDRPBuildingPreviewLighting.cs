using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace BSCCityBuilder.Editor.Buildings.HDRP
{
/// <summary>
/// Con HDRP la camera di anteprima userebbe i volumi della scena (esposizione automatica, nebbia):
/// la luminosità cambierebbe da un edificio all'altro. Qui la camera guarda solo un volume suo,
/// con esposizione fissa, acceso soltanto mentre rende l'anteprima.
/// </summary>
[InitializeOnLoad]
internal sealed class HDRPBuildingPreviewLighting : IBuildingPreviewLighting
{
    private const int PreviewLayer = 31;

    static HDRPBuildingPreviewLighting()
    {
        ProceduralBuildingEditorWindow.PreviewLighting = new HDRPBuildingPreviewLighting();
    }

    private sealed class State
    {
        public GameObject volume;
        public VolumeProfile profile;
    }

    public object Setup(PreviewRenderUtility preview, Color background)
    {
        Camera camera = preview.camera;
        HDAdditionalCameraData data = camera.GetComponent<HDAdditionalCameraData>();
        if (data == null) data = camera.gameObject.AddComponent<HDAdditionalCameraData>();
        data.volumeLayerMask = 1 << PreviewLayer;
        data.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        data.backgroundColorHDR = background;

        var state = new State { profile = ScriptableObject.CreateInstance<VolumeProfile>() };
        state.profile.hideFlags = HideFlags.HideAndDontSave;
        Exposure exposure = state.profile.Add<Exposure>(true);
        exposure.mode.Override(ExposureMode.Fixed);
        exposure.fixedExposure.Override(ProceduralBuildingEditorWindow.PreviewExposure);
        Fog fog = state.profile.Add<Fog>(true);
        fog.enabled.Override(false);

        state.volume = new GameObject("Volume anteprima edifici") { hideFlags = HideFlags.HideAndDontSave, layer = PreviewLayer };
        Volume volume = state.volume.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 1000f;
        volume.sharedProfile = state.profile;
        preview.AddSingleGO(state.volume);
        state.volume.SetActive(false);
        return state;
    }

    public void BeginRender(object state)
    {
        if (state is State s && s.volume != null) s.volume.SetActive(true);
    }

    public void EndRender(object state)
    {
        if (state is State s && s.volume != null) s.volume.SetActive(false);
    }

    public void Cleanup(object state)
    {
        if (!(state is State s)) return;
        if (s.volume != null) Object.DestroyImmediate(s.volume);
        if (s.profile != null) Object.DestroyImmediate(s.profile);
    }
}
}
