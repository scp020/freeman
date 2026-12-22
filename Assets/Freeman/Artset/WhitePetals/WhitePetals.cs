using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Freeman
{
    // One dynamic mesh, with the emitter origin at the bottom centre of the box.
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed partial class WhitePetals : MonoBehaviour, IWhitePetals
    {
        [Range(1, 2048)] public int count = 320;
        public int seed = 37;
        [Tooltip("局部空间覆盖范围（米），原点位于底面中心")]
        public Vector3 volume = new Vector3(12, 6, 12);
        [Tooltip("花瓣长度范围（米）")]
        public Vector2 lengths = new Vector2(.045f, .115f);
        [Tooltip("局部空间风速（米/秒）")]
        public Vector3 wind = new Vector3(1.05f, .08f, .32f);
        [Range(0, 3)] public float gust = .75f;
        [Range(0, 12)] public float gravity = 2.3f;
        [Range(0, 12)] public float faceDrag = 5.5f;
        [Range(0, 3)] public float edgeDrag = .68f;
        [Range(0, 4)] public float spin = 1;
        [Range(0, 2)] public float speed = 1;
        [Range(0, 1)] public float density = 1;

        [Header("Playback")]
        public TextAsset bakedClip;
        public bool useBaked;
        [Tooltip("循环时各片错开起点，在接缝处单独淡入淡出。关闭时保留原始模拟的时间顺序。")]
        public bool loop = true;
        [Tooltip("勾选后用 Playback Time 或 SetTime 驱动，适合 Animation 和谱面时钟。")]
        public bool manualTime;
        [Min(0)] public float playbackTime;

        [Header("Distance LOD")]
        public bool enableLOD = true;
        [Tooltip("默认使用 Main Camera，VR 建议指定头显的中心视点。")]
        public Transform lodTarget;
        [Min(0)] public float nearDistance = 5;
        [Min(.1f)] public float cullDistance = 18;
        [Range(0, 1)] public float farDensity = .45f;
        public bool Paused { get; set; }
        public int NearCount { get; private set; }
        public int FarCount { get; private set; }

        // A curled, slightly notched blade. XZ is the blade plane and +Y its face.
        static readonly float3[] Shape = {
            new(0, -.045f, .04f),
            new(0, .026f,-.51f), new(-.15f,.023f,-.33f), new(-.29f,.066f,-.09f),
            new(-.34f,.105f,.13f), new(-.29f,.119f,.33f), new(-.19f,.097f,.46f),
            new(-.066f,.079f,.49f), new(.008f,.059f,.394f), new(.104f,.062f,.475f),
            new(.235f,.069f,.413f), new(.325f,.055f,.23f), new(.32f,.029f,.02f),
            new(.24f,.008f,-.20f), new(.095f,.015f,-.395f)
        };

        struct Petal
        {
            public float3 position, velocity;
            public quaternion rotation;
            public float spinRate, tumble, phase, size, width, opacity;
        }

        struct Vertex
        {
            public float3 position;
            public Color32 color;
        }

        NativeArray<Petal> particles;
        NativeArray<Vertex> vertices;
        NativeArray<float3> shape;
        NativeArray<ushort> indices;
        NativeArray<int2> drawCounts;
        Mesh mesh;
        MeshFilter filter;
        int currentSeed;
        float clock;
        double playhead;
        Vector3 lastVolume;
        bool wasBaked;
        int sampledFrame = -1;
        float elapsed;

        void OnEnable()
        {
            playhead = math.max(0, playbackTime);
            elapsed = 0;
            Simulate(0);
        }

        void LateUpdate()
        {
            bool playing = Application.IsPlaying(gameObject);
            if (playing && sampledFrame == Time.frameCount && manualTime && wasBaked) return;
            elapsed += playing && !Paused ? Time.deltaTime : 0;
            // Distant emitters can reuse their mesh for one frame. Accumulate
            // simulation time, but never let batching push us over the step cap.
            if (playing && !Paused && NearCount == 0 && elapsed < .05f &&
                GekkouBudget.PetalLevel(gameObject.scene.handle) >= 2 && (Time.frameCount + seed) % 2 != 0) return;
            Simulate(elapsed);
            elapsed = 0;
        }

        // Absolute time is independent of speed. Keep sampling while paused so LOD follows the head.
        public void SetTime(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds > float.MaxValue) return;
            elapsed = 0;
            sampledFrame = Time.frameCount;
            manualTime = true;
            playbackTime = (float)System.Math.Max(0, seconds);
            Simulate(0);
        }

        public void ResumePlayback()
        {
            manualTime = false;
            sampledFrame = -1;
        }

        public void SetLOD(bool enabled, Transform viewer = null)
        {
            enableLOD = enabled;
            lodTarget = viewer;
            Simulate(0);
        }

        static void Initialize(NativeArray<Petal> petals, float3 box, int seed, float3 wind)
        {
            var rng = Unity.Mathematics.Random.CreateFromIndex(unchecked((uint)seed) % uint.MaxValue);
            for (int i = 0; i < petals.Length; i++)
            {
                petals[i] = new Petal {
                    position = rng.NextFloat3() * box,
                    velocity = (float3)wind + rng.NextFloat3(-.32f, .32f) + new float3(0,-.68f,0),
                    rotation = rng.NextQuaternionRotation(),
                    spinRate = rng.NextFloat(1.1f, 4.3f) * (rng.NextBool() ? 1 : -1),
                    tumble = rng.NextFloat(1.25f, 3.55f) * (rng.NextBool() ? 1 : -1),
                    phase = rng.NextFloat(0, 2 * math.PI), size = rng.NextFloat(),
                    width = rng.NextFloat(.72f, 1.12f), opacity = 1
                };
            }
        }

        void Allocate(int capacity)
        {
            Release();
            filter = GetComponent<MeshFilter>();
            particles = new NativeArray<Petal>(capacity, Allocator.Persistent);
            shape = new NativeArray<float3>(Shape, Allocator.Persistent);
            vertices = new NativeArray<Vertex>(capacity * Shape.Length, Allocator.Persistent);
            indices = new NativeArray<ushort>(capacity * (Shape.Length - 1) * 3, Allocator.Persistent);
            drawCounts = new NativeArray<int2>(1, Allocator.Persistent);
            mesh = new Mesh { name = "White Petals (dynamic)", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            mesh.SetVertexBufferParams(vertices.Length,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4));
            mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
            mesh.subMeshCount = 1;
            filter.sharedMesh = mesh;
        }

        Step PhysicsStep(NativeArray<Petal> data, float3 box, float3 oldBox, float time, float dt, int steps)
            => new Step {
                particles = data, box = box, oldBox = oldBox, time = time, delta = dt / steps,
                steps = steps, wind = wind, gust = gust, spin = spin, gravity = gravity,
                faceDrag = faceDrag, edgeDrag = edgeDrag
            };

        public void Simulate(float seconds)
        {
            if (isActiveAndEnabled) UpdateMesh(seconds);
        }

        // Prepare the baked emitter without enabling its scene or advancing
        // its local clock. OnEnable still samples the actual animated pose.
        void IWhitePetals.PrepareMesh()
        {
            if (!mesh && enabled && TryClip(out _)) UpdateMesh(0);
        }

        void IWhitePetals.ReleaseMesh() => Release();

        void UpdateMesh(float seconds)
        {
            int capacity = Mathf.Clamp(count, 1, 2048);
            float3 box = math.max((float3)volume, .1f);
            bool baked = TryClip(out var clip);
            bool allocate = !mesh || particles.Length != capacity;
            if (allocate) Allocate(capacity);
            if (allocate || currentSeed != seed || wasBaked != baked)
            {
                Initialize(particles, box, seed, wind);
                currentSeed = seed;
                lastVolume = box;
                clock = 0;
                playhead = math.max(0, playbackTime);
                wasBaked = baked;
            }

            float dt = math.max(seconds, 0) * math.clamp(speed, 0, 2);
            if (baked)
            {
                if (manualTime || (!Application.IsPlaying(gameObject) && seconds == 0))
                    playhead = math.max(0, playbackTime);
                else playhead += dt;
            }
            else
            {
                // Cap catch-up after a headset pause. Substeps keep drag stable at low FPS.
                dt = math.min(dt, .1f * math.clamp(speed, 0, 2));
                if (dt > 0 || math.any(box != (float3)lastVolume))
                    PhysicsStep(particles, box, lastVolume, clock, dt, math.max(1, (int)math.ceil(dt * 60))).Run();
                clock += dt;
            }
            lastVolume = box;
            float2 sizes = math.clamp((float2)lengths, .001f, 1);
            var bounds = new Bounds(new Vector3(0, box.y * .5f, 0), lastVolume + Vector3.one * math.cmax(sizes) * 1.5f);
            Transform viewer = enableLOD ? lodTarget : null;
            if (enableLOD && !viewer)
            {
                Camera cam = Camera.main;
                if (cam) viewer = cam.transform;
            }
            float near = math.max(0, nearDistance);
            float far = math.max(near + .1f, cullDistance);
            Vector3 eye = viewer ? viewer.position : default;
            Matrix4x4 world = transform.localToWorldMatrix;
            float active = capacity * math.saturate(density);
            if (active <= 0 || (viewer && Outside(bounds, world, eye, far)))
            {
                Upload(default, bounds);
                return;
            }
            if (baked) Sample(clip, box, active);
            new Draw {
                particles = particles, vertices = vertices, shape = shape, indices = indices,
                counts = drawCounts, box = box, sizes = sizes, active = active,
                lod = viewer != null, world = world, eye = eye, near = near, far = far,
                farDensity = math.saturate(farDensity) * (GekkouBudget.PetalLevel(gameObject.scene.handle) == 5 ? .7f : 1)
            }.Run();
            Upload(drawCounts[0], bounds);
        }

        static bool Outside(Bounds bounds, Matrix4x4 world, Vector3 eye, float far)
        {
            // Conservative world bounds, including non-uniform scale and rotated parents.
            float3 e = bounds.extents;
            float3x3 m = new float3x3((float4x4)world);
            float3 r = math.abs(m.c0)*e.x + math.abs(m.c1)*e.y + math.abs(m.c2)*e.z;
            float3 d = world.MultiplyPoint3x4(bounds.center) - eye;
            return math.lengthsq(math.max(0, math.abs(d) - r)) > far * far;
        }

        const int FarSides = 6;
        void Upload(int2 counts, Bounds bounds)
        {
            NearCount = counts.x;
            FarCount = counts.y;
            int indexCount = 3 * (NearCount * (Shape.Length - 1) + FarCount * FarSides);
            int vertexCount = indexCount / 3 + NearCount + FarCount;
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            if (indexCount > 0)
            {
                mesh.SetVertexBufferData(vertices, 0, 0, vertexCount, 0, flags);
                mesh.SetIndexBufferData(indices, 0, 0, indexCount, flags);
            }
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indexCount) {
                vertexCount = vertexCount, bounds = bounds
            }, flags);
            mesh.bounds = bounds;
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
        struct Step : IJob
        {
            public NativeArray<Petal> particles;
            public float3 box, oldBox, wind;
            public int steps;
            public float time, delta, gust, spin, gravity, faceDrag, edgeDrag;

            public void Execute()
            {
                float3 resize = box / oldBox;
                for (int i = 0; i < particles.Length; i++)
                {
                    Petal p = particles[i];
                    p.position *= resize;
                    for (int j = 0; j < steps && delta > 0; j++)
                    {
                        float t = time + j * delta;
                        float wave = math.sin(1.83f * t + p.phase + p.position.z * .63f);
                        float swirl = .85f * t + p.position.x * .57f + p.position.z * .31f;
                        math.sincos(swirl, out float s, out float c);
                        float3 air = wind + gust * new float3(c + .23f * wave, .36f * wave, s);
                        float3 omega = new float3(p.tumble + wave * 1.65f, p.spinRate, c * 1.5f);
                        float3 turn = omega * (.5f * delta * spin);
                        p.rotation = math.normalize(math.mul(p.rotation, new quaternion(new float4(turn, 1))));
                        float3 n = math.rotate(p.rotation, new float3(0, 1, 0));
                        float3 flow = air - p.velocity;
                        flow.y -= gravity * delta;
                        // Resolve relative air velocity into normal and tangent components.
                        // Implicit quadratic drag: broadside petals follow the wind fastest.
                        float vn = math.dot(flow, n);
                        float3 tangent = flow - n * vn;
                        float drag = delta * (1.2f - .4f * p.size);
                        p.velocity = air - tangent / (1 + drag * edgeDrag * math.length(tangent))
                            - n * (vn / (1 + drag * faceDrag * math.abs(vn)));
                        p.position += p.velocity * delta;
                        p.position -= math.floor(p.position / box) * box;
                    }
                    particles[i] = p;
                }
            }
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
        struct Draw : IJob
        {
            [ReadOnly] public NativeArray<Petal> particles;
            [ReadOnly] public NativeArray<float3> shape;
            [WriteOnly] public NativeArray<Vertex> vertices;
            [WriteOnly] public NativeArray<ushort> indices;
            [WriteOnly] public NativeArray<int2> counts;
            public float3 box, eye;
            public float4x4 world;
            public float2 sizes;
            public bool lod;
            public float near, far, farDensity, active;

            public void Execute()
            {
                int2 drawn = 0;
                int root = 0, index = 0;
                float3 origin = new float3(.5f, 0, .5f) * box;
                for (int i = 0; i < active; i++)
                {
                    Petal p = particles[i];
                    float3 center = p.position - origin;
                    float fade = math.saturate(active - i) * p.opacity;
                    bool simple = false;
                    if (lod)
                    {
                        float d = math.distance(math.transform(world, center), eye);
                        if (d >= far) continue;
                        if (d > near)
                        {
                            simple = true;
                            float band = math.min(2, (far - near) * .5f);
                            // Stable subset, independent of the draw order and eye movement.
                            float rank = (math.hash(new uint2((uint)i, 123)) >> 8) * (1f / 16777216);
                            if (rank >= farDensity) fade *= 1 - math.smoothstep(near, near + band, d);
                            fade *= 1 - math.smoothstep(far - band, far, d);
                        }
                    }
                    if (fade <= 0) continue;
                    int sides = simple ? FarSides : shape.Length - 1;
                    if (simple) drawn.y++; else drawn.x++;
                    float edge = math.cmin(math.min(p.position, box - p.position));
                    float scale = math.lerp(sizes.x, sizes.y, p.size) * math.smoothstep(0, .4f, edge)
                        * fade;
                    float3x3 basis = new float3x3(p.rotation);
                    float light = .62f + .38f * math.abs(basis.c1.y);
                    for (int k = 0; k <= sides; k++)
                    {
                        // Far contour uses points 1, 3, 5, 8, 10 and 12.
                        int point = simple && k > 0 ? 1 + (k - 1) * (shape.Length - 1) / FarSides : k;
                        float3 q = shape[point];
                        q.x *= p.width;
                        float value = light * (.88f + q.z * .22f + q.y * .75f);
                        // The fan centre is 1, the entire contour is 0. Alpha is
                        // free on this opaque mesh, so no extra UV stream is needed.
                        byte interior = k == 0 ? (byte)255 : (byte)0;
                        vertices[root + k] = new Vertex {
                            position = center + scale * math.mul(basis, q),
                            color = new Color32((byte)(255 * math.saturate(value)),
                                (byte)(255 * math.saturate(value)), (byte)(255 * math.saturate(value + .035f)), interior)
                        };
                    }
                    for (int k = 1; k <= sides; k++)
                    {
                        indices[index++] = (ushort)root;
                        indices[index++] = (ushort)(root + k);
                        indices[index++] = (ushort)(root + (k == sides ? 1 : k + 1));
                    }
                    root += sides + 1;
                }
                counts[0] = drawn;
            }
        }

        void OnDisable() => Release();
        void Release()
        {
            if (particles.IsCreated) particles.Dispose();
            if (vertices.IsCreated) vertices.Dispose();
            if (shape.IsCreated) shape.Dispose();
            if (indices.IsCreated) indices.Dispose();
            if (drawCounts.IsCreated) drawCounts.Dispose();
            NearCount = FarCount = 0;
            if (!mesh) return;
            if (filter && filter.sharedMesh == mesh) filter.sharedMesh = null;
            if (Application.IsPlaying(gameObject)) Destroy(mesh);
            else DestroyImmediate(mesh);
            mesh = null;
        }

        void OnDrawGizmosSelected()
        {
            var old = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.up * (volume.y * .5f), volume);
            Gizmos.matrix = old;
        }
    }
}
