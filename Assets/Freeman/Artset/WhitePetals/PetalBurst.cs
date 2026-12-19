using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.ParticleSystemJobs;

namespace Freeman
{
    [ExecuteAlways, DefaultExecutionOrder(-10), DisallowMultipleComponent, RequireComponent(typeof(ParticleSystem))]
    public sealed class PetalBurst : MonoBehaviour
    {
        [Range(0, 1), Tooltip("最低初速时保留的重力比例。1 表示全部使用 Main 的重力。")]
        public float slowGravityScale = .4f;
        [Range(.01f, 1), Tooltip("在 Start Speed 的最小值和最大值之间，达到此比例的初速使用完整重力。")]
        public float fullGravityAt = 2f / 3f;

        ParticleSystem emitter;
        void OnEnable()
        {
            emitter = GetComponent<ParticleSystem>();
            // Allocate Custom1 once. Unity keeps it with each particle and clears it on birth.
            if (!emitter.customData.enabled)
                emitter.SetCustomParticleData(new System.Collections.Generic.List<Vector4>(), ParticleSystemCustomData.Custom1);
        }

        public void Replay()
        {
            if (!isActiveAndEnabled) return;
            if (TryGetComponent<PetalPrewarm>(out var warm) && warm.isActiveAndEnabled &&
                warm.loadOnEnable && warm.snapshot)
            {
                warm.LoadPrewarm();
                return;
            }
            emitter.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            emitter.Play(false);
        }

        void OnParticleUpdateJobScheduled()
        {
            if (!isActiveAndEnabled || !emitter) return;
            var main = emitter.main;
            float dt = (main.useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime) * main.simulationSpeed;
            if (dt > 0) Forces(emitter, dt).Schedule(emitter);
        }

#if UNITY_EDITOR
        public void ApplyBakeStep(ParticleSystem sim, ParticleSystem.Particle[] particles, int count,
            System.Collections.Generic.List<Vector4> weights, float dt)
        {
            var job = Forces(sim, dt);
            for (int i = 0; i < count; i++)
            {
                ref var p = ref particles[i];
                float3 position = p.position;
                float weight = weights[i].x;
                p.velocity = job.Step(ref position, p.velocity, math.radians((float3)p.rotation3D),
                    p.startLifetime - p.remainingLifetime, p.randomSeed, ref weight);
                p.position = position;
                weights[i] = new Vector4(weight, 0, 0, 0);
            }
        }
#endif

        AirDrag Forces(ParticleSystem source, float dt)
        {
            var main = source.main;
            var job = new AirDrag { dt = math.min(dt, .1f) };
            var speed = main.startSpeed;
            if (!source.customData.enabled && speed.mode == ParticleSystemCurveMode.TwoConstants &&
                speed.constantMax > speed.constantMin && main.gravitySource == ParticleSystemGravitySource.Physics3D &&
                main.gravityModifier.mode == ParticleSystemCurveMode.Constant)
            {
                var space = main.simulationSpace == ParticleSystemSimulationSpace.Local ? source.transform :
                    main.simulationSpace == ParticleSystemSimulationSpace.Custom ? main.customSimulationSpace : null;
                var gravity = Physics.gravity * main.gravityModifier.constant;
                job.gravity = space ? space.InverseTransformDirection(gravity) : gravity;
                job.minSpeed = speed.constantMin;
                job.fullSpeed = Mathf.Lerp(speed.constantMin, speed.constantMax, fullGravityAt);
                job.reduction = 1 - Mathf.Clamp01(slowGravityScale);
            }
            return job;
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
        struct AirDrag : IJobParticleSystem
        {
            public float dt;
            public float3 gravity;
            public float minSpeed, fullSpeed, reduction;

            public void Execute(ParticleSystemJobData data)
            {
                var velocities = data.velocities;
                var rotations = data.rotations;
                var positions = data.positions;
                var weights = data.customData1.x;
                for (int i = 0; i < data.count; i++)
                {
                    float age = data.aliveTimePercent[i] / math.max(data.inverseStartLifetimes[i], .0001f);
                    float3 position = positions[i];
                    float weight = i < weights.Length ? weights[i] : 2;
                    velocities[i] = Step(ref position, velocities[i], rotations[i], age, data.randomSeeds[i], ref weight);
                    if (fullSpeed > minSpeed && i < weights.Length)
                    {
                        positions[i] = position;
                        weights[i] = weight;
                    }
                }
            }

            public float3 Step(ref float3 position, float3 v, float3 angles, float age, uint seed, ref float weight)
            {
                if (fullSpeed > minSpeed)
                {
                    float step = math.min(age, dt);
                    // Shuriken already applied gravity. Recover launch speed before the first drag step.
                    if (weight == 0)
                    {
                        float speed = math.length(v - gravity * step);
                        weight = 1 + math.smoothstep(minSpeed, fullSpeed, speed);
                    }
                    if (weight < 2)
                    {
                        float3 correction = gravity * (step * reduction * (2 - weight));
                        v -= correction;
                        position -= correction * step;
                    }
                }
                float phase = (seed & 65535u) * (2 * math.PI / 65536);
                float3 normal = math.rotate(quaternion.EulerZXY(angles), new float3(0, 1, 0));
                float fall = math.saturate(-v.y);
                // Broadside petals slow down faster and slip sideways as they turn.
                float3 wind = fall * new float3(.17f + .48f * math.sin(4.7f * age + phase), 0,
                    .40f * math.cos(3.4f * age + phase));
                float3 flow = v - wind;
                float vn = math.dot(flow, normal);
                float3 tangent = flow - normal * vn;
                float drag = math.lerp(.22f, 1.75f, fall);
                return wind + tangent / (1 + dt * .14f * math.length(tangent))
                    + normal * (vn / (1 + dt * drag * math.abs(vn)));
            }
        }
    }
}
