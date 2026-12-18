using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Freeman.Editor
{
    internal static class RomeInkTools
    {
        internal const string Folder = "Assets/Freeman/Artset/RomeInk";
        internal const string Master = Folder + "/M_RomeInk.mat";
        const string ApplyMenu = "Freeman/Rome Ink/Apply to Selection";
        const string VariantMenu = "Assets/Freeman/Create Rome Ink Variant";

        [MenuItem(ApplyMenu, true)]
        static bool CanApply() => Selection.transforms.Any(t => t.gameObject.scene.IsValid());

        [MenuItem(ApplyMenu)]
        static void ApplySelection()
        {
            Undo.SetCurrentGroupName("Apply Rome Ink");
            var cache = new Dictionary<Material, Material>();
            int count = 0;
            foreach (var root in Selection.transforms.Where(t => t.gameObject.scene.IsValid()))
                count += Apply(root.gameObject, cache, true);
            Debug.Log($"Rome Ink applied to {count} renderers.");
        }

        [MenuItem(VariantMenu, true)]
        static bool CanCreate() => Selection.GetFiltered<GameObject>(SelectionMode.Assets)
            .Any(go => AssetDatabase.GetAssetPath(go).EndsWith(".prefab"));

        [MenuItem(VariantMenu)]
        static void CreateVariants()
        {
            var results = new List<Object>();
            foreach (var source in Selection.GetFiltered<GameObject>(SelectionMode.Assets))
                if (AssetDatabase.GetAssetPath(source).EndsWith(".prefab"))
                    results.Add(CreateVariant(source));
            Selection.objects = results.ToArray();
        }

        internal static GameObject CreateVariant(GameObject source)
        {
            EnsureFolder("Prefabs");
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, scene);
                Apply(instance, new Dictionary<Material, Material>(), false);
                var path = AssetDatabase.GenerateUniqueAssetPath($"{Folder}/Prefabs/{source.name}_Ink.prefab");
                return PrefabUtility.SaveAsPrefabAsset(instance, path);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        static void EnsureFolder(string name)
        {
            if (!AssetDatabase.IsValidFolder(Folder + "/" + name))
                AssetDatabase.CreateFolder(Folder, name);
        }

        internal static int Apply(GameObject root, Dictionary<Material, Material> cache, bool undo)
        {
            var master = AssetDatabase.LoadAssetAtPath<Material>(Master);
            if (!master || !master.shader.isSupported)
                throw new System.InvalidOperationException("Rome Ink material or shader unavailable.");
            int count = 0;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
                var slots = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    var source = slots[i];
                    if (!source || source.shader == master.shader) continue;
                    if (!cache.TryGetValue(source, out var ink))
                        cache[source] = ink = ForSource(source, master);
                    slots[i] = ink;
                    changed = true;
                }
                if (!changed) continue;
                if (undo) Undo.RecordObject(renderer, "Apply Rome Ink");
                renderer.sharedMaterials = slots;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                count++;
            }
            // Original coloured decal projectors would paint over the white surface.
            foreach (var decal in root.GetComponentsInChildren<DecalProjector>(true))
            {
                if (!decal.enabled) continue;
                if (undo) Undo.RecordObject(decal, "Apply Rome Ink");
                decal.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(decal);
            }
            return count;
        }

        static Material ForSource(Material source, Material master)
        {
            bool lit = source.HasTexture("_BumpMap");
            string key = lit ? "_BumpMap" : "_NormalMap";
            var normal = source.HasTexture(key) ? source.GetTexture(key) : null;
            // Some converted Rome Lit assets still store the normal in the
            // previous shader's saved texture list (not exposed by URP Lit).
            if (!normal && lit)
            {
                var textures = new SerializedObject(source).FindProperty("m_SavedProperties.m_TexEnvs");
                for (int i = 0; textures != null && i < textures.arraySize; i++)
                {
                    var entry = textures.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue != "_NormalMap") continue;
                    normal = entry.FindPropertyRelative("second.m_Texture").objectReferenceValue as Texture;
                    break;
                }
            }
            if (!normal) return master;

            Vector2 scale = Vector2.one, offset = Vector2.zero;
            float strength = 1;
            if (lit)
            {
                string uv = source.HasTexture("_BaseMap") ? "_BaseMap" : key;
                scale = source.GetTextureScale(uv);
                offset = source.GetTextureOffset(uv);
                if (source.HasFloat("_BumpScale")) strength = source.GetFloat("_BumpScale");
            }
            else if (source.HasFloat("_UENormalTile"))
                scale *= source.GetFloat("_UENormalTile");
            else
            {
                scale = source.GetTextureScale(key);
                offset = source.GetTextureOffset(key);
            }

            // Only the normal map and its sampling settings differ from the master.
            EnsureFolder("Normals");
            var id = GlobalObjectId.GetGlobalObjectIdSlow(normal);
            var hash = Hash128.Compute(System.FormattableString.Invariant(
                $"{id}_{scale.x:R}_{scale.y:R}_{offset.x:R}_{offset.y:R}_{strength:R}"));
            string path = $"{Folder}/Normals/Ink_{hash}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing) return existing;
            var variant = new Material(master) { parent = master };
            variant.SetTexture("_BumpMap", normal);
            variant.SetTextureScale("_BumpMap", scale);
            variant.SetTextureOffset("_BumpMap", offset);
            if (strength != 1) variant.SetFloat("_BumpScale", strength);
            AssetDatabase.CreateAsset(variant, path);
            return variant;
        }
    }
}
