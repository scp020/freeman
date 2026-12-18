using UnityEngine;

namespace Freeman
{
    // Animation events are delivered to the Animator's GameObject, not its children.
    [DisallowMultipleComponent]
    public sealed class PetalEvents : MonoBehaviour
    {
        readonly System.Collections.Generic.List<PetalPrewarm> preview = new();
        AnimationEvent[] cues;
        PetalPrewarm[] targets;
        int[] lastCue;

        static bool Matches(PetalPrewarm emitter, string group) =>
            string.IsNullOrEmpty(group) || emitter.group == group;

        public void LoadPrewarm(string group)
        {
            // Manual PlayableGraph evaluation may also dispatch a native event on the same frame.
            if (!isActiveAndEnabled || cues != null) return;
            GetComponentsInChildren(true, preview);
            foreach (var emitter in preview)
                if (Matches(emitter, group)) emitter.LoadPrewarm();
        }

        internal void Bind(AnimationClip clip)
        {
            cues = System.Array.FindAll(clip.events, e => e.functionName == nameof(LoadPrewarm));
            if (cues.Length == 0) return;
            targets = GetComponentsInChildren<PetalPrewarm>(true);
            lastCue = new int[targets.Length];
            System.Array.Fill(lastCue, -1);
        }

        internal void Sample(float seconds)
        {
            if (targets == null || !isActiveAndEnabled) return;
            for (int i = 0; i < targets.Length; i++)
            {
                var emitter = targets[i];
                if (!emitter) continue;
                int key = cues.Length - 1;
                while (key >= 0 && (cues[key].time > seconds || !Matches(emitter, cues[key].stringParameter)))
                    key--;
                if (lastCue[i] == key) continue;
                lastCue[i] = key;
                if (key < 0) emitter.ClearPrewarm();
                else emitter.LoadPrewarm();
            }
        }

        internal void ResetCues()
        {
            if (lastCue == null) return;
            for (int i = 0; i < targets.Length; i++)
            {
                if (lastCue[i] >= 0 && targets[i]) targets[i].ClearPrewarm();
                lastCue[i] = -1;
            }
        }
    }
}
