using UnityEngine;
using UnityEngine.SceneManagement;

namespace Freeman
{
    [DisallowMultipleComponent]
    public sealed class SkyboxEvents : MonoBehaviour
    {
        [Min(0), Tooltip("可在 Animation 中打关键帧。最终曝光 = 事件指定值（默认取天空盒材质的曝光）× 此倍率。")]
        public float exposureMultiplier = 1f;

        static readonly int Exposure = Shader.PropertyToID("_Exposure");
        AnimationEvent[] cues;
        Scene scene;
        Material original, selected, applied;
        Material instance, instanceSource;
        float? exposure;
        Material coveredSky;
        float sampleTime, coveredAt;

        // Native Animator events. The manual graph resolves these together after evaluation.
        public void SetSkybox(Material skybox)
        {
            if (cues == null && skybox) Apply(skybox, exposure);
        }

        // UnityEvent from the petal transition, independent of native Animation Events.
        public void SetCoveredSkybox(Material skybox)
        {
            if (!skybox || !isActiveAndEnabled) return;
            if (cues != null)
            {
                coveredSky = skybox;
                coveredAt = sampleTime;
            }
            Apply(skybox, exposure);
        }

        public void SetSkyboxExposure(float value)
        {
            if (cues == null) Apply(selected, value);
        }

        public void RestoreSkyboxExposure()
        {
            if (cues == null) Apply(selected, null);
        }

        public void RestoreSkybox()
        {
            if (cues == null) Apply(null, null);
        }

        void OnDidApplyAnimationProperties()
        {
            if (cues == null && Application.IsPlaying(gameObject)) Apply(selected, exposure);
        }

        internal void Bind(AnimationClip clip)
        {
            cues = System.Array.FindAll(clip.events, e =>
                e.functionName == nameof(RestoreSkybox) ||
                e.functionName == nameof(SetSkyboxExposure) ||
                e.functionName == nameof(RestoreSkyboxExposure) ||
                (e.functionName == nameof(SetSkybox) && e.objectReferenceParameter is Material));
        }

        // Reconstruct both tracks from song time, including skipped events and backward seeks.
        internal void Sample(float time)
        {
            sampleTime = time;
            if (time < coveredAt) coveredSky = null;
            Material sky = null;
            float? value = null;
            foreach (var cue in cues)
            {
                if (cue.time > time) break;
                // Later sky cues take over. Exposure keys still affect the covered sky.
                if (coveredSky && cue.time > coveredAt &&
                    (cue.functionName == nameof(SetSkybox) || cue.functionName == nameof(RestoreSkybox)))
                    coveredSky = null;
                switch (cue.functionName)
                {
                    case nameof(SetSkybox): sky = (Material)cue.objectReferenceParameter; break;
                    case nameof(SetSkyboxExposure): value = cue.floatParameter; break;
                    case nameof(RestoreSkyboxExposure): value = null; break;
                    case nameof(RestoreSkybox): sky = null; value = null; break;
                }
            }
            Apply(coveredSky ? coveredSky : sky, value);
        }

        void Apply(Material sky, float? value)
        {
            if (!isActiveAndEnabled) return;
            bool adjust = value.HasValue || exposureMultiplier != 1f;
            if (!sky && !adjust)
            {
                ResetSkybox();
                return;
            }

            // RenderSettings belongs to the active scene, even for an additive performance.
            var active = SceneManager.GetActiveScene();
            var current = RenderSettings.skybox;
            if (!applied || scene != active || current != applied)
            {
                // Leave a replacement from another system alone until the next cue.
                if (applied && scene == active && selected == sky && exposure == value) return;
                scene = active;
                original = current;
            }
            selected = sky;
            exposure = value;
            var source = sky ? sky : original;
            var target = source;
            if (source && adjust && source.HasProperty(Exposure))
            {
                if (!instance || instanceSource != source)
                {
                    ReleaseInstance();
                    instanceSource = source;
                    instance = new Material(source) { hideFlags = HideFlags.HideAndDontSave };
                }
                float baseline = value ?? source.GetFloat(Exposure);
                instance.SetFloat(Exposure, Mathf.Max(0f, baseline) * Mathf.Max(0f, exposureMultiplier));
                target = instance;
            }
            if (current != target) RenderSettings.skybox = target;
            applied = target;
        }

        void ReleaseInstance()
        {
            if (!instance) return;
            if (Application.isPlaying) Destroy(instance);
            else DestroyImmediate(instance);
            instance = instanceSource = null;
        }

        internal void ResetSkybox()
        {
            if (applied && scene == SceneManager.GetActiveScene() && RenderSettings.skybox == applied)
                RenderSettings.skybox = original;
            original = selected = applied = coveredSky = null;
            exposure = null;
            ReleaseInstance();
        }

        internal void Unbind()
        {
            ResetSkybox();
            cues = null;
        }

        void OnDisable() => ResetSkybox();
    }
}
