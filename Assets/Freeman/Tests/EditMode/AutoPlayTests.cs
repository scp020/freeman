using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;

namespace Freeman.Tests
{
    public class AutoPlayTests
    {
        internal static IEnumerator WaitForEnvironment(RhythmGame game)
        {
            float timeout = Time.realtimeSinceStartup + 60;
            while (game.WaitingForPerformance && Time.realtimeSinceStartup < timeout) yield return null;
            Assert.IsFalse(game.WaitingForPerformance, "Timed out loading the song environment.");
            Assert.IsTrue(SceneManager.GetSceneByPath(game.Map.PerformanceScene).isLoaded);
        }

        [TestCase("Gekkou", "constraint")]
        [TestCase("Gekkou", "freedom")]
        [TestCase("UmiyuriKaiteitan", "constraint")]
        [TestCase("UmiyuriKaiteitan", "freedom")]
        [TestCase("Meinichi", "liberity")]
        [TestCase("WarningWarningWarning", "ver4")]
        [TestCase("Mousou", "freedom")]
        public void AutomaticHitsFollowAudioTimeAcrossFrameDrops(string song, string chart)
        {
            string path = "FreemanSongs/" + song + "/";
            var map = Beatmap.Parse(Resources.Load<TextAsset>(path + "index").text, Resources.Load<TextAsset>(path + chart).text);
            var judge = new RhythmJudge(map, .75f, .5f);
            int events = 0;
            judge.Judged += (index, result) =>
            {
                var note = map.Notes[index];
                double beat = result == Judgement.HoldComplete ? note.EndBeat : note.Beat;
                Assert.That(judge.JudgementSeconds, Is.EqualTo(map.BeatToSeconds(beat)).Within(1e-8));
                Assert.That(judge.LastContactWasRight(index), Is.EqualTo(note.RightHand));
                events++;
            };
            for (double t = -2; t < map.BeatToSeconds(map.EndBeat); t += .173) judge.StepAutoplay(t);
            judge.StepAutoplay(map.BeatToSeconds(map.EndBeat) + 1);
            judge.StepAutoplay(map.BeatToSeconds(map.EndBeat) + 2);
            int holds = map.Notes.Count(n => n.Hold.Length > 1);
            Assert.That(events, Is.EqualTo(map.Notes.Length + holds));
            Assert.That(judge.Score, Is.EqualTo(map.Notes.Length * 1000 + holds * 500));
            Assert.That(judge.Result.PercentText, Is.EqualTo("100.00%"));
            Assert.That(judge.Result.Grade, Is.EqualTo("牛"));
            Assert.That(judge.Perfect, Is.EqualTo(map.Notes.Length));
            Assert.That(judge.MaxCombo, Is.EqualTo(map.Notes.Length));
            Assert.That(judge.HoldsCompleted, Is.EqualTo(holds));
            Assert.That(judge.Misses + judge.HoldsBroken, Is.Zero);
        }

        internal static Transform OpenPoster(RhythmGame game, RhythmRoom room)
        {
            var head = game.head;
            void Tick(bool confirm = false) => room.Update(confirm, false, false, default);
            Tick(); Tick(true);
            RhythmRoomTests.SettleBackground(room);
            Tick(true); Tick(true);
            head.position += Vector3.forward * 12;
            Tick(true);
            head.position += Vector3.right * 12;
            Tick(true);
            RhythmRoomTests.ConfirmAreaSkippingTutorial(room);
            room.AdvanceBackground(RhythmRoom.CalibrationFadeSeconds);
            Assert.IsTrue(room.InLobby);
            var root = game.transform.Find("Freeman Room (Runtime)");
            ChapterTests.Enter(game, room);
            var poster = root.Find("Song posters/GEKKOU poster");
            var beacon = root.Find("GEKKOU position beacon");
            head.SetPositionAndRotation(beacon.position + Vector3.up * (head.position.y - .012f), poster.rotation);
            Tick();
            Assert.IsTrue(poster.Find("Auto Play/Master").gameObject.activeInHierarchy);
            Assert.IsFalse(poster.Find("Auto Play/Options").gameObject.activeInHierarchy);
            return poster;
        }

        static void Step(RhythmRoom room, Vector2 stick)
        {
            Assert.False(room.Update(false, false, false, stick));
            Assert.False(room.Update(false, false, false, default));
            Assert.True(room.InLobby);
        }

        internal static void Toggle(RhythmRoom room, AutoPlayOptions.Switch control = AutoPlayOptions.Switch.Master)
        {
            Step(room, Vector2.right);
            for (int i = 0; i < (int)control; i++) Step(room, Vector2.down);
            Assert.False(room.Update(true, false, false, default), control.ToString());
            for (int i = 0; i < (int)control; i++) Step(room, Vector2.up);
            Step(room, Vector2.left);
        }

        [UnityTest]
        public IEnumerator StickSelectsOneAutoPlayRowAndSetsItsValueWithoutChangingDifficulty()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = ChapterTests.Calibrate(game, 12, 0);
            ChapterTests.Enter(game, room);
            var head = game.head;
            var root = game.transform.Find("Freeman Room (Runtime)");
            var poster = root.Find("Song posters/UMIYURI KAITEITAN poster");
            head.SetPositionAndRotation(root.Find("UMIYURI KAITEITAN position beacon").position + Vector3.up * 1.638f, poster.rotation);
            room.Update(false, false, false, default);
            var menu = poster.Find("Auto Play");
            var master = menu.Find("Master");
            var options = menu.Find("Options");
            var card = (RectTransform)poster;
            var button = (RectTransform)master;
            var corner = card.InverseTransformPoint(button.TransformPoint(button.rect.min));
            Assert.That(corner.x, Is.EqualTo(card.rect.xMax).Within(.01f));
            Assert.That(corner.y, Is.EqualTo(card.rect.yMin).Within(.01f));
            Assert.AreEqual(button.rect.width, button.rect.height);
            Assert.True(button.rect.Contains(button.InverseTransformPoint(master.Find("Switch").position)));
            var difficulty = poster.Find("Difficulty options/Difficulty 6/Selected").GetComponent<Image>();
            bool On(string row) => menu.Find(row + "/Switch/Knob").localPosition.x > 0;
            void Active(string row) => Assert.Greater(menu.Find(row).GetComponent<Image>().color.g, .9f, row);
            void Move(Vector2 stick)
            {
                Step(room, stick);
                Assert.True(difficulty.enabled, "Auto Play must not consume a difficulty step");
            }

