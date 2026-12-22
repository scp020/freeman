using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Freeman.EditorTools
{
    public static class WindowGlowSetup
    {
        private const string Root = "Assets/Freeman/Artset/WindowGlow";
        private const string PrefabFolder = Root + "/Prefabs";
        private const string MaterialPath = Root + "/M_WindowGlow_HDR.mat";
        private const string ScenePath = "Assets/Freeman/Resources/FreemanSongs/Gekkou/Gekkou_Env.unity";

        // The 04_13 "Window" meshes are hinged outer shutters. Only the
        // recessed 05_07 inserts should emit, including on the copied prefabs.
        private static readonly string[] WindowPrefabNames =
        {
            "sm_Elevation_05_07_Window_01",
            "sm_Elevation_05_07_Window_02"
        };

        [MenuItem("Freeman/Window Glow/Apply HDR Material To Part2")]
        public static void ApplyToPart2()
        {
            var shader = Shader.Find("Freeman/Window Glow HDR URP");
            if (shader == null)
            {
                Debug.LogError("Window Glow shader was not found. Wait for shader import, then run this command again.");
                return;
            }

            EnsureFolders();
            var material = LoadOrCreateMaterial(shader);
            if (material == null)
            {
                Debug.LogError("Could not create or load the Window Glow material.");
                return;
            }

            var copiedPrefabCount = CopyAndConfigurePrefabs(material);
            var activeScene = SceneManager.GetActiveScene();
            if (activeScene.path != ScenePath)
            {
                Debug.LogError("Open the Gekkou_Env scene before applying Window Glow. Active scene is " + activeScene.path);
                return;
            }

            var part2Roots = FindAllInScene(activeScene)
                .Where(go => go.name == "Part2")
                .ToArray();
            if (part2Roots.Length != 1)
            {
                Debug.LogError("Expected one Part2 object in Gekkou_Env, found " + part2Roots.Length + ". No scene renderers were changed.");
                return;
            }

            var targetRenderers = part2Roots[0].GetComponentsInChildren<Renderer>(true)
                .Where(renderer => IsWindowLodObject(renderer.gameObject.name))
                .ToArray();
            if (targetRenderers.Length == 0)
            {
                Debug.LogError("No supported window LOD renderers were found beneath Part2.");
                return;
            }

            var sceneChanged = 0;
            foreach (var renderer in targetRenderers)
            {
                if (renderer.sharedMaterials.All(existing => existing == material))
                    continue;

                Undo.RecordObject(renderer, "Apply Window Glow Material");
                var materials = renderer.sharedMaterials;
                if (materials.Length == 0)
                    materials = new[] { material };
                else
                    for (var i = 0; i < materials.Length; i++)
                        materials[i] = material;
                renderer.sharedMaterials = materials;
                EditorUtility.SetDirty(renderer);
                sceneChanged++;
            }

            if (sceneChanged > 0)
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                if (!EditorSceneManager.SaveScene(activeScene))
                {
                    Debug.LogError("Window Glow materials were assigned, but saving Gekkou_Env failed. Save the scene manually.");
                    return;
                }
            }

            AssetDatabase.SaveAssets();
            Debug.Log("Window Glow setup complete. Configured " + copiedPrefabCount + " copied prefabs and " + targetRenderers.Length +
                      " Part2 window LOD renderers (changed " + sceneChanged + "). HDR emission is white at 8.0. Bloom visibility depends on the active camera post-processing and Volume settings.");
        }

        private static Material LoadOrCreateMaterial(Shader shader)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader) { name = "M_WindowGlow_HDR" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            material.shader = shader;
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_EmissionColor"))
                material.SetColor("_EmissionColor", new Color(8f, 8f, 8f, 1f));
            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", 0.25f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static int CopyAndConfigurePrefabs(Material material)
        {
            var configured = 0;
            foreach (var prefabName in WindowPrefabNames)
            {
                var source = "Assets/ScansFactory/Rome/URP/Prefabs/Elevations/" + prefabName + ".prefab";
                var destination = PrefabFolder + "/WindowGlow_" + prefabName + ".prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(destination) == null)
                {
                    if (!AssetDatabase.CopyAsset(source, destination))
                    {
                        Debug.LogError("Failed to copy window prefab " + source);
                        continue;
                    }
                }

                var prefabRoot = PrefabUtility.LoadPrefabContents(destination);
                try
                {
                    var renderers = prefabRoot.GetComponentsInChildren<Renderer>(true);
                    foreach (var renderer in renderers)
                    {
                        var materials = renderer.sharedMaterials;
                        if (materials.Length == 0)
                            materials = new[] { material };
                        else
                            for (var i = 0; i < materials.Length; i++)
                                materials[i] = material;
                        renderer.sharedMaterials = materials;
                    }

                    PrefabUtility.SaveAsPrefabAsset(prefabRoot, destination);
                    configured++;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(prefabRoot);
                }
            }
            return configured;
        }

        private static bool IsWindowLodObject(string objectName)
        {
            foreach (var prefabName in WindowPrefabNames)
            {
                if (objectName == prefabName + "_LOD0" ||
                    objectName == prefabName + "_LOD1" ||
                    objectName == prefabName + "_LOD2" ||
                    objectName == prefabName + "_LOD3")
                    return true;
            }
            return false;
        }

        private static IEnumerable<GameObject> FindAllInScene(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                yield return root;
                foreach (var child in root.GetComponentsInChildren<Transform>(true))
                {
                    if (child.gameObject != root)
                        yield return child.gameObject;
                }
            }
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder(Root))
                AssetDatabase.CreateFolder("Assets/Freeman/Artset", "WindowGlow");
            if (!AssetDatabase.IsValidFolder(PrefabFolder))
                AssetDatabase.CreateFolder(Root, "Prefabs");
            if (!AssetDatabase.IsValidFolder(Root + "/Editor"))
                AssetDatabase.CreateFolder(Root, "Editor");
        }
    }
}
