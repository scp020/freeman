using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Freeman.Tests
{
    public sealed class GripInputTests
    {
        static Beatmap Chart(string extra = "") => Beatmap.Parse(
            "{\"bpm\":60,\"offset\":0,\"x\":0,\"y\":0,\"o\":0}",
            "{\"ar\":700,\"trail\":[{\"t\":0}],\"notes\":[{\"t\":1,\"x\":0,\"y\":0" + extra + "}]}");

        static GripSample Sample(double t, Vector3 point, bool valid = true) =>
            new GripSample(t, point, Quaternion.identity, valid);

        sealed class HapticProbe : IRhythmHapticOutput
        {
            internal long Sent;
            public bool Send(bool rightHand, float amplitude, float duration)
            {
                Sent = Stopwatch.GetTimestamp();
                return true;
            }
            public void Stop(bool rightHand) { }
        }

        [Test]
        public void InputSystemDrainsMultipleRealStateEventsOnce()
        {
            var map = Chart();
            Vector3 target = map.WorldPosition(map.Notes[0], 1, .7f);
            var rig = new GameObject("Input test rig");
            var hand = new GameObject("Grip").transform;
            hand.SetParent(rig.transform);
            rig.transform.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(0, 45, 0));
            var device = InputSystem.AddDevice<XRController>();
            try
            {
                InputSystem.SetDeviceUsage(device, CommonUsages.LeftHand);
                using var input = new GripInput(hand, hand);
                var probe = new HapticProbe();
                var material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Freeman/Materials/Hit Geometry.mat");
                using var feedback = new RhythmHitFeedback(map, .7f, rig.transform, rig.transform, material,
                    Color.blue, Color.red, new RhythmHitFeedback.Settings(), probe);
                double start = Time.realtimeSinceStartupAsDouble - .1;
                double total = 0, maximum = 0, outputTotal = 0, outputMax = 0;
                for (int i = 0; i < 51; i++)
                {
                    var judge = new RhythmJudge(map, .7f);
                    long sent = 0, received = 0;
                    feedback.ResetSession();
                    judge.Judged += (index, result) =>
                    {
                        received = Stopwatch.GetTimestamp();
                        feedback.OnJudged(index, result, 1.08, judge.LastContactWasRight(index));
                    };
                    input.Start(.95, start);
                    sent = Stopwatch.GetTimestamp();
                    Event(.03, -.23f);
                    Event(.07, .23f);
                    InputSystem.Update();
                    int count = input.Queue.Drain(judge, 1.08, null);
                    feedback.FlushHaptics(1.08, judge);
                    Assert.AreEqual(1, feedback.HapticAccepted);
                    Assert.GreaterOrEqual(probe.Sent, received);
                    Assert.AreEqual(2, count);
                    Assert.AreEqual(1, judge.Perfect);
                    Assert.AreEqual(1, judge.JudgementSeconds, 1e-5);
                    Assert.AreEqual(0, input.Queue.Drain(judge, 1.08, null));
                    double ms = (received - sent) * 1000.0 / Stopwatch.Frequency;
                    double output = (probe.Sent - sent) * 1000.0 / Stopwatch.Frequency;
                    if (i != 0)
                    {
                        total += ms;
                        maximum = Math.Max(maximum, ms);
                        outputTotal += output;
                        outputMax = Math.Max(outputMax, output);
                    }
                }
                TestContext.Out.WriteLine($"StateEvent to Judged (50 batches), mean {total/50:F5} ms, max {maximum:F5} ms.");
                TestContext.Out.WriteLine($"StateEvent to haptic output (50 batches), mean {outputTotal/50:F5} ms, max {outputMax:F5} ms.");

                void Event(double dt, float offset)
                {
                    using (StateEvent.From(device, out var ev))
                    {
                        ev.time = start + dt;
                        device.trackingState.WriteValueIntoEvent(3, ev);
                        device.isTracked.WriteValueIntoEvent(1f, ev);
                        var rotation = Quaternion.Euler(0, 90, 0);
                        var point = rig.transform.InverseTransformPoint(target + Vector3.right * offset);
                        device.devicePosition.WriteValueIntoEvent(point - rotation * Vector3.forward * .08f, ev);
                        device.deviceRotation.WriteValueIntoEvent(rotation, ev);
                        InputSystem.QueueEvent(ev);
                    }
                }
            }
            finally
            {
                InputSystem.RemoveDevice(device);
                UnityEngine.Object.DestroyImmediate(rig);
            }
        }

        [Test]
        public void PendingFutureInputAndOldSessionNeverCrossPauseBoundary()
        {
            var map = Chart();
            var point = map.WorldPosition(map.Notes[0], 1, .7f);
            var judge = new RhythmJudge(map, .7f);
            var input = new TimedHandBuffer();
            input.Push(0, Sample(.98, point - Vector3.right * .25f));
            input.Push(0, Sample(1.02, point + Vector3.right * .25f));
            Assert.AreEqual(1, input.Drain(judge, 1, null));
            Assert.AreEqual(NoteState.Pending, judge.States[0]);
            input.Reset();
            input.Push(0, Sample(1.03, point + Vector3.right * .25f));
            input.Drain(judge, 1.4, null);
            Assert.AreEqual(1, judge.Misses);
        }

        [Test]
        public void FlickCanFinishAfterWindowOnlyWhenItPassedThroughInsideWindow()
        {
            var map = Chart(",\"swing\":0");
            var point = map.WorldPosition(map.Notes[0], 1, .7f);
            foreach (bool correct in new[] { true, false })
            {
                var judge = new RhythmJudge(map, .7f);
                var input = new TimedHandBuffer();
                var direction = Vector3.up * (correct ? 1 : -1);
                input.Push(0, Sample(1.064, point - direction * .35f));
                input.Push(1, Sample(1.073, point + Vector3.left));
                input.Push(1, Sample(1.105, point + Vector3.left));
                input.Push(0, Sample(1.12, point + direction * .35f));
                input.Drain(judge, 1.35, null);
                Assert.AreEqual(correct ? 1 : 0, judge.FlickPerfect);
                if (correct) Assert.AreEqual(1.092, judge.JudgementSeconds, 1e-6);
            }
        }

        [Test]
        public void MovingHoldHeadAndTailShareOneVerifiedStroke()
        {
            var map = Chart(",\"swing\":90,\"hold\":[{\"t\":1.4,\"x\":80,\"y\":0}]");
            var judge = new RhythmJudge(map, .7f);
            var chain = judge.Path(0).Flicks;
            var head = chain.Center(0);
            var tail = chain.Center(chain.Count - 1);
            var input = new TimedHandBuffer();
            input.Push(0, Sample(.99, head - (tail - head) * .25f));
            input.Push(0, Sample(1.04, tail));
            input.Drain(judge, 1.3, null);
            Assert.AreEqual(1, judge.HoldsCompleted);
            Assert.AreEqual(1, judge.Combo);
            Assert.AreEqual(1500, judge.Score);
        }

        [TestCase(.975, 1.025, true, 1.0)]
        [TestCase(1.07, 1.12, true, 1.095)]
        [TestCase(1.105, 1.15, false, 0)]
        [TestCase(.95, 1.05, false, 0)]
        [TestCase(.9, 1.10, false, 0)]
        public void OnlyMeasuredCrossingsInTheWindowQualify(double from, double to, bool hit, double expected)
        {
            var map = Chart();
            Vector3 point = map.WorldPosition(map.Notes[0], 1, .7f);
            var judge = new RhythmJudge(map, .7f);
            var input = new TimedHandBuffer();
            Assert.True(input.Push(0, Sample(to, point + Vector3.up * .25f)));
            Assert.True(input.Push(0, Sample(from, point - Vector3.up * .25f)));
            Assert.False(input.Push(0, Sample(to, point)));
            input.Drain(judge, 1.3, null);
            Assert.False(input.Push(0, Sample(to, point)));
            Assert.AreEqual(hit ? NoteState.Hit : NoteState.Miss, judge.States[0]);
            if (hit) Assert.AreEqual(expected, judge.JudgementSeconds, 1e-6);
        }

        [Test]
        public void InvalidSamplesResetMotionAndOverflowDoesNotJoinUnrelatedEndpoints()
        {
            var map = Chart();
            var judge = new RhythmJudge(map, .7f);
            var input = new TimedHandBuffer();
            Vector3 point = map.WorldPosition(map.Notes[0], 1, .7f);
            input.Push(0, Sample(.96, point - Vector3.right));
            input.Push(0, Sample(.98, point, false));
            input.Push(0, Sample(1, point + Vector3.right));
            input.Drain(judge, 1.01, null);
            input.Reset();
            for (int i = 0; i <= TimedHandBuffer.Capacity; i++)
                input.Push(0, Sample(1.02 + i * .0001, i == 0 ? point + Vector3.right : point - Vector3.right));
            input.Drain(judge, 1.3, null);
            Assert.AreEqual(1, input.Dropped);
            Assert.AreEqual(1, judge.Misses);
        }

        [Test]
        public void IndependentHandsDoNotDoubleCreditAnOverlappingHold()
        {
            var map = Chart(",\"hold\":[{\"t\":1.5,\"x\":0,\"y\":0}]");
            Vector3 target = map.WorldPosition(map.Notes[0], 1, .7f);
            var judge = new RhythmJudge(map, .7f);
            var input = new TimedHandBuffer();
            input.Push(0, Sample(.98, target - Vector3.right * .03f));
            for (int i = 0; i <= 60; i++) input.Push(i % 2, Sample(1 + i * .01, target));
            input.Drain(judge, 1.4, null);
            Assert.AreEqual(NoteState.Holding, judge.States[0]);
            Assert.AreEqual(1.4, judge.HoldFrontier(0), 1e-6);
            input.Drain(judge, 1.6, null);
            Assert.AreEqual(1, judge.HoldsCompleted);
            Assert.AreEqual(1, judge.MaxCombo);
        }

        [Test]
        public void BufferedStrokeOnMovingStageUsesHistoricalChartSpace()
        {
            var a = new Beatmap.TrailPose(2, 1, 60);
            var b = new Beatmap.TrailPose(0, 0, 0);
            var visual = Matrix4x4.TRS(a.Position(.7f), Quaternion.Euler(0, 60, 0), Vector3.one);
            var previous = RhythmGame.MovingChart(visual, a, b, .7f, true);
            Assert.Less(Vector3.Distance(Vector3.one, previous.MultiplyPoint3x4(Vector3.one)), 1e-5);
            var map = Chart();
            var judge = new RhythmJudge(map, .7f);
            var input = new TimedHandBuffer();
            Vector3 target = map.WorldPosition(map.Notes[0], 1, .7f);
            input.Push(0, Sample(.98, target));
            input.Push(0, Sample(1, target));
            input.Drain(judge, 1.4, t => t < 1 ? visual : previous);
            Assert.AreEqual(1, judge.Misses);
        }
    }
}
