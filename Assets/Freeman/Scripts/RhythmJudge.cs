using System;
using System.Collections.Generic;
using UnityEngine;

namespace Freeman
{
    public enum NoteState { Pending, Holding, Hit, Miss }
    public enum Judgement { Perfect, Good, Miss, HoldComplete, HoldBreak, HoldStart }

    public readonly struct HandSample
    {
        public readonly bool Tracked, Pressed;
        public readonly Vector3 Position, Previous;
        public readonly float DeltaSeconds;
        public readonly Vector3 Velocity;
        public HandSample(bool tracked, Vector3 position, Vector3 previous, float deltaSeconds, bool pressed = false)
            : this(tracked, position, previous, deltaSeconds,
                deltaSeconds > 0 ? (position - previous) / deltaSeconds : Vector3.zero, pressed) { }
        public HandSample(bool tracked, Vector3 position, Vector3 previous, float deltaSeconds, Vector3 velocity, bool pressed = false)
        { Tracked = tracked; Position = position; Previous = previous; DeltaSeconds = deltaSeconds; Velocity = velocity; Pressed = pressed; }
    }

    public sealed class HandVelocityAverage
    {
        public const double WindowSeconds = .04;
        internal const double MaximumSampleGapSeconds = .1;

        struct Sample
        {
            public readonly double Seconds;
            public readonly Vector3 Position;
            public Sample(double seconds, Vector3 position) { Seconds = seconds; Position = position; }
        }

        readonly Sample[] samples = new Sample[TimedHandBuffer.Capacity];
        int first, count;

        public Vector3 Add(double seconds, Vector3 position, bool continuous)
        {
            if (count != 0)
            {
                double dt = seconds - samples[(first + count - 1) % samples.Length].Seconds;
                if (!continuous || dt <= 0 || dt >= MaximumSampleGapSeconds) Reset();
            }
            double cutoff = seconds - WindowSeconds;
            while (count > 1 && (count == samples.Length || samples[(first + 1) % samples.Length].Seconds <= cutoff))
            {
                first = (first + 1) % samples.Length;
                count--;
            }
            samples[(first + count++) % samples.Length] = new Sample(seconds, position);
            if (count == 1) return Vector3.zero;

            // Integrated piecewise-linear velocity is displacement between
            // the window boundaries. Only the oldest interval may be partial.
            var a = samples[first];
            if (a.Seconds >= cutoff) return (position - a.Position) / (float)(seconds - a.Seconds);
            var b = samples[(first + 1) % samples.Length];
            if (b.Seconds == seconds) return (position - a.Position) / (float)(seconds - a.Seconds);
            float fraction = (float)((b.Seconds - cutoff) / (b.Seconds - a.Seconds));
            return ((position - b.Position) + (b.Position - a.Position) * fraction) / (float)WindowSeconds;
        }

        public void Reset() => first = count = 0;
    }

    // Pure gameplay state: the same judge is used by real devices, XRI simulation, and tests.
    public sealed class RhythmJudge
    {
        public const double HitWindow = .100, PerfectWindow = .065;
        public const double HoldGraceSeconds = .3;
        public const float HitRadius = .14f;
        public const float DefaultHoldJudgementRadius = .18f, MinHoldJudgementRadius = .05f, MaxHoldJudgementRadius = .5f;
        public const float DefaultTapPredictionSeconds = .25f, MinimumTapPredictionSpeed = .25f;
        public const float DefaultFlickHitRadius = .30f, MinFlickHitRadius = .05f, MaxFlickHitRadius = .5f;
        public const float DefaultFlickDirectionToleranceDegrees = 60f;
        public const float MinFlickDirectionToleranceDegrees = 15f, MaxFlickDirectionToleranceDegrees = 90f;
        const double TimingEpsilon = 1e-9;

        struct HoldContact
        {
            public double LastSampleSeconds, Frontier, CoveredUntil;
            public bool RightHand;
        }

        struct HeadCandidate
        {
            public double Seconds, Error;
            public bool RightHand;
            public HoldContact Contact;
            public (Judgement Result, double Seconds)? HoldEnd;
        }

