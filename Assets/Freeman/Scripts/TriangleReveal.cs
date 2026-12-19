using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif

namespace Freeman
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class TriangleReveal : MonoBehaviour
    {
        [Tooltip("从近端沿本地 +Z 显现的距离（米）。0 隐藏全部。可在 Animation 中打关键帧。")]
        [Min(0)] public float distance = 100;
        [Tooltip("按三角形中心排序。更换模型或改变朝向后用组件菜单重新烘焙。")]
        public TriangleRevealData data;

        sealed class Target
        {
            public Renderer renderer;
            public bool wasHidden;
            public MeshFilter filter;
            public TriangleRevealData.Part part;
            public float offset;
            public Mesh partial;
        }

        readonly List<Target> targets = new();
        readonly Dictionary<Mesh, Stack<Mesh>> available = new();
        float sampled = float.NaN;

        void OnEnable()
        {
#if UNITY_EDITOR
            EditorSceneManager.sceneSaving += BeforeSave;
            EditorSceneManager.sceneSaved += AfterSave;
#endif
            Apply();
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            EditorSceneManager.sceneSaving -= BeforeSave;
            EditorSceneManager.sceneSaved -= AfterSave;
#endif
            ResetMeshes();
        }

#if UNITY_EDITOR
        // Never serialize preview meshes into the scene or its prefab overrides.
        void BeforeSave(Scene scene, string path)
        {
            if (scene == gameObject.scene) ResetMeshes();
        }

        void AfterSave(Scene scene)
        {
            if (scene == gameObject.scene) Apply();
        }
#endif

        void OnDidApplyAnimationProperties() => Apply();
        void LateUpdate() => Apply();

        void Collect()
        {
            var inverse = transform.worldToLocalMatrix;
            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            {
                var matrix = inverse * renderer.transform.localToWorldMatrix;
                var target = new Target {
                    renderer = renderer, wasHidden = renderer.forceRenderingOff,
                    offset = matrix.m23 - data.startZ
                };
                if (renderer is MeshRenderer && renderer.TryGetComponent(out target.filter))
                {
                    target.part = data.Find(target.filter.sharedMesh, matrix.GetRow(2));
                    if (target.part == null || renderer.isPartOfStaticBatch)
                    {
                        Debug.LogWarning("Triangle Reveal 缺少对应的烘焙数据，或网格已静态合批。", renderer);
                        continue;
                    }
                }
                else if (!(renderer is ParticleSystemRenderer)) continue;
                targets.Add(target);
            }
        }

        void Apply()
        {
            if (!isActiveAndEnabled || distance == sampled) return;
            if (!data || distance >= data.length)
            {
                ResetMeshes();
                sampled = distance;
                return;
            }
            if (targets.Count == 0) Collect();
            sampled = distance;
            foreach (var target in targets)
            {
                if (!target.renderer) continue;
                float z = distance - target.offset;
                var part = target.part;
                bool hidden = distance <= 0 || z < (part?.min ?? 0);
                target.renderer.forceRenderingOff = hidden || target.wasHidden;
                // Particle effects keep their existing emission clock.
                if (part == null) continue;
                if (hidden || z >= part.max)
                {
                    Release(target);
                    continue;
                }

                if (!target.partial)
                {
                    if (!available.TryGetValue(part.sorted, out var pool))
                        available.Add(part.sorted, pool = new Stack<Mesh>());
                    target.partial = pool.Count > 0 ? pool.Pop() : Instantiate(part.sorted);
                    target.partial.hideFlags = HideFlags.HideAndDontSave;
                    target.filter.sharedMesh = target.partial;
                }
                for (int i = 0; i < part.sections.Length; i++)
                {
                    var sub = part.sorted.GetSubMesh(i);
                    sub.indexCount = CountVisible(part.sections[i].depths, z) * 3;
                    target.partial.SetSubMesh(i, sub, MeshUpdateFlags.DontRecalculateBounds |
                        MeshUpdateFlags.DontValidateIndices);
                }
            }
        }

        static int CountVisible(float[] depths, float z)
        {
            int lo = 0, hi = depths.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (depths[mid] <= z) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        void Release(Target target)
        {
            if (!target.partial) return;
            if (target.filter && target.filter.sharedMesh == target.partial)
                target.filter.sharedMesh = target.part.source;
            available[target.part.sorted].Push(target.partial);
            target.partial = null;
        }

        void ResetMeshes()
        {
            foreach (var target in targets)
            {
                if (target.renderer) target.renderer.forceRenderingOff = target.wasHidden;
                Release(target);
            }
            targets.Clear();
            foreach (var pool in available.Values)
                foreach (var mesh in pool)
                    if (Application.isPlaying) Destroy(mesh);
                    else DestroyImmediate(mesh);
            available.Clear();
            sampled = float.NaN;
        }
    }
}
