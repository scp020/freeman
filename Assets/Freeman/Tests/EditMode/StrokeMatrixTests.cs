using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace Freeman.Tests
{
    // Intentionally independent of ChartHandPath and the automatic judge.
    public sealed class StrokeMatrixTests
    {
        const int Hz = 360;

        [Test]
        public void LabelledStrokesAcrossFrameSchedules()
        {
            const string song = "{\"bpm\":60,\"offset\":0,\"x\":0,\"y\":0,\"o\":0}";
            const string notes = "[" +
                "{\"t\":1,\"x\":0,\"y\":0}," +
                "{\"t\":2,\"x\":0,\"y\":0,\"swing\":0}," +
                "{\"t\":3,\"x\":-32,\"y\":0},{\"t\":3,\"x\":32,\"y\":0,\"rh\":true}," +
                "{\"t\":4,\"x\":-40,\"y\":0},{\"t\":4.1,\"x\":0,\"y\":0},{\"t\":4.2,\"x\":40,\"y\":0}," +
                "{\"t\":5,\"x\":0,\"y\":0,\"hold\":[{\"t\":5.5,\"x\":0,\"y\":0}]}," +
                "{\"t\":6,\"x\":0,\"y\":0,\"hold\":[{\"t\":6.6,\"x\":60,\"y\":0}]}," +
                "{\"t\":7,\"x\":0,\"y\":0,\"swing\":0}," +
                "{\"t\":8,\"x\":0,\"y\":0},{\"t\":9,\"x\":0,\"y\":0}," +
                "{\"t\":10,\"x\":0,\"y\":0},{\"t\":11,\"x\":0,\"y\":0}," +
                "{\"t\":12,\"x\":0,\"y\":0,\"hold\":[{\"t\":12.5,\"x\":0,\"y\":0}]}]";
            var map = Beatmap.Parse(song, "{\"ar\":700,\"trail\":[{\"t\":0}],\"notes\":" + notes + "}");
            var targets = Array.ConvertAll(map.Notes, n => map.WorldPosition(n, n.Beat, .7f));
            var trace = new GripSample[13 * Hz + 1, 2];
            for (int i = 0; i < trace.GetLength(0); i++)
            {
                double t = (double)i / Hz;
                var p = targets[0];
                bool valid = true, chord = t >= 2.5 && t < 3.5;
                float Swipe(double center) => Mathf.Clamp((float)(t - center) * 14, -.27f, .27f);
                if (t < 1.5) p += Vector3.up * Swipe(1.016);
                else if (t < 2.5) p += Vector3.up * Swipe(2.016);
                else if (chord) p = targets[2] + Vector3.up * Swipe(3.016);
                else if (t < 4.6)
                {
                    // Three consecutive note centers, 100 ms apart.
                    float u = (float)((t - 4) * 10);
                    p = u <= 1 ? Vector3.LerpUnclamped(targets[4], targets[5], Mathf.Max(-1, u)) :
                        Vector3.LerpUnclamped(targets[5], targets[6], Mathf.Min(2, u - 1));
                }
                else if (t < 5.7) p += Vector3.up * Mathf.Min(0, Swipe(5));
                else if (t < 6.72)
                {
                    p = map.WorldPosition(map.Notes[8], Math.Clamp(t, 6, 6.6), .7f);
                    p += Vector3.up * Mathf.Min(0, Swipe(6));
                }
                else if (t < 7.5) p -= Vector3.up * Swipe(7); // wrong Flick
                else if (t < 8.5) p += Vector3.up * Swipe(7.81); // early
                else if (t < 9.5) p += Vector3.up * Swipe(9.19); // late
                else if (t < 10.5)
                {
                    valid = Math.Abs(t - 10) > .13;
                    p += Vector3.up * Swipe(10); // no tracked stroke
                }
                else if (t < 11.5) p += Vector3.up * Swipe(11.088); // Good
                else
                {
                    p += Vector3.up * Mathf.Min(0, Swipe(12));
                    valid = t < 12.12 || t > 12.64; // intentional release
                }
                trace[i, 0] = new GripSample(t, p, Quaternion.identity, valid);
                trace[i, 1] = new GripSample(t, targets[3] + Vector3.up * Swipe(3.016), Quaternion.identity, chord);
            }

            var csv = new StringBuilder("source,frames,perfect,good,miss,combo,breaks,completed,duplicates,falseHits,grades\n");
            foreach (bool full in new[] { true, false })
            foreach (int fps in new[] {90,72,60,45,30,20,-50,-100,-150,-200,0})
            {
                var input = new TimedHandBuffer();
                var judge = new RhythmJudge(map, .7f);
                var grades = new char[targets.Length];
                int duplicates = 0, wrong = 0;
                judge.Judged += (index, result) =>
                {
                    if (result == Judgement.HoldStart) return;
                    if (grades[index] != 0) duplicates++;
                    grades[index] = result switch {
                        Judgement.Miss => 'M', Judgement.HoldBreak => 'B', Judgement.Good => 'G', _ => 'P'
                    };
                    if (index >= 9 && index <= 12 && result != Judgement.Miss ||
                        index == 14 && result == Judgement.HoldComplete) wrong++;
                };
                var rng = new System.Random(1312);
                int last = trace.GetLength(0) - 1, stall = Hz - 10;
                for (int from = -1, to = 0; from < last; from = to)
                {
                    int step = fps == 0 ? (int)Math.Round((double)Hz / rng.Next(30,91)) : fps > 0 ? Hz / fps : Hz / 90;
                    if (fps < 0 && from >= stall)
                    {
                        step = (int)Math.Round(-fps * Hz / 1000.0);
                        stall += Hz;
                    }
                    to = from < 0 ? 0 : Math.Min(last, from + step);
                    for (int i = full ? from + 1 : to; i <= to; i++)
                    {
                        input.Push(0, trace[i, 0]);
                        input.Push(1, trace[i, 1]);
                    }
                    input.Drain(judge, (double)to / Hz, null);
                }
                csv.AppendLine($"{(full ? "full" : "sparse")},{fps},{judge.Perfect},{judge.Good},{judge.Misses},{judge.MaxCombo},{judge.HoldsBroken},{judge.HoldsCompleted},{duplicates},{wrong},{new string(grades)}");
                Assert.Zero(duplicates);
                Assert.Zero(wrong);
                if (full) Assert.AreEqual("PPPPPPPPPMMMMGB", new string(grades));
            }
            string output = Environment.GetEnvironmentVariable("FREEMAN_RESULTS");
            if (!string.IsNullOrEmpty(output)) File.WriteAllText(Path.Combine(output, "strokes.csv"), csv.ToString());
        }
    }
}
