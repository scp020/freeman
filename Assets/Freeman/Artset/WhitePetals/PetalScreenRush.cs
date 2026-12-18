using UnityEngine;
using UnityEngine.Events;
using Random = Unity.Mathematics.Random;

namespace Freeman
{
    // The particle system only batches the meshes. World-space motion has a single owner.
    [ExecuteAlways, DefaultExecutionOrder(200), DisallowMultipleComponent, RequireComponent(typeof(ParticleSystem))]
    public sealed class PetalScreenRush : MonoBehaviour, IPerformanceCamera
    {
        [Tooltip("留空时跟随 Main Camera。VR 使用双眼近平面合并范围。")]
        public Camera targetCamera;
        void IPerformanceCamera.UseCamera(Camera camera) => targetCamera = camera;
        [Tooltip("可选世界空间发射中心。不指定时从相机前方分批生成。")]
        public Transform source;
        [Range(64, 3000)] public int count = 480;
        public int seed = 4212;
        [Min(.1f)] public float spawnDistance = 2.6f;
        [Min(0), Tooltip("远处发射点沿相机视线投影到此距离（米），保持来向。0 使用原始世界坐标。")]
        public float maxSourceDistance;
        [Min(.01f), Tooltip("到达目标点附近后锁定当前速度，单位为米。")]
        public float releaseDistance = .14f;
        [Tooltip("切换前后短暂用白色填满花瓣间的空隙。")]
        public bool fillGaps = true;
        [HideInInspector] public MeshRenderer backing;
        [Range(.1f, 3)] public float sizeMultiplier = 1;
        [Header("Timing")]
        [Min(.3f), Tooltip("从开始到切换的秒数。加速度按出生距离和预计抵达时间计算。")]
        public float cutTime = 1;
        public bool playOnEnable = true;
        [Tooltip("勾选后在 Animation 中将 Playback Time 从 0 线性打到 1.6 × Cut Time。")]
        public bool manualTime;
        [Min(0)] public float playbackTime;
        [Tooltip("到达切换时刻调用一次，仅在运行时触发。")]
        public UnityEvent onCovered = new UnityEvent();

        struct Petal
        {
            public Vector2 uv;
            public Vector3 position, velocity, spin, rotation, arc;
            public float birth, acceleration, size, inverseFlight;
            public bool released;
        }

        struct PlaneFrame
        {
            public Vector3 origin, right, up, normal;
            public Vector3 At(Vector2 uv) => origin + right * uv.x + up * uv.y;
        }

        readonly Vector3[] corners = new Vector3[4];
        static readonly int Opacity = Shader.PropertyToID("_Opacity");
        MaterialPropertyBlock properties;
        ParticleSystem systemSource;
        Camera mainCamera;
        Petal[] petals;
        ParticleSystem.Particle[] draw;
        float elapsed;
        bool running, covered, initialized;
        public float Duration => 1.6f * cutTime;

        void OnEnable()
        {
            systemSource = GetComponent<ParticleSystem>();
            running = playOnEnable;
            ResetFlight();
        }

        void OnDisable()
        {
            if (systemSource) systemSource.Clear(false);
            if (backing)
            {
                backing.forceRenderingOff = true;
                backing.SetPropertyBlock(null);
                backing.ResetBounds();
            }
        }

        public void Replay()
        {
            if (!isActiveAndEnabled) return;
            manualTime = false;
            running = true;
            ResetFlight();
        }

