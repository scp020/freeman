using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Freeman.Water
{
    // Only request camera copies on frames where a water surface can be seen.
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(MeshRenderer))]
    public sealed class WaterSurfaceCameraInputs : MonoBehaviour
    {
        static readonly List<WaterSurfaceCameraInputs> surfaces = new();
        static readonly Plane[] planes = new Plane[6];
        static readonly Dictionary<Camera, (UniversalAdditionalCameraData data,
            CameraOverrideOption depth, CameraOverrideOption color)> overrides = new();
        MeshRenderer surface;

        void OnEnable()
        {
            surface = GetComponent<MeshRenderer>();
            surfaces.Add(this);
            if (surfaces.Count != 1) return;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
        }

        void OnDisable()
        {
            surfaces.Remove(this);
            if (surfaces.Count != 0) return;
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.endCameraRendering -= End;
            foreach (var camera in new List<Camera>(overrides.Keys))
                End(default, camera);
        }

#if UNITY_EDITOR
        // Scene cameras ignore UniversalAdditionalCameraData. Declare the inputs
        // to URP so it schedules its own copies before drawing transparent water.
        sealed class SceneWaterInputs : ScriptableRenderPass
        {
            public SceneWaterInputs()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                ConfigureInput(ScriptableRenderPassInput.Color | ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(
                UnityEngine.Rendering.RenderGraphModule.RenderGraph graph, ContextContainer frameData) { }
        }

        static SceneWaterInputs sceneInputs;
#endif

        static void Begin(ScriptableRenderContext _, Camera camera)
        {
#if UNITY_EDITOR
            if (camera.cameraType == CameraType.SceneView)
            {
                var pipeline = UniversalRenderPipeline.asset;
                if (pipeline && (!pipeline.supportsCameraOpaqueTexture || !pipeline.supportsCameraDepthTexture)
                    && CanSeeWater(camera))
                    pipeline.scriptableRenderer.EnqueuePass(sceneInputs ??= new SceneWaterInputs());
                return;
            }
#endif
            if (camera.cameraType != CameraType.Game || overrides.ContainsKey(camera) ||
                !camera.TryGetComponent<UniversalAdditionalCameraData>(out var data) ||
                data.renderType != CameraRenderType.Base ||
                (data.requiresDepthTexture && data.requiresColorTexture) || !CanSeeWater(camera)) return;

            overrides.Add(camera, (data, data.requiresDepthOption, data.requiresColorOption));
            data.requiresDepthOption = CameraOverrideOption.On;
            data.requiresColorOption = CameraOverrideOption.On;
        }

        static bool CanSeeWater(Camera camera)
        {
#if UNITY_EDITOR
            // A preview camera may be isolated from the open scene.
            var scene = camera.scene;
#endif
            // A mono frustum can clip a water edge that's visible to only one eye.
            if (!camera.stereoEnabled) GeometryUtility.CalculateFrustumPlanes(camera, planes);
            foreach (var item in surfaces)
            {
                var mesh = item.surface;
                if (!mesh || !mesh.enabled || mesh.forceRenderingOff ||
                    (camera.cullingMask & (1 << item.gameObject.layer)) == 0) continue;
#if UNITY_EDITOR
                if (scene.IsValid() && scene != item.gameObject.scene) continue;
#endif
                if (!camera.stereoEnabled && !GeometryUtility.TestPlanesAABB(planes, mesh.bounds)) continue;

                return true;
            }
            return false;
        }

        static void End(ScriptableRenderContext _, Camera camera)
        {
            if (!overrides.Remove(camera, out var saved) || !saved.data) return;
            saved.data.requiresDepthOption = saved.depth;
            saved.data.requiresColorOption = saved.color;
        }
    }
}
