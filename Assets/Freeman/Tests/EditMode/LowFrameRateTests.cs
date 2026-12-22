using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Freeman.Tests
{
    public sealed class LowFrameRateTests
    {
        // 360 Hz is a deterministic test time grid divisible by all six frame rates.
        // It is not a claim about the device reporting rate.
        const int Hz = 360;
        static readonly int[] Cases = { 90, 72, 60, 45, 30, 20, -50, -100, -150, -200, 0 };

        [Test]
        public void GekkouFreedomInputReplay()
        {
            string folder = Path.Combine(Application.dataPath, "Freeman/Resources/FreemanSongs/Gekkou");
            var map = Beatmap.Parse(File.ReadAllText(Path.Combine(folder, "index.json")),
                File.ReadAllText(Path.Combine(folder, "freedom.json")));
            var left = new ChartHandPath(map, false, .7f, .7f);
            var right = new ChartHandPath(map, true, .7f, .7f);
            int last = (int)Math.Ceiling((map.BeatToSeconds(map.EndBeat) + 1) * Hz);
            var trace = new (Vector3 l, Vector3 r)[last + 1];
            for (int i = 0; i <= last; i++)
            {
                double beat = map.SecondsToBeat(i / (double)Hz);
                left.TryPosition(beat, 1, out trace[i].l);
                right.TryPosition(beat, 1, out trace[i].r);
            }

            var csv = new StringBuilder("source,frames,perfect,good,miss,combo,breaks,completed,duplicates,agree,notes,score,delayMeanMs,delayMaxMs,cpuMs,gcBytes,framesRun,samples,grades\n");
            int n = map.Notes.Length;
            char[] reference = null;
            foreach (bool full in new[] { true, false })
            foreach (int fps in Cases)
            {
                var judge = new RhythmJudge(map, .7f);
                var input = new TimedHandBuffer();
                var grades = new char[n];
                var starts = new bool[n];
                int duplicates = 0, callbacks = 0, frames = 0, samples = 0;
                double now = 0, totalMs = 0, maxMs = 0;
                judge.Judged += (index, result) =>
                {
                    if (result == Judgement.HoldStart)
                    {
                        if (starts[index] || grades[index] != 0) duplicates++;
                        starts[index] = true;
                    }
                    else
                    {
                        if (grades[index] != 0) duplicates++;
                        grades[index] = result == Judgement.Good ? 'G' :
                            result == Judgement.Miss || result == Judgement.HoldBreak ? 'M' : 'P';
                    }
                    if (result == Judgement.Miss || result == Judgement.HoldBreak) return;
                    callbacks++;
                    double ms = (now - judge.JudgementSeconds) * 1000;
                    totalMs += ms;
                    maxMs = Math.Max(ms, maxMs);
                };
                var random = new System.Random(1312);
                long ticks = 0, bytes = 0;
                int stall = 2 * Hz;
                for (int from = -1, to = 0; from < last; from = to)
                {
                    int step = fps == 0 ? (int)Math.Round((double)Hz / random.Next(30, 91)) :
                        fps > 0 ? Hz / fps : Hz / 90;
                    if (fps < 0 && from >= stall)
                    {
                        step = (int)Math.Round(-fps * Hz / 1000.0);
                        stall += 3 * Hz;
                    }
                    to = from < 0 ? 0 : Math.Min(last, from + step);
                    now = (double)to / Hz;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    long begin = Stopwatch.GetTimestamp();
                    for (int i = full ? from + 1 : to; i <= to; i++)
                    {
                        double t = (double)i / Hz;
                        input.Push(0, new GripSample(t, trace[i].l, Quaternion.identity, true));
                        input.Push(1, new GripSample(t, trace[i].r, Quaternion.identity, true));
                        samples++;
                    }
                    input.Drain(judge, now, null);
                    ticks += Stopwatch.GetTimestamp() - begin;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    frames++;
                }
                Assert.AreEqual(n, judge.Perfect + judge.Good + judge.Misses);
                Assert.Zero(duplicates);
                if (reference == null) reference = grades;
                int same = 0;
                for (int i = 0; i < n; i++) if (reference[i] == grades[i]) same++;
                if (full) Assert.AreEqual(n, same, $"Different grade at {fps}");
                csv.AppendLine(FormattableString.Invariant($"{(full ? "full" : "sparse")},{fps},{judge.Perfect},{judge.Good},{judge.Misses},{judge.MaxCombo},{judge.HoldsBroken},{judge.HoldsCompleted},{duplicates},{same},{n},{judge.Score},{totalMs/callbacks:F3},{maxMs:F3},{ticks * 1000.0 / Stopwatch.Frequency:F3},{bytes},{frames},{samples},{new string(grades)}"));
            }
            string output = Environment.GetEnvironmentVariable("FREEMAN_RESULTS");
            if (!string.IsNullOrEmpty(output)) File.WriteAllText(Path.Combine(output, "replay.csv"), csv.ToString());
        }
    }
}
