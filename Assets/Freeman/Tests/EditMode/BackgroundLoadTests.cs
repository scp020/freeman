using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Freeman.Tests
{
    public class BackgroundLoadTests
    {
        [TestCase(72)]
        [TestCase(90)]
        public void SustainedPressureAndRecoveryHaveSeparateDelays(int refresh)
        {
            var load = new BackgroundLoad();
            Assert.Zero(load.Observe(.2f, refresh));
            for (int i = 0; i < refresh * 2; i++) Assert.Zero(load.Observe(1f / refresh, refresh));
            int level = 0;
            for (int i = 0; i < 180; i++)
            {
                int next = load.Observe(1f / 30, refresh);
                Assert.That(next - level, Is.InRange(0, 1));
                level = next;
            }
            Assert.AreEqual(5, level);
            Assert.False(load.AllowScale, "An unhelpful composite must fall back");
            for (int i = 0; i < refresh * 3; i++) Assert.AreEqual(5, load.Observe(1f / refresh, refresh));
            for (int i = 0; i < refresh * 25; i++) load.Observe(1f / refresh, refresh);
            Assert.Zero(load.Level);
        }

        [Test]
        public void HelpfulScaleStaysActiveWhileDeviceRemainsLoaded()
        {
            var load = new BackgroundLoad();
            for (int i = 0; i < 80 && load.Level < 3; i++) load.Observe(1f / 30, 90);
            Assert.AreEqual(3, load.Level);
            for (int i = 0; i < 120; i++) load.Observe(1f / 80, 90);
            Assert.True(load.AllowScale);
            Assert.AreEqual(3, load.Level);
        }

        [Test]
        public void NativeEyesSkipTheCompositeTrialButStillShedLoadAndRecover()
        {
            var load = new BackgroundLoad(allowScale: false);
            for (int frame = 0; frame < 100; frame++)
            {
                load.Observe(1f / 30, 90);
                Assert.False(load.AllowScale);
            }
            Assert.AreEqual(5, load.Level);
            for (int frame = 0; frame < 90 * 25; frame++) load.Observe(1f / 90, 90);
            Assert.Zero(load.Level);
            Assert.False(load.AllowScale);
        }

        [Test]
        public void XrCameraNeverSwitchesRendererEvenWhenTheDisplayIsNotRunning()
        {
            var original = QualitySettings.renderPipeline;
            var mobile = UnityEditor.AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Mobile_RPAsset.asset");
            var obj = new GameObject("Gekkou test camera");
            try
            {
                QualitySettings.renderPipeline = mobile;
                var eye = obj.AddComponent<Camera>();
                eye.enabled = false;
                var data = eye.GetUniversalAdditionalCameraData();
                data.allowXRRendering = true;
                var renderer = data.scriptableRenderer;
                Assert.IsNotNull(renderer);
                Assert.AreSame(mobile.scriptableRenderer, renderer);
                float[] initial = eye.layerCullDistances;
                initial[24] = 32;
                initial[25] = 24;
                initial[0] = 120;
                eye.layerCullDistances = initial;
                int scene = obj.scene.handle;
                using (var budget = new GekkouBudget(eye, obj.transform))
                {
                    for (int cycle = 0; cycle < 2; cycle++)
                    {
                        for (int i = 0; i < 180; ++i)
                        {
                            budget.Advance(1f / 30);
                            Assert.AreSame(renderer, data.scriptableRenderer);
                        }
                        Assert.AreEqual(5, GekkouBudget.PetalLevel(scene));
                        CollectionAssert.AreEqual(initial, eye.layerCullDistances);
                        if (cycle == 1) break; // Dispose while under pressure.
                        for (int i = 0; i < 90 * 25; ++i)
                        {
                            budget.Advance(1f / 90);
                            Assert.AreSame(renderer, data.scriptableRenderer);
                        }
                        Assert.AreEqual(0, GekkouBudget.PetalLevel(scene));
                    }
                }
                Assert.AreSame(renderer, data.scriptableRenderer);
                CollectionAssert.AreEqual(initial, eye.layerCullDistances);
                Assert.Zero(GekkouBudget.PetalLevel(scene));
            }
            finally
            {
                Object.DestroyImmediate(obj);
                QualitySettings.renderPipeline = original;
            }
        }

        [Test]
        public void SceneryRendererLeavesGameplayLayersAtOriginalResolution()
        {
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Mobile_RPAsset.asset");
            var main = (UniversalRendererData)asset.rendererDataList[0];
            var reduced = (UniversalRendererData)asset.rendererDataList[1];
            Assert.IsInstanceOf<SceneryFeature>(reduced.rendererFeatures[0]);
            int scenery = (1 << 24) | (1 << 25);
            Assert.AreEqual(main.opaqueLayerMask.value & ~scenery, reduced.opaqueLayerMask.value);
            Assert.AreEqual(main.transparentLayerMask.value & ~scenery, reduced.transparentLayerMask.value);
            Assert.AreEqual(1, asset.renderScale);
        }
    }
}
