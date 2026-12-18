using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Freeman.Tests
{
    public class ChartPlayPreviewTests
    {
        [UnityTest]
        public IEnumerator EnvironmentToggleFollowsTheAnimationAndSkipsGameplay()
        {
            EditorSceneManager.OpenScene("Assets/Freeman/Resources/FreemanSongs/Gekkou/Gekkou_Env.unity");
            yield return new EnterPlayMode();
            var camera = Camera.main.transform;
            var preview = Object.FindFirstObjectByType<ChartPlayPreview>();
            Assert.IsNotNull(preview);
            var animator = preview.GetComponent<Animator>();
            var notes = preview.GetComponentInChildren<ChartNotePreview>();
            Assert.IsNull(preview.GetComponentInChildren<RhythmGame>());
            var clip = animator.runtimeAnimatorController.animationClips[0];
            var song = Beatmap.Parse(Resources.Load<TextAsset>("FreemanSongs/Gekkou/index").text,
                Resources.Load<TextAsset>("FreemanSongs/Gekkou/freedom").text);
            var settings = new SerializedObject(preview);
            void Toggle(bool value)
            {
                settings.FindProperty("previewNotesAndMusic").boolValue = value;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            int Strokes() => notes.GetComponentsInChildren<LineRenderer>().Count(r => r.enabled);
            void Seek(float seconds)
            {
                animator.Play("GekkouTimeline", 0, seconds / clip.length);
                animator.Update(0);
            }
            void CheckHeading()
            {
                float heading = (float)(song.TrailAt(song.SecondsToBeat(notes.Seconds)).Heading - song.TrailAt(0).Heading);
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(camera.eulerAngles.y,
                    preview.transform.eulerAngles.y + heading)), Is.LessThan(.01f));
            }

            Toggle(true);
            yield return null;
            Seek(2.15f);
            yield return null;
            var audio = preview.GetComponent<AudioSource>();
            Assert.IsNotNull(audio);
            Assert.AreEqual(Resources.Load<AudioClip>("FreemanSongs/Gekkou/Gekkou"), audio.clip);
            Assert.IsTrue(audio.isPlaying);
            Assert.That(audio.timeSamples / (double)audio.clip.frequency, Is.EqualTo(notes.Seconds).Within(.12));
            Assert.GreaterOrEqual(Strokes(), 4);
            Toggle(false);
            yield return null;
            Assert.IsFalse(audio.isPlaying);
            Assert.AreEqual(0, Strokes());
            // The animated PlayerPose moves the rig. Heading preview must preserve the camera mount.
            preview.enabled = false;
            var originalRotation = camera.localRotation;
            var originalPosition = camera.localPosition;
            preview.enabled = true;
            var route = preview.transform.Find("RoutePreview");
            route.gameObject.SetActive(false);
            animator.speed = 0;
            Seek((float)song.BeatToSeconds(17.5));
            yield return null;
            CheckHeading();
            Assert.AreEqual(originalPosition, camera.localPosition);
            settings.FindProperty("followChartHeading").boolValue = false;
            settings.ApplyModifiedPropertiesWithoutUndo();
            yield return null;
            Assert.That(Quaternion.Angle(originalRotation, camera.localRotation), Is.LessThan(.05f));
            settings.FindProperty("followChartHeading").boolValue = true;
            settings.ApplyModifiedPropertiesWithoutUndo();
            route.gameObject.SetActive(true);
            animator.speed = 1;
            Seek(35f);
            Toggle(true);
            yield return null;
            Assert.IsTrue(audio.isPlaying);
            Assert.That(notes.Seconds, Is.EqualTo(35).Within(.35));
            Assert.That(audio.timeSamples / (double)audio.clip.frequency, Is.EqualTo(notes.Seconds).Within(.12));
            Assert.AreEqual(1, preview.GetComponents<AudioSource>().Length);
            var stage = new GameObject("Test stage");
            var performance = ChartPerformance.Create(song, stage.transform, .7f);
            try
            {
                performance.Render(2.25, true);
                yield return null;
                CheckHeading();
                Assert.IsNull(stage.GetComponentInChildren<AudioSource>());
                Assert.IsNull(stage.GetComponentInChildren<ChartNotePreview>().GetComponentInChildren<LineRenderer>());
            }
            finally { performance.Dispose(); }
            preview.enabled = false;
            yield return null;
            Assert.That(Quaternion.Angle(originalRotation, camera.localRotation), Is.LessThan(.05f));
            Assert.IsFalse(audio.isPlaying);
            Assert.AreEqual(0, Strokes());
            yield return new ExitPlayMode();
        }
    }
}
