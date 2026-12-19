using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Freeman
{
    // Collect upcoming note heads during the normal stage pass. Never rely on
    // an active note renderer: the cue starts before the note itself appears.
    internal sealed class NoteEdgeGuide
    {
        // A fixed span for placing the markers, with an extra 10° before they light up.
        internal const int ViewHalfAngle = 40, TriggerHalfAngle = ViewHalfAngle + 10;
        static readonly float SinLimit = Mathf.Sin(TriggerHalfAngle * Mathf.Deg2Rad);
        static readonly float CosLimit = Mathf.Cos(TriggerHalfAngle * Mathf.Deg2Rad);
        internal const float AnchorFraction = 1f / 20, TriangleOpacity = .6f;
        internal const float CircumdiameterDegrees = 5, TriangleInsetDegrees = 4;
        internal const double FadeStart = 1.7, FadeComplete = 1.5;
        [System.Flags]
        internal enum Side { None = 0, Left = 1, Right = 2, Both = Left | Right }

        internal struct Frame
        {
            readonly double start, full;
            readonly Matrix4x4 view;
            internal float Left { get; private set; }
            internal float Right { get; private set; }
            internal Side Sides => (Left > 0 ? Side.Left : Side.None) | (Right > 0 ? Side.Right : Side.None);

            internal Frame(double noteLead, Matrix4x4 view)
            {
                start = FadeStart * noteLead;
                full = FadeComplete * noteLead;
                this.view = view;
                Left = Right = 0;
            }

            internal void Include(NoteState state, double until, Vector3 target)
            {
                if (start <= 0 || state != NoteState.Pending || until < 0 || until >= start ||
                    (Left >= 1 && Right >= 1)) return;

                // Compute each frame from song time. A later note cannot dim an
                // earlier one, and a side without any qualifying notes clears immediately.
                Side side = Outside(target);
                if (side == Side.None) return;
                float amount = until <= full ? 1 : (float)((start - until) / (start - full));
                if ((side & Side.Left) != 0) Left = Mathf.Max(Left, amount);
                if ((side & Side.Right) != 0) Right = Mathf.Max(Right, amount);
            }

            Side Outside(Vector3 target)
            {
                Vector3 headSpace = view.MultiplyPoint3x4(target);
                float lateral = Mathf.Abs(headSpace.x);
                // Unity camera space looks down -Z. Keep the boundary itself inside.
                if (lateral * CosLimit + headSpace.z * SinLimit <= .000001f) return Side.None;
                if (headSpace.z > 0 && lateral < .00001f) return Side.Both;
                return headSpace.x < 0 ? Side.Left : Side.Right;
            }
        }

        readonly Camera camera;
        Camera drawCamera;
        readonly Material material;
        readonly Mesh quads;
        readonly MeshRenderer overlay;
        readonly NoteEdgeLog log = new NoteEdgeLog();
        int drawFrame = -1;
        static readonly int SidesId = Shader.PropertyToID("_Sides");

        static readonly int LeftRayId = Shader.PropertyToID("_LeftRay");
        static readonly int RightRayId = Shader.PropertyToID("_RightRay");

        internal NoteEdgeGuide(Camera camera)
        {
            this.camera = camera;
            material = new Material(Resources.Load<Shader>("Freeman/NoteEdgeGuide"));
            float radius = Mathf.Tan(.5f * CircumdiameterDegrees * Mathf.Deg2Rad);
            material.SetFloat("_AnchorFraction", AnchorFraction);
            material.SetFloat("_RadiusTan", radius);
            material.SetFloat("_InsetTan", Mathf.Tan(TriangleInsetDegrees * Mathf.Deg2Rad));
            // Ink green (#0B4F3A). Premultiply once in the active working space.
            Color ink = new Color32(11, 79, 58, 255);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) ink = ink.linear;
            material.SetVector("_TriangleInk", new Vector4(ink.r, ink.g, ink.b, 1) * TriangleOpacity);
            // X selects the side. Z runs from the inner to the outer edge in the shader.
            quads = new Mesh
            {
                name = "Offscreen note markers",
                vertices = new[]
                {
                    new Vector3(-1,-1,1), new Vector3(-.5f,-1,0), new Vector3(-1,1,1), new Vector3(-.5f,1,0),
                    new Vector3(1,-1,1), new Vector3(.5f,-1,0), new Vector3(1,1,1), new Vector3(.5f,1,0)
                },
                triangles = new[] { 0,1,2, 2,1,3, 4,5,6, 6,5,7 }
            };
            quads.UploadMeshData(true);

            // Transparent sorting order precedes the material queue. Draw above
            // the ice rails, note heads and Hold cursor (orders 1, 2 and 3).
            var surface = new GameObject(quads.name);
            surface.transform.SetParent(camera.transform, false);
            surface.AddComponent<MeshFilter>().sharedMesh = quads;
            overlay = surface.AddComponent<MeshRenderer>();
            overlay.enabled = false;
            overlay.sharedMaterial = material;
            overlay.sortingOrder = 4;
            overlay.shadowCastingMode = ShadowCastingMode.Off;
            overlay.receiveShadows = false;
            overlay.allowOcclusionWhenDynamic = false;
            RenderPipelineManager.beginCameraRendering += BeforeCamera;
        }

        // A paused game can skip Draw, so never leave a stale marker visible.
        void BeforeCamera(ScriptableRenderContext context, Camera current)
        {
            if (!overlay) return;
            bool visible = current == drawCamera && drawFrame == Time.frameCount;
            if (overlay.enabled != visible) overlay.enabled = visible;
        }

        internal Frame BeginFrame(Transform stage, double noteLead)
        {
            log.Begin(camera);
            return new Frame(noteLead, camera.worldToCameraMatrix * stage.localToWorldMatrix);
        }

        internal void Draw(in Frame frame, Camera gameplayCamera = null)
        {
            // During a performance only the gameplay overlay draws the markers.
            drawCamera = gameplayCamera ? gameplayCamera : camera;
            log.Marker(frame.Sides);
            drawFrame = frame.Sides != Side.None ? Time.frameCount : -1;
            if (frame.Sides == Side.None) return;
            material.SetVector(SidesId, new Vector4(frame.Left, frame.Right, 0, 0));
            // Project directions at infinity so the same bearing is used in both eyes.
            Vector3 forward = camera.transform.forward * Mathf.Cos(ViewHalfAngle * Mathf.Deg2Rad);
            Vector3 right = camera.transform.right * Mathf.Sin(ViewHalfAngle * Mathf.Deg2Rad);
            material.SetVector(LeftRayId, forward - right);
            material.SetVector(RightRayId, forward + right);
        }

        internal void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            log.Marker(Side.None);
            log.Flush();
            if (overlay)
            {
                overlay.enabled = false;
                Object.Destroy(overlay.gameObject);
            }
            Object.Destroy(material);
            Object.Destroy(quads);
        }
    }
}