            var frame = poster.Find("Focus frame").gameObject;
            var actions = poster.Find("Poster actions").GetComponent<Text>();
            Assert.True(frame.activeInHierarchy);
            Move(Vector2.right);
            Active("Master");
            Assert.False(frame.activeInHierarchy);
            Assert.That(actions.text, Does.Contain("开启"));
            Move(Vector2.down);
            Move(Vector2.right);
            Assert.False(On("Master"), "Entering Auto Play only changes focus.");
            Assert.False(options.gameObject.activeInHierarchy);
            Assert.False(room.Update(true, false, false, default));
            Assert.That(actions.text, Does.Contain("关闭"));
            Assert.True(On("Master"));
            Assert.True(options.gameObject.activeInHierarchy);
            room.Update(false, false, false, Vector2.down);
            room.Update(false, false, false, Vector2.down);
            room.Update(false, false, false, default);
            Active("Options/Turn");
            Move(Vector2.left);
            Move(Vector2.left);
            Assert.False(On("Options/Turn"));
            Assert.True(On("Options/Hit"));
            Move(Vector2.down);
            Active("Options/Hit");
            Move(Vector2.left);
            Assert.False(On("Options/Hit"));
            Move(Vector2.down);
            Move(Vector2.down);
            Active("Options/Third person");
            Move(Vector2.right);
            Move(Vector2.up);
            Move(Vector2.left);
            Assert.True(On("Options/Third person"), "Turning off an already-off switch must not change modes");
            Move(Vector2.right);
            Assert.True(On("Options/Hit"));
            Assert.False(On("Options/Third person"));
            Move(Vector2.down);
            Move(Vector2.right);
            Assert.False(On("Options/Hit"));
            Move(Vector2.up);
            Move(Vector2.up);
            Move(Vector2.right);
            Assert.True(On("Options/Turn"));
            Assert.False(On("Options/Third person"));
            Move(Vector2.up);
            Active("Master");
            Assert.False(room.Update(true, false, false, default));
            Assert.False(On("Master"));
            Assert.False(options.gameObject.activeInHierarchy);
            Assert.False(room.Update(true, false, false, default));
            Assert.True(On("Options/Turn"));
            Assert.False(On("Options/Hit"));
            Move(Vector2.left);
            Assert.True(frame.activeInHierarchy);
            Assert.True(On("Master"), "Returning to difficulty must preserve Auto Play.");
            Assert.False(options.gameObject.activeInHierarchy);
            room.Update(false, false, false, Vector2.down);
            Assert.IsFalse(difficulty.enabled);
            room.Update(false, false, false, default);
            Assert.True(room.Update(true, false, false, default));
            Assert.True(game.AutoPlaying && game.AutomaticTurn);
            Assert.False(game.AutomaticHits || game.ThirdPerson);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator AutoPlaySelectionIgnoresHeadMotionAndClearsWhenLeavingTheSong()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = ChapterTests.Calibrate(game, 12, 0);
            ChapterTests.Enter(game, room);
            var head = game.head;
            var root = game.transform.Find("Freeman Room (Runtime)");
            var poster = root.Find("Song posters/UMIYURI KAITEITAN poster");
            var mark = root.Find("UMIYURI KAITEITAN position beacon").position + Vector3.up * 1.638f;
            head.SetPositionAndRotation(mark, poster.rotation);
            room.Update(false, false, false, default);
            Step(room, Vector2.down);
            var difficulty = poster.Find("Difficulty options/Difficulty 13/Selected").GetComponent<Image>();
            var master = poster.Find("Auto Play/Master");
            var options = poster.Find("Auto Play/Options");
            var turn = options.Find("Turn");
            bool On(Transform row) => row.Find("Switch/Knob").localPosition.x > 0;
            Assert.True(difficulty.enabled);
            head.LookAt(master);
            Assert.False(room.Update(true, false, false, default));
            Assert.False(On(master), "Looking at the switch must not select it.");
            head.rotation = Quaternion.LookRotation(-poster.forward);
            Assert.False(room.Update(true, false, false, Vector2.right));
            Assert.False(On(master), "Confirm cannot leak through a focus change.");
            room.Update(false, false, false, default);
            Assert.False(room.Update(true, false, false, default));
            Assert.True(On(master));
            Step(room, Vector2.down);
            typeof(RhythmRoom).GetField("openedAt", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(room, Time.unscaledTimeAsDouble - 1);
            foreach (var target in new[] { options.Find("Hit"), root.Find("Selection hall/Performance settings"),
                root.Find("Selection hall/Score history"), poster })
            {
                head.LookAt(target);
                room.Update(false, false, false, default);
                Assert.True(options.gameObject.activeInHierarchy);
                Assert.Greater(turn.GetComponent<Image>().color.g, .9f);
            }
            Assert.False(room.Update(true, false, false, default));
            Assert.False(On(turn));
            Assert.True(On(options.Find("Hit")));
            Assert.False(room.Update(false, true, false, default));
            Assert.False(options.gameObject.activeInHierarchy);
            Assert.True(poster.Find("Focus frame").gameObject.activeSelf);
            Step(room, Vector2.right);
            Assert.False(room.Update(true, false, false, Vector2.left));
            Assert.True(room.InLobby);
            room.Update(false, false, false, default);
            Step(room, Vector2.right);
            Assert.True(options.gameObject.activeInHierarchy);
            head.position = mark + poster.right * .65f;
            room.Update(false, false, false, default);
            Assert.False(master.gameObject.activeInHierarchy);
            head.SetPositionAndRotation(mark, poster.rotation);
            room.Update(false, false, false, default);
            Assert.True(poster.Find("Focus frame").gameObject.activeInHierarchy);
            Assert.False(options.gameObject.activeInHierarchy);
            Assert.True(difficulty.enabled && On(master) && !On(turn));
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator FreeViewMovesAndHitsWithoutTurningTheStage()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            var entry = game.transform.Find("Freeman Room (Runtime)/Entry space");
            var head = game.head;
            head.SetPositionAndRotation(new Vector3(-3, 1.65f, 2), Quaternion.Euler(8, -20, 0));
            var poster = OpenPoster(game, room);
            Toggle(room);
            Toggle(room, AutoPlayOptions.Switch.Turn);
            head.LookAt(poster);
            Assert.IsTrue(room.Update(true, false, false, default));
            Assert.IsTrue(!game.AutomaticTurn && game.AutoPlaying && game.AutomaticHits);
            yield return WaitForEnvironment(game);
            Assert.IsFalse(entry.gameObject.activeInHierarchy);
            var field = game.transform.Find("Freeman Playfield (Runtime)");
            // Rewinding before the first cue must close the old window,
            // including heads that were visible before the seek.
            var stage = (RhythmStage)typeof(RhythmGame).GetField("stage", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            var first = game.Map.Notes[0];
            var headNote = field.Find(first.RightHand ? "Note 0 R" : "Note 0 L").gameObject;
            double entrySeconds = game.Map.BeatToSeconds(first.Beat) - game.NoteApproachSeconds * .5;
            stage.Render(default, default, entrySeconds);
            Assert.True(headNote.activeSelf);
            stage.Render(default, default, entrySeconds - 2 * game.NoteApproachSeconds);
            Assert.False(headNote.activeSelf);
            stage.Render(default, default, entrySeconds);
            Assert.True(headNote.activeSelf);

            var facing = field.rotation;
            var start = field.position;
            foreach (double beat in new[] { 0d, 16, 17, 34, 41 })
            {
                head.rotation = Quaternion.Euler(0, (float)beat * 2, 0);
                var turn = head.rotation;
                game.RecordingFrameSeconds = game.Map.BeatToSeconds(beat);
                game.SendMessage("LateUpdate");
                Assert.That(Quaternion.Angle(facing, field.rotation), Is.LessThan(.01f));
                Assert.That(head.rotation, Is.EqualTo(turn));
                var pos = field.TransformPoint(game.Map.TrailPosition(beat, game.Stride));
                Assert.That(Vector2.Distance(RhythmRoomArea.Horizontal(head.position), RhythmRoomArea.Horizontal(pos)), Is.LessThan(.0001));
                if (beat == 16) Assert.That(Vector3.Distance(start, field.position), Is.GreaterThan(.1f));
            }
            Assert.That(game.Judge.Perfect, Is.GreaterThan(0));
            Assert.That(game.Judge.Misses, Is.Zero);
            room.Update(false, true, false, Vector2.zero);
            Assert.IsFalse(game.AutoPlaying);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator PosterSwitchesKeepTheStageFixedForAWalkingSpectator()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            var head = game.head;
            head.position = Vector3.up * 1.65f;
            var poster = OpenPoster(game, room);
            var controls = poster.Find("Auto Play");
            var drawer = controls.Find("Options");
            bool On(string name) => controls.Find(name + "/Switch/Knob").localPosition.x > 0;
            void PressA() => Assert.False(room.Update(true, false, false, default));
            void Check(bool turn, bool hit, bool third)
            {
                Assert.IsTrue(drawer.gameObject.activeInHierarchy);
                Assert.AreEqual(turn, On("Options/Turn"));
                Assert.AreEqual(hit, On("Options/Hit"));
                Assert.AreEqual(third, On("Options/Third person"));
            }
            Assert.IsFalse(On("Master"));
            Step(room, Vector2.right);
            PressA();
            Check(true, true, false);
            PressA();
            Assert.IsFalse(drawer.gameObject.activeSelf);
            PressA();
            var master = (RectTransform)controls.Find("Master");
            var panel = (RectTransform)drawer;
            var edge = master.TransformPoint(Vector3.right * master.rect.xMax);
            Assert.Less(panel.InverseTransformPoint(edge).x, panel.rect.xMin);
            Step(room, Vector2.down);
            Step(room, Vector2.down);
            Step(room, Vector2.down);
            PressA();
            Check(false, false, true);
            Step(room, Vector2.up);
            PressA();
            Check(false, true, false);
            Step(room, Vector2.down);
            PressA();
            Step(room, Vector2.up);
            Step(room, Vector2.up);
            PressA();
            Check(true, false, false);
            Step(room, Vector2.down);
            Step(room, Vector2.down);
            PressA();
            Check(false, false, true);
            room.Update(false, true, false, default);
            Assert.IsFalse(drawer.gameObject.activeSelf);
            Assert.IsTrue(On("Master"));
            Step(room, Vector2.right);
            Check(false, false, true);
            Step(room, Vector2.left);
            Assert.IsTrue(room.Update(true, false, false, default));
            Assert.IsTrue(game.ThirdPerson && game.AutomaticHits);
            yield return WaitForEnvironment(game);
            var field = game.transform.Find("Freeman Playfield (Runtime)");
            var actor = field.Find("Auto player");
            var original = new Pose(field.position, field.rotation);
            void Render(double beat)
            {
                game.RecordingFrameSeconds = game.Map.BeatToSeconds(beat);
                game.SendMessage("LateUpdate");
                Assert.AreEqual(original.position, field.position);
                Assert.AreEqual(original.rotation, field.rotation);
                Assert.That(RhythmRoomArea.Horizontal(actor.localPosition),
                    Is.EqualTo(RhythmRoomArea.Horizontal(game.Map.TrailPosition(beat, game.Stride))));
            }
            Render(0);
            var start = actor.position;
            Assert.IsTrue(actor.Find("Performer/Head").gameObject.activeInHierarchy);
            head.SetPositionAndRotation(head.position + Vector3.right * 1.2f, Quaternion.Euler(-15, 131, 0));
            var spectator = new Pose(head.position, head.rotation);
            Render(16);
            var facing = actor.rotation;
            Assert.Greater(Vector3.Distance(start, actor.position), .1f);
            Render(17);
            Assert.That(Quaternion.Angle(facing, actor.rotation), Is.EqualTo(45).Within(.01));
            Assert.AreEqual(spectator.position, head.position);
            Assert.AreEqual(spectator.rotation, head.rotation);
            var hold = game.Map.Notes.Single(n => n.Beat == 16 && !n.RightHand);
            var expected = field.TransformPoint(game.Map.WorldPosition(hold, 17, game.reach, game.Stride));
            Assert.Less(Vector3.Distance(expected, actor.Find("Performer/Screen left hand").position), .001f);
            Assert.Greater(game.Judge.Perfect, 0);
            Assert.Zero(game.Judge.Misses);
            room.Update(false, true, false, default);
            Assert.IsTrue(room.InLobby);
            Assert.IsFalse(game.ThirdPerson || game.AutomaticHits || game.AutoPlaying);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ManualStrikesWithAndWithoutAutomaticTurning()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var game = RhythmRoomTests.CreateRoomGame();
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", flags).GetValue(game);
            var scores = new ScoreHistory(System.IO.Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N")));
            typeof(RhythmRoom).GetField("scores", flags).SetValue(room, scores);
            var head = game.head;
            head.position = Vector3.up * 1.65f;
            var poster = OpenPoster(game, room);
            Toggle(room);
            Toggle(room, AutoPlayOptions.Switch.Hit);
            foreach (bool turn in new[] { true, false })
            {
                if (!turn)
                {
                    head.LookAt(poster);
                    room.Update(false, false, false, default);
                    Toggle(room, AutoPlayOptions.Switch.Turn);
                }
                head.LookAt(poster);
                Assert.True(room.Update(true, false, false, default));
                Assert.True(game.AutoPlaying);
                Assert.AreEqual(turn, game.AutomaticTurn);
                yield return WaitForEnvironment(game);
                Assert.False(game.ThirdPerson || game.AutomaticHits);
                var field = game.transform.Find("Freeman Playfield (Runtime)");
                Assert.IsNull(field.Find("Auto player"));
                Assert.IsNull(field.Find("Auto left hand"));
                void Render(double beat)
                {
                    game.RecordingFrameSeconds = game.Map.BeatToSeconds(beat);
                    game.SendMessage("LateUpdate");
                }
                Render(0);
                Assert.Zero(game.Judge.Perfect);
                var note = game.Map.Notes[0];
                var target = game.Map.WorldPosition(note, note.Beat, game.reach, game.Stride);
                var sample = new HandSample(true, target, target - Vector3.forward * .02f, .01f);
                typeof(RhythmGame).GetMethod("AdvanceStage", flags).Invoke(game,
                    new object[] { sample, default(HandSample), game.Map.BeatToSeconds(0) });
                Render(16);
                Assert.AreEqual(NoteState.Hit, game.Judge.States[0]);
                Assert.Greater(game.Judge.Misses, 0);
                var facing = field.rotation;
                var stage = (RhythmStage)typeof(RhythmGame).GetField("stage", flags).GetValue(game);
                var realTip = head.position + head.forward * .5f;
                game.SampleHand(0, realTip, true, .02f, 0, false);
                stage.FollowPlayer(17);
                var still = game.SampleHand(0, realTip, true, .02f, .02, false);
                Assert.AreEqual(Vector3.zero, still.Velocity);
                Assert.AreEqual(still.Previous, still.Position);
                var actual = game.SampleHand(0, realTip + .04f * field.right, true, .02f, .04, false);
                Assert.Less(Vector3.Distance(actual.Velocity, Vector3.right), .001);
                Render(17);
                Assert.That(Quaternion.Angle(facing, field.rotation), Is.EqualTo(turn ? 45 : 0).Within(.02));
                var position = field.TransformPoint(game.Map.TrailPosition(17, game.Stride));
                Assert.Less(RhythmRoomArea.Horizontal(position - head.position).magnitude, .001f);
                Render(game.Map.EndBeat + 20);
                Assert.AreEqual(SessionState.Finished, game.State);
                Assert.IsEmpty(scores.Read("Gekkou", "freedom", ScoreHistory.Order.Time, game.Judge.MaxScore));
                game.RecordingFrameSeconds = null;
                room.Update(false, true, false, default);
                Assert.IsTrue(room.InLobby);
                yield return null;
            }
            head.LookAt(poster);
            Toggle(room);
            Assert.IsTrue(room.Update(true, false, false, default));
            Assert.IsFalse(game.AutoPlaying || game.AutomaticHits || game.ThirdPerson);
            yield return WaitForEnvironment(game);
            yield return new ExitPlayMode();
        }

        [Test]
        public void GyroscopeRisesFromHalfHeightWithTwiceTheTimeAndKeepsItsFastFall()
        {
            static float Height(float seconds) =>
                GyroMotion.Tip(seconds*GyroMotion.TravelSpeed).y-GyroMotion.Rest.y;
            const float fall=.25f, apex=GyroMotion.Contact-fall;
            float lift=apex-2*fall*Mathf.Sqrt(.5f);
            float peak=Height(apex);
            Assert.AreEqual(152.88f,peak,.001f);
            Assert.Greater(Height(0),peak);
            Assert.Greater(Height(0)-Height(.25f),35f,"The opening drop must be visible in the first quarter second");
            Assert.Less(Height(lift),Height(0));
            Assert.AreEqual(.5f*peak,Height(lift),.001f);
            Assert.AreEqual(.5f*(Height(0)+Height(lift)),Height(.5f*lift),.001f);
            Assert.AreEqual(.75f*peak,Height(apex-fall),.001f);
            Assert.AreEqual(.75f*peak,Height(apex+.5f*fall),.001f);
            Assert.AreEqual(0,Height(GyroMotion.Contact),.001f);
            Assert.AreEqual(0,Height(GyroMotion.Contact+.1f),.001f);
        }

        [UnityTest]
        public IEnumerator EntrancePlaysOncePerVisitAndHoldsTheLandedWord()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            void Tick(bool confirm = false) => room.Update(confirm, false, false, Vector2.zero);
            Tick();
            var home = game.transform.Find("Freeman Room (Runtime)/Entry space/Start menu");
            var title = home.Find("Title").GetComponent<EntranceTitle>();
            var visual = title.GetComponent<MeshRenderer>();
            var sound = title.GetComponent<AudioSource>();
            var mesh = title.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(visual.sharedMaterial.shader.name, Is.EqualTo("Freeman/Entrance"));
            Assert.That(visual.sharedMaterial.mainTexture, Is.Not.Null);
            Assert.That(sound.clip.length, Is.EqualTo(6.35f).Within(.02f));
            Assert.IsFalse(sound.loop);
            Assert.IsFalse(visual.enabled);
            title.ShowPose(1.5);
            Assert.IsTrue(visual.enabled);
            title.ShowPose(1.8);
            Assert.IsFalse(visual.enabled, "The last EE fragments should have cleared before MAN.");
            title.ShowPose(2.25);
            Assert.IsTrue(visual.enabled);
            title.ShowPose(3.75);
            Assert.IsTrue(visual.enabled);
            title.ShowPose(4.85);
            // The buffer is sized for the busiest frame. Unused vertices are uninitialized.
            Vector3[] DrawnVertices()
            {
                var draw = mesh.GetSubMesh(0);
                Assert.Greater(draw.vertexCount, 0);
                var points = mesh.vertices.Skip(draw.firstVertex).Take(draw.vertexCount).ToArray();
                Assert.AreEqual(draw.vertexCount, points.Length);
                Assert.IsTrue(points.All(v => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z)));
                return points;
            }
            var settled = DrawnVertices();
            // Front quads carry the six glyph IDs (E is used twice). Check both
            // the arc and its inward normals, independent of the menu's world yaw.
            var data = new System.Collections.Generic.List<Vector4>();
            mesh.GetUVs(0, data);
            int faces = 0;
            for (int i = 0; i < settled.Length; i += 4)
            {
                if (Mathf.RoundToInt(data[mesh.GetSubMesh(0).firstVertex + i].z * 255) > 5) continue;
                var centre = (settled[i] + settled[i+1] + settled[i+2] + settled[i+3]) / 4;
                var toPlayer = game.head.position - title.transform.TransformPoint(centre);
                var normal = title.transform.TransformDirection(
                    Vector3.Cross(settled[i+1] - settled[i], settled[i+3] - settled[i]));
                toPlayer.y = normal.y = 0;
                Assert.That(toPlayer.magnitude, Is.EqualTo(1.65f).Within(.003f));
                Assert.Less(Vector3.Angle(normal, toPlayer), 1f, "Letter faces away from the player.");
                faces++;
            }
            Assert.AreEqual(7, faces);
            title.ShowPose(60);
            Tick();
            Assert.IsTrue(visual.enabled, "A visible menu must not restart on each tick.");
            CollectionAssert.AreEqual(settled, DrawnVertices());

            Tick(true);
            Assert.IsFalse(home.gameObject.activeInHierarchy);
            Assert.IsFalse(sound.isPlaying);
            room.Update(false, true, false, Vector2.zero);
            Assert.IsTrue(home.gameObject.activeInHierarchy);
            Assert.IsFalse(visual.enabled, "Re-entering should replay from the first frame.");
            Assert.AreSame(mesh, title.GetComponent<MeshFilter>().sharedMesh);
            Object.Destroy(game.gameObject);
            yield return null;
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator CompactMenuKeysKeepAStableRayTargetDuringFocusChanges()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", fields).GetValue(game);
            room.Update(false, false, false, Vector2.zero);
            var input = (StartMenu)typeof(RhythmRoom).GetField("home", fields).GetValue(room);
            var menu = game.transform.Find("Freeman Room (Runtime)/Entry space/Start menu");
            var start = (RectTransform)menu.Find("Start");
            var workshop = (RectTransform)menu.Find("Workshop");
            Assert.That(start.rect.width, Is.LessThan(menu.GetComponent<RectTransform>().rect.width * .5f));
            Assert.AreEqual(start.rect.size, workshop.rect.size);
            float resting = workshop.localScale.x;
            Assert.Less(resting, start.localScale.x);
            input.Read(Vector2Int.down, false, default, default, .08f);
            Assert.That(workshop.localScale.x, Is.InRange(resting + .001f, .999f));
            input.Read(Vector2Int.up, false, default, default, .08f);
            Assert.AreEqual(resting, workshop.localScale.x);

            int Point(RectTransform key, float offset)
            {
                var target = menu.TransformPoint(key.anchoredPosition + Vector2.right * offset);
                var origin = game.head.position;
                return input.Read(Vector2Int.zero, false, default,
                    new MenuRay(new Ray(origin, target - origin), true), .02f);
            }
            Assert.AreEqual(-1, Point(workshop, 250), "The old long tail must not respond.");
            Assert.AreEqual(StartMenu.Workshop, Point(workshop, workshop.rect.xMax - 4));
            Assert.AreEqual(StartMenu.Start, Point(start, -126));
            input.SetTracking(true, true);
            Assert.AreEqual("选择章节", menu.Find("Start label").GetComponent<Text>().text);
            Assert.AreEqual(StartMenu.Start, Point(start, 0));
            Object.Destroy(game.gameObject);
            yield return null;
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MobileGekkouSharesTheAnimatedOceanAndFollowsSkyChanges()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var originalSky = RenderSettings.skybox;
            var root = new GameObject("GekkouPerformance");
            root.SetActive(false);
            var ocean = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/WaterSystem/Prefabs/Water_Realistic_192m.prefab");
            var tiles = Object.Instantiate(ocean, root.transform).GetComponentsInChildren<MeshRenderer>(true);
            Assert.AreEqual(2, tiles.Length);
            var source = tiles[0].sharedMaterial;
            var clip = Resources.Load<AnimationClip>("FreemanSongs/Gekkou/GekkouTimeline");
            var skies = clip.events.Where(e => e.functionName == "SetSkybox" && e.time >= 94)
                .Select(e => (Material)e.objectReferenceParameter).Take(2).ToArray();
            var dusk = new Material(skies[1]);
            var eye = new GameObject("Water eye").AddComponent<Camera>();
            eye.enabled = false;
            eye.clearFlags = CameraClearFlags.Skybox;
            eye.backgroundColor = Color.cyan;
            var data = eye.GetUniversalAdditionalCameraData();
            var view = new PerformanceView();
            try
            {
                view.Prepare(root.transform, true);
                Assert.True(view.Show(eye, data));
                foreach (var cue in clip.events.Where(e => e.functionName == "SetSkybox" && e.time < 50))
                {
                    RenderSettings.skybox = (Material)cue.objectReferenceParameter;
                    view.SyncWaterSky();
                    Assert.AreEqual(CameraClearFlags.SolidColor, eye.clearFlags);
                    Assert.AreEqual(cue.time == 0 ? Color.white : Color.black, eye.backgroundColor);
                }
                var water = tiles[0].sharedMaterial;
                Assert.AreEqual("Freeman/Gekkou Open Water", water.shader.name);
                Assert.AreSame(water, tiles[1].sharedMaterial);
                Assert.IsTrue(water.HasProperty("_Surface_Exposure"));
                Assert.AreSame(source.GetTexture("_Caustics_Atlas"), water.GetTexture("_Caustics_Atlas"));
                Assert.Less(water.renderQueue, (int)UnityEngine.Rendering.RenderQueue.Geometry);
                var slope = water.GetTexture("_WindSlope") as Texture2D;
                Assert.IsNotNull(slope);
                Assert.AreSame(UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Freeman/Artset/GekkouWindSlope.asset"), slope);
                Assert.AreEqual(TextureFormat.RG16, slope.format);
                Assert.IsFalse(slope.isDataSRGB);
                Assert.AreEqual(TextureWrapMode.Repeat, slope.wrapMode);
                Assert.AreEqual(FilterMode.Bilinear, slope.filterMode);
                Assert.AreEqual(9, slope.mipmapCount);
                var chop = water.GetTexture("_ChopField") as Texture2D;
                Assert.AreSame(UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(
                    "Assets/Freeman/Artset/GekkouChop.asset"), chop);
                Assert.IsNotNull(chop);
                Assert.AreEqual(TextureFormat.RGBA32, chop.format);
                Assert.IsFalse(chop.isDataSRGB);
                Assert.AreEqual(TextureWrapMode.Repeat, chop.wrapMode);
                Assert.AreEqual(8, chop.mipmapCount);
                foreach (var name in new[] { "_Contact_Width", "_Contact_Intensity", "_Coastal_Width",
                                             "_Coastal_Intensity", "_Coastal_Frequency", "_Coastal_Speed",
                                             "_Swell_Height", "_Swell_Length", "_Swell_Speed",
                                             "_Swell_Choppiness", "_Swell_Irregularity",
                                             "_Caustics_Strength", "_Caustics_Scale", "_Caustics_Speed",
                                             "_Caustics_Fade_Depth", "_Depth_Density" })
                    Assert.AreEqual(source.GetFloat(name), water.GetFloat(name), name);
                foreach (var tile in tiles)
                    Assert.IsFalse(((Behaviour)tile.GetComponent("WaterSurfaceCameraInputs")).enabled);
                foreach (var sky in new[] { skies[0], dusk })
                {
                    RenderSettings.skybox = sky;
                    view.SyncWaterSky();
                    Assert.AreEqual(CameraClearFlags.Skybox, eye.clearFlags);
                    Assert.AreSame(sky.GetTexture("_Tex"), water.GetTexture("_WaterSky"));
                    var parameters = water.GetVector("_SkyParams");
                    float angle = sky.GetFloat("_Rotation") * Mathf.Deg2Rad;
                    Assert.AreEqual(Mathf.Cos(angle), parameters.x, .0001f);
                    Assert.AreEqual(Mathf.Sin(angle), parameters.y, .0001f);
                    Assert.AreEqual(sky.GetFloat("_Exposure"), parameters.z, .0001f);
                }
                dusk.SetFloat("_Exposure", 0);
                view.SyncWaterSky();
                Assert.Zero(water.GetVector("_SkyParams").z);
                Assert.AreEqual(CameraClearFlags.SolidColor, eye.clearFlags);
                Assert.AreEqual(Color.black, eye.backgroundColor);
                dusk.SetFloat("_Exposure", .01f);
                view.SyncWaterSky();
                Assert.AreEqual(CameraClearFlags.Skybox, eye.clearFlags);
                Assert.AreEqual(Color.cyan, eye.backgroundColor);
                dusk.SetFloat("_Exposure", 0);
                view.SyncWaterSky();
                view.Hide(eye, data);
                Assert.AreEqual(CameraClearFlags.Skybox, eye.clearFlags);
                Assert.AreEqual(Color.cyan, eye.backgroundColor);
                Assert.AreEqual("Water System/SG_Water_Plane", source.shader.name);
            }
            finally
            {
                RenderSettings.skybox = originalSky;
                view.Hide(eye, data);
                view.Release();
                Object.Destroy(eye.gameObject);
                Object.Destroy(dusk);
                Object.Destroy(root);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MobileGekkouTransmitsSubmergedSceneryWithoutCopyingTheEye()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var root = new GameObject("GekkouPerformance");
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/WaterSystem/Prefabs/Water_Realistic_192m.prefab");
            var surface = Object.Instantiate(prefab, root.transform).GetComponent<MeshRenderer>();
            var step = GameObject.CreatePrimitive(PrimitiveType.Cube);
            step.transform.SetParent(root.transform);
            step.transform.position = new Vector3(0, -.65f, .8f);
            step.transform.localScale = new Vector3(2, .1f, .95f);
            var stone = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            stone.SetColor("_BaseColor", new Color(.44f, 0, 0));
            step.GetComponent<MeshRenderer>().sharedMaterial = stone;
            var eye = new GameObject("Eye").AddComponent<Camera>();
            eye.enabled = false;
            eye.transform.SetPositionAndRotation(Vector3.up * 2, Quaternion.Euler(90, 0, 0));
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = Color.black;
            eye.fieldOfView = 65;
            eye.nearClipPlane = .05f;
            var data = eye.GetUniversalAdditionalCameraData();
            data.requiresColorOption = data.requiresDepthOption = CameraOverrideOption.Off;
            var target = new RenderTexture(256, 256, 24);
            var pixels = new Texture2D(256, 256, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            var view = new PerformanceView();
            void Capture()
            {
                eye.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 256, 256), 0, 0, false);
                RenderTexture.active = previous;
            }
            try
            {
                eye.targetTexture = target;
                view.Prepare(root.transform, true);
                Assert.True(view.Show(eye, data));
                var water = surface.sharedMaterial;
                var strength = water.GetFloat("_Caustics_Strength");
                Assert.Greater(strength, 0);
                Assert.IsNotNull(water.GetTexture("_Caustics_Atlas"));
                Capture();
                Assert.True(water.IsKeywordEnabled("_SUBMERGED"));
                Assert.IsEmpty(data.cameraStack);
                Assert.False(data.requiresDepthTexture || data.requiresColorTexture);
                // Offscreen cameras normally hide the direct-eye Y flip on Metal
                // and Vulkan. Exercise both URP conventions with the exact same
                // bed and water projection, without changing global shader state.
                var bias = new MaterialPropertyBlock();
                void CheckReceiver(Vector4 scaleBias)
                {
                    bias.SetVector("_ScaleBiasRt", scaleBias);
                    surface.SetPropertyBlock(bias);
                    Capture();
                    float upper = pixels.GetPixel(128, 190).r;
                    float lower = pixels.GetPixel(128, 66).r;
                    Assert.Greater(upper, lower + .16f, $"Step mirrored across the water ({scaleBias}).");
                }
                CheckReceiver(new Vector4(1, 0, 1, 1));
                CheckReceiver(new Vector4(-1, 1, -1, 1));
                surface.SetPropertyBlock(null);
                var lit = pixels.GetPixels32();
                water.SetFloat("_Caustics_Strength", 0);
                Capture();
                var unlit = pixels.GetPixels32();
                int brighter = 0;
                for (int y = 170; y < 210; y++)
                    for (int x = 88; x < 168; x++)
                        if (lit[y*256+x].r > unlit[y*256+x].r + 2) brighter++;
                Assert.Greater(brighter, 32, "Moving light should fall on the submerged step.");
                water.SetFloat("_Caustics_Strength", strength);
                step.SetActive(false);
                Capture();
                Assert.False(water.IsKeywordEnabled("_SUBMERGED"));
                Assert.Less(pixels.GetPixel(128, 190).r, .16f);
                step.SetActive(true);
                Capture();
                Assert.True(water.IsKeywordEnabled("_SUBMERGED"));
                Assert.Greater(pixels.GetPixel(128, 190).r, .16f);

                // The red step is entirely above a flat surface. Only actual
                // vertex displacement can put water in front of its top face.
                water.SetFloat("_Swell_Height", 0);
                water.SetFloat("_ChopScale", 0);
                step.transform.position = new Vector3(0, -.0495f, .8f);
                Capture();
                var dry = pixels.GetPixels32();
                water.SetFloat("_ChopScale", 1);
                Capture();
                var wet = pixels.GetPixels32();
                Assert.Greater(Changed(dry, wet), 32, "Small waves must cross the step.");

                // Isolate the two foam terms with a still, flat sea. Freeze
                // the breaker and select a phase that reaches the shallow step.
                water.SetFloat("_ChopScale", 0);
                water.SetFloat("_Coastal_Speed", 0);
                water.SetFloat("_Coastal_Intensity", 0);
                step.transform.position = new Vector3(0, -.09f, .8f);
                Capture();
                var edge = pixels.GetPixels32();
                water.SetFloat("_Contact_Intensity", 0);
                Capture();
                Assert.Greater(Changed(edge, pixels.GetPixels32()), 128, "Missing contact foam.");
                step.transform.position = new Vector3(0, -.4f, .8f);
                Capture();
                var quiet = pixels.GetPixels32();
                water.SetFloat("_Coastal_Intensity", .32f);
                water.SetFloat("_Coastal_Frequency", Mathf.PI / .7f);
                Capture();
                Assert.Greater(Changed(quiet, pixels.GetPixels32()), 128, "Missing shallow breaker.");
                step.transform.position = new Vector3(0, -1.4f, .8f);
                Capture();
                var deep = pixels.GetPixels32();
                water.SetFloat("_Coastal_Intensity", 0);
                Capture();
                Assert.Zero(Changed(deep, pixels.GetPixels32()), "Breaker leaked into deep water.");

                static int Changed(Color32[] a, Color32[] b)
                {
                    int count = 0;
                    for (int y = 170; y < 210; y++)
                        for (int x = 88; x < 168; x++)
                        {
                            int index = y * 256 + x;
                            if (Mathf.Abs(a[index].g - b[index].g) > 4) count++;
                        }
                    return count;
                }
            }
            finally
            {
                view.Hide(eye, data);
                view.Release();
                eye.targetTexture = null;
                RenderTexture.active = previous;
                target.Release();
                Object.Destroy(target);
                Object.Destroy(pixels);
                Object.Destroy(stone);
                Object.Destroy(eye.gameObject);
                Object.Destroy(root);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MobileGekkouSeparatesSetDepthFromGameplayDepth()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var eye = new GameObject("Eye").AddComponent<Camera>();
            var data = eye.GetUniversalAdditionalCameraData();
            eye.enabled = false;
            eye.cullingMask = 1;
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.allowHDR = false;
            var target = new RenderTexture(64, 64, 24);
            var pixels = new Texture2D(1, 1, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            var root = new GameObject("GekkouPerformance");
            var view = new PerformanceView();
            // Force depth writes within the transparent queue, like the ice shells.
            Renderer Quad(Color color, float depth, int queue)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.transform.position = Vector3.forward * depth;
                var renderer = quad.GetComponent<Renderer>();
                var material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { renderQueue = queue };
                material.SetColor("_BaseColor", color);
                renderer.sharedMaterial = material;
                return renderer;
            }
            var set = Quad(Color.blue, .5f, 2000);
            set.transform.SetParent(root.transform);
            var near = Quad(Color.red, 2, 3004);
            var far = Quad(Color.green, 3, 3005);
            Color Center()
            {
                eye.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(32, 32, 1, 1), 0, 0);
                return pixels.GetPixel(0, 0);
            }
            try
            {
                eye.targetTexture = target;
                view.Prepare(root.transform, true);
                Assert.True(view.Show(eye, data));
                Assert.IsEmpty(data.cameraStack);
                Assert.Greater(Center().r, .9f, "Nearest note must win over both scenery and a later, farther note.");
                near.enabled = false;
                Assert.Greater(Center().g, .9f);
                far.enabled = false;
                Assert.Greater(Center().b, .9f, "Depth reset must leave the set colour intact.");
            }
            finally
            {
                view.Hide(eye, data);
                view.Release();
                eye.targetTexture = null;
                RenderTexture.active = previous;
                target.Release();
                Object.Destroy(target);
                Object.Destroy(pixels);
                foreach (var renderer in new[] { set, near, far })
                {
                    Object.Destroy(renderer.sharedMaterial);
                    Object.Destroy(renderer.gameObject);
                }
                Object.Destroy(root);
                Object.Destroy(eye.gameObject);
            }
            yield return new ExitPlayMode();
        }

        static void VerifyStreetWindows(string scenePath)
        {
            var street = SceneManager.GetSceneByPath(scenePath).GetRootGameObjects()
                .Single(o => o.name == "GekkouPerformance").transform.Find("Scene/Part2/building");
            var renderers = street.GetComponentsInChildren<MeshRenderer>(true);
            var shutters = renderers.Where(r => r.name.StartsWith("sm_Elevation_04_13_Window_")).ToArray();
            var inserts = renderers.Where(r => r.name.StartsWith("sm_Elevation_05_07_Window_")).ToArray();
            Assert.IsNotEmpty(shutters);
            Assert.IsNotEmpty(inserts);
            foreach (var shutter in shutters)
                Assert.AreEqual("mi_Elevation_04_12", shutter.sharedMaterial.name, shutter.name);
            foreach (var insert in inserts)
                Assert.AreEqual("Freeman/Window Glow HDR URP", insert.sharedMaterial.shader.name, insert.name);
        }

        static void VerifyOpeningRoad(RhythmGame game, Camera eye, string scenePath)
        {
            game.RecordingFrameSeconds = 5.1d;
            game.SendMessage("LateUpdate");
            var opening = GekkouBudget.For(eye);
            Assert.IsNotNull(opening);
            var road = SceneManager.GetSceneByPath(scenePath).GetRootGameObjects()
                .Single(o => o.name == "GekkouPerformance").transform.Find("Scene/Part1/Grounds");
            var groups = road.GetComponentsInChildren<LODGroup>(true);
            Assert.IsNotEmpty(groups);
            foreach (var group in groups)
                Assert.Zero(group.GetLODs().Last().screenRelativeTransitionHeight, group.name);

            var sections = groups.Select(g => g.transform.parent).Distinct()
                .OrderBy(t => Vector3.Distance(eye.transform.position, t.position)).ToArray();
            Assert.AreEqual(5, sections.Length);
            Assert.Greater(Vector3.Distance(eye.transform.position, sections.Last().position), 50);
            Assert.AreEqual(1.66f * 1.85f, road.parent.Find("Directional Light").GetComponent<Light>().intensity, .001f);
            eye.transform.GetPositionAndRotation(out var position, out var rotation);
            for (int i = 0; i < 180; ++i)
            {
                eye.transform.rotation = Quaternion.Euler(0, i * 2, 0);
                opening.Advance(1f / 30);
                foreach (var section in sections)
                    Assert.IsTrue(section.gameObject.activeInHierarchy, section.name);
            }
            Assert.Zero(eye.layerCullDistances[25]);
            Assert.Zero(eye.layerCullDistances[24]);
            eye.transform.SetPositionAndRotation(position, rotation);
        }

        [UnityTest]
        public IEnumerator MobileGekkouCancelsBeforeLoadingAndDuringShaderPreparation()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game);
            game.head.position = Vector3.up * 1.65f;
            var poster = OpenPoster(game, room);
            Toggle(room);
            Toggle(room, AutoPlayOptions.Switch.Turn);
            game.MobilePresentation = true;
            Assert.True(room.Update(true, false, false, default));
            string path = game.Map.PerformanceScene;
            int initialScenes = SceneManager.sceneCount;
            Assert.False(SceneManager.GetSceneByPath(path).IsValid());
            room.Update(false, true, false, default);
            Assert.True(room.InLobby);
            yield return null;
            Assert.False(SceneManager.GetSceneByPath(path).IsValid());

