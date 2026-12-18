using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Freeman.Editor
{
    public static class TriangleRevealBaker
    {
        [MenuItem("CONTEXT/TriangleReveal/Rebake Triangle Order")]
        static void Rebake(MenuCommand command)
        {
            var reveal = (TriangleReveal)command.context;
            if (AnimationMode.InAnimationMode() || Application.isPlaying || !reveal.data)
            {
                Debug.LogWarning("请退出预览和播放，并指定 Triangle Reveal Data 后再烘焙。", reveal);
                return;
            }
            bool enabled = reveal.enabled;
            reveal.enabled = false;
            try { Bake(reveal.transform, reveal.data); }
            finally { reveal.enabled = enabled; }
        }

        public static void Bake(Transform root, TriangleRevealData data)
        {
            var parts = new List<TriangleRevealData.Part>();
            float start = float.PositiveInfinity, end = float.NegativeInfinity;
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                var matrix = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Vector3 axis = matrix.GetRow(2);
                var mesh = filter.sharedMesh;
                var part = parts.Find(p => p.source == mesh && (p.axis - axis).sqrMagnitude < 1e-8f);
                if (part == null)
                {
                    part = Sort(mesh, axis);
                    parts.Add(part);
                }
                start = Mathf.Min(start, matrix.m23 + part.min);
                end = Mathf.Max(end, matrix.m23 + part.max);
            }
            if (parts.Count == 0) throw new InvalidOperationException("No mesh renderers to bake.");

            var previous = data.parts;
            data.startZ = start;
            data.length = end - start;
            data.parts = parts.ToArray();
            foreach (var part in parts) AssetDatabase.AddObjectToAsset(part.sorted, data);
            if (previous != null)
                foreach (var part in previous)
                    if (part.sorted && AssetDatabase.IsSubAsset(part.sorted))
                        UnityEngine.Object.DestroyImmediate(part.sorted, true);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
        }

        static TriangleRevealData.Part Sort(Mesh source, Vector3 axis)
        {
            // Read imported meshes in the editor without enabling Read/Write on the FBXs.
            using var raw = MeshUtility.AcquireReadOnlyMeshData(source);
            var input = raw[0];
            using var vertices = new NativeArray<Vector3>(input.vertexCount, Allocator.Temp);
            input.GetVertices(vertices);
            var sorted = new Mesh { name = source.name + " (Reveal)", indexFormat = source.indexFormat };
            sorted.SetVertexBufferParams(input.vertexCount, source.GetVertexAttributes());
            for (int stream = 0; stream < input.vertexBufferCount; stream++)
            {
                var bytes = input.GetVertexData<byte>(stream);
                sorted.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream);
            }
            sorted.subMeshCount = input.subMeshCount;
            var part = new TriangleRevealData.Part {
                source = source, sorted = sorted, axis = axis,
                min = float.PositiveInfinity, max = float.NegativeInfinity,
                sections = new TriangleRevealData.Section[input.subMeshCount]
            };
            for (int s = 0; s < input.subMeshCount; s++)
            {
                var sub = input.GetSubMesh(s);
                if (sub.topology != MeshTopology.Triangles) throw new InvalidOperationException(source.name);
                using var indices = new NativeArray<int>(sub.indexCount, Allocator.Temp);
                input.GetIndices(indices, s, false);
                int count = indices.Length / 3;
                var depths = new float[count];
                var order = Enumerable.Range(0, count).ToArray();
                for (int i = 0; i < count; i++)
                {
                    var center = vertices[sub.baseVertex + indices[3*i]] +
                                 vertices[sub.baseVertex + indices[3*i+1]] +
                                 vertices[sub.baseVertex + indices[3*i+2]];
                    depths[i] = Vector3.Dot(axis, center) / 3f;
                }
                Array.Sort(depths, order);
                var output = new int[indices.Length];
                for (int i = 0; i < count; i++)
                    for (int k = 0; k < 3; k++)
                        output[3*i+k] = indices[3*order[i]+k];
                sorted.SetIndices(output, MeshTopology.Triangles, s, true, sub.baseVertex);
                part.sections[s].depths = depths;
                if (count == 0) continue;
                part.min = Mathf.Min(part.min, depths[0]);
                part.max = Mathf.Max(part.max, depths[count-1]);
            }
            sorted.bounds = source.bounds;
            return part;
        }
    }
}
