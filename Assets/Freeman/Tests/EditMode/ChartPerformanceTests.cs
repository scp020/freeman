using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Freeman.Tests
{
    public class ChartPerformanceTests
    {
        const string Folder = "FreemanSongs/Gekkou/";

        static Beatmap Gekkou() => Beatmap.Parse(Resources.Load<TextAsset>(Folder + "index").text,
            Resources.Load<TextAsset>(Folder + "freedom").text);

        [Test]
        public void GekkouTimelineUsesMusicSecondsAndMarksEveryFourBeats()
        {
            var map = Gekkou();
            var prefab = Resources.Load<GameObject>(map.PerformancePrefab);
            Assert.That(prefab.transform.Find("Effects"), Is.Not.Null);
            var clips = prefab.GetComponent<Animator>().runtimeAnimatorController.animationClips;
            Assert.That(clips, Has.Length.EqualTo(1));
            var clip = clips[0];
            Assert.IsFalse(clip.isLooping);
            Assert.That(clip.length, Is.GreaterThanOrEqualTo(Resources.Load<AudioClip>(Folder + "Gekkou").length));
            Assert.That(clip.frameRate, Is.EqualTo(104));
            var binding = EditorCurveBinding.FloatCurve("BarMarkers", typeof(Transform), "m_LocalScale.x");
            var markers = AnimationUtility.GetEditorCurve(clip, binding);
            Assert.That(markers, Is.Not.Null);
            for (int beat = 0; beat <= map.EndBeat; beat += 4)
                Assert.That(markers[beat / 4 + 1].time, Is.EqualTo(map.BeatToSeconds(beat)).Within(.00002));
            var other = Beatmap.Parse(Resources.Load<TextAsset>("FreemanSongs/Meinichi/index").text,
                Resources.Load<TextAsset>("FreemanSongs/Meinichi/liberity").text);
            Assert.IsNull(ChartPerformance.Create(other, null, .7f));
        }

        [Test]
        public void RoutePreviewMatchesTheChartAtEveryAnimationFrameAndCanBeHidden()
        {
            var map = Gekkou();
            var prefab = Resources.Load<GameObject>(map.PerformancePrefab);
            var clip = prefab.GetComponent<Animator>().runtimeAnimatorController.animationClips[0];
            var root = Object.Instantiate(prefab);
            try
            {
                var preview = root.transform.Find("RoutePreview");
                preview.gameObject.SetActive(true);
                var player = preview.Find("PlayerPose");
                var start = map.TrailAt(0);
                var facing = Quaternion.Euler(0, (float)start.Heading, 0);
                float worstDistance = 0, worstAngle = 0;
                int last = Mathf.RoundToInt(clip.length * clip.frameRate);
                for (int frame = 0; frame <= last; frame++)
                {
                    double seconds = frame / (double)clip.frameRate;
                    clip.SampleAnimation(root, (float)seconds);
                    var pose = map.TrailAt(map.SecondsToBeat(seconds));
                    var actual = start.Position(.7f) + facing * player.localPosition;
                    worstDistance = Mathf.Max(worstDistance, Vector3.Distance(actual, pose.Position(.7f)));
                    var yaw = (float)start.Heading + player.localEulerAngles.y;
                    worstAngle = Mathf.Max(worstAngle, Mathf.Abs(Mathf.DeltaAngle(yaw, (float)pose.Heading)));
                }
                Debug.Log($"Gekkou preview max errors: {worstDistance * 1000} mm, {worstAngle} degrees.");
                Assert.That(worstDistance, Is.LessThan(.0005f));
                Assert.That(worstAngle, Is.LessThan(.01f));
                preview.gameObject.SetActive(false);
                clip.SampleAnimation(root, 20);
                Assert.IsFalse(player.gameObject.activeInHierarchy);
                Assert.IsTrue(root.transform.Find("Effects").gameObject.activeInHierarchy);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void NotePreviewScrubsAllHeadsAndHoldEndsWithoutGameplay()
        {
            var map = Gekkou();
            var prefab = Resources.Load<GameObject>(map.PerformancePrefab);
            var clip = prefab.GetComponent<Animator>().runtimeAnimatorController.animationClips[0];
            var clock = AnimationUtility.GetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("NotePreview", typeof(ChartNotePreview), "songSeconds"));
            Assert.That(clock, Is.Not.Null);
            var keys = new System.Collections.Generic.HashSet<int>();
            foreach (var key in clock.keys) keys.Add(Mathf.RoundToInt(key.time * clip.frameRate));
            var instance = Object.Instantiate(prefab);
            try
            {
                var preview = instance.transform.Find("NotePreview").GetComponent<ChartNotePreview>();
                Assert.IsNull(instance.GetComponentInChildren<RhythmGame>());
                preview.gameObject.SetActive(true);
                var route = instance.transform.Find("RoutePreview");
                route.gameObject.SetActive(false);
                int heads = 0, flicks = 0, holds = 0;
                int last = Mathf.RoundToInt(clip.length * clip.frameRate);
                // Moving backwards must reproduce the full chart without a playback history.
                for (int i = last; i >= 0; i--)
                {
                    float seconds = i / clip.frameRate;
                    clip.SampleAnimation(instance, seconds);
                    Assert.That(preview.Seconds, Is.EqualTo(seconds).Within(.00002));
                    preview.Sample((note, until, remaining) =>
                    {
                        if (System.Math.Abs(until) < .00002)
                        {
                            Assert.IsTrue(keys.Contains(i));
                            heads++;
                            if (note.Swing.HasValue) flicks++;
                        }
                        if (note.Hold.Length > 1 && System.Math.Abs(remaining) < .00002)
                        {
                            Assert.IsTrue(keys.Contains(i));
                            holds++;
                        }
                    });
                }
                Assert.That(heads, Is.EqualTo(map.Notes.Length));
                Assert.That(flicks, Is.EqualTo(System.Array.FindAll(map.Notes, n => n.Swing.HasValue).Length));
                Assert.That(holds, Is.EqualTo(System.Array.FindAll(map.Notes, n => n.Hold.Length > 1).Length));
                route.gameObject.SetActive(true);
                preview.gameObject.SetActive(false);
                clip.SampleAnimation(instance, 2.5f);
                preview.Sample((note, until, end) => Assert.Fail("Disabled note preview should stay hidden."));
                Assert.IsTrue(route.gameObject.activeInHierarchy);
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void StillIntervalsFollowTheClipAndExcludeWaterAndPetalTransitions()
        {
            var clip = Resources.Load<AnimationClip>(Folder + "GekkouTimeline");
            var stills = ChartPlayPreview.FindStills(clip);
            bool Still(float t) => System.Array.Exists(stills, span => t >= span.x && t <= span.y);
            Assert.IsTrue(Still(76));
            Assert.IsTrue(Still(132));
            foreach (float t in new[] { 12f, 42.5f, 94.04f, 105.25f, 124.2f, 125.1f, 148.5f })
                Assert.IsFalse(Still(t), t.ToString());
        }

        [Test]
        public void StillIntervalsDoNotHideCurvedMotionOrReuseAPoseAcrossSeeks()
        {
            var root = new GameObject("Origin", typeof(Animator));
            var prop = new GameObject("Prop").transform;
            prop.SetParent(root.transform);
            var clip = new AnimationClip();
            var curve = new AnimationCurve(new Keyframe(0, 0), new Keyframe(2, 0, 0, 1),
                new Keyframe(4, 0, -1, 0), new Keyframe(5, 2), new Keyframe(8, 2));
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Prop", typeof(Transform), "m_LocalPosition.x"), curve);
            var stills = ChartPlayPreview.FindStills(clip);
            var performance = new ChartPerformance(root, root.GetComponent<Animator>(), clip, stills);
            try
            {
                Assert.That(stills, Has.Length.EqualTo(2));
                foreach (float t in new[] { 1f, 1.5f, 2.5f, 3f, 6f, 7f, 1f })
                {
                    performance.Render(t, true);
                    Assert.That(prop.localPosition.x, Is.EqualTo(curve.Evaluate(t)).Within(.0001f));
                }
                performance.Hide();
                prop.localPosition = Vector3.right;
                performance.Render(1.5, true);
                Assert.That(prop.localPosition.x, Is.EqualTo(0).Within(.0001f));
            }
            finally
            {
                performance.Dispose();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void SamplingTracksAbsoluteTimeAcrossFrameDropsPauseAndReplay()
        {
            var root = new GameObject("Test origin");
            root.SetActive(false);
            var prefab = Resources.Load<GameObject>(Gekkou().PerformancePrefab);
            var instance = Object.Instantiate(prefab, root.transform, false);
            var child = instance.transform.Find("Effects");
            var clip = new AnimationClip();
            AnimationUtility.SetEditorCurve(clip,
                EditorCurveBinding.FloatCurve("Effects", typeof(Transform), "m_LocalPosition.x"),
                AnimationCurve.Linear(0, 0, 150, 150));
            var performance = new ChartPerformance(root, instance.GetComponent<Animator>(), clip);
            try
            {
                performance.Render(-1, true);
                Assert.IsFalse(root.activeSelf);
                foreach (double seconds in new[] { 0d, 2.5, 2.534, 37.125, 37.125, 144.49, 12.2, 0 })
                {
                    performance.Render(seconds, true);
                    Assert.IsTrue(root.activeSelf);
                    Assert.That(child.localPosition.x, Is.EqualTo(seconds).Within(.0001));
                }
                performance.Render(144, false);
                Assert.IsFalse(root.activeSelf);
                performance.Render(1.375, true);
                Assert.That(child.localPosition.x, Is.EqualTo(1.375).Within(.0001));
            }
            finally
            {
                performance.Dispose();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(clip);
            }
        }
    }
}
