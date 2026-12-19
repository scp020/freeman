using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.ParticleSystemJobs;

namespace Freeman
{
    /// <summary>Applies orientation-dependent air resistance after Unity's particle update.</summary>
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(ParticleSystem))]
    public sealed class PetalAirDrag : MonoBehaviour
    {
        [Tooltip("风速（米/秒），坐标系跟随 Particle System 的 Simulation Space")]
        public Vector3 wind = new Vector3(.72f, .06f, .18f);
        [Range(0, 3)] public float gust = .65f;
        [Range(0, 12)] public float faceDrag = 5.5f;
        [Range(0, 3)] public float edgeDrag = .68f;

        ParticleSystem systemSource;

        void OnEnable() => systemSource = GetComponent<ParticleSystem>();

        void OnParticleUpdateJobScheduled()
        {
            if (!isActiveAndEnabled || !systemSource) return;
            var main = systemSource.main;
            float dt = (main.useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime) * main.simulationSpeed;
            if (dt <= 0) return;
            Forces(math.min(.1f, dt)).Schedule(systemSource);
        }

        DragJob Forces(float dt) => new DragJob {
            dt = dt, wind = wind, gust = gust, faceDrag = faceDrag, edgeDrag = edgeDrag
        };

#if UNITY_EDITOR
        public void ApplyBakeDrag(ParticleSystem.Particle[] particles, int count, float dt)
        {
            var job = Forces(dt);
            for (int i = 0; i < count; i++)
            {
                ref var p = ref particles[i];
                p.velocity = job.Velocity(p.position, p.velocity, math.radians((float3)p.rotation3D),
                    p.startLifetime - p.remainingLifetime, p.randomSeed);
            }
        }
#endif

        [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
        struct DragJob : IJobParticleSystem
        {
            public float dt, gust, faceDrag, edgeDrag;
            public float3 wind;

            public void Execute(ParticleSystemJobData data)
            {
                var velocities = data.velocities;
                for (int i = 0; i < data.count; i++)
                {
                    float age = data.aliveTimePercent[i] / math.max(data.inverseStartLifetimes[i], .0001f);
                    velocities[i] = Velocity(data.positions[i], velocities[i], data.rotations[i], age, data.randomSeeds[i]);
                }
            }

            public float3 Velocity(float3 p, float3 velocity, float3 radians, float age, uint seed)
            {
                float phase = (seed & 65535u) * (2 * math.PI / 65536);
                float flutter = math.sin(1.83f * age + phase + p.z * .63f);
                math.sincos(.85f * age + p.x * .57f + p.z * .31f + phase, out float s, out float c);
                float3 air = wind + gust * new float3(c + .23f * flutter, .36f * flutter, s);

                // Mesh lies in XZ. Particle job rotations are in radians.
                float3 normal = math.rotate(quaternion.EulerZXY(radians), new float3(0, 1, 0));
                float3 flow = air - velocity;
                float vn = math.dot(flow, normal);
                float3 tangent = flow - normal * vn;
                return air - tangent / (1 + dt * edgeDrag * math.length(tangent))
                    - normal * (vn / (1 + dt * faceDrag * math.abs(vn)));
            }
        }
    }
}
