using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace Freeman
{
    internal sealed class BackgroundLoad
    {
        float pressure = 1, over, recovered, baseline, measuring;
        internal bool AllowScale { get; private set; }
        internal BackgroundLoad(bool allowScale = true) => AllowScale = allowScale;
        internal int Level { get; private set; }

        internal int Observe(float seconds, float hz)
        {
            if (seconds <= 0 || hz <= 0) return Level;
            float dt = Mathf.Min(seconds, .05f);
            pressure += (Mathf.Min(seconds * hz, 4) - pressure) * (1 - Mathf.Exp(-dt / .35f));
            over = pressure > 1.16f ? over + dt : 0;
            recovered = pressure < 1.045f ? recovered + dt : 0;
            if (measuring > 0)
            {
                measuring -= dt;
                // An extra surface and composite may cost more than the
                // saved shading (e.g. CPU-bound frames or tile bandwidth).
                // Stop trying for the rest of this set on an inconclusive gain.
                if (measuring <= 0 && pressure > baseline * .96f) AllowScale = false;
                over = 0;
            }
            if (over >= .55f && Level < 5)
            {
                Level++;
                over = 0;
                if (Level == 3 && AllowScale)
                {
                    baseline = pressure;
                    measuring = 1.25f;
                }
            }
            if (recovered >= 4 && Level > 0) { Level--; recovered = 0; }
            return Level;
        }
    }

    // Active only on the mobile single-camera Gekkou set. Never changes the
    // pipeline render scale, XR eye textures, gameplay layers or music clock.
    public sealed class GekkouBudget : IDisposable
    {
        static GekkouBudget active;
        readonly BackgroundLoad load;
        readonly Camera eye;
        readonly UniversalAdditionalCameraData data;
        readonly float[] distances;
        readonly float farSet, farStreet;
        readonly int renderer = -1;
        readonly RenderObjects streetPass;
        bool suppressed;
        readonly int scene;
        readonly Transform street;
        readonly XRDisplaySubsystem display;
        float hz = 90, nextRefresh;
        int level;
        bool scaled;

        internal static GekkouBudget For(Camera camera) => active?.eye == camera ? active : null;
        public static int PetalLevel(int sceneHandle) => active != null && active.scene == sceneHandle ? active.level : 0;
        internal bool DrawOutline => level < 4 && street && street.gameObject.activeInHierarchy;
        internal float Scale => level == 5 ? .68f : .82f;

        // A stopped or not-yet-started XR session can report stereoEnabled=false.
        // Never opt an XR camera into a mono intermediate, even during resume.
        bool MonoOutput => data && !data.allowXRRendering && !eye.stereoEnabled && display == null;

        internal GekkouBudget(Camera camera, Transform root)
        {
            eye = camera;
            data = eye.GetComponent<UniversalAdditionalCameraData>();
            scene = root.gameObject.scene.handle;
            street = root.Find("Scene/Part2/building");
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var item in displays) if (item.running) { display = item; break; }
            if (MonoOutput)
            {
                distances = eye.layerCullDistances;
                farSet = distances[25];
                farStreet = distances[24];
            }
            var asset = UniversalRenderPipeline.asset;
            if (data && asset && data.scriptableRenderer == asset.scriptableRenderer &&
                GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>() is { enableRenderCompatibilityMode: false })
            {
                var list = asset.rendererDataList;
                foreach (var item in list[0].rendererFeatures)
                    if (item is RenderObjects pass && pass.name == "Part2 Building Outline") streetPass = pass;
                if (MonoOutput)
                {
                    for (int i = 1; i < list.Length; i++)
                        if (list[i] && list[i].rendererFeatures.Count == 1 &&
                            list[i].rendererFeatures[0] is SceneryFeature feature && feature.isActive) renderer = i;
                }
            }
            load = new BackgroundLoad(renderer >= 0);
            active = this;
#if UNITY_ANDROID && !UNITY_EDITOR
            Debug.Log($"[Freeman][Gekkou] begin frame={Time.frameCount} monoComposite={load.AllowScale} stereo={eye.stereoEnabled}");
#endif
        }

        internal void Advance(float seconds)
        {
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 2;
                if (display != null && display.TryGetDisplayRefreshRate(out float refresh) && refresh >= 60) hz = refresh;
            }
            SetLevel(load.Observe(seconds, hz));
        }

        void SetLevel(int next)
        {
            // In XR keep URP's native eye targets, projections, sky and depth
            // clear together for the entire song. Only the set's cost may change.
            bool usePass = next >= 3 && load.AllowScale && MonoOutput;
            if (next == level && scaled == usePass) return;
            if (level >= 4 && !scaled)
            {
                RenderPipelineManager.beginCameraRendering -= ReduceOutline;
                RenderPipelineManager.endCameraRendering -= RestoreOutline;
                RestoreOutline(default, eye);
            }
            level = next;
#if UNITY_ANDROID && !UNITY_EDITOR
            Debug.Log($"[Freeman][Gekkou] frame={Time.frameCount} level={next} composite={usePass}");
#endif
            if (level >= 4 && !usePass)
            {
                RenderPipelineManager.beginCameraRendering += ReduceOutline;
                RenderPipelineManager.endCameraRendering += RestoreOutline;
            }
            // The same facade has separate outline and detail batches. Moving
            // their clip planes independently pops parts of a house in and out.
            // Keep PerformanceView's authored cutoffs stable for both eyes.
            if (eye && distances != null)
            {
                bool trim = level >= 1 && MonoOutput;
                distances[25] = trim ? Mathf.Min(farSet, 22) : farSet;
                distances[24] = trim ? Mathf.Min(farStreet, 28) : farStreet;
                eye.layerCullDistances = distances;
            }
            if (scaled == usePass) return;
            scaled = usePass;
            if (data) data.SetRenderer(usePass ? renderer : -1);
        }

        void ReduceOutline(ScriptableRenderContext _, Camera camera)
        {
            if (camera != eye || !streetPass || !streetPass.isActive) return;
            streetPass.SetActive(false);
            suppressed = true;
        }

        void RestoreOutline(ScriptableRenderContext _, Camera camera)
        {
            if (camera != eye || !suppressed) return;
            if (streetPass) streetPass.SetActive(true);
            suppressed = false;
        }

        public void Dispose()
        {
            SetLevel(0);
            if (active == this) active = null;
        }
    }
}