            game.head.LookAt(poster);
            room.Update(false, false, false, default);
            Assert.True(room.Update(true, false, false, default));
            double frozen = game.SongSeconds;
            double deadline = Time.realtimeSinceStartupAsDouble + 60;
            Transform probe = null;
            while (!probe)
            {
                Assert.True(game.WaitingForPerformance);
                Assert.Less(Time.realtimeSinceStartupAsDouble, deadline);
                yield return null;
                probe = game.head.Find("Gekkou shader warmup");
            }
            Assert.Less(probe.localPosition.z, 0);
            var root = SceneManager.GetSceneByPath(path).GetRootGameObjects().Single(o => o.name == "GekkouPerformance");
            Assert.False(root.activeInHierarchy);
            var emitter = root.GetComponentsInChildren<IWhitePetals>(true).First(fx => fx.BakedDuration > 0);
            var filter = ((Component)emitter).GetComponent<MeshFilter>();
            Assert.True(filter.sharedMesh);
            var water = probe.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual("Freeman/Gekkou Open Water", water.shader.name);
            Assert.False(water.IsKeywordEnabled("_SUBMERGED"));
            yield return null;
            Assert.True(water.IsKeywordEnabled("_SUBMERGED"));
            Assert.AreEqual(frozen, game.SongSeconds);
            room.Update(false, true, false, default);
            Assert.True(room.InLobby);
            Assert.False(water.IsKeywordEnabled("_SUBMERGED"));
            Assert.False(filter.sharedMesh);
            while (SceneManager.GetSceneByPath(path).isLoaded)
            {
                Assert.Less(Time.realtimeSinceStartupAsDouble, deadline);
                yield return null;
            }
            yield return null;
            Assert.False(probe);
            Assert.AreEqual(initialScenes, SceneManager.sceneCount);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator StagedGekkouReplayRestoresXrCameraAndReleasesTheSet()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game);
            game.head.position = Vector3.up * 1.65f;
            OpenPoster(game, room);
            Toggle(room);
            Toggle(room, AutoPlayOptions.Switch.Turn);