        public readonly Beatmap Map;
        public readonly float Reach;
        public readonly float Stride;
        public readonly float TapPredictionSeconds;
        // Radius for Flick-headed Holds and their hidden path samples only.
        public readonly float FlickHitRadius;
        public readonly float FlickDirectionToleranceDegrees;
        public readonly float HoldJudgementRadius;
        public NoteState[] States { get; }
        public int Score { get; private set; }
        public int MaxScore { get; }
        public ChartScore Result => new ChartScore(Score, MaxScore);
        // Pending notes (including a hold in progress) still have full potential.
        // A failed hold head and a broken path both count once in HoldMiss.
        public ChartScore LiveResult => new ChartScore(MaxScore
            - (TapMiss + FlickMiss) * ChartScore.HitPoints
            - Good * (ChartScore.HitPoints - ChartScore.GoodPoints)
            - HoldMiss * ChartScore.HoldPoints, MaxScore);
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public int Perfect { get; private set; }
        public int Good { get; private set; }
        public int Misses { get; private set; }
        public int TapPerfect { get; private set; }
        public int TapGood { get; private set; }
        public int TapMiss { get; private set; }
        public int FlickPerfect { get; private set; }
        public int FlickGood { get; private set; }
        public int FlickMiss { get; private set; }
        public int HoldPerfect { get; private set; }
        public int HoldGood { get; private set; }
        public int HoldMiss { get; private set; }
        public int HoldsCompleted { get; private set; }
        public int HoldsBroken { get; private set; }
        // Only stationary Holds sustain on contact. A moving ribbon needs a physical strike.
        internal readonly List<int> MovingHolds = new List<int>(2);
        public bool LeftOnHold { get; private set; }
        public bool RightOnHold { get; private set; }
        public event Action<int, Judgement> Judged;
        public double JudgementSeconds { get; private set; }
        public double AutoplayEventSeconds { get; private set; }
        List<(double seconds, int index, bool tail)> autoplayEvents;
        int nextAutoplayEvent;
        readonly List<HoldFlicks> autoplayHolds = new List<HoldFlicks>(2);
        readonly HeadCandidate?[] candidates;
        readonly HoldContact[] contacts;
        readonly HoldPath[] paths;
        readonly double[] times;
        readonly Vector3[] targets;
        int first, end;
        bool timed, batch;
        double through;
        internal readonly double HoldLeadSeconds;
        HandSample previousLeft, previousRight;
        internal HoldPath Path(int index) => paths[index];
        internal double HeadTime(int index) => times[index];
        internal Vector3 Target(int index) => targets[index];
        int prepared;
        internal bool Ready => prepared == paths.Length;
        internal double HoldFrontier(int index) => paths[index].Flicks?.RibbonStart ?? candidates[index]?.Contact.Frontier ??
            (States[index] == NoteState.Holding ? contacts[index].Frontier : paths[index].Start);
        public bool LastContactWasRight(int index) => contacts[index].RightHand;
        double previousTime = double.NegativeInfinity;

        public RhythmJudge(Beatmap map, float reach, float? stride = null, float? tapPredictionSeconds = null,
            float? flickHitRadius = null, float? flickDirectionToleranceDegrees = null, float? holdJudgementRadius = null,
            double? approachSeconds = null)
            : this(map, reach, stride, false, tapPredictionSeconds, flickHitRadius,
                flickDirectionToleranceDegrees, holdJudgementRadius, approachSeconds) { }

        internal RhythmJudge(Beatmap map, float reach, float? stride, bool incremental,
            float? tapPredictionSeconds = null, float? flickHitRadius = null, float? flickDirectionToleranceDegrees = null,
            float? holdJudgementRadius = null, double? approachSeconds = null)
        {
            Map = map; Reach = reach; Stride = stride ?? reach;
            MaxScore = ChartScore.MaximumFor(map);
            TapPredictionSeconds = Mathf.Max(0, tapPredictionSeconds ?? DefaultTapPredictionSeconds);
            FlickHitRadius = Mathf.Clamp(flickHitRadius ?? DefaultFlickHitRadius, MinFlickHitRadius, MaxFlickHitRadius);
            FlickDirectionToleranceDegrees = Mathf.Clamp(flickDirectionToleranceDegrees ?? DefaultFlickDirectionToleranceDegrees,
                MinFlickDirectionToleranceDegrees, MaxFlickDirectionToleranceDegrees);
            HoldJudgementRadius = Mathf.Clamp(holdJudgementRadius ?? DefaultHoldJudgementRadius,
                MinHoldJudgementRadius, MaxHoldJudgementRadius);
            States = new NoteState[map.Notes.Length];
            candidates = new HeadCandidate?[States.Length];
            contacts = new HoldContact[States.Length];
            paths = new HoldPath[States.Length];
            times = new double[States.Length];
            targets = new Vector3[States.Length];
            HoldLeadSeconds = approachSeconds ?? map.ApproachSeconds;
            if (!incremental) Prepare(paths.Length);
        }

