using System;
using UnityEngine;

namespace Freeman
{
    // Seconds is event time projected onto the song clock, never the render time.
    // Point includes the calibrated grip-to-sphere offset in tracking space.
    internal readonly struct GripSample
    {
        internal readonly double Seconds;
        internal readonly Vector3 Point, Velocity, AngularVelocity;
        internal readonly Quaternion Rotation;
        internal readonly bool Tracked;

        internal GripSample(double seconds, Vector3 point, Quaternion rotation, bool tracked,
            Vector3 velocity = default, Vector3 angularVelocity = default)
        {
            Seconds = seconds;
            Point = point;
            Rotation = rotation;
            Velocity = velocity;
            AngularVelocity = angularVelocity;
            Tracked = tracked && float.IsFinite(point.sqrMagnitude);
        }
    }

    // Main-thread producer/consumer. Each hand has its own history. A right-hand
    // event neither releases the left hand nor replays its previous swing.
    internal sealed class TimedHandBuffer
    {
        internal const int Capacity = 256;
        const double Gap = HandVelocityAverage.MaximumSampleGapSeconds;

        sealed class Stream
        {
            readonly GripSample[] ring = new GripSample[Capacity];
            readonly HandVelocityAverage average = new HandVelocityAverage();
            int first, count;
            GripSample previous;
            internal double Last { get; private set; } = double.NegativeInfinity;
            internal double Next => count == 0 ? double.PositiveInfinity : ring[first].Seconds;
            internal bool Tracked => previous.Tracked;

            internal void Clear()
            {
                first = count = 0;
                Last = double.NegativeInfinity;
                Break();
            }

            void Break()
            {
                average.Reset();
                previous = default;
            }

            internal bool Push(in GripSample sample, ref int dropped)
            {
                double time = sample.Seconds;
                if (!double.IsFinite(time) || time <= Last) return false;
                // Usually append. Sort late events within an unconsumed batch.
                int n = count;
                while (n > 0 && ring[(first + n - 1) % Capacity].Seconds > time) n--;
                if (n > 0 && ring[(first + n - 1) % Capacity].Seconds == time)
                {
                    // Tracking loss wins a timestamp tie.
                    if (!sample.Tracked) ring[(first + n - 1) % Capacity] = sample;
                    return false;
                }
                if (count == Capacity)
                {
                    dropped++;
                    Break();
                    if (n == 0) return false;
                    first = (first + 1) % Capacity;
                    count--;
                    n--;
                }
                for (int i = count; i > n; i--)
                    ring[(first + i) % Capacity] = ring[(first + i - 1) % Capacity];
                ring[(first + n) % Capacity] = sample;
                count++;
                return true;
            }

            internal HandSample Take(double time, in Matrix4x4 chart)
            {
                if (Next != time) return default;
                var sample = ring[first];
                count--;
                first = (first + 1) % Capacity;
                double dt = time - Last;
                bool valid = sample.Tracked && previous.Tracked && dt > 0 && dt < Gap - 1e-9;
                var point = sample.Point;
                var start = valid ? previous.Point : point;
                // Preserve the game's 40 ms filter and speed thresholds. Device
                // velocity is diagnostic, never permission to invent a stroke.
                var velocity = average.Add(time, point, valid);
                previous = sample;
                Last = time;
                return new HandSample(sample.Tracked, chart.MultiplyPoint3x4(point), chart.MultiplyPoint3x4(start),
                    valid ? (float)dt : 0, chart.MultiplyVector(velocity));
            }
        }

        readonly Stream[] hands = { new Stream(), new Stream() };
        double consumed = double.NegativeInfinity;
        int dropped;
        internal int Dropped => dropped;
        internal bool Tracked(int hand) => hands[hand].Tracked;
        internal void Reset()
        {
            hands[0].Clear();
            hands[1].Clear();
            consumed = double.NegativeInfinity;
            dropped = 0;
        }

        internal bool Push(int hand, in GripSample sample) =>
            sample.Seconds >= consumed && hands[hand].Push(sample, ref dropped);

        internal int Drain(RhythmJudge judge, double now, Func<double, Matrix4x4> worldToChart)
        {
            int count = 0;
            var a = hands[0];
            var b = hands[1];
            while (true)
            {
                double t = Math.Min(a.Next, b.Next);
                if (t > now) break;
                var chart = worldToChart == null ? Matrix4x4.identity : worldToChart(t);
                var left = a.Take(t, chart);
                var right = b.Take(t, chart);
                // Don't close a window before the other controller can deliver
                // its segment. A silent or disconnected hand cannot block play.
                double through = Math.Max(t - Gap, Math.Min(a.Tracked ? a.Last : t, b.Tracked ? b.Last : t));
                judge.StepTimed(t, left, right, through, count != 0);
                consumed = t;
                count++;
            }
            if (now - Gap > consumed)
            {
                consumed = now - Gap;
                judge.StepTimed(consumed, default, default, consumed, count != 0);
                count++;
            }
            return count;
        }
    }
}
