using UnityEngine;

namespace Freeman
{
    // Place under GekkouPerformance. Animation frames 4212–4276 at 104 fps.
    [DisallowMultipleComponent, RequireComponent(typeof(ParticleSystem))]
    public sealed class GekkouLeftHoldPetals : MonoBehaviour
    {
        const double StartBeat = 123.5, EndBeat = 125.5;
        readonly HandVelocityAverage motion = new HandVelocityAverage();
        ParticleSystem petals;
        RhythmGame game;
        RhythmJudge judge;
        Transform stage;
        int target;
        bool pending;

        void Awake() => petals = GetComponent<ParticleSystem>();

        void OnEnable()
        {
            game = GetComponentInParent<RhythmGame>();
            if (!game) return;
            // The playfield is the ancestor directly below RhythmGame.
            stage = transform;
            while (stage.parent && stage.parent != game.transform) stage = stage.parent;
            Bind(game.Judge);
        }

        void Bind(RhythmJudge next)
        {
            if (judge != null) judge.Judged -= OnJudged;
            pending = false;
            motion.Reset();
            petals.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            judge = next;
            target = -1;
            if (judge == null || judge.Map.PerformancePrefab != "FreemanSongs/Gekkou/GekkouPerformance") return;
            target = System.Array.FindIndex(judge.Map.Notes, n =>
                !n.RightHand && n.Beat == StartBeat && n.EndBeat == EndBeat);
            if (target >= 0) judge.Judged += OnJudged;
        }

        void OnJudged(int index, Judgement result)
        {
            if (index == target && result == Judgement.HoldComplete && !judge.LastContactWasRight(index))
                pending = true;
        }

        void LateUpdate()
        {
            if (!game) return;
            if (game.Judge != judge) Bind(game.Judge);
            if (target < 0) return;
            if (game.State == SessionState.Paused)
            {
                if (petals.isPlaying) petals.Pause(false);
                motion.Reset();
                return;
            }
            if (game.State != SessionState.Playing) return;
            if (petals.isPaused) petals.Play(false);

            if (!pending && judge.States[target] != NoteState.Holding &&
                System.Math.Abs(game.VisualSongSeconds - judge.Map.BeatToSeconds(StartBeat)) > .25) return;

            Vector3 point = default, velocity = default;
            if (!game.AutomaticHits)
            {
                if (!game.LeftTracked || !game.leftController)
                {
                    pending = false;
                    motion.Reset();
                    return;
                }
                // Match RhythmGame.ReadHand's visible scoring point, 8 cm ahead of the grip.
                point = game.leftController.TransformPoint(Vector3.forward * .08f);
                velocity = motion.Add(Time.unscaledTimeAsDouble, point, true);
            }
            if (!pending) return;
            pending = false;

            // A very slow finish and AutoPlay use the last tangent at the player's actual scale.
            if (velocity.sqrMagnitude < .0025f)
            {
                var map = judge.Map;
                var note = map.Notes[target];
                var end = map.WorldPosition(note, EndBeat, judge.Reach, judge.Stride);
                var before = map.WorldPosition(note, EndBeat - .025, judge.Reach, judge.Stride);
                if (game.AutomaticHits) point = stage.TransformPoint(end);
                velocity = stage.TransformVector(end - before);
            }
            if (velocity.sqrMagnitude < 1e-10f) return;
            transform.SetPositionAndRotation(point, Quaternion.FromToRotation(Vector3.forward, velocity.normalized));
            petals.Play(false);
        }

        void OnDisable() => Bind(null);
    }
}
