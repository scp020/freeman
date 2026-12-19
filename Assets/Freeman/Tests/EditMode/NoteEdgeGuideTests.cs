using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine;
using Side = Freeman.NoteEdgeGuide.Side;

namespace Freeman.Tests
{
    public class NoteEdgeGuideTests
    {
        static NoteEdgeGuide.Frame View(double lead = .6) => new NoteEdgeGuide.Frame(lead, Matrix4x4.identity);

        [TestCase(.6, 1.03, 0)]
        [TestCase(.6, 1.02, 0)]
        [TestCase(.6, .99, .25f)]
        [TestCase(.6, .96, .5f)]
        [TestCase(.6, .93, .75f)]
        [TestCase(.6, .90, 1)]
        [TestCase(.6, .7, 1)]
        [TestCase(.4, .7, 0)]
        [TestCase(.4, .64, .5f)]
        [TestCase(.4, 0, 1)]
        [TestCase(.4, -.001, 0)]
        public void LeadTracksSelectedSongTiming(double lead, double until, float expected)
        {
            var frame = View(lead);
            frame.Include(NoteState.Pending, until, new Vector3(-2, 0, -1));
            Assert.AreEqual(expected, frame.Left, .00001f);
            Assert.AreEqual(expected > 0 ? Side.Left : Side.None, frame.Sides);
        }

        [Test]
        public void BothSidesKeepTheirStrongestCueRegardlessOfOrder()
        {
            var frame = View();
            frame.Include(NoteState.Pending, .99, Vector3.forward);
            Assert.AreEqual(Side.Both, frame.Sides);
            frame.Include(NoteState.Pending, .96, new Vector3(2, 0, -1));
            frame.Include(NoteState.Pending, .9, new Vector3(-2, 0, -1));
            frame.Include(NoteState.Pending, .99, new Vector3(-2, 0, -1));
            Assert.AreEqual(1, frame.Left, .00001f);
            Assert.AreEqual(.5f, frame.Right, .00001f);
        }

        [Test]
        public void EachSideClearsIndependentlyWithoutCountingHitOrHeldHeads()
        {
            var l = new Vector3(-2, 0, -1);
            var r = new Vector3(2, 0, -1);
            var frame = View();
            frame.Include(NoteState.Pending, .2, l);
            frame.Include(NoteState.Pending, .3, l);
            frame.Include(NoteState.Pending, .5, r);
            Assert.AreEqual(Side.Both, frame.Sides);
            frame = View();
            frame.Include(NoteState.Hit, .1, l);
            frame.Include(NoteState.Holding, .2, l);
            frame.Include(NoteState.Pending, .4, r);
            Assert.AreEqual(Side.Right, frame.Sides);
            frame = View();
            frame.Include(NoteState.Miss, 0, r);
            frame.Include(NoteState.Pending, .3, new Vector3(.3f, 0, -1));
            Assert.AreEqual(Side.None, frame.Sides);
        }

        [TestCase(-.4f, 0, 1, (int)Side.Left)]
        [TestCase(.4f, 0, 1, (int)Side.Right)]
        [TestCase(0, 0, 1, (int)Side.Both)]
        [TestCase(0, 2, -1, (int)Side.None)]
        [TestCase(-.4f, 0, 0, (int)Side.Left)]
        [TestCase(.9f, 0, -1, (int)Side.None)]
        public void TurningHintsDoNotMirrorRearNotesOrReactToHeightAlone(float x, float y, float z, int expected)
        {
            var frame = View();
            frame.Include(NoteState.Pending, .2, new Vector3(x, y, z));
            Assert.AreEqual((Side)expected, frame.Sides);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void TurnCueStartsStrictlyBeyondFiftyDegrees(int sign)
        {
            var frame = View();
            foreach (float depth in new[] { .25f, 1f, 3f })
            {
                foreach (float degrees in new[] { 40f, 45f, 49.99f, 50f })
                {
                    float x = sign * depth * Mathf.Tan(degrees * Mathf.Deg2Rad);
                    frame.Include(NoteState.Pending, .3, new Vector3(x, 2, -depth));
                    Assert.AreEqual(Side.None, frame.Sides, $"At {degrees}° and depth {depth}");
                }
            }
            frame.Include(NoteState.Pending, .3, new Vector3(sign * Mathf.Tan(50.01f * Mathf.Deg2Rad), 0, -1));
            Assert.AreEqual(sign < 0 ? Side.Left : Side.Right, frame.Sides);
        }

        [Test]
        public void LogUsesFixedFortyDegreeViewClippedPerEye()
        {
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1));
            var clip = Matrix4x4.Perspective(110, 1, .01f, 100) * view;
            string fields = NoteEdgeLog.Ranges(clip);
            StringAssert.Contains("visibleDeg=[-40.00,40.00]", fields);
            StringAssert.Contains("leftTriangleDeg=-33.06 rightTriangleDeg=33.06", fields);
            var shifted = Matrix4x4.Frustum(-1.2f, .8f, -1, 1, 1, 100) * view;
            StringAssert.Contains("visibleDeg=[-40.00,38.66]", NoteEdgeLog.Ranges(shifted));
        }