        // Called only before the song clock and input stream start.
        internal void Prepare(int count)
        {
            int limit = Math.Min(paths.Length, prepared + count);
            for (; prepared < limit; prepared++)
            {
                var note = Map.Notes[prepared];
                times[prepared] = Map.BeatToSeconds(note.Beat);
                targets[prepared] = Map.WorldPosition(note, note.Beat, Reach, Stride);
                if (note.Hold.Length > 1) paths[prepared] = new HoldPath(Map, note, Reach, Stride, FlickHitRadius);
            }
        }

        // Only the timestamped stream can vouch for both endpoints. Public Step
        // remains the single-frame API for preview, tools and legacy callers.
        internal void StepTimed(double seconds, HandSample left, HandSample right, double settled, bool sameBatch)
        {
            previousLeft = Previous(left);
            previousRight = Previous(right);
            StepCore(seconds, left, right, settled, true, sameBatch);
        }

        static HandSample Previous(HandSample hand) =>
            new HandSample(hand.Tracked && hand.DeltaSeconds > 0, hand.Previous, hand.Previous, 0);

        internal void StepMovingStage(double seconds, HandSample left, HandSample right)
        {
            previousLeft = Previous(left);
            previousRight = Previous(right);
            Step(seconds, left, right);
        }

        public void Step(double seconds, HandSample left, HandSample right) =>
            StepCore(seconds, left, right, seconds, false, false);

        void StepCore(double seconds, HandSample left, HandSample right, double settled, bool verified, bool sameBatch)
        {
            if (seconds < previousTime) return;
            previousTime = seconds;
            timed = verified;
            through = settled;
            batch = sameBatch;
            MovingHolds.Clear();
            LeftOnHold = RightOnHold = false;
            // Both chart importers sort heads stably. Never retire an active
            // hold or an unfinished visual tail just because its head is old.
            while (end < times.Length && times[end] <= seconds + HitWindow + TimingEpsilon) end++;
            while (first < end && (States[first] == NoteState.Miss || States[first] == NoteState.Hit &&
                (paths[first]?.Flicks == null || paths[first].Flicks.Cleared || seconds > paths[first].End + HoldGraceSeconds)))
                first++;
            // Complete existing holds before judging a new head at their end beat.
            for (int i = first; i < end; i++)
            {
                var note = Map.Notes[i];
                if (States[i] == NoteState.Holding)
                {
                    var result = FollowHold(i, seconds, left, right, ref contacts[i], out bool leftContact, out bool rightContact);
                    if (result.HasValue) EndHold(i, result.Value, timed ? Math.Min(seconds, paths[i].End + HoldGraceSeconds) : seconds);
                    else
                    {
                        LeftOnHold |= leftContact;
                        RightOnHold |= rightContact;
                    }
                }
                else if (States[i] == NoteState.Hit && paths[i]?.Flicks is HoldFlicks tail && !tail.Cleared &&
                    seconds <= paths[i].End + HoldGraceSeconds)
                {
                    // The last group can score before the hand reaches its end.
                    // Finish drawing that stroke without scoring or vibrating twice.
                    double previous = contacts[i].LastSampleSeconds;
                    tail.Touch(previousLeft, left, previousRight, right, previous, seconds, HoldLeadSeconds, timed, batch);
                    contacts[i].LastSampleSeconds = seconds;
                }
                else if (note.Hold.Length > 1 && candidates[i] is HeadCandidate candidate && !candidate.HoldEnd.HasValue)
                {
                    var result = FollowHold(i, seconds, left, right, ref candidate.Contact, out _, out _);
                    if (result.HasValue) candidate.HoldEnd = (result.Value, timed ? Math.Min(seconds, paths[i].End + HoldGraceSeconds) : seconds);
                    candidates[i] = candidate;
                }
            }
            SelectHeads(seconds, left, right);

            for (int index = first; index < end; index++)
            {
                if (States[index] == NoteState.Holding && paths[index].Flicks != null) MovingHolds.Add(index);
                if (States[index] != NoteState.Pending) continue;
                double offset = through - times[index];
                if (candidates[index] is HeadCandidate candidate)
                {
                    if (offset + TimingEpsilon < candidate.Error) continue;
                    candidates[index] = null;
                    bool perfect = IsFlick(Map.Notes[index]) || candidate.Error <= PerfectWindow + TimingEpsilon;
                    HitHead(index, perfect, candidate.Seconds, candidate.RightHand);
                    if (States[index] == NoteState.Holding)
                    {
                        contacts[index] = candidate.Contact;
                        if (candidate.HoldEnd is { } tail) EndHold(index, tail.Result, tail.Seconds);
                    }
                }
                else if (offset > HitWindow + TimingEpsilon)
                {
                    States[index] = NoteState.Miss; Combo = 0; Misses++; Publish(index, Judgement.Miss, seconds);
                }
            }
            previousLeft = left;
            previousRight = right;
        }

