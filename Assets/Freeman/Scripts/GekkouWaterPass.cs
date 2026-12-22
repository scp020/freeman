using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Freeman
{
    // Only the opaque scenery underneath the waves needs a refracted image.
    // Reuse URP's culling and per-eye matrices without copying the eye buffers.
    internal sealed class GekkouWaterPass : ScriptableRenderPass
    {
        static readonly int BedColor = Shader.PropertyToID("_GekkouBedColor");
        static readonly int BedDepth = Shader.PropertyToID("_GekkouBedDepth");
        static readonly List<ShaderTagId> Tags = new()
        {
            new ShaderTagId("SRPDefaultUnlit"), new ShaderTagId("UniversalForward"),
            new ShaderTagId("UniversalForwardOnly")
        };
        // The sea renders at Geometry-1. Exclude the sea itself, the alpha-tested
        // canopy, the sky, all transparent effects and every gameplay layer.
        const int First = (int)RenderQueue.Geometry;
        const int Last = (int)RenderQueue.AlphaTest - 1;
        readonly List<Renderer> tiles = new();
        readonly List<MeshRenderer> receivers = new();
        readonly Material water;
        readonly LocalKeyword submerged;
        readonly bool supported;
        readonly GraphicsFormat depthFormat;
        readonly int layers;
        sealed class DrawData { internal RendererListHandle Receivers; }

        internal GekkouWaterPass(int layer, Material material)
        {
            water = material;
            submerged = new LocalKeyword(water.shader, "_SUBMERGED");
            supported = GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>() is { enableRenderCompatibilityMode: false };
            depthFormat = SystemInfo.IsFormatSupported(GraphicsFormat.D16_UNorm, GraphicsFormatUsage.Render) &&
                          SystemInfo.IsFormatSupported(GraphicsFormat.D16_UNorm, GraphicsFormatUsage.Sample)
                ? GraphicsFormat.D16_UNorm : SystemInfo.GetGraphicsFormat(DefaultFormat.DepthStencil);
            layers = 1 << layer;
            renderPassEvent = RenderPassEvent.BeforeRenderingOpaques - 1;
        }

        internal void AddSurface(Renderer tile)
        {
            tiles.Add(tile);
            // One near mesh and one child outer ring share each animated set.
            var part = tile.transform.parent;
            if (!part || part.TryGetComponent<Renderer>(out _)) return;
            foreach (var mesh in part.GetComponentsInChildren<MeshRenderer>(true))
            {
                var source = mesh.sharedMaterial;
                if (source && source.renderQueue >= First && source.renderQueue <= Last &&
                    source.shader.name != "Water System/SG_Water_Plane") receivers.Add(mesh);
            }
        }

        bool NeedsCapture()
        {
            foreach (var tile in tiles)
            {
                if (!tile || !tile.enabled || tile.forceRenderingOff || !tile.gameObject.activeInHierarchy || tile.sharedMaterial != water) continue;
                // With no platforms, roots or petals present the sea is open.
                foreach (var mesh in receivers)
                    if (mesh && mesh.enabled && mesh.gameObject.activeInHierarchy && !mesh.forceRenderingOff)
                        return true;
                break;
            }
            return false;
        }

        internal void Prepare(Camera eye, UniversalAdditionalCameraData data)
        {
            bool capture = supported && (eye.cullingMask & layers) != 0 && NeedsCapture();
            if (water.IsKeywordEnabled(submerged) != capture) water.SetKeyword(submerged, capture);
            if (capture) data.scriptableRenderer.EnqueuePass(this);
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var camera = frameData.Get<UniversalCameraData>();
            var rendering = frameData.Get<UniversalRenderingData>();
            var lights = frameData.Get<UniversalLightData>();
            // Keep the XR array slices intact. Only the underwater lookup
            // runs at one third per axis, the surface stays at eye resolution.
            var desc = camera.cameraTargetDescriptor;
            desc.width = (desc.width + 2) / 3;
            desc.height = (desc.height + 2) / 3;
            desc.msaaSamples = 1;
            desc.bindMS = false;
            desc.memoryless = RenderTextureMemoryless.None;
            desc.depthStencilFormat = GraphicsFormat.None;
            var color = graph.CreateTexture(new TextureDesc(desc) {
                name = "Gekkou submerged color", clearBuffer = true, clearColor = Color.clear,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            });
            desc.graphicsFormat = GraphicsFormat.None;
            desc.depthStencilFormat = depthFormat;
            var depth = UniversalRenderer.CreateRenderGraphTexture(graph, desc, "Gekkou submerged depth", true);
            using var builder = graph.AddRasterRenderPass<DrawData>("Gekkou refraction", out var data);
            var draw = RenderingUtils.CreateDrawingSettings(Tags, rendering, camera, lights, camera.defaultOpaqueSortFlags);
            var opaque = new FilteringSettings(new RenderQueueRange { lowerBound = First, upperBound = Last }, layers);
            data.Receivers = graph.CreateRendererList(new RendererListParams(rendering.cullResults, draw, opaque));
            builder.UseRendererList(data.Receivers);
            builder.UseAllGlobalTextures(true);
            builder.SetRenderAttachment(color, 0, AccessFlags.Write);
            builder.SetRenderAttachmentDepth(depth, AccessFlags.Write);
            builder.SetGlobalTextureAfterPass(color, BedColor);
            builder.SetGlobalTextureAfterPass(depth, BedDepth);
            builder.SetRenderFunc(static (DrawData d, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(d.Receivers));
        }
    }
}
