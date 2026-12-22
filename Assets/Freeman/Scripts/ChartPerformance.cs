using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Freeman
{
    // One clip per performance. The controller is for editing in the Animation window;
    // only RhythmStage's song clock may advance the runtime instance.
    internal sealed class ChartPerformance
    {
        readonly GameObject anchor;
        readonly double duration;
        readonly SkyboxEvents skybox;
        readonly PetalEvents petals;
        readonly Vector2[] stills;
        double sampled = -1;
        PlayableGraph graph;
        AnimationClipPlayable playback;

        public static ChartPerformance Create(Beatmap map, Transform stage, float stride)
        {
            if (string.IsNullOrEmpty(map.PerformancePrefab)) return null;
            var prefab = Resources.Load<GameObject>(map.PerformancePrefab);
            var animator = prefab ? prefab.GetComponent<Animator>() : null;
            var controller = animator ? animator.runtimeAnimatorController : null;
            var clips = controller ? controller.animationClips : null;
            if (clips == null || clips.Length != 1 || !clips[0] || clips[0].isLooping)
            {
                Debug.LogWarning($"Skipping performance '{map.PerformancePrefab}': expected a root Animator with one non-looping clip.");
                return null;
            }

            var anchor = new GameObject("Performance origin");
            anchor.SetActive(false);
            anchor.transform.SetParent(stage, false);
            var pose = map.TrailAt(0);
            anchor.transform.SetLocalPositionAndRotation(pose.Position(stride), Quaternion.Euler(0, (float)pose.Heading, 0));
            var instance = Object.Instantiate(animator, anchor.transform, false);
            instance.gameObject.name = prefab.name;
            return new ChartPerformance(anchor, instance, clips[0]);
        }

        internal ChartPerformance(GameObject anchor, Animator animator, AnimationClip clip, Vector2[] stills = null)
        {
            this.anchor = anchor;
            this.stills = stills;
            duration = clip.length;
            petals = animator.GetComponent<PetalEvents>();
            if (petals) petals.Bind(clip);
            skybox = animator.GetComponent<SkyboxEvents>();
            if (skybox) skybox.Bind(clip);
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            graph = PlayableGraph.Create(clip.name);
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            playback = AnimationClipPlayable.Create(graph, clip);
            playback.SetSpeed(0);
            var output = AnimationPlayableOutput.Create(graph, "Performance", animator);
            output.SetSourcePlayable(playback);
            graph.Play();
        }

        public void Render(double seconds, bool active)
        {
            if (!active || seconds < 0)
            {
                Hide();
                return;
            }
            if (!anchor.activeSelf) anchor.SetActive(true);
            double time = System.Math.Min(seconds, duration);
            if (!SamePose(time))
            {
                playback.SetTime(time);
                graph.Evaluate(0);
                sampled = time;
            }
            if (petals) petals.Sample((float)time);
            if (skybox) skybox.Sample((float)time);
        }

        // Only reuse a sampled pose within one uninterrupted still interval.
        // Events above and all time-driven effects continue at the song clock.
        bool SamePose(double time)
        {
            if (stills == null) return false;
            foreach (var span in stills)
                if (time >= span.x && time <= span.y) return sampled >= span.x && sampled <= span.y;
            return false;
        }

        public void Hide()
        {
            sampled = -1;
            if (skybox) skybox.ResetSkybox();
            if (anchor.activeSelf)
            {
                if (petals) petals.ResetCues();
                anchor.SetActive(false);
            }
        }

        public void Dispose()
        {
            if (skybox) skybox.Unbind();
            if (graph.IsValid()) graph.Destroy();
        }
    }
}