        void RememberHit(int index, double error, double seconds, bool rightHand, HandSample hand)
        {
            if (paths[index]?.Flicks is HoldFlicks chain)
            {
                // The first contact spends the head. A closer timing sample
                // cannot win it back or trigger a second head impulse.
                contacts[index].LastSampleSeconds = previousTime;
                HitHead(index, false, seconds, rightHand);
                chain.Start(hand, previousTime, HoldLeadSeconds, rightHand, timed ? seconds : (double?)null);
                if (chain.Complete) EndHold(index, Judgement.HoldComplete, seconds);
                return;
            }
            candidates[index] = new HeadCandidate
            {
                Seconds = seconds, Error = error, RightHand = rightHand,
                Contact = candidates[index]?.Contact ?? BeginContact(index, seconds, rightHand),
                HoldEnd = candidates[index]?.HoldEnd
            };
        }

        // Two choices per hand suffice: if both prefer the same head, only
        // the hand giving it up needs a fallback. Keep ties in chart order.
        struct HandChoices
        {
            public (int Index, double Error, float Distance, double Time)? Best, Other;

            public void Offer(int index, double error, float distance, double time)
            {
                bool BetterThan((int Index, double Error, float Distance, double Time)? other) =>
                    !other.HasValue || error < other.Value.Error ||
                    (error == other.Value.Error && distance < other.Value.Distance);

                if (BetterThan(Best))
                {
                    Other = Best;
                    Best = (index, error, distance, time);
                }
                else if (BetterThan(Other))
                    Other = (index, error, distance, time);
            }
        }

        void SelectHeads(double seconds, HandSample left, HandSample right)
        {
            if (!left.Tracked && !right.Tracked) return;
            HandChoices leftTaps = default, rightTaps = default, leftHolds = default, rightHolds = default;
            for (int i = first; i < end; i++)
            {
                if (States[i] != NoteState.Pending) continue;
                var note = Map.Notes[i];
                if (seconds - times[i] > HitWindow + (timed ? Math.Max(left.DeltaSeconds, right.DeltaSeconds) : 0) + TimingEpsilon)
                    continue;
                bool l = Match(i, left, seconds, out double lt, out double le, out float ld);
                bool r = Match(i, right, seconds, out double rt, out double re, out float rd);
                if (paths[i] != null)
                {
                    if (l) leftHolds.Offer(i, le, ld, lt);
                    if (r) rightHolds.Offer(i, re, rd, rt);
                }
                else if (!note.Swing.HasValue)
                {
                    if (l) leftTaps.Offer(i, le, ld, lt);
                    if (r) rightTaps.Offer(i, re, rd, rt);
                }
                else if (l || r)
                {
                    // Standalone Flicks are independent of Taps and Holds.
                    if (r && (!l || re < le || re == le && rd < ld)) RememberHit(i, re, rt, true, right);
                    else RememberHit(i, le, lt, false, left);
                }
            }
            AssignHands(left, right, leftTaps, rightTaps);
            AssignHands(left, right, leftHolds, rightHolds);
        }

