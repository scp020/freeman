using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Freeman
{
    public sealed partial class WhitePetals
    {
        // .bytes layout: two uint4 headers, then frame-major 16-byte poses.
        // TextAsset owns the storage, so all emitters can share the same cache.
        const uint Magic = 0x31545057; // WPT1
        const int Header = 2;

        bool TryClip(out NativeArray<uint4> data)
        {
            data = default;
            if (!useBaked || !bakedClip) return false;
            var bytes = bakedClip.GetData<byte>();
            if (bytes.Length < 64 || bytes.Length % 16 != 0) return false;
            data = bytes.Reinterpret<uint4>(1);
            uint4 h = data[0];
            int n = math.clamp(count, 1, 2048);
            return h.x == Magic && h.y == n && h.z > 0 && h.z <= 60 && h.w == unchecked((uint)seed)
                && data[1].x >= 2 && data[1].x * (long)n == data.Length - Header;
        }

        public float BakedDuration => TryClip(out var data) ? (data[1].x - 1) / (float)data[0].z : 0;

        void Sample(NativeArray<uint4> data, float3 box, float active)
        {
            int last = (int)data[1].x - 1;
            int fps = (int)data[0].z;
            double frame = playhead * fps;
            new SampleJob {
                particles = particles, samples = data, box = box, last = last,
                frame = (float)(loop ? frame % last : System.Math.Min(frame, last)),
                loop = loop, fadeFrames = math.min(.18f * fps, last * .15f),
                visible = (int)math.ceil(active)
            }.Run();
        }

        [BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
        struct SampleJob : IJob
        {
            public NativeArray<Petal> particles;
            [ReadOnly] public NativeArray<uint4> samples;
            public float3 box;
            public float frame, fadeFrames;
            public int last, visible;
            public bool loop;

            static float3 Position(uint4 v) =>
                new float3(v.x & 65535u, v.x >> 16, v.y & 65535u) * (1f / 65535);

            static quaternion Rotation(uint4 v) => new quaternion(
                new float4(v.z & 65535u, v.z >> 16, v.w & 65535u, v.w >> 16) * (2f / 65535) - 1);

            public void Execute()
            {
                for (int i = 0; i < visible; i++)
                {
                    var p = particles[i];
                    float t = frame;
                    p.opacity = 1;
                    if (loop)
                    {
                        // Stagger the seams so the whole cloud never resets at once.
                        t += p.phase * (last / (2 * math.PI));
                        if (t >= last) t -= last;
                        p.opacity = math.smoothstep(0, fadeFrames, math.min(t, last - t));
                    }
                    int k = math.min((int)t, last - 1);
                    int offset = Header + k * particles.Length + i;
                    uint4 a = samples[offset], b = samples[offset + particles.Length];
                    float3 start = Position(a);
                    float3 delta = Position(b) - start;
                    // Follow the short path through the periodic volume boundary.
                    p.position = math.frac(start + (delta - math.round(delta)) * (t - k)) * box;
                    p.rotation = math.nlerp(Rotation(a), Rotation(b), t - k);
                    particles[i] = p;
                }
            }
        }

#if UNITY_EDITOR
        [HideInInspector, Min(1)] public int bakeSeconds = 12;
        [HideInInspector] public int bakeFPS = 20;
        uint MotionHash => math.hash(new uint4(
            math.hash((float3)volume), math.hash((float3)wind),
            math.hash(new float4(gust, gravity, faceDrag, edgeDrag)), math.asuint(spin)));
        public bool MotionChanged => TryClip(out var data) && data[1].y != MotionHash;
        public long BakeBytes => 16L * (Header + math.clamp(count, 1, 2048) * (1L + (long)bakeSeconds * bakeFPS));

        // Independent state: baking never advances the preview or changes the scene clock.
        public byte[] Bake()
        {
            if (bakeSeconds < 1 || bakeFPS < 1 || bakeFPS > 60 || 60 % bakeFPS != 0
                || BakeBytes > 128L * 1024 * 1024)
                throw new System.ArgumentException("烘焙时长须为正，采样率须能整除 60，单个文件上限为 128 MiB。");
            int capacity = math.clamp(count, 1, 2048);
            int frames = bakeSeconds * bakeFPS + 1;
            float3 box = math.max((float3)volume, .1f);
            using var petals = new NativeArray<Petal>(capacity, Allocator.Persistent);
            using var buffer = new NativeArray<uint4>((int)(BakeBytes / 16), Allocator.Persistent);
            var data = buffer;
            data[0] = new uint4(Magic, (uint)capacity, (uint)bakeFPS, unchecked((uint)seed));
            data[1] = new uint4((uint)frames, MotionHash, 0, 0);
            Initialize(petals, box, seed, wind);
            for (int f = 0; f < frames; f++)
            {
                if (f > 0)
                    PhysicsStep(petals, box, box, (f - 1f) / bakeFPS, 1f / bakeFPS, 60 / bakeFPS).Run();
                for (int i = 0; i < capacity; i++)
                {
                    var p = petals[i];
                    uint3 pos = (uint3)math.round(math.saturate(p.position / box) * 65535);
                    uint4 rot = (uint4)math.round(math.saturate(p.rotation.value * .5f + .5f) * 65535);
                    data[Header + f * capacity + i] = new uint4(pos.x | pos.y << 16, pos.z,
                        rot.x | rot.y << 16, rot.z | rot.w << 16);
                }
            }
            return buffer.Reinterpret<byte>(16).ToArray();
        }
#endif
    }
}
