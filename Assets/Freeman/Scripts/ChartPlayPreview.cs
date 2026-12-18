using UnityEngine;
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine.SceneManagement;
#endif

namespace Freeman
{
    [DisallowMultipleComponent, RequireComponent(typeof(Animator))]
    public sealed class ChartPlayPreview : MonoBehaviour
    {
#if UNITY_EDITOR
        [SerializeField, InspectorName("Play 模式预览 Note 和音乐")]
        [Tooltip("在 Gekkou_Env 单独播放时显示参考音符并播放歌曲。关闭后演出动画继续。")]
        bool previewNotesAndMusic = true;
        [SerializeField, InspectorName("预演镜头跟随谱面朝向")]
        [Tooltip("Play 模式下让主相机跟随谱面的水平转向，保留机位、俯仰和倾斜。关闭后恢复原朝向。")]
        bool followChartHeading = true;
        [SerializeField, HideInInspector] AudioClip music;
        [SerializeField, HideInInspector] Material lineMaterial;
        [SerializeField, HideInInspector] ChartNotePreview notes;

        readonly List<LineRenderer> lines = new();
        MaterialPropertyBlock properties;
        Animator animator;
        AudioSource source;
        Transform playerPose, previewCamera;
        Quaternion originalRotation;
        int used;

        void Awake()
        {
            animator = GetComponent<Animator>();
            playerPose = transform.Find("RoutePreview/PlayerPose");
        }

        void LateUpdate()
        {
            // The game samples its own controller-less instance via ChartPerformance.
            // Never play the environment's reference track over an additive game scene.
            bool previewing = animator.isActiveAndEnabled && animator.runtimeAnimatorController &&
                gameObject.scene == SceneManager.GetActiveScene() && gameObject.scene.name == "Gekkou_Env";
            FollowCamera(previewing && followChartHeading && playerPose ? Camera.main : null);
            if (!previewing || !previewNotesAndMusic || !notes || !notes.isActiveAndEnabled || !music || !lineMaterial)
            {
                StopPreview();
                return;
            }

            used = 0;
            notes.DrawInPlayMode(this);
            for (int i = used; i < lines.Count; i++) lines[i].enabled = false;

            // The Animator has already sampled the same clock that positions the notes.
            float seconds = (float)notes.Seconds;
            if (seconds < 0 || seconds >= music.length || Time.timeScale <= 0 || animator.speed <= 0)
            {
                if (source && source.isPlaying) source.Stop();
                return;
            }
            if (!source)
            {
                source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0;
                source.clip = music;
            }
            source.pitch = animator.speed * Time.timeScale;
            int sample = Mathf.Min(Mathf.RoundToInt(seconds * music.frequency), music.samples - 1);
            if (!source.isPlaying)
            {
                source.timeSamples = sample;
                source.Play();
            }
            else if (Mathf.Abs(source.timeSamples - sample) > .06f * music.frequency)
                source.timeSamples = sample;
        }

        void FollowCamera(Camera camera)
        {
            var target = camera && camera.gameObject.scene == gameObject.scene ? camera.transform : null;
            if (previewCamera != target)
            {
                if (previewCamera) previewCamera.localRotation = originalRotation;
                previewCamera = target;
                if (previewCamera) originalRotation = previewCamera.localRotation;
            }
            if (!previewCamera) return;

            // PlayerPose carries the baked chart heading, including turns while stationary.
            var angles = originalRotation.eulerAngles;
            angles.y = playerPose.eulerAngles.y;
            previewCamera.rotation = Quaternion.Euler(angles);
        }

        // Reuse strokes for the current notes instead of spawning a full chart.
        internal void Stroke(Matrix4x4 pose, Color color, float width, Vector3[] points, int count)
        {
            if (used == lines.Count)
            {
                var obj = new GameObject("Preview stroke");
                obj.transform.SetParent(notes.transform, false);
                var renderer = obj.AddComponent<LineRenderer>();
                renderer.sharedMaterial = lineMaterial;
                renderer.useWorldSpace = true;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.numCornerVertices = 3;
                lines.Add(renderer);
            }
            var line = lines[used++];
            line.enabled = true;
            line.widthMultiplier = width;
            line.positionCount = count;
            for (int i = 0; i < count; i++) line.SetPosition(i, pose.MultiplyPoint3x4(points[i]));
            properties ??= new MaterialPropertyBlock();
            RhythmNoteVisuals.SetOpacity(line, color, 1, properties);
        }

        void StopPreview()
        {
            if (source && source.isPlaying) source.Stop();
            while (used > 0) lines[--used].enabled = false;
        }

        void OnDisable()
        {
            FollowCamera(null);
            StopPreview();
        }

        void OnDestroy()
        {
            if (source) Destroy(source);
            foreach (var line in lines)
                if (line) Destroy(line.gameObject);
        }
#endif
    }
}