        void AssignHands(HandSample left, HandSample right, in HandChoices leftChoices, in HandChoices rightChoices)
        {
            var leftHit = leftChoices.Best;
            var rightHit = rightChoices.Best;
            if (leftHit.HasValue && rightHit.HasValue && leftHit.Value.Index == rightHit.Value.Index)
            {
                var otherLeft = leftChoices.Other;
                var otherRight = rightChoices.Other;
                double leftError = otherLeft?.Error ?? double.PositiveInfinity;
                double rightError = otherRight?.Error ?? double.PositiveInfinity;
                bool giveSharedToRight = leftError != rightError ? leftError < rightError :
                    rightHit.Value.Distance + (otherLeft?.Distance ?? 0) < leftHit.Value.Distance + (otherRight?.Distance ?? 0);
                if (giveSharedToRight) leftHit = otherLeft; else rightHit = otherRight;
            }
            if (leftHit.HasValue) RememberHit(leftHit.Value.Index, leftHit.Value.Error, leftHit.Value.Time, false, left);
            if (rightHit.HasValue) RememberHit(rightHit.Value.Index, rightHit.Value.Error, rightHit.Value.Time, true, right);
        }

        bool Match(int i, HandSample hand, double seconds, out double time, out double error, out float distance)
        {
            time = seconds;
            error = Math.Abs(seconds - times[i]);
            distance = float.PositiveInfinity;
            if (!hand.Tracked) return false;
            var note = Map.Notes[i];
            Vector3 target = targets[i];
            bool tap = !note.Swing.HasValue;
            if (hand.Velocity.magnitude < (tap ? MinimumTapPredictionSpeed : .3f)) return false;
            if (!tap && Vector3.Dot(hand.Velocity.normalized, Map.WorldSwingDirection(note)) <
                Mathf.Cos(FlickDirectionToleranceDegrees * Mathf.Deg2Rad)) return false;

            // Prediction is the original Tap rule at the measured endpoint only.
            // Never extrapolate a sample into a future (or expired) window.
            bool matched = tap && error <= HitWindow + TimingEpsilon && TryTap(hand, target, TapPredictionSeconds, out distance);
            if (!timed)
            {
                if (error > HitWindow + TimingEpsilon) return false;
                if (!tap)
                {
                    distance = DistanceToSegment(target, hand.Previous, hand.Position);
                    matched = IsFlick(note)
                        ? FlickInterval(Map.HeadRotation(note), hand.Previous - target, hand.Position - target, out _, out _)
                        : distance <= FlickHitRadius;
                }
            }
            else if (hand.DeltaSeconds > 0 && hand.DeltaSeconds < HandVelocityAverage.MaximumSampleGapSeconds)
            {
                Vector3 a = hand.Previous - target, b = hand.Position - target, delta = b - a;
                float length = delta.sqrMagnitude;
                if (length > 1e-12f)
                {
                    float enter, exit;
                    bool crosses = IsFlick(note)
                        ? FlickInterval(Map.HeadRotation(note), a, b, out enter, out exit)
                        : SphereInterval(a, delta, length, tap ? HitRadius : FlickHitRadius, out enter, out exit);
                    if (crosses)
                    {
                        // Intersect the measured spatial interval with the *original*
                        // time window. Do not replay a departing Tap from the prior sample.
                        double start = seconds - hand.DeltaSeconds;
                        double from = Math.Max(start + enter * hand.DeltaSeconds, times[i] - HitWindow);
                        double to = Math.Min(start + exit * hand.DeltaSeconds, times[i] + HitWindow);
                        float closest = -Vector3.Dot(a, delta) / length;
                        if (from <= to + TimingEpsilon && (!tap || closest > 0))
                        {
                            double contact = Math.Max(from, Math.Min(to, start + closest * hand.DeltaSeconds));
                            double offset = Math.Abs(contact - times[i]);
                            if (!matched || offset < error)
                            {
                                time = contact;
                                error = offset;
                                distance = (a + delta * (float)((contact - start) / hand.DeltaSeconds)).magnitude;
                                matched = true;
                            }
                        }
                    }
                }
            }
            return matched && (!(candidates[i] is HeadCandidate prior) || error < prior.Error - TimingEpsilon);
        }

        static bool SphereInterval(Vector3 a, Vector3 delta, float length, float radius, out float enter, out float exit)
        {
            float middle = -Vector3.Dot(a, delta) / length;
            float margin = radius * radius - (a + delta * middle).sqrMagnitude;
            float span = Mathf.Sqrt(Mathf.Max(0, margin / length));
            enter = Mathf.Max(0, middle - span);
            exit = Mathf.Min(1, middle + span);
            return margin >= 0 && enter <= exit;
        }

