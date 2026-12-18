using System.IO;
using UnityEditor;
using UnityEngine;

namespace Freeman.Editor
{
    [CustomEditor(typeof(WhitePetals))]
    public sealed class WhitePetalsEditor : UnityEditor.Editor
    {
        static readonly int[] Rates = { 10, 15, 20, 30, 60 };
        static readonly string[] Labels = { "10 Hz", "15 Hz", "20 Hz", "30 Hz", "60 Hz" };

        public override void OnInspectorGUI()
        {
            var fx = (WhitePetals)target;
            bool changed = DrawDefaultInspector();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("轨迹烘焙", EditorStyles.boldLabel);
            serializedObject.Update();
            var seconds = serializedObject.FindProperty("bakeSeconds");
            var fps = serializedObject.FindProperty("bakeFPS");
            EditorGUILayout.PropertyField(seconds, new GUIContent("时长（秒）"));
            fps.intValue = EditorGUILayout.IntPopup("采样率", fps.intValue, Labels, Rates);
            serializedObject.ApplyModifiedProperties();
            EditorGUILayout.LabelField("预计大小", EditorUtility.FormatBytes(fx.BakeBytes));
            if (fx.BakeBytes > 128L * 1024 * 1024)
                EditorGUILayout.HelpBox("单份缓存上限 128 MiB，请降低采样率或缩短时长。", MessageType.Warning);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                using (new EditorGUI.DisabledScope(fx.BakeBytes > 128L * 1024 * 1024))
                {
                    if (GUILayout.Button("烘焙并绑定…"))
                    {
                        string path = EditorUtility.SaveFilePanelInProject("保存花瓣轨迹", "WhitePetals_" + fx.bakeSeconds + "s",
                            "bytes", "另存新文件可保留其他实例使用的旧轨迹。");
                        if (!string.IsNullOrEmpty(path)) BakeAndBind(fx, path);
                    }
                }
                if (fx.bakedClip && GUILayout.Button("解除绑定，保留文件"))
                {
                    Bind(fx, null);
                    changed = true;
                }
            }
            if (fx.useBaked)
            {
                float duration = fx.BakedDuration;
                if (duration <= 0)
                    EditorGUILayout.HelpBox("缓存缺失或 Count、Seed 不一致，已退回实时模拟。请重新烘焙。", MessageType.Warning);
                else
                {
                    if (fx.MotionChanged)
                        EditorGUILayout.HelpBox("运动参数已修改，播放仍使用旧轨迹。请重新烘焙以更新运动。", MessageType.Warning);
                    EditorGUILayout.LabelField("缓存时长", duration + " 秒");
                    if (!Application.isPlaying || fx.manualTime)
                    {
                        serializedObject.Update();
                        var time = serializedObject.FindProperty("playbackTime");
                        EditorGUI.BeginChangeCheck();
                        float t = EditorGUILayout.Slider("预览（秒）", Mathf.Min(time.floatValue, duration), 0, duration);
                        if (EditorGUI.EndChangeCheck()) time.floatValue = t;
                        changed |= serializedObject.ApplyModifiedProperties();
                    }
                }
            }
            if (changed && !EditorUtility.IsPersistent(fx)) fx.Simulate(0);
            if (!EditorUtility.IsPersistent(fx))
                EditorGUILayout.LabelField($"近景 {fx.NearCount}    远景 {fx.FarCount}    三角形 {14*fx.NearCount + 6*fx.FarCount}");
        }

        public static void BakeAndBind(WhitePetals fx, string path)
        {
            if (!path.StartsWith("Assets/") || !path.EndsWith(".bytes") || path.Contains(".."))
                throw new System.ArgumentException("请在 Assets 下选择 .bytes 文件。");
            File.WriteAllBytes(path, fx.Bake());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var clip = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if (!clip) throw new IOException("轨迹导入失败 " + path);
            Bind(fx, clip);
        }

        static void Bind(WhitePetals fx, TextAsset clip)
        {
            var obj = new SerializedObject(fx);
            obj.FindProperty("bakedClip").objectReferenceValue = clip;
            obj.FindProperty("useBaked").boolValue = clip != null;
            obj.ApplyModifiedProperties();
            if (EditorUtility.IsPersistent(fx)) AssetDatabase.SaveAssetIfDirty(fx.gameObject);
            else fx.Simulate(0);
            SceneView.RepaintAll();
        }
    }
}
