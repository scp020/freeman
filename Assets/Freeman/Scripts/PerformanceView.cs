using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Freeman
{
    // The opaque depth buffer describes the set, never transparent notes. Finish
    // the set's post effects first and draw gameplay in the same XR camera stack.
    internal sealed class PerformanceView
    {
        const int RomeOutline = 24;
        const int Scenery = 25;
        const int Background = (1 << RomeOutline) | (1 << Scenery);
        Camera foreground;
        internal Camera GameplayCamera => foreground;
        int originalMask;
        bool mobileGekkou, originalShadows;
        internal bool UsePostProcessing => !mobileGekkou;
        float[] originalDistances;
        Material openSea;

        internal void Prepare(Transform root, bool mobile)
        {
            mobileGekkou = mobile && root.name == "GekkouPerformance";
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.gameObject.layer != RomeOutline || SkipDetailOutline(renderer))
                    renderer.gameObject.layer = Scenery;
                if (renderer is MeshRenderer && renderer.sharedMaterial &&
                    renderer.sharedMaterial.shader.name == "Water System/SG_Water_Plane")
                    PrepareOpenWater(renderer);
            }
        }

        // The street uses baked LOD meshes without LODGroups. Omit a second
        // hull for small fittings and low-detail trim, keeping the main facade.
        static bool SkipDetailOutline(Renderer renderer)
        {
            var size = renderer.bounds.size;
            if (size.sqrMagnitude < 1.5f * 1.5f) return true;
            if (size.sqrMagnitude >= 6f * 6f) return false;
            var meshName = renderer.name;
            return meshName.EndsWith("_LOD2", System.StringComparison.Ordinal) ||
                   meshName.EndsWith("_LOD3", System.StringComparison.Ordinal);
        }

        void PrepareOpenWater(Renderer surface)
        {
            if (mobileGekkou)
            {
                if (!openSea)
                {
                    var shader = Resources.Load<Shader>("Freeman/GekkouWater");
                    if (shader && shader.isSupported)
                    {
                        var source = surface.sharedMaterial;
                        openSea = new Material(shader) { name = "Gekkou Open Water" };
                        openSea.SetTexture("_Water_Normal", source.GetTexture("_Water_Normal"));
                        openSea.SetTexture("_Wave_Ripple_Normal", source.GetTexture("_Wave_Ripple_Normal"));
                    }
                }
                if (openSea) surface.sharedMaterial = openSea;
            }

            // No bottom or coastline in the open sea. Retain the depth tint
            // and the animated swell, normals, foam and highlights.
            var properties = new MaterialPropertyBlock();
            surface.GetPropertyBlock(properties);
            properties.SetFloat("_Enable_Refraction", 0);
            properties.SetFloat("_Enable_Caustics", 0);
            properties.SetFloat("_Enable_Shoreline_Foam", 0);
            properties.SetFloat("_Enable_Coastal_Foam", 0);
            properties.SetFloat("_Water_Opacity", 1);
            surface.SetPropertyBlock(properties);

            // This optional pack lives in Assembly-CSharp. Stop its per-camera
            // color/depth copy requests without changing the imported prefab.
            if (surface.GetComponent("WaterSurfaceCameraInputs") is Behaviour inputs)
                inputs.enabled = false;
        }

        internal void Release()
        {
            if (openSea) Object.Destroy(openSea);
            openSea = null;
        }

        internal bool Show(Camera eye, UniversalAdditionalCameraData data)
        {
            if (data.renderType != CameraRenderType.Base || data.cameraStack == null) return false;
            originalMask = eye.cullingMask;
            var child = new GameObject("Freeman gameplay");
            child.SetActive(false);
            child.transform.SetParent(eye.transform, false);
            foreground = child.AddComponent<Camera>();
            foreground.CopyFrom(eye);
            foreground.enabled = true;
            foreground.cullingMask = originalMask & ~Background;

            var overlay = child.AddComponent<UniversalAdditionalCameraData>();
            overlay.renderType = CameraRenderType.Overlay;
            overlay.renderPostProcessing = false;
            overlay.renderShadows = false;
            overlay.requiresDepthOption = CameraOverrideOption.Off;
            overlay.requiresColorOption = CameraOverrideOption.Off;
            overlay.allowXRRendering = data.allowXRRendering;
            overlay.volumeLayerMask = 0;

            eye.cullingMask = Background;
            if (mobileGekkou)
            {
                originalShadows = data.renderShadows;
                data.renderShadows = false;
                originalDistances = eye.layerCullDistances;
                var distances = (float[])originalDistances.Clone();
                // Restrict the set only. The foreground camera keeps the original frustum.
                distances[Scenery] = 24;
                distances[RomeOutline] = 32;
                eye.layerCullDistances = distances;
            }
            data.cameraStack.Add(foreground);
            child.SetActive(true);
            return true;
        }

        internal void Hide(Camera eye, UniversalAdditionalCameraData data)
        {
            if (!foreground) return;
            if (mobileGekkou)
            {
                if (eye) eye.layerCullDistances = originalDistances;
                if (data) data.renderShadows = originalShadows;
            }
            if (eye) eye.cullingMask = originalMask;
            if (data) data.cameraStack?.Remove(foreground);
            foreground.enabled = false;
            Object.Destroy(foreground.gameObject);
            foreground = null;
        }
    }
}
