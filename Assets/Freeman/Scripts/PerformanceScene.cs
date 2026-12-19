using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Freeman
{
    public interface IPerformanceCamera
    {
        void UseCamera(Camera camera);
    }

    // Keep the environment in its own scene. Parenting it to the game would transfer
    // scene ownership and make UnloadSceneAsync leave the set behind.
    internal sealed class PerformanceScene : IDisposable
    {
        readonly RhythmGame game;
        readonly PerformanceView view = new();
        readonly Transform stage;
        readonly Camera eye;
        readonly string path;
        readonly Vector3 start;
        readonly Quaternion heading;
        readonly float stride;
        IWhitePetals[] petals;
        internal bool Showing => showing;
        internal Camera GameplayCamera => view.GameplayCamera;
        readonly List<ParticleSystem> paused = new();
        readonly List<Behaviour> suspended = new();
        ParticleSystem[] systems;
        Scene scene;
        Transform root;
        ChartPerformance performance;
        UniversalAdditionalCameraData cameraData;
        CameraClearFlags clear;
        bool post, hdr, showing, disposed;
        public bool Loading { get; private set; }

        // An exit followed by a second selection can overlap a non-cancellable load.
        static readonly List<PerformanceScene> pending = new();

        public PerformanceScene(RhythmGame game, Transform stage)
        {
            this.game = game;
            this.stage = stage;
            eye = game.head.GetComponent<Camera>();
            path = game.Map.PerformanceScene;
            stride = game.Stride;
            var origin = game.Map.TrailAt(0);
            start = origin.Position(stride);
            heading = Quaternion.Euler(0, (float)origin.Heading, 0);
            if (!Application.CanStreamedLevelBeLoaded(path))
            {
                Debug.LogWarning($"演出场景未加入构建，继续播放谱面：{path}");
                return;
            }

            Loading = true;
            if (pending.Count == 0) SceneManager.sceneLoaded += OnLoaded;
            pending.Add(this);
            var op = SceneManager.LoadSceneAsync(path, LoadSceneMode.Additive);
            if (op == null) Failed();
            else op.completed += _ => { if (Loading) Failed(); };
        }

        static void OnLoaded(Scene loaded, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Additive) return;
            var request = pending.Find(p => p.path == loaded.path);
            if (request == null) return;
            request.EndLoad();
            request.scene = loaded;
            if (request.disposed || !request.stage)
            {
                foreach (var obj in loaded.GetRootGameObjects()) obj.SetActive(false);
                request.Unload();
                return;
            }
            try { request.Bind(); }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                request.Unload();
            }
        }

        void Failed()
        {
            EndLoad();
            if (!disposed && stage && Application.isPlaying) Debug.LogWarning($"无法载入演出场景，继续播放谱面：{path}");
        }

        void EndLoad()
        {
            Loading = false;
            pending.Remove(this);
            if (pending.Count == 0) SceneManager.sceneLoaded -= OnLoaded;
        }

        void Bind()
        {
            Animator animator = null;
            foreach (var obj in scene.GetRootGameObjects())
            {
                obj.SetActive(false);
                if (obj.TryGetComponent<Animator>(out var candidate)) animator = candidate;
            }
            var clips = animator ? animator.runtimeAnimatorController?.animationClips : null;
            if (clips == null || clips.Length != 1 || !clips[0] || clips[0].isLooping)
                throw new InvalidOperationException($"Expected one non-looping performance in {path}");
            root = animator.transform;
            root.Find("RoutePreview")?.gameObject.SetActive(false);
            root.Find("NotePreview")?.gameObject.SetActive(false);
            if (root.TryGetComponent<ChartPlayPreview>(out var preview)) preview.enabled = false;
            foreach (var camera in root.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
            foreach (var listener in root.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
            foreach (var target in root.GetComponentsInChildren<IPerformanceCamera>(true)) target.UseCamera(eye);
            view.Prepare(root, Application.isMobilePlatform);
            systems = root.GetComponentsInChildren<ParticleSystem>(true);
            petals = root.GetComponentsInChildren<IWhitePetals>(true);
            performance = new ChartPerformance(root.gameObject, animator, clips[0]);
        }

        void Suspend(Behaviour component)
        {
            if (!component || !component.enabled) return;
            suspended.Add(component);
            component.enabled = false;
        }

        void Show()
        {
            showing = true;
            clear = eye.clearFlags;
            hdr = eye.allowHDR;
            Suspend(eye.GetComponent<Skybox>());
            eye.clearFlags = CameraClearFlags.Skybox;
            if (eye.TryGetComponent(out cameraData))
            {
                post = cameraData.renderPostProcessing;
                cameraData.renderPostProcessing = view.Show(eye, cameraData) && view.UsePostProcessing;
                eye.allowHDR = cameraData.renderPostProcessing;
            }
            foreach (var obj in game.gameObject.scene.GetRootGameObjects())
            {
                if (obj.TryGetComponent<Light>(out var light) && light.type == LightType.Directional) Suspend(light);
                if (obj.TryGetComponent<Volume>(out var volume) && volume.isGlobal) Suspend(volume);
            }
        }

        public void Render(double seconds, bool active, bool pause)
        {
            if (performance == null) return;
            if (!root || !active || seconds < 0) { Hide(); return; }
            if (!showing) Show();
            var offset = start;
            // First-person autoplay moves the world. Keep the original camera path
            // even when the player selected a shorter step for gameplay.
            if (game.AutoPlaying && !game.ThirdPerson)
            {
                const float authoredStep = .7f;
                var map = game.Map;
                offset += map.TrailPosition(map.SecondsToBeat(seconds), stride - authoredStep)
                    - map.TrailPosition(0, stride - authoredStep);
            }
            root.SetPositionAndRotation(stage.TransformPoint(offset), stage.rotation * heading);
            performance.Render(seconds, true);
            foreach (var effect in petals) effect.Paused = pause;
            if (pause)
            {
                foreach (var system in systems)
                    if (system && system.isPlaying) { system.Pause(false); paused.Add(system); }
            }
            else Resume();
        }

        void Resume()
        {
            foreach (var system in paused)
                if (system && system.isPaused) system.Play(false);
            paused.Clear();
        }

        public void Hide()
        {
            if (!showing) return;
            showing = false;
            Resume();
            foreach (var effect in petals) effect.Paused = false;
            if (root) performance.Hide();
            view.Hide(eye, cameraData);
            if (eye) { eye.clearFlags = clear; eye.allowHDR = hdr; }
            if (cameraData) cameraData.renderPostProcessing = post;
            foreach (var item in suspended) if (item) item.enabled = true;
            suspended.Clear();
        }

        void Unload()
        {
            view.Release();
            if (scene.IsValid() && scene.isLoaded && SceneManager.sceneCount > 1)
                SceneManager.UnloadSceneAsync(scene);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Hide();
            performance?.Dispose();
            Unload();
        }
    }
}