        void ResetFlight()
        {
            SetFill(0);
            elapsed = 0;
            covered = initialized = false;
            systemSource.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        void SetFill(float alpha)
        {
            if (!backing) return;
            backing.forceRenderingOff = alpha <= 0;
            if (alpha <= 0) return;
            properties ??= new MaterialPropertyBlock();
            properties.SetFloat(Opacity, alpha);
            backing.SetPropertyBlock(properties);
        }

        void LateUpdate()
        {
            if (manualTime) Sample(playbackTime);
            else if (Application.IsPlaying(gameObject) && running)
                Sample(elapsed + Time.deltaTime);
        }

        // Keep UVs stable. Rebuild only the world-space near plane as the head moves.
        PlaneFrame NearPlane(Camera cam)
        {
            float z = cam.nearClipPlane;
            var view = cam.transform;
            var rect = new Rect(0, 0, 1, 1);
            if (!cam.stereoEnabled)
            {
                cam.CalculateFrustumCorners(rect, z, Camera.MonoOrStereoscopicEye.Mono, corners);
                return new PlaneFrame {
                    origin = view.position + view.rotation * corners[0], normal = view.forward,
                    right = view.rotation * (corners[3] - corners[0]),
                    up = view.rotation * (corners[1] - corners[0])
                };
            }

            // Use one shared cloud for both eyes, including IPD and asymmetric projections.
            var lo = Vector2.positiveInfinity;
            var hi = Vector2.negativeInfinity;
            for (int i = 0; i < 2; i++)
            {
                var eye = (Camera.StereoscopicEye)i;
                cam.CalculateFrustumCorners(rect, z, i == 0 ? Camera.MonoOrStereoscopicEye.Left :
                    Camera.MonoOrStereoscopicEye.Right, corners);
                var toHead = view.worldToLocalMatrix * cam.GetStereoViewMatrix(eye).inverse;
                foreach (var v in corners)
                {
                    Vector2 p = toHead.MultiplyPoint3x4(new Vector3(v.x, v.y, -v.z));
                    lo = Vector2.Min(lo, p);
                    hi = Vector2.Max(hi, p);
                }
            }
            return new PlaneFrame {
                origin = view.TransformPoint(lo.x, lo.y, z), normal = view.forward,
                right = view.right * (hi.x - lo.x), up = view.up * (hi.y - lo.y)
            };
        }

        void Initialize()
        {
            if (petals == null || petals.Length != count)
            {
                petals = new Petal[count];
                draw = new ParticleSystem.Particle[count];
                var main = systemSource.main;
                if (main.maxParticles < count) main.maxParticles = count;
            }
            var rng = Random.CreateFromIndex((uint)seed % uint.MaxValue);
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count * 1.5f));
            int rows = Mathf.CeilToInt((float)count / columns);
            for (int i = 0; i < count; i++)
            {
                // Stratified jitter avoids a dense centre and empty corners.
                int row = i / columns;
                int width = Mathf.Min(columns, count - row * columns);
                Vector2 uv = new Vector2((i % columns + rng.NextFloat()) / width,
                    (row + rng.NextFloat()) / rows);
                petals[i] = new Petal {
                    uv = uv,
                    birth = rng.NextFloat(0, .34f) * cutTime,
                    spin = rng.NextFloat3(-230, 230), rotation = rng.NextFloat3(0, 360)
                };
            }
            initialized = true;
        }

        void Spawn(ref Petal p, int index, PlaneFrame plane, Vector3 sourceCenter)
        {
            var rng = Random.CreateFromIndex((uint)(seed + 7919 * (index + 1)) % uint.MaxValue);
            Vector3 target = plane.At(p.uv);
            Vector3 center = source ? sourceCenter : plane.At(Vector2.one * .5f)
                + plane.normal * (spawnDistance * rng.NextFloat(.82f, 1.18f));
            p.position = center + plane.right.normalized * (spawnDistance * rng.NextFloat(-1.42f, .55f))
                + plane.up.normalized * (spawnDistance * rng.NextFloat(-.6f, .55f));
            float arrival = cutTime * (1.078f + .11f * (p.uv.x - .5f) + rng.NextFloat(-.105f, .105f) + (index % 9 == 0 ? .19f : 0));
            float flight = arrival - p.birth;
            if (source && maxSourceDistance > 0)
            {
                // A round plume spreads from the projected source, then converges
                // on each eye-plane target. Leave the guided simulation untouched.
                var disk = (Vector2)rng.NextFloat2Direction() * rng.NextFloat();
                Vector3 spread = plane.right.normalized * disk.x + plane.up.normalized * disk.y;
                p.position = center + spread * (spawnDistance * .15f);
                p.arc = spread * (spawnDistance * 1.5f);
                p.inverseFlight = 1f / flight;
            }
            p.acceleration = 2 * Vector3.Distance(p.position, target) / (flight * flight);
            p.size = rng.NextFloat(.15f, .26f) * Mathf.Sqrt(plane.right.magnitude * plane.up.magnitude / .23f);
        }

