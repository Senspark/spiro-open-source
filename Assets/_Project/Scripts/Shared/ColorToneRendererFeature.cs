using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Scripting;

[Preserve]
public class ColorToneRendererFeature : ScriptableRendererFeature
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ForcePreserve() { }

    public Material material;

    ColorTonePass m_Pass;

    static readonly int s_ToneColor        = Shader.PropertyToID("_ToneColor");
    static readonly int s_Intensity        = Shader.PropertyToID("_Intensity");
    static readonly int s_Saturation       = Shader.PropertyToID("_Saturation");
    static readonly int s_Brightness       = Shader.PropertyToID("_Brightness");
    static readonly int s_Contrast         = Shader.PropertyToID("_Contrast");
    static readonly int s_VignetteStrength = Shader.PropertyToID("_VignetteStrength");
    static readonly int s_GrainIntensity   = Shader.PropertyToID("_GrainIntensity");
    static readonly int s_ScanlineStrength = Shader.PropertyToID("_ScanlineStrength");
    static readonly int s_ChromaOffset     = Shader.PropertyToID("_ChromaOffset");
    static readonly int s_PosterizeLevels  = Shader.PropertyToID("_PosterizeLevels");
    static readonly int s_EdgeStrength     = Shader.PropertyToID("_EdgeStrength");
    static readonly int s_PixelSize        = Shader.PropertyToID("_PixelSize");
    static readonly int s_ThermalStrength  = Shader.PropertyToID("_ThermalStrength");

    public override void Create()
    {
        m_Pass = new ColorTonePass(name);
        m_Pass.renderPassEvent             = RenderPassEvent.AfterRenderingPostProcessing;
        m_Pass.requiresIntermediateTexture = true;
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (material == null)
        {
            LogManager.LogWarning("[ColorTone] AddRenderPasses: material is NULL — assign it in the Renderer2D asset.");
            return;
        }

        var cameraType = renderingData.cameraData.cameraType;
        if (cameraType == CameraType.Preview || cameraType == CameraType.Reflection) return;

        var filter = ColorToneFilter.Current;
        if (filter == null)
        {
            if (Time.frameCount % 60 == 0)
                LogManager.LogWarning("[ColorTone] AddRenderPasses: ColorToneFilter.Current is null — no ColorToneFilter component active in scene.");
            return;
        }

        material.SetColor(s_ToneColor,        filter.toneColor);
        material.SetFloat(s_Intensity,        filter.intensity);
        material.SetFloat(s_Saturation,       filter.saturation);
        material.SetFloat(s_Brightness,       filter.brightness);
        material.SetFloat(s_Contrast,         filter.contrast);
        material.SetFloat(s_VignetteStrength, filter.vignetteStrength);
        material.SetFloat(s_GrainIntensity,   filter.grainIntensity);
        material.SetFloat(s_ScanlineStrength, filter.scanlineStrength);
        material.SetFloat(s_ChromaOffset,     filter.chromaOffset);
        material.SetFloat(s_PosterizeLevels,  filter.posterizeLevels);
        material.SetFloat(s_EdgeStrength,     filter.edgeStrength);
        material.SetFloat(s_PixelSize,        filter.pixelSize);
        material.SetFloat(s_ThermalStrength,  filter.thermalStrength);

        m_Pass.renderPassEvent             = RenderPassEvent.AfterRenderingPostProcessing;
        m_Pass.requiresIntermediateTexture = true;
        m_Pass.Setup(material);
        renderer.EnqueuePass(m_Pass);
    }

    class ColorTonePass : ScriptableRenderPass
    {
        Material m_Material;

        [Preserve]
        public ColorTonePass(string passName)
        {
            profilingSampler = new ProfilingSampler(passName);
        }

        public void Setup(Material mat) => m_Material = mat;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();

            if (resources.isActiveTargetBackBuffer)
            {
                LogManager.LogWarning("[ColorTone] Skipping: isActiveTargetBackBuffer=true — requiresIntermediateTexture not respected on this device.");
                return;
            }

            if (!resources.activeColorTexture.IsValid())
            {
                LogManager.LogWarning("[ColorTone] Skipping: activeColorTexture is not valid.");
                return;
            }

            var desc = renderGraph.GetTextureDesc(resources.activeColorTexture);
            desc.name        = "_ColorToneSrc";
            desc.clearBuffer = false;
            TextureHandle src = renderGraph.CreateTexture(desc);

            renderGraph.AddBlitPass(
                resources.activeColorTexture, src,
                Vector2.one, Vector2.zero,
                passName: "ColorTone-Copy");

            var blitParams = new RenderGraphUtils.BlitMaterialParameters(
                src, resources.activeColorTexture, m_Material, 0);
            renderGraph.AddBlitPass(blitParams, passName: "ColorTone-Apply");
        }
    }
}
