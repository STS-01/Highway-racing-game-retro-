using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Share one URP color copy between ink and speed blur. The HUD is drawn
// afterwards. With ink off, skip the pass entirely at rest.
public sealed class TougeSpeedBlurFeature : FullScreenPassRendererFeature
{
    Material runtimeMaterial;
    public override void Create()
    {
        injectionPoint=InjectionPoint.BeforeRenderingPostProcessing;
        fetchColorBuffer=true;
        requirements=ScriptableRenderPassInput.Depth;
        passIndex=0;
        bindDepthStencilAttachment=false;
        base.Create();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer,ref RenderingData renderingData)
    {
        if(renderingData.cameraData.cameraType!=CameraType.Game) return;
        var camera=renderingData.cameraData.camera;
        if(!camera || !camera.TryGetComponent<DrivingCamera>(out var driving)) return;
        if(!driving.InkEnabled && driving.SpeedZoomBlur<.001f) return;
        if(!runtimeMaterial)
        {
            var shader=Resources.Load<Shader>("TougeSpeedBlur");
            if(!shader || !shader.isSupported) return;
            runtimeMaterial=CoreUtils.CreateEngineMaterial(shader);
        }
        runtimeMaterial.SetFloat("_Strength",driving.SpeedZoomBlur);
        runtimeMaterial.SetFloat("_Ink",driving.InkEnabled ? 1 : 0);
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