        static bool FlickInterval(Quaternion rotation, Vector3 from, Vector3 to, out float begin, out float finish)
        {
            // Right-handed chart axes in the Unity glyph: X = up (tip),
            // Y = forward (away from the player), Z = left (across the arrow).
            var inverse = Quaternion.Inverse(rotation);
            Vector3 a = inverse * from;
            Vector3 b = inverse * to;
            float enter = 0, exit = 1;
            bool hit = Clip(a.y, b.y, .25f) && Clip(a.z, b.z, .40f) && Clip(-a.x, -b.x, .25f);
            begin = enter;
            finish = exit;
            return hit;

            // All three slabs must contain the hand at the same point of the swept segment.
            bool Clip(float start, float end, float halfExtent)
            {
                halfExtent += 1e-6f; // Include the faces after float rotation and translation.
                if (start == end) return Mathf.Abs(start) <= halfExtent;
                float t0 = (-halfExtent - start) / (end - start);
                float t1 = ( halfExtent - start) / (end - start);
                enter = Mathf.Max(enter, Mathf.Min(t0, t1));
                exit = Mathf.Min(exit, Mathf.Max(t0, t1));
                return enter <= exit;
            }
        }

        HoldContact BeginContact(int index, double seconds, bool rightHand)
        {
            return new HoldContact
            {
                LastSampleSeconds = previousTime,
                CoveredUntil = previousTime,
                Frontier = paths[index]?.Start ?? seconds,
                RightHand = rightHand
            };
        }

        Judgement? FollowHold(int index, double seconds, HandSample left, HandSample right,
            ref HoldContact contact, out bool leftContact, out bool rightContact)
        {
            leftContact = rightContact = false;
            var path = paths[index];
            double deadline = path.End + HoldGraceSeconds;
            if (seconds > deadline + TimingEpsilon)
            {
                if (!timed) return Judgement.HoldBreak;
                left = Until(left, seconds, deadline);
                right = Until(right, seconds, deadline);
                seconds = deadline;
            }
            double previous = contact.LastSampleSeconds;
            contact.LastSampleSeconds = seconds;
            bool continuous = seconds - previous < .1;
            if (path.Flicks is HoldFlicks chain)
            {
                contact.RightHand = chain.Touch(previousLeft, left, previousRight, right, previous, seconds, HoldLeadSeconds, timed, batch)
                    ?? contact.RightHand;
                if (chain.Complete) return Judgement.HoldComplete;
            }
            else
            {
                // A point with duration has no arc length to subdivide.
                leftContact = path.NearStart(left, HoldJudgementRadius);
                rightContact = path.NearStart(right, HoldJudgementRadius);
                if (leftContact != rightContact) contact.RightHand = rightContact;
                bool heldLeft = leftContact && left.DeltaSeconds > 0 && path.NearStart(previousLeft, HoldJudgementRadius);
                bool heldRight = rightContact && right.DeltaSeconds > 0 && path.NearStart(previousRight, HoldJudgementRadius);
                if ((heldLeft || heldRight) && (timed || continuous))
                {
                    // Only credit the union of observed intervals, even with
                    // alternating or overlapping reports from the two hands.
                    double start = timed ? Math.Max(contact.CoveredUntil, seconds -
                        Math.Max(heldLeft ? left.DeltaSeconds : 0, heldRight ? right.DeltaSeconds : 0)) : previous;
                    contact.Frontier += Math.Max(0, seconds - Math.Max(start, path.Start));
                    contact.CoveredUntil = seconds;
                }
                if (contact.Frontier + TimingEpsilon >= path.End) return Judgement.HoldComplete;
            }
            return through + TimingEpsilon >= deadline ? Judgement.HoldBreak : (Judgement?)null;
        }

        static HandSample Until(HandSample hand, double seconds, double deadline)
        {
            double dt = hand.DeltaSeconds - (seconds - deadline);
            if (!hand.Tracked || dt <= 0) return default;
            var endpoint = Vector3.Lerp(hand.Previous, hand.Position, (float)(dt / hand.DeltaSeconds));
            return new HandSample(true, endpoint, hand.Previous, (float)dt, hand.Velocity);
        }

