using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Freeman.Editor
{
    [CustomEditor(typeof(PetalPrewarm))]
    public sealed class PetalPrewarmEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var targetFx = (PetalPrewarm)target;
            var main = targetFx.GetComponent<ParticleSystem>().main;
            if (main.prewarm)
                EditorGUILayout.HelpBox("请先关闭 Particle System 自带的 Prewarm。", MessageType.Warning);
            if (targetFx.snapshot && targetFx.snapshot.particles != null)
            {
                EditorGUILayout.LabelField($"已烘焙 {targetFx.snapshot.seconds:0.##} 秒，共 {targetFx.snapshot.particles.Length} 片");
                if (Mathf.Abs(targetFx.bakeSeconds - targetFx.snapshot.seconds) > 1f / 120)
                    EditorGUILayout.HelpBox("起始秒数已更改，重新烘焙后生效。", MessageType.Info);
            }
            using (new EditorGUI.DisabledScope(main.prewarm || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("烘焙预热并绑定…"))
                {
                    string path = EditorUtility.SaveFilePanelInProject("烘焙花瓣预热", targetFx.name + "_Prewarm",
                        "asset", "覆盖共享快照会更新所有引用它的发射器。");
                    if (!string.IsNullOrEmpty(path))
                    {
                        try { BakeAndBind(targetFx, path); }
                        catch (System.InvalidOperationException e)
                        {
                            EditorUtility.DisplayDialog("无法烘焙花瓣", e.Message, "确定");
                        }
                    }
                }
            }
            using (new EditorGUI.DisabledScope(!targetFx.snapshot || main.prewarm || !targetFx.isActiveAndEnabled ||
                       EditorUtility.IsPersistent(targetFx)))
            {
                if (GUILayout.Button("Load Prewarm · 载入预热"))
                {
                    targetFx.LoadPrewarm();
                    SceneView.RepaintAll();
                }
            }
        }

        public static void BakeAndBind(PetalPrewarm fx, string path)
        {
            var ps = fx.GetComponent<ParticleSystem>();
            if (ps.main.prewarm || ps.main.simulationSpace == ParticleSystemSimulationSpace.Custom)
                throw new System.InvalidOperationException("请关闭原生预热，并选择 World 或 Local 模拟空间。");
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing && !(existing is PetalSnapshot))
                throw new System.InvalidOperationException("只能覆盖花瓣预热快照。");
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var go = new GameObject("Petal bake");
                SceneManager.MoveGameObjectToScene(go, scene);
                var sim = go.AddComponent<ParticleSystem>();
                sim.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                EditorUtility.CopySerialized(ps, sim);
                var main = sim.main;
                main.playOnAwake = false;
                main.stopAction = ParticleSystemStopAction.None;
                main.simulationSpeed = 1;
                sim.randomSeed = (uint)Mathf.Max(1, fx.bakeSeed);
                var drag = fx.GetComponent<PetalAirDrag>();
                var burst = fx.GetComponent<PetalBurst>();
                bool bakeBurst = burst && burst.enabled;
                var weights = new System.Collections.Generic.List<Vector4>();
                if (bakeBurst)
                {
                    if (sim.customData.enabled)
                        throw new System.InvalidOperationException("请关闭 Custom Data，喷发花瓣使用 Custom1 保存重力。");
                    if (main.simulationSpace == ParticleSystemSimulationSpace.Local)
                        go.transform.rotation = fx.transform.rotation;
                    sim.SetCustomParticleData(weights, ParticleSystemCustomData.Custom1);
                }
                var buffer = new ParticleSystem.Particle[main.maxParticles];
                int steps = Mathf.Max(1, Mathf.RoundToInt(fx.bakeSeconds * 60));
                int count = 0;
                const float dt = 1f / 60;
                for (int frame = 0; frame < steps; frame++)
                {
                    // Simulate one native step, then integrate exactly the same force as the runtime job.
                    sim.Simulate(dt, false, frame == 0, false);
                    count = sim.GetParticles(buffer);
                    if (bakeBurst && count > 0)
                    {
                        if (sim.GetCustomParticleData(weights, ParticleSystemCustomData.Custom1) != count)
                            throw new System.InvalidOperationException("无法读取花瓣的初速重力数据。");
                        burst.ApplyBakeStep(sim, buffer, count, weights, dt);
                        sim.SetParticles(buffer, count);
                        sim.SetCustomParticleData(weights, ParticleSystemCustomData.Custom1);
                    }
                    if (drag && drag.enabled && count > 0)
                    {
                        drag.ApplyBakeDrag(buffer, count, dt);
                        sim.SetParticles(buffer, count);
                    }
                }
                if (count == 0)
                    throw new System.InvalidOperationException("预热结束时没有存活粒子，请检查发射率和预热时长。");

                var data = existing ? (PetalSnapshot)existing : CreateInstance<PetalSnapshot>();
                data.gravityWeights = bakeBurst ? weights.ConvertAll(v => v.x).ToArray() : null;
                data.seconds = steps * dt;
                data.systemTime = sim.time;
                data.space = main.simulationSpace;
                data.particles = new PetalSnapshot.State[count];
                for (int i = 0; i < count; i++)
                {
                    var p = buffer[i];
                    data.particles[i] = new PetalSnapshot.State {
                        position = p.position, velocity = p.velocity,
                        rotation = p.rotation3D, angularVelocity = p.angularVelocity3D,
                        size = p.startSize3D, color = p.startColor, seed = p.randomSeed,
                        lifetime = p.startLifetime, remaining = p.remainingLifetime
                    };
                }
                if (!existing) AssetDatabase.CreateAsset(data, path);
                else
                {
                    EditorUtility.SetDirty(data);
                    AssetDatabase.SaveAssetIfDirty(data);
                }
                var serialized = new SerializedObject(fx);
                serialized.FindProperty("snapshot").objectReferenceValue = data;
                serialized.ApplyModifiedProperties();
                if (EditorUtility.IsPersistent(fx)) AssetDatabase.SaveAssetIfDirty(fx.gameObject);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
