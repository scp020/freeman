using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Freeman
{
    // Finish the set before drawing gameplay. Post-processed sets need an
    // overlay camera. Mobile Gekkou only needs a fresh depth buffer.
    internal sealed class PerformanceView
    {
        const int RomeOutline = 24;
        const int Scenery = 25;
        const int Background = (1 << RomeOutline) | (1 << Scenery);
        const int DepthOrder = -10;
        Transform street;
        RenderObjects inkPass, streetPass;
        bool hasInk;
        Camera foreground;
        Material clearDepth;
        GameObject depthQuad;
        internal Camera GameplayCamera => foreground;
        int originalMask;
        bool mobileGekkou, originalShadows, originalOcclusion;
        internal bool MobileGekkou => mobileGekkou;
        internal bool UsePostProcessing => !mobileGekkou;
        VolumeFrameworkUpdateMode? originalVolumes;
        float[] originalDistances;
        readonly HashSet<Mesh> streetMeshes = new();
        Material openSea, reflectedSky;
        GekkouWaterPass waterPass;
        UniversalAdditionalCameraData eyeData;
        float skyExposure;
        Camera activeEye;
        Color originalBackground;
        CameraClearFlags originalClear;
        bool solidSky;
        static readonly int SkyCube = Shader.PropertyToID("_Tex");
        static readonly int SkyRotation = Shader.PropertyToID("_Rotation");
        static readonly int Exposure = Shader.PropertyToID("_Exposure");
        static readonly int WaterSky = Shader.PropertyToID("_WaterSky");
        static readonly int SkyParams = Shader.PropertyToID("_SkyParams");

        internal void Prepare(Transform root, bool mobile)
        {
            foreach (var _ in PrepareSteps(root, mobile)) { }
        }

        internal IEnumerable<int> PrepareSteps(Transform root, bool mobile)
        {
            int visited = 0;
            mobileGekkou = mobile && root.name == "GekkouPerformance";
            if (mobileGekkou)
            {
                var shader = Resources.Load<Shader>("Freeman/GekkouGameplayDepth");
                if (shader && shader.isSupported) clearDepth = new Material(shader);

                // The performance is scenery only. Gameplay uses its own chart
                // coordinates and hand samples, independent of the set's colliders.
                foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                {
                    collider.enabled = false;
                    if (++visited % 64 == 0) yield return 0;
                }
                yield return 0;
            }
            var materials = new List<Material>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (++visited % 32 == 0) yield return 0;
                // Even an Overlay-queue screen rush belongs behind the notes.
                // Preserve the relative order of the set's transparent effects.
                if (clearDepth) renderer.sortingOrder += 2 * DepthOrder;
                if (mobileGekkou)
                {
                    if (!hasInk)
                    {
                        renderer.GetSharedMaterials(materials);
                        foreach (var material in materials)
                            if (material && material.shader.name == "Freeman/Rome Ink") hasInk = true;
                    }
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    if (renderer.lightmapIndex >= 0) renderer.lightProbeUsage = LightProbeUsage.Off;
                }
                if (renderer.gameObject.layer != RomeOutline || SkipDetailOutline(renderer))
                    renderer.gameObject.layer = Scenery;
                if (renderer is MeshRenderer && renderer.sharedMaterial &&
                    renderer.sharedMaterial.shader.name == "Water System/SG_Water_Plane")
                    PrepareOpenWater(renderer);
            }
            if (mobileGekkou)
            {
                // Lift the unanimated opening key on the scene instance only.
                // The lobby and later acts use different directional lights.
                var sun = root.Find("Scene/Part1/Directional Light");
                if (sun && sun.TryGetComponent<Light>(out var key)) key.intensity *= 1.85f;

                // Keep the last mesh for the whole street, including sign plates,
                // railings and the steps behind the buildings.
                foreach (var path in new[] { "Scene/Part1/Grounds", "Scene/Part2" })
                {
                    var part = root.Find(path);
                    if (!part) continue;
                    foreach (var group in part.GetComponentsInChildren<LODGroup>(true))
                    {
                        KeepSilhouette(group);
                        if (++visited % 16 == 0) yield return 0;
                    }
                }

                street = root.Find("Scene/Part2/building");
                foreach (var step in BatchStreet(street)) yield return step;
            }
        }

        static void KeepSilhouette(LODGroup group)
        {
            var levels = group.GetLODs();
            int last = levels.Length - 1;
            if (last < 0 || levels[last].screenRelativeTransitionHeight == 0) return;
            // Some imported groups begin at 100% or contain equal thresholds.
            // Unity requires descending heights with room for the final zero.
            float ceiling = 1f;
            for (int i = 0; i < last; i++)
            {
                float height = Mathf.Clamp(levels[i].screenRelativeTransitionHeight,
                    (last - i) * .0001f, ceiling - .0001f);
                levels[i].screenRelativeTransitionHeight = height;
                ceiling = height;
            }
            levels[last].screenRelativeTransitionHeight = 0f;
            group.SetLODs(levels);
        }

        // The building subtree moves as a unit. Keep each lightmap and
        // outline layer separate, with local bounds for frustum culling.
        IEnumerable<int> BatchStreet(Transform street)
        {
            if (!street) yield break;
            const int vertexLimit = 48000;
            int visited = 0;
            var groups = new Dictionary<(Material material, int map, int layer, int section),
                List<(MeshRenderer source, CombineInstance part)>>();
            var inverse = street.worldToLocalMatrix;
            foreach (var renderer in street.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (++visited % 32 == 0) yield return 0;
                if (!renderer.enabled || !renderer.gameObject.activeSelf || renderer.isPartOfStaticBatch ||
                    renderer.HasPropertyBlock() || !renderer.TryGetComponent<MeshFilter>(out var filter)) continue;
                var mesh = filter.sharedMesh;
                if (!mesh || !mesh.isReadable || mesh.vertexCount > vertexLimit) continue;
                var materials = renderer.sharedMaterials;
                if (mesh.subMeshCount != materials.Length || materials.Length == 0 ||
                    System.Array.Exists(materials, m => !m || m.renderQueue > (int)RenderQueue.GeometryLast)) continue;

                int section = Mathf.RoundToInt(inverse.MultiplyPoint3x4(renderer.bounds.center).z / 24f);
                for (int i = 0; i < materials.Length; i++)
                {
                    var key = (materials[i], renderer.lightmapIndex, renderer.gameObject.layer, section);
                    if (!groups.TryGetValue(key, out var parts)) groups.Add(key, parts = new());
                    parts.Add((renderer, new CombineInstance {
                        mesh = mesh, subMeshIndex = i, transform = inverse * renderer.localToWorldMatrix,
                        lightmapScaleOffset = renderer.lightmapScaleOffset
                    }));
                }
                renderer.enabled = false;
            }

            // Bound each non-interruptible native combine. Upload once and discard
            // CPU copies immediately. Never batch the already combined set again.
            foreach (var (key, parts) in groups)
            {
                int first = 0;
                while (first < parts.Count)
                {
                    int end = first + 1, vertices = parts[first].part.mesh.vertexCount;
                    while (end < parts.Count && vertices + parts[end].part.mesh.vertexCount <= vertexLimit)
                        vertices += parts[end++].part.mesh.vertexCount;
                    // Copying a single intact renderer saves no draw call. Keep its shared GPU mesh.
                    if (end == first + 1 && parts[first].part.mesh.subMeshCount == 1)
                    {
                        parts[first++].source.enabled = true;
                        if (++visited % 32 == 0) yield return 0;
                        continue;
                    }
                    var batch = new CombineInstance[end - first];
                    for (int i = 0; i < batch.Length; i++) batch[i] = parts[first++].part;
                    var mesh = new Mesh { name = "Gekkou street" };
                    streetMeshes.Add(mesh);
                    mesh.CombineMeshes(batch, true, true, key.map >= 0);
                    mesh.UploadMeshData(true);
                    var section = new GameObject(mesh.name) { layer = key.layer };
                    section.transform.SetParent(street, false);
                    section.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = section.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = key.material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    renderer.lightmapIndex = key.map;
                    if (key.map >= 0)
                    {
                        renderer.lightmapScaleOffset = new Vector4(1, 1, 0, 0);
                        renderer.lightProbeUsage = LightProbeUsage.Off;
                    }
                    yield return 0;
                }
                parts.Clear();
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
                        openSea.CopyMatchingPropertiesFromMaterial(source);
                    }
                }
                if (openSea)
                {
                    surface.sharedMaterial = openSea;
                    waterPass ??= new GekkouWaterPass(Scenery, openSea);
                    waterPass.AddSurface(surface);
                    // The pass captures only scenery. Never request full eye copies.
                    if (surface.GetComponent("WaterSurfaceCameraInputs") is Behaviour copies)
                        copies.enabled = false;
                    return;
                }
            }

            // Preserve the existing imported-material fallback and overlay path.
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

        // SkyboxEvents samples the clip before this call. Exposure may change
        // on the same sky instance during the transition into the white tree.
        internal void SyncWaterSky()
        {
            if (!openSea) return;
            var sky = RenderSettings.skybox;
            float exposure = sky && sky.HasProperty(Exposure) ? sky.GetFloat(Exposure) : 0f;
            if (sky == reflectedSky && exposure == skyExposure) return;
            reflectedSky = sky;
            skyExposure = exposure;
            var cube = sky && sky.HasProperty(SkyCube) ? sky.GetTexture(SkyCube) as Cubemap : null;
            float angle = sky && sky.HasProperty(SkyRotation) ? sky.GetFloat(SkyRotation) * Mathf.Deg2Rad : 0f;
            // The opening and street use uniform cubemaps. White tree fades
            // all the way to black. Keep sampling the actual sky during fades.
            Color? solid = null;
            if (cube && (exposure == 0f || cube.name == "Black")) solid = Color.black;
            else if (cube && cube.name == "White" && sky.name == "Sky_White" && exposure >= 1f) solid = Color.white;
            SetSolidSky(solid);
            openSea.SetTexture(WaterSky, cube);
            openSea.SetVector(SkyParams, new Vector4(Mathf.Cos(angle), Mathf.Sin(angle), cube ? exposure : 0f, 0f));
        }

        void SetSolidSky(Color? color)
        {
            if (!activeEye || (!solidSky && !color.HasValue)) return;
            solidSky = color.HasValue;
            activeEye.backgroundColor = color ?? originalBackground;
            activeEye.clearFlags = solidSky ? CameraClearFlags.SolidColor : originalClear;
        }

        // Submit one material per frame before the song is scheduled.
        // The renderer bounds intersect the frustum but its vertices stay behind
        // both eyes. No extra camera, eye-buffer copy or visible scene activation.
        internal IEnumerable<int> PrepareSeaDraws(Transform root, Camera camera)
        {
            if (!openSea || !camera) yield break;
            var probe = new GameObject("Gekkou shader warmup", typeof(MeshFilter), typeof(MeshRenderer));
            var filter = probe.GetComponent<MeshFilter>();
            var draw = probe.GetComponent<MeshRenderer>();
            var keyword = new LocalKeyword(openSea.shader, "_SUBMERGED");
            bool submerged = openSea.IsKeywordEnabled(keyword);
            try
            {
                probe.transform.SetParent(camera.transform, false);
                probe.transform.localPosition = Vector3.back;
                draw.shadowCastingMode = ShadowCastingMode.Off;
                draw.allowOcclusionWhenDynamic = false;
                draw.lightProbeUsage = LightProbeUsage.Off;
                draw.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                var seen = new HashSet<Material>();
                foreach (var path in new[] { "Scene/Part3", "Scene/Part4" })
                {
                    var part = root.Find(path);
                    if (!part) continue;
                    foreach (var source in part.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var material = source.sharedMaterial;
                        if (!material || (material != openSea && material.shader.name != "Freeman/White Petals" &&
                            material.shader.name != "Freeman/Unlit Emission")) continue;
                        if (!source.TryGetComponent<MeshFilter>(out var shape)) continue;
                        var mesh = shape.sharedMesh;
                        if (!mesh || mesh.subMeshCount == 0 || mesh.GetIndexCount(0) == 0 || !seen.Add(material)) continue;

                        filter.sharedMesh = mesh;
                        draw.sharedMaterial = material;
                        float radius = mesh.bounds.center.magnitude + mesh.bounds.extents.magnitude;
                        probe.transform.localScale = Vector3.one * (.05f / (1f + radius));
                        draw.bounds = new Bounds(camera.transform.position, Vector3.one * 4);
                        if (material == openSea) openSea.SetKeyword(keyword, false);
                        yield return WaitForDraw;
                        if (material != openSea) continue;
                        openSea.SetKeyword(keyword, true);
                        yield return WaitForDraw;
                        openSea.SetKeyword(keyword, submerged);
                    }
                }
            }
            finally
            {
                if (openSea) openSea.SetKeyword(keyword, submerged);
                if (probe)
                {
                    probe.SetActive(false);
                    Object.Destroy(probe);
                }
            }
        }

        internal const int WaitForDraw = 1;

        internal void Release()
        {
            foreach (var mesh in streetMeshes) if (mesh) Object.Destroy(mesh);
            streetMeshes.Clear();
            if (clearDepth) Object.Destroy(clearDepth);
            clearDepth = null;
            waterPass = null;
            if (openSea) Object.Destroy(openSea);
            openSea = reflectedSky = null;
        }

        void AddDepthClear(Camera eye)
        {
            // All gameplay here (including the ice shells) is transparent-queue.
            // Reset depth once between the set and the first gameplay renderer,
            // keeping depth tests *within* gameplay intact for both eyes.
            depthQuad = new GameObject("Gekkou gameplay depth") { layer = Scenery };
            depthQuad.transform.SetParent(eye.transform, false);
            depthQuad.transform.localPosition = Vector3.forward;
            depthQuad.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var renderer = depthQuad.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = clearDepth;
            renderer.sortingOrder = DepthOrder;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        // The two outline passes are independent. The art tool's ink shader
        // is optional, and only the second act uses the building hull.
        void BeginSetCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != activeEye) return;
            waterPass?.Prepare(camera, eyeData);
            if (inkPass) inkPass.SetActive(false);
            if (streetPass && street && !street.gameObject.activeInHierarchy) streetPass.SetActive(false);
        }

        void EndSetCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != activeEye) return;
            if (inkPass) inkPass.SetActive(true);
            if (streetPass) streetPass.SetActive(true);
        }

        internal bool Show(Camera eye, UniversalAdditionalCameraData data)
        {
            if (data.renderType != CameraRenderType.Base || data.cameraStack == null) return false;
            originalMask = eye.cullingMask;
            if (mobileGekkou)
            {
                activeEye = eye;
                eyeData = data;
                if (UniversalRenderPipeline.asset)
                {
                    foreach (var renderer in UniversalRenderPipeline.asset.rendererDataList)
                    {
                        if (!renderer) continue;
                        foreach (var feature in renderer.rendererFeatures)
                        {
                            if (feature is not RenderObjects pass || !pass.isActive) continue;
                            if (!hasInk && pass.name == "Rome Ink Outline") inkPass = pass;
                            if (street && pass.name == "Part2 Building Outline") streetPass = pass;
                        }
                    }
                    RenderPipelineManager.beginCameraRendering += BeginSetCamera;
                    RenderPipelineManager.endCameraRendering += EndSetCamera;
                }
                originalBackground = eye.backgroundColor;
                originalClear = eye.clearFlags;
                reflectedSky = null;
                skyExposure = float.NaN;
                originalOcclusion = eye.useOcclusionCulling;
                eye.useOcclusionCulling = false;
                // Post-processing is off for this set. Reuse a local stack
                // instead of blending volumes on every camera render. URP
                // cannot create that stack until its first initialization.
                if (VolumeManager.instance.isInitialized && data.requiresVolumeFrameworkUpdate)
                {
                    originalVolumes = eye.GetVolumeFrameworkUpdateMode();
                    eye.SetVolumeFrameworkUpdateMode(VolumeFrameworkUpdateMode.ViaScripting);
                }
                originalShadows = data.renderShadows;
                data.renderShadows = false;
                originalDistances = eye.layerCullDistances;
                var distances = (float[])originalDistances.Clone();
                // The two layers share facades. A short, camera-aligned
                // cutoff made roofs and windows pop independently on turns.
                // Zero uses the original far plane, including under load.
                distances[Scenery] = distances[RomeOutline] = 0;
                eye.layerCullDistances = distances;
            }
            if (clearDepth)
            {
                eye.cullingMask = originalMask | Background;
                AddDepthClear(eye);
                return true;
            }
            var child = new GameObject("Freeman gameplay");
            child.SetActive(false);
            child.transform.SetParent(eye.transform, false);
            foreground = child.AddComponent<Camera>();
            foreground.CopyFrom(eye);
            if (mobileGekkou) foreground.layerCullDistances = originalDistances;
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
            data.cameraStack.Add(foreground);
            child.SetActive(true);
            return true;
        }

        internal void Hide(Camera eye, UniversalAdditionalCameraData data)
        {
            if (!foreground && !depthQuad) return;
            if (mobileGekkou)
            {
                SetSolidSky(null);
                RenderPipelineManager.beginCameraRendering -= BeginSetCamera;
                RenderPipelineManager.endCameraRendering -= EndSetCamera;
                EndSetCamera(default, activeEye);
                inkPass = streetPass = null;
                activeEye = null;
                eyeData = null;
                if (eye)
                {
                    eye.layerCullDistances = originalDistances;
                    eye.useOcclusionCulling = originalOcclusion;
                }
                if (originalVolumes.HasValue && eye && data)
                    eye.SetVolumeFrameworkUpdateMode(originalVolumes.Value);
                originalVolumes = null;
                if (data) data.renderShadows = originalShadows;
            }
            if (eye) eye.cullingMask = originalMask;
            if (depthQuad)
            {
                depthQuad.SetActive(false);
                Object.Destroy(depthQuad);
                depthQuad = null;
                return;
            }
            if (data) data.cameraStack?.Remove(foreground);
            foreground.enabled = false;
            Object.Destroy(foreground.gameObject);
            foreground = null;
        }
    }
}
