using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Freeman.Editor
{
    // Follow the Animation window without changing the clip, scene or gameplay clock.
    [InitializeOnLoad]
    static class GekkouMusicPreview
    {
        const string Folder = "Assets/Freeman/Resources/FreemanSongs/Gekkou/";
        const string MenuPath = "Freeman/Gekkou Animation Music";
        const string Preference = "Freeman.Gekkou.AnimationMusic";
        static bool enabled = EditorPrefs.GetBool(Preference, true);
        static AnimationWindow window;
        static AnimationClip timeline;
        static AudioClip music;
        static bool started;
        static double lastSeek;
        static float previousTime;
        static double nextWindowSearch;

        static GekkouMusicPreview()
        {
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode) Stop();
            };
        }

        [MenuItem(MenuPath)]
        static void Toggle()
        {
            enabled = !enabled;
            EditorPrefs.SetBool(Preference, enabled);
            if (!enabled) Stop();
        }

        [MenuItem(MenuPath, true)]
        static bool Validate()
        {
            Menu.SetChecked(MenuPath, enabled);
            return true;
        }

        static void Update()
        {
            if (!enabled || EditorApplication.isPlayingOrWillChangePlaymode || !AnimationMode.InAnimationMode())
            {
                Stop();
                return;
            }

            if (EditorWindow.focusedWindow is AnimationWindow focused) window = focused;
            double now = EditorApplication.timeSinceStartup;
            if (!window && now >= nextWindowSearch)
            {
                nextWindowSearch = now + .25;
                foreach (var candidate in Resources.FindObjectsOfTypeAll<AnimationWindow>())
                {
                    window = candidate;
                    if (candidate.playing) break;
                }
            }
            if (!window || !window.playing || !window.animationClip)
            {
                Stop();
                return;
            }

            if (!timeline) timeline = AssetDatabase.LoadAssetAtPath<AnimationClip>(Folder + "GekkouTimeline.anim");
            if (window.animationClip != timeline)
            {
                Stop();
                return;
            }

            if (!music) music = AssetDatabase.LoadAssetAtPath<AudioClip>(Folder + "Gekkou.mp3");
            float time = window.time;
            if (!music || time < 0 || time >= music.length)
            {
                Stop();
                return;
            }

            if (Audio.Play == null || Audio.Stop == null || Audio.Position == null || Audio.Seek == null || Audio.Playing == null)
            {
                enabled = false;
                Debug.LogWarning("Gekkou music preview unavailable in this Unity Editor version.");
                return;
            }

            int sample = Mathf.Min(Mathf.RoundToInt(time * music.frequency), music.samples - 1);
            // A loop may wrap after the previous audio preview has already ended.
            if (!started || (now - lastSeek > .1 && !Audio.Playing()))
            {
                Audio.Play(music, sample, false);
                started = true;
                lastSeek = now;
            }
            else if (time < previousTime ||
                     (now - lastSeek > .1 && Mathf.Abs(Audio.Position() - sample) > .06f * music.frequency))
            {
                // Correct jumps and drift, allowing for the editor audio buffer after a seek.
                Audio.Seek(music, sample);
                lastSeek = now;
            }
            previousTime = time;
        }

        static void Stop()
        {
            if (!started) return;
            Audio.Stop();
            started = false;
        }

        // Unity's Inspector preview API is internal. Bind once, outside the per-frame path.
        static class Audio
        {
            static T Bind<T>(string name) where T : Delegate =>
                typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil")?.GetMethod(name,
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.CreateDelegate(typeof(T)) as T;

            internal static readonly Action<AudioClip, int, bool> Play = Bind<Action<AudioClip, int, bool>>("PlayPreviewClip");
            internal static readonly Action Stop = Bind<Action>("StopAllPreviewClips");
            internal static readonly Action<AudioClip, int> Seek = Bind<Action<AudioClip, int>>("SetPreviewClipSamplePosition");
            internal static readonly Func<bool> Playing = Bind<Func<bool>>("IsPreviewClipPlaying");
            internal static readonly Func<int> Position = Bind<Func<int>>("GetPreviewClipSamplePosition");
        }
    }
}