        static void Advance(ref Petal p, Vector3 target, Vector3 normal, float dt, float radius)
        {
            Vector3 delta = target - p.position;
            float distance = delta.magnitude;
            if (distance <= radius || Vector3.Dot(delta, normal) >= 0) p.released = true;
            if (p.released)
            {
                p.position += p.velocity * dt;
                return;
            }
            Vector3 acceleration = delta * (p.acceleration / distance);
            Vector3 step = (p.velocity + acceleration * (.5f * dt)) * dt;
            // Check the swept segment as well, so a low frame rate cannot skip the release.
            float along = Mathf.Clamp01(Vector3.Dot(delta, step) / Mathf.Max(step.sqrMagnitude, 1e-12f));
            if ((delta - step * along).sqrMagnitude <= radius * radius ||
                Vector3.Dot(delta - step, normal) >= 0) p.released = true;
            p.position += step;
            p.velocity += acceleration * dt;
        }

        void Sample(float time)
        {
            time = Mathf.Clamp(time, 0, Duration);
            if (time < elapsed || (initialized && petals.Length != count))
            {
                // Scrubbing back within the reveal must not trigger a second scene switch.
                bool keepCut = covered && time >= cutTime;
                ResetFlight();
                covered = keepCut;
            }
            if (time == elapsed) return;
            if (!targetCamera && (!mainCamera || !mainCamera.isActiveAndEnabled)) mainCamera = Camera.main;
            var cam = targetCamera ? targetCamera : mainCamera;
            if (!cam) return;
            // A long frame can jump over the entire opaque interval. Show the cut
            // pose for this render, then resume the supplied animation clock.
            bool crossing = !covered && time >= cutTime;
            if (crossing && fillGaps && backing && Application.IsPlaying(gameObject))
                time = cutTime;
            if (!initialized) Initialize();
            var plane = NearPlane(cam);
            // Keep distant sources on their original sightline without crossing the
            // entire near field in one frame. Only newly spawned petals use this point.
            Vector3 sourceCenter = source ? source.position : default;
            if (source && maxSourceDistance > 0)
            {
                var eye = cam.transform.position;
                sourceCenter = eye + Vector3.ClampMagnitude(sourceCenter - eye, maxSourceDistance);
            }
            // Smoothly fill any gaps from head movement, without steering released petals.
            float alpha = fillGaps ? Mathf.SmoothStep(0, 1,
                (.14f - Mathf.Abs(time / cutTime - 1)) / .1f) : 0;
            if (backing && alpha > 0) backing.bounds = new Bounds(cam.transform.position, Vector3.one * 10);
            SetFill(alpha);
            float growth = Mathf.SmoothStep(.42f, 1, (time / cutTime - .48f) / .52f);
            float scale = growth * sizeMultiplier * Mathf.SmoothStep(0, 1, (Duration - time) / (.18f * cutTime));
            int visible = 0;
            for (int i = 0; i < petals.Length; i++)
            {
                ref Petal p = ref petals[i];
                float age = time - p.birth;
                if (age <= 0) continue;
                if (elapsed <= p.birth) Spawn(ref p, i, plane, sourceCenter);
                float dt = Mathf.Min(age, time - elapsed);
                Vector3 target = plane.At(p.uv);
                int steps = Mathf.Clamp(Mathf.CeilToInt(dt * 90), 1, 180);
                for (int j = 0; j < steps; j++)
                    Advance(ref p, target, plane.normal, dt / steps, releaseDistance);
                float size = scale * p.size * Mathf.SmoothStep(0, 1, age / (.15f * cutTime));
                if (size <= 0 || Vector3.Dot(p.position - target, plane.normal) < -.6f * size) continue;
                Vector3 drawPosition = p.position;
                if (p.inverseFlight > 0)
                {
                    float t = Mathf.Min(1, age * p.inverseFlight);
                    // Ease out the last portion so the arc meets the release velocity.
                    float end = Mathf.Min(1, (1 - t) * 10f);
                    drawPosition += p.arc * (4f * t * (1 - t) * end * (2 - end));
                }
                draw[visible++] = new ParticleSystem.Particle {
                    position = drawPosition, rotation3D = p.rotation + p.spin * age,
                    startSize = size, startColor = Color.white, startLifetime = 2, remainingLifetime = 1,
                    randomSeed = (uint)(i + 1)
                };
            }
            systemSource.SetParticles(draw, visible);
            elapsed = time;
            if (time >= Duration) running = false;
            if (crossing)
            {
                covered = true;
                if (Application.IsPlaying(gameObject)) onCovered.Invoke();
            }
        }
    }
}
