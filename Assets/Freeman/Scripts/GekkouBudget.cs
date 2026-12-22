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
        readonly Transform street, road;
        readonly List<Transform> roadSections = new(5);
        bool showingRoad;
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
            road = root.Find("Scene/Part1/Grounds");
            if (road)
            {
                foreach (var group in road.GetComponentsInChildren<LODGroup>(true))
                {
                    // Each Ground container moves with its animated rt pivot.
                    // Leave the pivots and their nested section timing intact.
                    var section = group.transform.parent;
                    if (section && section != road && section.gameObject.activeSelf && !roadSections.Contains(section))
                        roadSections.Add(section);
                }
            }
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var item in displays) if (item.running) { display = item; break; }
            if (road || MonoOutput)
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
            UpdateRoad();
#if UNITY_ANDROID && !UNITY_EDITOR
            Debug.Log($"[Freeman][Gekkou] begin frame={Time.frameCount} monoComposite={load.AllowScale} stereo={eye.stereoEnabled}");
#endif
        }

        // The player's view rotates independently of the stage. A camera-
        // aligned layer plane can slice through rails and sign assemblies.
        // Cull whole 14 m sections by head position, with a 4 m dead band.
        void UpdateRoad()
        {
            bool visible = road && road.gameObject.activeInHierarchy;
            if (visible != showingRoad)
            {
                showingRoad = visible;
                ApplyDistances();
            }
            if (!visible || farSet <= 0f) return;
            var center = eye.transform.position;
            foreach (var section in roadSections)
            {
                bool drawn = section.gameObject.activeSelf;
                // Keep the existing 24 m budget, measured at each section
                // pivot instead of at each renderer along the gaze direction.
                float range = drawn ? farSet : Mathf.Max(0f, farSet - 4f);
                bool keep = (section.position - center).sqrMagnitude <= range * range;
                if (drawn != keep) section.gameObject.SetActive(keep);
            }
        }

        internal void Advance(float seconds)
        {
            UpdateRoad();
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
            ApplyDistances();
            if (scaled == usePass) return;
            scaled = usePass;
            if (data) data.SetRenderer(usePass ? renderer : -1);
        }

        void ApplyDistances()
        {
            if (!eye || distances == null) return;
            bool trim = level >= 1 && MonoOutput;
            // Zero uses the camera far plane. All other acts retain their
            // original XR cutoffs and the optional mono load reduction.
            float scenery = trim ? Mathf.Min(farSet, 22) : farSet;
            distances[25] = showingRoad ? 0f : scenery;
            distances[24] = trim ? Mathf.Min(farStreet, 28) : farStreet;
            eye.layerCullDistances = distances;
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
            if (showingRoad)
            {
                showingRoad = false;
                ApplyDistances();
            }
            foreach (var section in roadSections)
                if (section && !section.gameObject.activeSelf) section.gameObject.SetActive(true);
            SetLevel(0);
            if (active == this) active = null;
        }
    }
}
