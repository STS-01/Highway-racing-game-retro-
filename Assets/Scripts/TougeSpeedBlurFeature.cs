using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Reuse URP's render-graph compatible full-screen pass. Only the active
// driving camera requests it, and there is no full-screen copy when idle.
public sealed class TougeSpeedBlurFeature : FullScreenPassRendererFeature
{
    Material runtimeMaterial;
    public override void Create()
    {
        injectionPoint=InjectionPoint.BeforeRenderingPostProcessing;
        fetchColorBuffer=true;
        requirements=ScriptableRenderPassInput.None;
        passIndex=0;
        bindDepthStencilAttachment=false;
        base.Create();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer,ref RenderingData renderingData)
    {
        if(renderingData.cameraData.cameraType!=CameraType.Game) return;
        var camera=renderingData.cameraData.camera;
        if(!camera || !camera.TryGetComponent<DrivingCamera>(out var driving) || driving.SpeedZoomBlur<.001f) return;
        if(!runtimeMaterial)
        {
            var shader=Resources.Load<Shader>("TougeSpeedBlur");
            if(!shader || !shader.isSupported) return;
            runtimeMaterial=CoreUtils.CreateEngineMaterial(shader);
        }
        runtimeMaterial.SetFloat("_Strength",driving.SpeedZoomBlur);
        passMaterial=runtimeMaterial;
        base.AddRenderPasses(renderer,ref renderingData);
    }

    protected override void Dispose(bool disposing)
    {
        if(runtimeMaterial) CoreUtils.Destroy(runtimeMaterial);
        passMaterial=null;runtimeMaterial=null;
        base.Dispose(disposing);
    }
}