        void HitHead(int index, bool perfect, double seconds, bool rightHand)
        {
            Combo++; MaxCombo = Math.Max(MaxCombo, Combo);
            contacts[index].RightHand = rightHand;
            if (paths[index] != null)
            {
                States[index] = NoteState.Holding;
                Publish(index, Judgement.HoldStart, seconds);
                return;
            }
            States[index] = NoteState.Hit;
            if (perfect) Perfect++; else Good++;
            Score += perfect ? ChartScore.HitPoints : ChartScore.GoodPoints;
            Publish(index, perfect ? Judgement.Perfect : Judgement.Good, seconds);
        }

        void EndHold(int index, Judgement result, double seconds)
        {
            if (result == Judgement.HoldComplete)
            {
                States[index] = NoteState.Hit; HoldsCompleted++;
                Perfect++; HoldPerfect++; Score += ChartScore.HoldPoints;
            }
            else
            {
                States[index] = NoteState.Miss; Combo = 0; HoldsBroken++;
                Misses++; HoldMiss++;
            }
            Publish(index, result, seconds);
        }

        void Publish(int index, Judgement result, double seconds)
        {
            if (result == Judgement.Perfect || result == Judgement.Good || result == Judgement.Miss)
                CountHeadJudgement(Map.Notes[index], result);
            JudgementSeconds = seconds;
            Judged?.Invoke(index, result);
        }

        static bool IsFlick(Beatmap.Note note) => note.Hold.Length <= 1 && note.Swing.HasValue;

        void CountHeadJudgement(Beatmap.Note note, Judgement result)
        {
            if (note.Hold.Length > 1)
            {
                // Successful starts have their own event and are scored at completion.
                HoldMiss++;
            }
            else if (IsFlick(note))
            {
                if (result == Judgement.Perfect) FlickPerfect++;
                else if (result == Judgement.Good) FlickGood++;
                else FlickMiss++;
            }
            else
            {
                if (result == Judgement.Perfect) TapPerfect++;
                else if (result == Judgement.Good) TapGood++;
                else TapMiss++;
            }
        }

        public void StepAutoplay(double seconds)
        {
            MovingHolds.Clear();
            LeftOnHold = RightOnHold = false;
            if (autoplayEvents == null)
            {
                autoplayEvents = new List<(double seconds, int index, bool tail)>(States.Length);
                for (int index = 0; index < States.Length; index++)
                {
                    var note = Map.Notes[index];
                    autoplayEvents.Add((Map.BeatToSeconds(note.Beat),index,false));
                    if (note.Hold.Length > 1) autoplayEvents.Add((Map.BeatToSeconds(note.EndBeat),index,true));
                }
                autoplayEvents.Sort((left,right) => left.seconds != right.seconds ? left.seconds.CompareTo(right.seconds) :
                    left.tail != right.tail ? right.tail.CompareTo(left.tail) : left.index.CompareTo(right.index));
            }
            while (nextAutoplayEvent < autoplayEvents.Count && autoplayEvents[nextAutoplayEvent].seconds <= seconds)
            {
                var entry = autoplayEvents[nextAutoplayEvent++];
                AutoplayEventSeconds = entry.seconds;
                if (entry.tail)
                {
                    if (paths[entry.index].Flicks is HoldFlicks active)
                    {
                        active.PlayUntil(entry.seconds);
                        autoplayHolds.Remove(active);
                    }
                    EndHold(entry.index, Judgement.HoldComplete, entry.seconds);
                }
                else
                {
                    HitHead(entry.index, true, entry.seconds, Map.Notes[entry.index].RightHand);
                    if (paths[entry.index]?.Flicks is HoldFlicks chain) autoplayHolds.Add(chain);
                }
            }
            foreach (var chain in autoplayHolds) chain.PlayUntil(seconds);
        }

        internal static bool TryTap(HandSample hand, Vector3 target, float prediction, out float distance)
        {
            distance = float.PositiveInfinity;
            if (!hand.Tracked || hand.Velocity.magnitude < MinimumTapPredictionSpeed) return false;
            distance = DistanceToSegment(target, hand.Position, hand.Position + hand.Velocity * prediction);
            return distance <= HitRadius;
        }

        public static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float u = d.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude) : 0;
            return Vector3.Distance(p, a + u * d);
        }
    }
}
