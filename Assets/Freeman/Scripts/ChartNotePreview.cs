using UnityEngine;
#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Freeman
{
    // The Animation window samples this clock like any other curve. Both previews
    // share the chart geometry and never invoke gameplay or judgement.
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class ChartNotePreview : MonoBehaviour
    {
        [SerializeField] float songSeconds;
#if UNITY_EDITOR
        [SerializeField] TextAsset song, chart;
        [SerializeField] float stride;
        const float Reach = .70f, Radius = RhythmNoteVisuals.TargetRadius;
        Beatmap map;
        Matrix4x4 chartToLocal;
        static readonly Vector3[] Circle = ClosedOutline(false), Arrow = ClosedOutline(true);
        readonly Vector3[] ribbon = new Vector3[65];

        public void Configure(TextAsset metadata, TextAsset notes, float step)
        {
            song = metadata;
            chart = notes;
            stride = step;
            map = null;
        }

        void OnEnable() => SceneView.duringSceneGui += Draw;
        void OnDisable() => SceneView.duringSceneGui -= Draw;
        void OnValidate() => map = null;
        void OnDidApplyAnimationProperties()
        {
            if (!Application.isPlaying) SceneView.RepaintAll();
        }

        static Vector3[] ClosedOutline(bool flick)
        {
            var points = RhythmNoteVisuals.Outline(flick);
            Array.Resize(ref points, points.Length + 1);
            points[points.Length - 1] = points[0];
            return points;
        }

        internal double Seconds => songSeconds;

        internal void Sample(Action<Beatmap.Note, double, double> visit)
        {
            if (!song || !chart || !isActiveAndEnabled) return;
            if (map == null)
            {
                map = Beatmap.Parse(song.text, chart.text);
                var origin = map.TrailAt(0);
                chartToLocal = Matrix4x4.TRS(origin.Position(stride),
                    Quaternion.Euler(0, (float)origin.Heading, 0), Vector3.one).inverse;
            }

            foreach (var note in map.Notes)
            {
                double until = map.BeatToSeconds(note.Beat) - songSeconds;
                if (until > map.ApproachSeconds) break;
                double remaining = map.BeatToSeconds(note.EndBeat) - songSeconds;
                if (remaining >= -.00001) visit(note, until, remaining);
            }
        }

        void Draw(SceneView view)
        {
            if (Application.isPlaying || Event.current.type != EventType.Repaint ||
                !StageUtility.GetStageHandle(gameObject).Equals(StageUtility.GetCurrentStageHandle())) return;
            Sample(DrawNote);
        }

        ChartPlayPreview playPreview;

        internal void DrawInPlayMode(ChartPlayPreview preview)
        {
            playPreview = preview;
            try { Sample(DrawNote); }
            finally { playPreview = null; }
        }

        void Stroke(Matrix4x4 pose, Color color, float pixels, float metres, Vector3[] points, int count)
        {
            if (playPreview)
                playPreview.Stroke(pose, color, metres, points, count);
            else
                using (new Handles.DrawingScope(color, pose))
                    Handles.DrawAAPolyLine(pixels, count, points);
        }

        void DrawNote(Beatmap.Note note, double until, double remaining)
        {
            var space = transform.localToWorldMatrix * chartToLocal;
            bool flick = note.Swing.HasValue;
            float radius = IceNoteSkin.DisplayRadius(Radius, flick);
            var frame = RhythmNoteVisuals.Evaluate(Math.Max(0, until), map.ApproachSeconds, songSeconds, default, flick);
            if (until >= -.00001)
            {
                var center = map.WorldPosition(note, note.Beat, Reach, stride);
                var rotation = RhythmNoteVisuals.Rotation(map, note, note.Beat, Reach);
                var points = flick ? Arrow : Circle;
                var color = flick ? IceNoteSkin.Pink : IceNoteSkin.Blue;
                color.a = frame.Alpha;
                var pose = space * Matrix4x4.TRS(center, rotation, Vector3.one);
                Stroke(pose * Matrix4x4.Scale(Vector3.one * (radius / .1f)), color, 5f,
                    RhythmNoteVisuals.TargetWidth, points, points.Length);
                float rail = IceNoteSkin.RailRadius(Radius, flick, frame.ApproachScale);
                Stroke(pose * Matrix4x4.Scale(Vector3.one * (rail / .1f)), color, 2f,
                    RhythmNoteVisuals.ApproachWidth, points, points.Length);
            }

            if (note.Hold.Length < 2 || remaining <= 0) return;
            double from = Math.Max(songSeconds, map.BeatToSeconds(note.Beat));
            double to = Math.Min(map.BeatToSeconds(note.EndBeat), songSeconds + map.ApproachSeconds);
            int steps = Mathf.Clamp((int)Math.Ceiling((to - from) * 60), 1, ribbon.Length - 1);
            for (int i = 0; i <= steps; i++)
            {
                double beat = map.SecondsToBeat(from + (to - from) * i / steps);
                ribbon[i] = map.WorldPosition(note, beat, Reach, stride);
            }
            Stroke(space, new Color(.78f, .92f, 1, frame.Alpha * .8f), 6f,
                RhythmNoteVisuals.HoldRibbonWidth, ribbon, steps + 1);
            if (until > 0) return;
            float alpha = RhythmNoteVisuals.HoldOpacity(remaining, map.ApproachSeconds);
            var camera = playPreview ? Camera.main : SceneView.currentDrawingSceneView.camera;
            var cursor = Matrix4x4.TRS(space.MultiplyPoint3x4(ribbon[0]), camera ? camera.transform.rotation : Quaternion.identity,
                Vector3.one * (radius / .1f));
            Stroke(cursor, new Color(1, 1, 1, alpha), 3f, .012f, Circle, Circle.Length);
        }
#endif
    }
}
