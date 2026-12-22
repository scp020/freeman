using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Freeman
{
    // Only used with the scenery renderer. Its standard opaque/transparent
    // masks exclude layers 24/25, so the set is submitted exactly once.
    public sealed class SceneryFeature : ScriptableRendererFeature
    {
        [SerializeField] Material outline;
        SceneryPass pass;
        SkyGate suppress, restore;

        public override void Create()
        {
            pass = new SceneryPass { renderPassEvent = RenderPassEvent.BeforeRenderingOpaques };
            suppress = new SkyGate { renderPassEvent = RenderPassEvent.BeforeRenderingSkybox };
            restore = new SkyGate { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            pass.Outline = outline;
            renderer.EnqueuePass(pass);
            if (renderingData.cameraData.camera.clearFlags != CameraClearFlags.Skybox) return;
            renderer.EnqueuePass(suppress);
            renderer.EnqueuePass(restore);
        }

        // Skybox renderer lists need Skybox mode during culling AND execution.
        // Suppress only the native full-size sky while URP records its graph.
        sealed class SkyGate : ScriptableRenderPass
        {
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                frameData.Get<UniversalCameraData>().camera.clearFlags =
                    renderPassEvent == RenderPassEvent.BeforeRenderingSkybox ? CameraClearFlags.SolidColor : CameraClearFlags.Skybox;
            }
        }

        sealed class SceneryPass : ScriptableRenderPass
        {
            static readonly List<ShaderTagId> Tags = new()
            {
                new ShaderTagId("SRPDefaultUnlit"), new ShaderTagId("UniversalForward"),
                new ShaderTagId("UniversalForwardOnly")
            };
            internal Material Outline;
            sealed class SetData
            {
                internal RendererListHandle Opaque, Transparent, Lines, Sky;
                internal bool WithLines, WithSky, Stereo;
            }
            sealed class CopyData { internal TextureHandle Source, Destination; }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var camera = frameData.Get<UniversalCameraData>();
                var rendering = frameData.Get<UniversalRenderingData>();
                var lights = frameData.Get<UniversalLightData>();
                var budget = GekkouBudget.For(camera.camera);
                float scale = budget?.Scale ?? 1;
                // Preserve array shape, eye count, color space and XR usage.
                // Independent depth means the set can never occlude a note.
                var desc = camera.cameraTargetDescriptor;
                desc.width = Mathf.Max(1, Mathf.RoundToInt(desc.width * scale));
                desc.height = Mathf.Max(1, Mathf.RoundToInt(desc.height * scale));
                desc.msaaSamples = 1;
                desc.bindMS = false;
                desc.depthStencilFormat = GraphicsFormat.None;
                var color = graph.CreateTexture(new TextureDesc(desc) {
                    name = "Gekkou color", clearBuffer = true, clearColor = camera.backgroundColor,
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                });
                desc.graphicsFormat = GraphicsFormat.None;
                desc.depthStencilFormat = SystemInfo.GetGraphicsFormat(DefaultFormat.DepthStencil);
                var depth = UniversalRenderer.CreateRenderGraphTexture(graph, desc, "Gekkou depth", true);
                const int street = 1 << 24, set = street | (1 << 25);
                using (var builder = graph.AddRasterRenderPass<SetData>("Gekkou scenery", out var data))
                {
                    var draw = RenderingUtils.CreateDrawingSettings(Tags, rendering, camera, lights, camera.defaultOpaqueSortFlags);
                    var opaque = new FilteringSettings(RenderQueueRange.opaque, set);
                    data.Opaque = graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, opaque));
                    builder.UseRendererList(data.Opaque);
                    data.WithLines = Outline && (budget == null || budget.DrawOutline);
                    if (data.WithLines)
                    {
                        opaque.layerMask = street;
                        draw.overrideMaterial = Outline;
                        draw.overrideMaterialPassIndex = 0;
                        data.Lines = graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, opaque));
                        builder.UseRendererList(data.Lines);
                    }
                    data.WithSky = camera.camera.clearFlags == CameraClearFlags.Skybox;
                    data.Stereo = camera.xr.enabled && camera.xr.singlePassEnabled;
                    if (data.WithSky)
                    {
                        data.Sky = data.Stereo
                            ? graph.CreateSkyboxRendererList(camera.camera, camera.GetProjectionMatrix(0), camera.GetViewMatrix(0),
                                camera.GetProjectionMatrix(1), camera.GetViewMatrix(1))
                            : camera.xr.enabled
                                ? graph.CreateSkyboxRendererList(camera.camera, camera.GetProjectionMatrix(0), camera.GetViewMatrix(0))
                                : graph.CreateSkyboxRendererList(camera.camera);
                        builder.UseRendererList(data.Sky);
                    }
                    draw = RenderingUtils.CreateDrawingSettings(Tags, rendering, camera, lights, SortingCriteria.CommonTransparent);
                    var transparent = new FilteringSettings(RenderQueueRange.transparent, set);
                    data.Transparent = graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, transparent));
                    builder.UseRendererList(data.Transparent);
                    builder.SetRenderAttachment(color, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(depth, AccessFlags.Write);
                    builder.UseAllGlobalTextures(true);
                    builder.SetRenderFunc(static (SetData d, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.DrawRendererList(d.Opaque);
                        if (d.WithLines) ctx.cmd.DrawRendererList(d.Lines);
                        if (d.WithSky)
                        {
                            if (d.Stereo) ctx.cmd.SetSinglePassStereo(SystemInfo.supportsMultiview
                                ? SinglePassStereoMode.Multiview : SinglePassStereoMode.Instancing);
                            ctx.cmd.DrawRendererList(d.Sky);
                            if (d.Stereo) ctx.cmd.SetSinglePassStereo(SinglePassStereoMode.None);
                        }
                        ctx.cmd.DrawRendererList(d.Transparent);
                    });
                }
                using (var builder = graph.AddRasterRenderPass<CopyData>("Gekkou composite", out var copy))
                {
                    copy.Source = color;
                    copy.Destination = resources.activeColorTexture;
                    builder.UseTexture(color, AccessFlags.Read);
                    builder.SetRenderAttachment(copy.Destination, 0, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (CopyData data, RasterGraphContext ctx) =>
                    {
                        bool flip = ctx.GetTextureUVOrigin(in data.Source) != ctx.GetTextureUVOrigin(in data.Destination);
                        Blitter.BlitTexture(ctx.cmd, data.Source, flip ? new Vector4(1,-1,0,1) : new Vector4(1,1,0,0), 0, true);
                    });
                }
            }
        }
    }
}