            var eye = game.head.GetComponent<Camera>();
            var data = eye.GetUniversalAdditionalCameraData();
            data.allowXRRendering = true;
            var renderer = data.scriptableRenderer;
            var distances = eye.layerCullDistances;
            int mask = eye.cullingMask;
            int initialScenes = SceneManager.sceneCount;
            game.MobilePresentation = true;
            Assert.True(room.Update(true, false, false, default));
            var scenePath = game.Map.PerformanceScene;
            for (int play = 0; play < 2; ++play)
            {
                if (play == 1) game.ScheduleSong();
                Assert.True(game.WaitingForPerformance);
                Assert.IsNull(GekkouBudget.For(eye));
                CollectionAssert.AreEqual(distances, eye.layerCullDistances);
                yield return WaitForEnvironment(game);
                VerifyOpeningRoad(game, eye, scenePath);
                VerifyStreetWindows(scenePath);
                game.RecordingFrameSeconds = play == 0 ? 72d : 109d;
                game.SendMessage("LateUpdate");
                var budget = GekkouBudget.For(eye);
                Assert.IsNotNull(budget);
                for (int i = 0; i < 180; ++i) budget.Advance(1f / 30);
                Assert.AreSame(renderer, data.scriptableRenderer);
                if (play == 0)
                {
                    Assert.True(budget.DrawOutline, "Load changes must not toggle facade outlines.");
                    var part = SceneManager.GetSceneByPath(scenePath).GetRootGameObjects()
                        .Single(o => o.name == "GekkouPerformance").transform.Find("Scene/Part2");
                    var groups = part.GetComponentsInChildren<LODGroup>(true);
                    Assert.IsNotEmpty(groups);
                    foreach (var group in groups)
                        Assert.Zero(group.GetLODs().Last().screenRelativeTransitionHeight, group.name);
                }
                Assert.IsEmpty(data.cameraStack);
                Assert.Zero(eye.layerCullDistances[24]);
                Assert.Zero(eye.layerCullDistances[25]);
                Assert.AreEqual(1, eye.GetComponentsInChildren<MeshRenderer>()
                    .Count(m => m.name == "Gekkou gameplay depth"));
                Assert.AreEqual(initialScenes + 1, SceneManager.sceneCount);
                game.RecordingFrameSeconds = null;
            }