        [Test]
        public void LogPersistsFixedViewAndOnlyChangesOfSide()
        {
            string dir = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var camera = new GameObject("Log camera", typeof(Camera)).GetComponent<Camera>();
            try
            {
                camera.aspect = 1;
                camera.fieldOfView = 90;
                camera.transform.SetPositionAndRotation(new Vector3(12, 5, -1), Quaternion.Euler(23, 70, 10));
                var log = new NoteEdgeLog(dir);
                log.Begin(camera);
                log.Begin(camera);
                string file = Path.Combine(dir, "edge-guide.log");
                var rows = File.ReadAllLines(file);
                Assert.AreEqual(2, rows.Length);
                StringAssert.Contains("event=play source=fixed playerDeg=[-40.00,40.00] fovDeg=80.00 triggerDeg=[-50.00,50.00]", rows[0]);
                StringAssert.Contains("triangleInsetDeg=4.00 circumdiameterDeg=5.00 triangleAlpha=1.00 fadeStart=1.7 fadeComplete=1.5", rows[0]);
                StringAssert.Contains("eye=Mono", rows[1]);
                StringAssert.Contains("leftTriangleDeg=-33.06 rightTriangleDeg=33.06", rows[1]);
                foreach (var side in new[] { Side.None, Side.Left, Side.Left, Side.Both, Side.Right, Side.None })
                    log.Marker(side);
                log.Flush();
                rows = File.ReadAllLines(file);
                Assert.AreEqual(6, rows.Length);
                StringAssert.EndsWith("event=triangle side=Left", rows[2]);
                StringAssert.EndsWith("side=Both", rows[3]);
                StringAssert.EndsWith("side=Right", rows[4]);
                StringAssert.EndsWith("side=None", rows[5]);
            }
            finally
            {
                Object.DestroyImmediate(camera.gameObject);
                Directory.Delete(dir, true);
            }
        }

        static void CheckTrianglesOnly(Texture2D pixels, Side sides, float level = 1)
        {
            // Project the three expected vertices independently of the shader.
            // These cameras have a 90 degree square frustum, even on non-square targets.
            int width = pixels.width, height = pixels.height;
            // ±40° sits inside each eye's ±45° projection.
            float span = width * Mathf.Tan(40 * Mathf.Deg2Rad);
            float left = (width - span) / 2, right = left + span;
            foreach (Side side in new[] { Side.Left, Side.Right })
            {
                float sign = side == Side.Left ? -1 : 1;
                float anchor = side == Side.Left ? left + span / 20 : right - span / 20;
                float yaw = Mathf.Atan(2 * anchor / width - 1) - sign * 4 * Mathf.Deg2Rad;
                var axis = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
                var outward = sign * new Vector3(axis.z, 0, -axis.x);
                Vector2 Vertex(float degrees)
                {
                    float rad = degrees * Mathf.Deg2Rad;
                    var v = axis + Mathf.Tan(2.5f * Mathf.Deg2Rad) *
                        (Mathf.Cos(rad) * outward + Mathf.Sin(rad) * Vector3.up);
                    return new Vector2((v.x / v.z + 1) * width / 2, (v.y / v.z + 1) * height / 2);
                }

                Vector2 tip = Vertex(0), top = Vertex(120), bottom = Vertex(240);
                float Distance(Vector2 a, Vector2 b, Vector2 pos) =>
                    sign * Vector2.Dot(Vector2.Perpendicular(b - a).normalized, pos - a);
                int start = side == Side.Left ? 0 : width / 2;
                int end = start + width / 2;
                int count = 0;
                float darkest = 1, brightest = 0;
                for (int y = 0; y < height; y++)
                for (int x = start; x < end; x++)
                {
                    var pos = new Vector2(x + .5f, y + .5f);
                    float distance = Mathf.Min(Distance(tip, top, pos),
                        Mathf.Min(Distance(top, bottom, pos), Distance(bottom, tip, pos)));
                    if ((sides & side) != 0 && Mathf.Abs(distance) < 1.25f) continue; // Anti-aliased edge.
                    var c = pixels.GetPixel(x, y);
                    if ((sides & side) != 0 && distance > 0)
                    {
                        count++;
                        // A bright bevel and a dark centre share the same opacity.
                        if (Mathf.Abs(c.a - level) > .01f || c.g < c.r - .01f ||
                            c.g < c.b - .01f || c.g > c.a + .01f)
                            Assert.Fail($"Expected {side} jade crystal at {x},{y} with alpha {level}, got {c}");
                        darkest = Mathf.Min(darkest, c.g / level);
                        brightest = Mathf.Max(brightest, c.g / level);
                    }
                    else if (c.a > .01f || c.maxColorComponent > .01f)
                        Assert.Fail($"Expected a clear background at {x},{y}, got {c}");
                }
                if ((sides & side) != 0)
                {
                    Assert.Greater(count, 0);
                    Assert.Greater(brightest - darkest, .25f, "Missing contrast between bevel and centre");
                }
            }
        }

