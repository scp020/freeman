using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Freeman.Editor
{
    public static class GekkouRouteBaker
    {
        const string Folder = "Assets/Freeman/Resources/FreemanSongs/Gekkou/";
        const string Prefab = Folder + "GekkouPerformance.prefab";
        const string PosePath = "RoutePreview/PlayerPose";
        const float Stride = .70f;

        [MenuItem("Freeman/Rebake Gekkou Route Preview")]
        public static void Bake()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Save and exit Prefab Mode and Play Mode before baking.");
            var song = AssetDatabase.LoadAssetAtPath<TextAsset>(Folder + "index.json");
            var chart = AssetDatabase.LoadAssetAtPath<TextAsset>(Folder + "freedom.json");
            var map = Beatmap.Parse(song.text, chart.text);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(Folder + "GekkouTimeline.anim");
            float fps = clip.frameRate;
            int last = Mathf.RoundToInt(clip.length * fps);
            var start = map.TrailAt(0);
            var inverse = Quaternion.Euler(0, -(float)start.Heading, 0);
            var positions = new Vector3[last + 1];
            var headings = new Vector3[last + 1];
            for (int i = 0; i <= last; i++)
            {
                var pose = map.TrailAt(map.SecondsToBeat(i / (double)fps));
                positions[i] = inverse * new Vector3((float)(pose.Y - start.Y), 0, (float)(pose.X - start.X)) * Stride;
                // Keep the continuous yaw, including complete turns.
                headings[i] = Vector3.up * (float)(pose.Heading - start.Heading);
            }
            var travel = Simplify(positions, .00025f);
            var turns = Simplify(headings, .001f);
            var path = new List<Vector3>();
            foreach (int i in travel)
                if (path.Count == 0 || (positions[i] - path[path.Count - 1]).sqrMagnitude > 1e-8f)
                    path.Add(positions[i]);

            using (var scope = new PrefabUtility.EditPrefabContentsScope(Prefab))
            {
                var notes = Child(scope.prefabContentsRoot.transform, "NotePreview");
                if (!notes.TryGetComponent(out ChartNotePreview clock)) clock = notes.gameObject.AddComponent<ChartNotePreview>();
                clock.Configure(song, chart, Stride);
                var preview = Child(scope.prefabContentsRoot.transform, "RoutePreview");
                var player = Child(preview, "PlayerPose");
                player.SetLocalPositionAndRotation(positions[0], Quaternion.Euler(headings[0]));
                Line(preview, "Route", "Left Cyan", .018f, -1.60f, path.ToArray());
                var ring = new Vector3[49];
                for (int i = 0; i < ring.Length; i++)
                    ring[i] = Quaternion.Euler(0, 360f * i / (ring.Length - 1), 0) * Vector3.forward * .14f;
                Line(player, "Position", "Right Coral", .035f, -1.58f, ring);
                Line(player, "Facing", "Right Coral", .045f, -1.57f, new[] {
                    new Vector3(-.11f, 0, .22f), new Vector3(0, 0, .41f), new Vector3(.11f, 0, .22f)
                });
            }

            Undo.RecordObject(clip, "Bake Gekkou route");
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            void Bind(string name, List<int> frames, Vector3[] samples, int axis)
            {
                var keys = new Keyframe[frames.Count];
                for (int k = 0; k < keys.Length; k++)
                    keys[k] = new Keyframe(frames[k] / fps, samples[frames[k]][axis]);
                var curve = new AnimationCurve(keys);
                for (int k = 0; k < keys.Length; k++)
                {
                    AnimationUtility.SetKeyBroken(curve, k, true);
                    AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                }
                bindings.Add(EditorCurveBinding.FloatCurve(PosePath, typeof(Transform), name));
                curves.Add(curve);
            }
            for (int axis = 0; axis < 3; axis++)
            {
                Bind("m_LocalPosition." + "xyz"[axis], travel, positions, axis);
                Bind("localEulerAnglesRaw." + "xyz"[axis], turns, headings, axis);
            }
            // Linear clock with visible keys at each distinct head and hold end.
            var times = new SortedSet<float> { 0, clip.length };
            foreach (var note in map.Notes)
            {
                times.Add((float)map.BeatToSeconds(note.Beat));
                times.Add((float)map.BeatToSeconds(note.EndBeat));
            }
            var clockKeys = new List<Keyframe>();
            foreach (float time in times) clockKeys.Add(new Keyframe(time, time, 1, 1));
            bindings.Add(EditorCurveBinding.FloatCurve("NotePreview", typeof(ChartNotePreview), "songSeconds"));
            curves.Add(new AnimationCurve(clockKeys.ToArray()));
            AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
            AssetDatabase.SaveAssetIfDirty(clip);
            Debug.Log($"Gekkou route: {last + 1} frames, {travel.Count} position keys, {turns.Count} heading keys.");
        }

        // Compare at equal song times so accelerations and stops survive even on a straight line.
        static List<int> Simplify(Vector3[] samples, float tolerance)
        {
            var result = new List<int> { 0 };
            void Split(int a, int b)
            {
                float worst = tolerance * tolerance;
                int split = -1;
                for (int i = a + 1; i < b; i++)
                {
                    var expected = Vector3.Lerp(samples[a], samples[b], (float)(i - a) / (b - a));
                    float error = (samples[i] - expected).sqrMagnitude;
                    if (error > worst) { worst = error; split = i; }
                }
                if (split < 0) { result.Add(b); return; }
                Split(a, split);
                Split(split, b);
            }
            Split(0, samples.Length - 1);
            return result;
        }

        static Transform Child(Transform parent, string name)
        {
            var child = parent.Find(name);
            if (child) return child;
            child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        static void Line(Transform parent, string name, string material, float width, float y, Vector3[] points)
        {
            var child = Child(parent, name);
            child.localPosition = Vector3.up * y;
            if (!child.TryGetComponent(out LineRenderer line)) line = child.gameObject.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>($"Assets/Freeman/Materials/{material}.mat");
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.numCornerVertices = line.numCapVertices = 4;
            line.widthMultiplier = width;
            line.positionCount = points.Length;
            line.SetPositions(points);
        }
    }
}
