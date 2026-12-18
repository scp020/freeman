using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Freeman.Tests
{
    public class SkyboxEventsTests
    {
        GameObject root;
        Animator animator;
        Material original, first, second;
        AnimationClip clip;

        [SetUp]
        public void SetUp()
        {
            original = RenderSettings.skybox;
            var shader = Shader.Find("Skybox/Procedural");
            first = new Material(shader);
            second = new Material(shader);
            root = Object.Instantiate(Resources.Load<GameObject>("FreemanSongs/Gekkou/GekkouPerformance"));
            animator = root.GetComponent<Animator>();
            Assert.IsNotNull(animator.GetComponent<SkyboxEvents>());
            clip = Object.Instantiate(animator.runtimeAnimatorController.animationClips[0]);
            AnimationUtility.SetAnimationEvents(clip, new[]
            {
                new AnimationEvent { time = 1, functionName = "SetSkybox", objectReferenceParameter = first },
                new AnimationEvent { time = 2, functionName = "SetSkybox", objectReferenceParameter = second },
                new AnimationEvent { time = 3, functionName = "RestoreSkybox" }
            });
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            RenderSettings.skybox = original;
            Object.DestroyImmediate(clip);
            Object.DestroyImmediate(first);
            Object.DestroyImmediate(second);
        }

        [Test]
        public void RestoreHandlesEmptySkyAndRespectsExternalChanges()
        {
            var receiver = animator.GetComponent<SkyboxEvents>();
            RenderSettings.skybox = null;
            receiver.SetSkybox(first);
            receiver.SetSkybox(second);
            receiver.SetSkybox(null);
            Assert.AreEqual(second, RenderSettings.skybox);
            receiver.RestoreSkybox();
            Assert.IsNull(RenderSettings.skybox);
            receiver.SetSkybox(first);
            RenderSettings.skybox = second;
            receiver.RestoreSkybox();
            Assert.AreEqual(second, RenderSettings.skybox);
        }

        [Test]
        public void SongClockHandlesSkippedEventsPauseRewindAndExit()
        {
            root.SetActive(false);
            var performance = new ChartPerformance(root, animator, clip);
            try
            {
                void Check(double time, Material expected)
                {
                    performance.Render(time, true);
                    Assert.AreEqual(expected, RenderSettings.skybox, $"Song time {time}");
                }
                Check(0, original);
                Check(2.5, second);
                Check(2.5, second);
                Check(1, first);
                Check(.99, original);
                Check(2, second);
                Check(3, original);
                Check(1.5, first);
                performance.Hide();
                Assert.AreEqual(original, RenderSettings.skybox);
                Check(1.5, first);
            }
            finally { performance.Dispose(); }
            Assert.AreEqual(original, RenderSettings.skybox);
        }

        [Test]
        public void ExposureFollowsSkyChangesAndSeeksWithoutEditingMaterials()
        {
            first.SetFloat("_Exposure", .66f);
            second.SetFloat("_Exposure", 1.83f);
            AnimationUtility.SetAnimationEvents(clip, new[]
            {
                new AnimationEvent { time = 1, functionName = "SetSkybox", objectReferenceParameter = first },
                new AnimationEvent { time = 1, functionName = "SetSkyboxExposure", floatParameter = 2 },
                new AnimationEvent { time = 2, functionName = "SetSkybox", objectReferenceParameter = second },
                new AnimationEvent { time = 2.5f, functionName = "RestoreSkyboxExposure" },
                new AnimationEvent { time = 3, functionName = "RestoreSkybox" }
            });
            var binding = EditorCurveBinding.FloatCurve("", typeof(SkyboxEvents), nameof(SkyboxEvents.exposureMultiplier));
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Linear(1, 0, 2, 1));
            root.SetActive(false);
            var performance = new ChartPerformance(root, animator, clip);
            try
            {
                performance.Render(1, true);
                Assert.AreEqual(0, RenderSettings.skybox.GetFloat("_Exposure"));
                var instance = RenderSettings.skybox;
                performance.Render(1.5, true);
                Assert.AreEqual(instance, RenderSettings.skybox);
                Assert.AreEqual(1, instance.GetFloat("_Exposure"), .001f);
                performance.Render(2.5, true);
                Assert.AreEqual(second, RenderSettings.skybox);
                performance.Render(2, true);
                Assert.AreEqual(2, RenderSettings.skybox.GetFloat("_Exposure"), .001f);
                performance.Render(3, true);
                Assert.AreEqual(original, RenderSettings.skybox);
                performance.Render(1.25, true);
                Assert.AreEqual(.5f, RenderSettings.skybox.GetFloat("_Exposure"), .001f);
                performance.Hide();
                Assert.AreEqual(original, RenderSettings.skybox);
                Assert.AreEqual(.66f, first.GetFloat("_Exposure"), .001f);
                Assert.AreEqual(1.83f, second.GetFloat("_Exposure"), .001f);
            }
            finally { performance.Dispose(); }
        }

        [Test]
        public void CurveAloneScalesSceneSkyWithoutCompounding()
        {
            RenderSettings.skybox = first;
            first.SetFloat("_Exposure", 1.8f);
            AnimationUtility.SetAnimationEvents(clip, new AnimationEvent[0]);
            var binding = EditorCurveBinding.FloatCurve("", typeof(SkyboxEvents), nameof(SkyboxEvents.exposureMultiplier));
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Linear(0, 1, 2, 0));
            var performance = new ChartPerformance(root, animator, clip);
            try
            {
                performance.Render(1, true);
                performance.Render(1, true);
                Assert.AreEqual(.9f, RenderSettings.skybox.GetFloat("_Exposure"), .001f);
                performance.Render(0, true);
                Assert.AreEqual(first, RenderSettings.skybox);
                performance.Render(2, true);
                Assert.AreEqual(0, RenderSettings.skybox.GetFloat("_Exposure"));
            }
            finally { performance.Dispose(); }
            Assert.AreEqual(first, RenderSettings.skybox);
            Assert.AreEqual(1.8f, first.GetFloat("_Exposure"), .001f);
        }

        [Test]
        public void AnimatorDispatchesMaterialAndRestoreEvents()
        {
            AnimationUtility.SetAnimationEvents(clip, new[]
            {
                new AnimationEvent { time = 1, functionName = "SetSkybox", objectReferenceParameter = first },
                new AnimationEvent { time = 1.25f, functionName = "SetSkyboxExposure", floatParameter = .4f },
                new AnimationEvent { time = 1.75f, functionName = "RestoreSkyboxExposure" },
                new AnimationEvent { time = 2, functionName = "SetSkybox", objectReferenceParameter = second },
                new AnimationEvent { time = 3, functionName = "RestoreSkybox" }
            });
            var controller = new AnimatorOverrideController(animator.runtimeAnimatorController);
            try
            {
                controller[animator.runtimeAnimatorController.animationClips[0]] = clip;
                animator.runtimeAnimatorController = controller;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Update(0);
                animator.Update(1.1f);
                Assert.AreEqual(first, RenderSettings.skybox);
                animator.Update(.4f);
                Assert.AreEqual(.4f, RenderSettings.skybox.GetFloat("_Exposure"), .001f);
                animator.Update(.4f);
                Assert.AreEqual(first, RenderSettings.skybox);
                animator.Update(.2f);
                Assert.AreEqual(second, RenderSettings.skybox);
                animator.Update(1);
                Assert.AreEqual(original, RenderSettings.skybox);
            }
            finally
            {
                animator.runtimeAnimatorController = null;
                Object.DestroyImmediate(controller);
            }
        }
    }
}