            room.Update(false, true, false, default);
            Assert.IsNull(GekkouBudget.For(eye));
            Assert.AreSame(renderer, data.scriptableRenderer);
            CollectionAssert.AreEqual(distances, eye.layerCullDistances);
            Assert.AreEqual(mask, eye.cullingMask);
            double deadline = Time.realtimeSinceStartupAsDouble + 60;
            while (SceneManager.GetSceneByPath(scenePath).isLoaded)
            {
                Assert.Less(Time.realtimeSinceStartupAsDouble, deadline);
                yield return null;
            }
            yield return null;
            Assert.AreEqual(initialScenes, SceneManager.sceneCount);
            Assert.IsNull(eye.transform.Find("Gekkou gameplay depth"));
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MobileGekkouUsesTheFarPlaneAndRestoresTheCameraAfterReplay()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var eye = new GameObject("Eye").AddComponent<Camera>();
            var data = eye.GetUniversalAdditionalCameraData();
            data.renderShadows = true;
            eye.cullingMask = 1;
            var distances = new float[32];
            distances[0] = 72;
            distances[24] = 35;
            distances[25] = 50;
            eye.useOcclusionCulling = true;
            var updateMode = eye.GetVolumeFrameworkUpdateMode();
            eye.layerCullDistances = distances;
            var root = new GameObject("GekkouPerformance");
            var view = new PerformanceView();
            view.Prepare(root.transform, true);
            Assert.IsNotNull(Resources.Load<Shader>("Freeman/GekkouWater"));
            for (int i = 0; i < 2; i++)
            {
                Assert.True(view.Show(eye, data));
                Assert.False(view.UsePostProcessing);
                Assert.False(eye.useOcclusionCulling);
                Assert.False(data.renderShadows);
                Assert.Zero(eye.layerCullDistances[25]);
                Assert.Zero(eye.layerCullDistances[24]);
                Assert.AreEqual(72, eye.layerCullDistances[0]);
                Assert.AreEqual(1 | (1 << 24) | (1 << 25), eye.cullingMask);
                Assert.IsEmpty(data.cameraStack);
                Assert.IsNull(view.GameplayCamera);
                Assert.AreEqual(1, eye.GetComponentsInChildren<MeshRenderer>().Length);
                view.Hide(eye, data);
                Assert.True(data.renderShadows);
                Assert.True(eye.useOcclusionCulling);
                Assert.AreEqual(updateMode, eye.GetVolumeFrameworkUpdateMode());
                CollectionAssert.AreEqual(distances, eye.layerCullDistances);
                Assert.AreEqual(1, eye.cullingMask);
                Assert.IsEmpty(eye.GetComponentsInChildren<MeshRenderer>());
                Assert.IsEmpty(data.cameraStack);
            }
            view.Release();
            root.name = "OtherPerformance";
            view.Prepare(root.transform, true);
            Assert.True(view.Show(eye, data));
            Assert.True(view.UsePostProcessing);
            Assert.AreSame(view.GameplayCamera, data.cameraStack.Single());
            Assert.True(data.renderShadows);
            CollectionAssert.AreEqual(distances, eye.layerCullDistances);
            view.Hide(eye, data);
            view.Release();
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator FollowFromThePosterThenReturnToTheSameLobby()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var game = RhythmRoomTests.CreateRoomGame();
            var room = (RhythmRoom)typeof(RhythmGame).GetField("room", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            var head = game.head;
            var initial = new Vector3(3, 1.23f, -4);
            head.SetPositionAndRotation(initial, Quaternion.Euler(0, 61, 0));
            bool Tick(bool a = false, bool b = false, bool x = false, Vector2 stick = default) => room.Update(a,b,x,stick);
            void Render(double beat)
            {
                game.RecordingFrameSeconds = game.Map.BeatToSeconds(beat);
                game.SendMessage("LateUpdate");
            }
            Tick();
            var guide = head.Find("Boundary guide");
            var entry = game.transform.Find("Freeman Room (Runtime)/Entry space");
            var home = entry.Find("Start menu");
            Assert.IsTrue(home.gameObject.activeInHierarchy);
            Assert.That(home.Find("Title").GetComponent<EntranceTitle>(), Is.Not.Null);
            Assert.IsNull(home.Find("Wave"));
            Assert.That(home.Find("Start caption").GetComponent<Text>().text, Is.EqualTo("G A M E   S T A R T"));
            Assert.That(home.Find("Workshop caption").GetComponent<Text>().text, Is.EqualTo("W O R K S H O P"));
            Assert.That(home.Find("Controls"), Is.Null);
            Assert.That(home.Find("Tracking").GetComponent<Text>().enabled, Is.False);
            Assert.That(Vector3.Distance(home.position, initial + head.forward * 1.65f - Vector3.up * .14f), Is.LessThan(.0001));
            var originalPose = new Pose(home.position, home.rotation);
            head.SetPositionAndRotation(initial + Vector3.right, Quaternion.Euler(15, 108, 10));
            Tick();
            Assert.That(home.position, Is.EqualTo(originalPose.position));
            Assert.That(home.rotation, Is.EqualTo(originalPose.rotation));
            head.SetPositionAndRotation(initial, Quaternion.Euler(0, 61, 0));
            var startKey = home.Find("Start").GetComponent<Image>();
            var workshopKey = home.Find("Workshop").GetComponent<Image>();
            Assert.That(startKey.material.shader.name, Is.EqualTo("Freeman/Entrance Key"));
            Assert.That(workshopKey.material, Is.SameAs(startKey.material));
            Assert.That(startKey.color.a, Is.GreaterThan(workshopKey.color.a));
            var ray = new MenuRay(new Ray(initial, startKey.transform.position - initial), false);
            room.UpdateWithRays(false, false, false, Vector2.zero, default, ray);
            room.UpdateWithRays(false, false, false, Vector2.down, default, ray);
            room.UpdateWithRays(false, false, false, Vector2.down, default, ray);
            Assert.IsNull(home.Find("Auto Play"));
            Assert.IsNull(entry.Find("Auto play selection"));
            Assert.IsFalse(room.ModeShortcut(), "Y cannot bypass calibration from the main menu.");
            Assert.That(workshopKey.color.a, Is.GreaterThan(startKey.color.a),
                "A resting pointer must not steal stick focus.");
            Tick(); Tick(stick:Vector2.up); Tick();
            var poster = OpenPoster(game, room);
            initial = head.position;
            Toggle(room);
            Assert.IsFalse(room.OpenWorkshop());
            var lobbyClear = head.GetComponent<Camera>().clearFlags;
            Assert.IsFalse(guide.gameObject.activeSelf);
            var menu = poster.Find("Auto Play");
            foreach (var label in menu.GetComponentsInChildren<Text>(true))
                Assert.That(label.preferredWidth, Is.LessThanOrEqualTo(label.rectTransform.rect.width), label.name);
            head.LookAt(poster);
            Assert.IsTrue(Tick(a:true));
            Assert.That(game.AutoPlaying, Is.True);
            Assert.That(game.RecordingAutoplay, Is.False);
            Assert.That(menu.gameObject.activeSelf, Is.False);
            Assert.That(room.OpenWorkshop(), Is.False);
            Assert.That(game.State, Is.EqualTo(SessionState.Playing));
            var field = game.transform.Find("Freeman Playfield (Runtime)");
            yield return WaitForEnvironment(game);
            var scene = SceneManager.GetSceneByPath(game.Map.PerformanceScene);
            var sky = game.head.GetComponent<Skybox>();
            var originalSky = RenderSettings.skybox;
            var eye = head.GetComponent<Camera>();
            var originalClear = eye.clearFlags;
            Assert.AreEqual(CameraClearFlags.SolidColor, originalClear, "Skip the lobby sky during countdown.");
            var originalMask = eye.cullingMask;
            var data = eye.GetUniversalAdditionalCameraData();
            var originalPost = data.renderPostProcessing;
            var performance = scene.GetRootGameObjects().Single(o => o.name == "GekkouPerformance").transform;
            Assert.AreNotEqual(SceneManager.GetActiveScene(), scene);
            Assert.IsTrue(performance.GetComponentsInChildren<IWhitePetals>(true).Any(fx => fx.BakedDuration > 0),
                "The environment needs a playable baked petal clip.");
            Assert.IsNull(field.Find("Performance origin"), "Must not spawn a second copy.");
            Assert.IsFalse(performance.gameObject.activeInHierarchy, "Hidden during countdown.");
            Assert.IsNull(field.Find("Playfield walls"));
            var prompts = head.Find("Playback prompts");
            Assert.That(head.Find("Freeman HUD"), Is.Null);
            Assert.That(prompts.Find("Score"), Is.Null);
            Render(0);
            Assert.IsTrue(performance.gameObject.activeInHierarchy);
            Assert.That(Vector3.Distance(field.InverseTransformPoint(performance.position), game.Map.TrailPosition(0, game.Stride)), Is.LessThan(.0001f));
            Assert.IsFalse(sky.enabled);
            Assert.AreEqual(CameraClearFlags.Skybox, eye.clearFlags, "Keep the performance sky.");
            var foreground = data.cameraStack.Single();
            Assert.AreSame(eye.transform, foreground.transform.parent);
            Assert.IsTrue(data.renderPostProcessing);
            var overlay = foreground.GetUniversalAdditionalCameraData();
            Assert.AreEqual(CameraRenderType.Overlay, overlay.renderType);
            Assert.IsTrue(overlay.clearDepth);
            Assert.IsFalse(overlay.renderPostProcessing);
            Assert.AreEqual(0, eye.cullingMask & foreground.cullingMask);
            Assert.AreEqual(originalMask, eye.cullingMask | foreground.cullingMask);
            Assert.AreNotEqual(0, foreground.cullingMask & (1 << field.gameObject.layer));
            Assert.AreEqual(LayerMask.GetMask("RomeOutline", "PerformanceBackground"), eye.cullingMask);
            Assert.IsTrue(performance.Find("Scene/Part1").gameObject.activeInHierarchy);
            Assert.IsFalse(performance.Find("RoutePreview").gameObject.activeInHierarchy);
            Assert.IsFalse(performance.Find("NotePreview").gameObject.activeInHierarchy);
            Assert.IsEmpty(performance.GetComponentsInChildren<Camera>().Where(c => c.enabled));
            Assert.IsEmpty(performance.GetComponentsInChildren<AudioListener>().Where(c => c.enabled));
            Assert.That(game.Judge.Perfect, Is.GreaterThan(0));
            Assert.IsFalse(prompts.gameObject.activeSelf);
            Assert.IsNull(field.Find("Playfield walls"));
            var note = game.Map.Notes[0];
            var hand = field.Find(note.RightHand ? "Auto right hand" : "Auto left hand");
            Assert.That(hand.gameObject.activeSelf, Is.True);
            Assert.That(Vector3.Distance(hand.localPosition,game.Map.WorldPosition(note,0,game.reach,game.Stride)), Is.LessThan(.0001f));
            Assert.That(game.HitFeedback.ActiveBursts, Is.GreaterThan(0));
            Assert.That(game.HitFeedback.HapticAccepted, Is.Zero);
            var first = field.position;
            Render(16);
            Assert.That(Vector3.Distance(first, field.position), Is.GreaterThan(.01));
            var facing = field.rotation;
            head.rotation = Quaternion.Euler(0, 81, 0);
            Render(17);
            Assert.IsNull(field.Find("Playfield walls"));
            Assert.That(Quaternion.Angle(facing, field.rotation), Is.EqualTo(45).Within(.01f));
            Assert.That(head.position, Is.EqualTo(initial));
            Assert.That(head.eulerAngles.y, Is.EqualTo(81).Within(.001));
            var hold = game.Map.Notes.Single(n => n.Beat == 16 && !n.RightHand);
            Assert.That(hold.EndBeat, Is.GreaterThan(17));
            var expected = game.Map.WorldPosition(hold, 17, game.reach, game.Stride);
            Assert.That(Vector3.Distance(field.Find("Auto left hand").localPosition, expected), Is.LessThan(.0001f));
            var trail = field.TransformPoint(game.Map.TrailPosition(17,game.Stride));
            Assert.That(Vector2.Distance(RhythmRoomArea.Horizontal(trail),RhythmRoomArea.Horizontal(initial)), Is.LessThan(.0001f));
            Tick(x:true);
            Assert.That(game.State, Is.EqualTo(SessionState.Paused));
            var paused = field.rotation;
            Render(24);
            Assert.IsTrue(performance.gameObject.activeInHierarchy);
            Assert.That(game.VisualSongSeconds, Is.EqualTo(game.Map.BeatToSeconds(17)).Within(.0001));
            Assert.IsNull(field.Find("Playfield walls"));
            Assert.IsTrue(prompts.gameObject.activeSelf);
            Assert.That(Quaternion.Angle(paused,field.rotation), Is.LessThan(.01));
            Tick(x:true);
            foreach (var key in new[] { (12d, "Part1"), (42d, "TR"), (50d, "Part2"), (100d, "Part3"), (130d, "Part4"), (146d, "TR_final"), (147.75d, "TR_final") })
            {
                Render(game.Map.SecondsToBeat(key.Item1));
                yield return null;
                Assert.That(game.State, Is.EqualTo(SessionState.Playing));
                Assert.IsTrue(performance.Find("Scene/" + key.Item2).gameObject.activeInHierarchy, key.Item2);
                Assert.AreSame(foreground, data.cameraStack.Single());
                Assert.IsTrue(field.Find("Ground reference grid").GetComponent<Renderer>().forceRenderingOff);
                Assert.IsNull(field.Find("Playfield walls"));
                if (key.Item2 == "Part3" || key.Item2 == "Part4")
                {
                    var ocean = performance.Find("Scene/" + key.Item2 + "/Water_Realistic_192m");
                    var block = new MaterialPropertyBlock();
                    foreach (var surface in ocean.GetComponentsInChildren<MeshRenderer>())
                    {
                        Assert.AreNotEqual(0, eye.cullingMask & (1 << surface.gameObject.layer));
                        surface.GetPropertyBlock(block);
                        foreach (var property in new[] { "_Enable_Refraction", "_Enable_Caustics",
                                     "_Enable_Shoreline_Foam", "_Enable_Coastal_Foam" })
                        {
                            Assert.IsTrue(block.HasFloat(property), property);
                            Assert.AreEqual(0f, block.GetFloat(property), property);
                        }
                        Assert.IsFalse(((Behaviour)surface.GetComponent("WaterSurfaceCameraInputs")).enabled);
                    }
                }
            }
            Render(game.Map.EndBeat + 20);
            Assert.That(game.State, Is.EqualTo(SessionState.Finished));
            Assert.IsNull(field.Find("Playfield walls"));
            Assert.IsFalse(performance.gameObject.activeInHierarchy, "No performance over the results.");
            Assert.IsTrue(sky.enabled);
            Assert.AreEqual(originalSky, RenderSettings.skybox);
            Assert.AreEqual(originalClear, eye.clearFlags);
            room.AdvanceBackground(0);
            Assert.AreEqual(lobbyClear, eye.clearFlags, "Restore the lobby sky over results.");
            Assert.IsEmpty(data.cameraStack);
            Assert.AreEqual(originalMask, eye.cullingMask);
            Assert.AreEqual(originalPost, data.renderPostProcessing);
            Assert.That(game.Judge.Perfect, Is.EqualTo(game.Map.Notes.Length));
            Assert.That(head.Find("Freeman Results/Final score").GetComponent<Text>().text, Is.EqualTo("100.00%"));
            Assert.IsFalse(head.Find("Freeman Results/Final grade").gameObject.activeSelf);
            Assert.IsNotNull(head.Find("Freeman Results/Perfect gyroscope"));
            Assert.That(head.Find("Freeman Results/Max combo").GetComponent<Text>().text, Is.EqualTo(game.Judge.MaxCombo.ToString("00")));
            Assert.That(head.Find("Freeman Results/Result actions").GetComponent<Text>().text, Does.Contain("再播一次"));
            var results = head.Find("Freeman Results");
            var background = results.Find("Background").GetComponent<Image>().material;
            Assert.That(background.shader.name, Is.EqualTo("Freeman/Result Panel"));
            Assert.IsTrue(background.shader.isSupported);
            Assert.That(results.Find("Run summary").GetComponent<Text>().text, Is.EqualTo("全完美"));
            // The animated result must finish even when playback time is frozen.
            var stage = (RhythmStage)typeof(RhythmGame).GetField("stage", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
            double end = Time.unscaledTimeAsDouble;
            var gyro=results.Find("Perfect gyroscope");
            int panelOrder = results.GetComponent<Canvas>().sortingOrder;
            foreach (var part in gyro.GetComponentsInChildren<MeshRenderer>(true))
                Assert.Greater(part.sortingOrder, panelOrder, part.name);
            var impact=results.Find("Landing wave");
            var echo=results.Find("Impact echo");
            stage.AnimateResults(end);
            Assert.False(echo.gameObject.activeSelf);
            static Vector3[] Vertices(Transform panel, string name="Final score")
            {
                Canvas.ForceUpdateCanvases();
                return panel.Find(name).GetComponent<CanvasRenderer>().GetMesh().vertices;
            }
            var restingScore = Vertices(results);
            var restingRow = Vertices(results,"TAP row");
            var restingRule = Vertices(results,"Stats rule");
            var restingCover = Vertices(results,"Song jacket");
            Assert.GreaterOrEqual(restingScore.Length, 28);
            var wheel=gyro.Find("Upright frame/X cradle/Z carriage/Spindle/Flywheel");
            var spokes=wheel.Cast<Transform>().Where(t=>t.name=="Swept spoke").Select(t=>
                t.localRotation*t.GetComponent<MeshFilter>().sharedMesh.bounds.center).ToArray();
            Assert.AreEqual(3,spokes.Length);
            for (int i=0;i<3;i++)
                Assert.AreEqual(120f,Vector3.Angle(spokes[i],spokes[(i+1)%3]),.01f);
            Assert.AreEqual(2,wheel.Cast<Transform>().Count(t=>t.name=="Spin index"));
            float entryY = gyro.localPosition.y;
            Assert.Greater(entryY-GyroMotion.Rest.y,220);
            var centre=results.localPosition;
            var rest=results.localRotation;
            var rule=results.Find("Stats rule");
            var frame=results.Find("Background");
            var score=results.Find("Final score");
            var ruleHome=rule.position;
            var frameHome=frame.position;
            var scoreHome=score.position;
            var cameraPosition=head.position;
            var cameraRotation=head.rotation;
            float prevY=entryY, prevStep=0;
            for (int i=1;i<=98;i++)
            {
                stage.AnimateResults(end+GyroMotion.Contact*(i/98f));
                Assert.Less(Mathf.Abs(gyro.localPosition.z), 20f, "Keep the tip within 28 mm of the panel.");
                float height=gyro.localPosition.y, step=height-prevY;
                if (i<=61)
                {
                    Assert.Less(step,0);
                    if (i>1) Assert.AreEqual(prevStep,step,.001f);
                }
                // Frame 62 spans both slopes. The higher entry makes the net
                // motion in that frame downward even though lift has begun.
                else if (i==62)
                {
                    Assert.Less(step,0);
                    Assert.Greater(height-GyroMotion.Rest.y,76.44f);
                }
                else
                {
                    if (i<=83) Assert.Greater(step,0);
                    else Assert.Less(step,0);
                    // On both sides of the apex velocity decreases.
                    if (i>=64) Assert.Less(step,prevStep);
                }
                Assert.GreaterOrEqual(height,GyroMotion.Rest.y-.001f);
                prevY=height;
                prevStep=step;
                Assert.AreEqual(centre,results.localPosition);
                if (i<98)
                {
                    Assert.IsFalse(impact.gameObject.activeSelf);
                    Assert.IsFalse(echo.gameObject.activeSelf);
                }
            }
            // The frame recoils immediately. Individual pieces wait for the ring.
            double contact=end+GyroMotion.Contact;
            stage.AnimateResults(contact);
            Assert.AreEqual(0f, gyro.localPosition.z, .001f, "Land on the panel plane.");
            Assert.True(echo.gameObject.activeSelf);
            Assert.Less(Vector3.Distance(gyro.localPosition+Vector3.left*6,echo.localPosition),.001f);
            Assert.AreEqual(gyro.localRotation,echo.localRotation);
            var echoWheel=echo.Find("Upright frame/X cradle/Z carriage/Spindle/Flywheel");
            var frozen=echoWheel.localRotation;
            Assert.AreEqual(wheel.localRotation,frozen);
            var echoPart=echoWheel.Find("Swept spoke");
            Assert.AreSame(wheel.Find("Swept spoke").GetComponent<MeshFilter>().sharedMesh,
                echoPart.GetComponent<MeshFilter>().sharedMesh);
            var ghostGlass=echoPart.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.AreEqual(0,ghostGlass.GetFloat("_DepthWrite"));
            float opacity=ghostGlass.GetVector("_Light").x;
            Assert.AreEqual(.12f,opacity,.0001f);
            stage.AnimateResults(contact+.055);
            Assert.IsTrue(impact.gameObject.activeSelf);
            Assert.AreEqual(GyroMotion.Rest.y,gyro.localPosition.y,.001f);
            Assert.Less(results.localPosition.y,centre.y);
            Assert.Greater(Quaternion.Angle(rest,results.localRotation),.5f);
            float unit=results.localScale.x;
            Assert.Greater(Vector3.Distance(frame.position,frameHome)/unit,12f);
            Assert.Greater(Vector3.Distance(rule.position,ruleHome)/unit,12f);
            Assert.Greater(Vector3.Distance(score.position,scoreHome)/unit,10f);
            Assert.AreEqual(Vector3.Distance(ruleHome,scoreHome),Vector3.Distance(rule.position,score.position),.0001f);
            Assert.AreEqual(cameraPosition,head.position);
            Assert.AreEqual(cameraRotation,head.rotation);
            CollectionAssert.AreEqual(restingScore,Vertices(results));
            var firstHit=results.localPosition;
            stage.AnimateResults(contact+.14);
            Assert.AreEqual(opacity*.5f,ghostGlass.GetVector("_Light").x,.0001f);
            stage.AnimateResults(contact+.17);
            Assert.Greater(results.localPosition.y,centre.y);
            Assert.True(echo.gameObject.activeSelf);
            Assert.AreEqual(frozen,echoWheel.localRotation);
            Assert.AreNotEqual(frozen,wheel.localRotation);
            Assert.Less(ghostGlass.GetVector("_Light").x,opacity);
            var arrival=Vertices(results);
            Assert.Greater(Vector3.Distance(arrival[0],restingScore[0]),5);
            Assert.AreEqual(restingScore.Last(),arrival.Last(),"Wave has not reached the percent sign");
            // The left echo lasts through frame 114 and clears before frame 115.
            stage.AnimateResults(contact+16/60.0);
            Assert.True(echo.gameObject.activeSelf);
            Assert.That(ghostGlass.GetVector("_Light").x,Is.GreaterThan(0f).And.LessThan(.002f));
            stage.AnimateResults(contact+17/60.0);
            Assert.IsFalse(echo.gameObject.activeSelf);
            stage.AnimateResults(contact+.43);
            var separated=Vertices(results);
            Assert.Greater(Vector3.Distance(separated.Last(),restingScore.Last()),5);
            Assert.Greater(Vector3.Distance(separated[0]-restingScore[0],separated[4]-restingScore[4]),5);
            Assert.Greater(Vertices(results,"TAP row").Length,restingRow.Length);
            Assert.Greater(Vertices(results,"Stats rule").Length,restingRule.Length);
            CollectionAssert.AreNotEqual(restingCover,Vertices(results,"Song jacket"));

            // The digit spacing must already be closing as the board comes to rest.
            // A delayed reset can satisfy a final-position check while snapping on the way home.
            stage.AnimateResults(contact+1);
            Assert.AreEqual(centre,results.localPosition);
            Assert.AreEqual(rest,results.localRotation);
            var settling=Vertices(results);
            CollectionAssert.AreNotEqual(restingScore,settling,"Digits continue to swing after the frame settles");
            float remaining=settling.Zip(restingScore,Vector3.Distance).Max();
            Assert.Less(remaining,18f,"Most of the displacement should be gone by one second");
            for (int i=61;i<=120;i++)
            {
                stage.AnimateResults(contact+i/60.0);
                var next=Vertices(results);
                float step=next.Zip(settling,Vector3.Distance).Max();
                Assert.Less(step,1f,"Sudden score movement after one second at frame "+i);
                settling=next;
            }
            stage.AnimateResults(contact+.43);
            CollectionAssert.AreEqual(separated,Vertices(results),"Seeking must reproduce the same poses");
            stage.AnimateResults(contact+.055);
            Assert.AreEqual(firstHit,results.localPosition);
            Assert.True(echo.gameObject.activeSelf);
            CollectionAssert.AreEqual(restingScore,Vertices(results));
            stage.AnimateResults(contact+2);
            CollectionAssert.AreEqual(restingScore,Vertices(results));
            CollectionAssert.AreEqual(restingRow,Vertices(results,"TAP row"));
            CollectionAssert.AreEqual(restingRule,Vertices(results,"Stats rule"));
            CollectionAssert.AreEqual(restingCover,Vertices(results,"Song jacket"));
            Assert.AreEqual(GyroMotion.Rest.y,gyro.localPosition.y,.001f);
            Assert.IsFalse(impact.gameObject.activeSelf);
            Assert.AreEqual("100.00%", results.Find("Final score").GetComponent<Text>().text);
            stage.AnimateResults(contact+.135);
            game.RecordingFrameSeconds = null;
            Tick(a:true);
            Assert.AreEqual(centre,results.localPosition);
            Assert.AreEqual(rest,results.localRotation);
            Assert.That(game.Judge.Perfect, Is.Zero);
            Assert.IsFalse(head.Find("Freeman Results").gameObject.activeSelf);
            Assert.IsFalse(gyro.gameObject.activeSelf);
            Assert.IsFalse(echo.gameObject.activeSelf);
            Assert.IsFalse(impact.gameObject.activeSelf);
            Assert.That(game.State, Is.EqualTo(SessionState.Playing));
            game.SendMessage("LateUpdate");
            Assert.IsNull(field.Find("Playfield walls"));
            Assert.IsFalse(performance.gameObject.activeInHierarchy, "Replay starts with a fresh countdown.");
            game.SendMessage("OnApplicationFocus", false);
            game.SendMessage("OnApplicationFocus", true);
            Assert.That(game.State, Is.EqualTo(SessionState.Paused));
            Tick(b:true);
            Assert.That(game.AutoPlaying, Is.False);
            Assert.That(game.Map, Is.Null);
            float unloadDeadline = Time.realtimeSinceStartup + 15;
            while (scene.isLoaded && Time.realtimeSinceStartup < unloadDeadline) yield return null;
            Assert.IsFalse(scene.isLoaded);
            Tick();
            Assert.IsTrue(room.InLobby);
            Assert.IsTrue(poster.gameObject.activeInHierarchy);
            Assert.IsFalse(guide.gameObject.activeSelf);
            Assert.IsFalse(room.ModeShortcut());
            ChapterTests.WalkOut(game, room);
            Assert.IsTrue(room.InLobby);
            Assert.IsFalse(room.ModeShortcut());
            ChapterTests.WalkOut(game, room);
            Assert.IsTrue(home.gameObject.activeInHierarchy);
            Assert.That(game.State, Is.EqualTo(SessionState.Ready));
            yield return new ExitPlayMode();
        }
    }
}
