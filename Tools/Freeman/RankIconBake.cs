// Optional offline step after bake-rank-letters.cjs. Temporarily copy this
// file to Assets/Freeman/Tests/EditMode in a disposable project copy, then run
// only RankIconBake.RenderSheet. The 512-square sheet is used by small UI labels.
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Freeman.Tests
{
    public class RankIconBake
    {
        [UnityTest]
        public IEnumerator RenderSheet()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            bool asyncCompilation = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            var camera = new GameObject("Rank icons").AddComponent<Camera>();
            camera.enabled = false;
            camera.transform.position = Vector3.back * 500;
            camera.orthographic = true;
            camera.orthographicSize = 256;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            var canvas = new GameObject("Icons", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var ranks = new RankAssets();
            ranks.SetTime(.72);
            var labels = new[] {"D","C","B","A","AA","AAA","S","SS","SSS"};
            for (int i = 0; i < labels.Length; i++)
            {
                var xy = new Vector2((i % 2) * 256 - 128, 208 - (i / 2) * 96);
                new RankWord(ranks,canvas.transform,labels[i],xy,238,80).Show(labels[i]);
            }
            // The last cell is the same gold and blue trophy as the results panel.
            // Sample it after the impact, with room for the rim at mip boundaries.
            var panel = new GameObject("Trophy", typeof(RectTransform), typeof(Canvas)).transform;
            panel.SetParent(camera.transform, false);
            panel.localScale = Vector3.one * .42f;
            var trophy = new ResultGyroscope(panel);
            const float pose = 4.5f;
            var tip = GyroMotion.Tip(pose * GyroMotion.TravelSpeed);
            panel.position = new Vector3(128, -176, 0) - (tip + Vector3.up * 2.62f * GyroMotion.Unit) * .42f;
            trophy.Show(pose);
            panel.Find("Tip reflection").gameObject.SetActive(false);
            var temp = RenderTexture.GetTemporary(512, 512, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            camera.targetTexture = temp;
            camera.Render();
            var sheet = new Texture2D(512, 512, TextureFormat.RGBA32, false);
            RenderTexture.active = temp;
            sheet.ReadPixels(new Rect(0,0,512,512),0,0);
            sheet.Apply();
            File.WriteAllBytes("Assets/Freeman/Resources/Freeman/RankIcons.png",sheet.EncodeToPNG());
            RenderTexture.active = null;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(temp);
            UnityEditor.ShaderUtil.allowAsyncCompilation = asyncCompilation;
            Object.Destroy(sheet);
            trophy.Dispose();
            Object.Destroy(camera.gameObject);
            Object.Destroy(canvas.gameObject);
            ranks.Dispose();
            yield return null;
            yield return new ExitPlayMode();
        }
    }
}