        [UnityTest]
        public IEnumerator FixedViewProjectsBothMarkersAndPreservesTransparentNotes()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            const int size = 512;
            var camera = new GameObject("Fixed view test camera", typeof(Camera)).GetComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.allowHDR = false;
            var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var previous = RenderTexture.active;
            camera.targetTexture = target;
            camera.aspect = 1;
            camera.fieldOfView = 90;
            var guide = new NoteEdgeGuide(camera);
            var skin = IceNoteSkin.Create(true);
            void Read()
            {
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            }
            try
            {
                camera.transform.SetPositionAndRotation(new Vector3(3,2,-4), Quaternion.Euler(20,68,0));
                var both = View();
                both.Include(NoteState.Pending, .3, Vector3.forward);
                guide.Draw(both);
                Read();
                CheckTrianglesOnly(pixels, Side.Both);
                Assert.Less(pixels.GetPixel(256, 256).g, .01f);

                // A transparent note near the edge must keep its original color and alpha.
                var ice = skin.Part("Edge overlap", camera.transform, false, false);
                ice.transform.localPosition = new Vector3(-.535f, .25f, 1);
                ice.transform.localScale = Vector3.one * .065f;
                Read();
                Color withGuide = pixels.GetPixel(119, 320);
                yield return null;
                Read();
                Color original = pixels.GetPixel(119, 320);
                Assert.Greater(original.a, .1f);
                Assert.Less(original.r, .95f);
                Assert.AreEqual(original, withGuide);
                Assert.Less(pixels.GetPixel(120, 100).a, .01f);
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                guide.Dispose();
                skin.Dispose();
                Object.Destroy(pixels);
                Object.Destroy(target);
                Object.Destroy(camera.gameObject);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator OnlyTrianglesFadeInAndClearImmediately()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("The triangle test requires a graphics device.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            const int width = 900, height = 360;
            var camera = new GameObject("Edge test camera", typeof(Camera)).GetComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.allowHDR = false;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var guide = new NoteEdgeGuide(camera);
            var previous = RenderTexture.active;
            camera.targetTexture = target;
            camera.aspect = 1;
            camera.fieldOfView = 90;
            var stage = new GameObject("Moving chart").transform;
            stage.SetPositionAndRotation(new Vector3(4, 1, -7), Quaternion.Euler(0, 35, 0));
            camera.transform.position = stage.position;
            try
            {
                foreach (var side in new[] { Side.Left, Side.Both, Side.Right, Side.None })
                {
                    float turn = side == Side.Left ? 30 : side == Side.Right ? -30 : 0;
                    camera.transform.rotation = stage.rotation * Quaternion.Euler(0, turn, 0);
                    var frame = guide.BeginFrame(stage, .6);
                    double until = side == Side.None ? -.1 : side == Side.Both ? .96 : .8;
                    frame.Include(NoteState.Pending, until, Quaternion.Euler(0, -65, 0) * Vector3.forward);
                    frame.Include(NoteState.Pending, until, Quaternion.Euler(0, 65, 0) * Vector3.forward);
                    Assert.AreEqual(side, frame.Sides);
                    guide.Draw(frame);
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    CheckTrianglesOnly(pixels, side, side == Side.Both ? .5f : 1);
                    yield return null;
                }
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                guide.Dispose();
                target.Release();
                Object.Destroy(target);
                Object.Destroy(pixels);
                Object.Destroy(stage.gameObject);
                Object.Destroy(camera.gameObject);
            }
            yield return new ExitPlayMode();
        }

        [Test]
        public void MovingStageUsesHeadSpace()
        {
            var view = Matrix4x4.TRS(new Vector3(2, 0, -1), Quaternion.Euler(0, -90, 0), Vector3.one);
            var frame = new NoteEdgeGuide.Frame(.6, view);
            frame.Include(NoteState.Pending, .2, Vector3.forward);
            Assert.AreEqual(Side.None, frame.Sides);
            frame.Include(NoteState.Pending, .2, Vector3.zero);
            Assert.AreEqual(Side.Right, frame.Sides);
        }
    }
}
