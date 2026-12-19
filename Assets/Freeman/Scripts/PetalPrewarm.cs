using UnityEngine;

namespace Freeman
{
    [DisallowMultipleComponent, RequireComponent(typeof(ParticleSystem))]
    public sealed class PetalPrewarm : MonoBehaviour
    {
        public PetalSnapshot snapshot;
        [Tooltip("Animation Event 的字符串参数。留空的事件会触发所有发射器。")]
        public string group;
        public bool loadOnEnable;
        [Min(.01667f)] public float bakeSeconds = 6f;
        [Min(1)] public int bakeSeed = 1789;

        ParticleSystem source;
        ParticleSystem.Particle[] buffer;
        System.Collections.Generic.List<Vector4> customData;
        bool pending;

        ParticleSystem Source => source ? source : source = GetComponent<ParticleSystem>();

        void OnEnable()
        {
            if (pending || loadOnEnable) LoadPrewarm();
        }

        // Can also be called directly by an Animator on this GameObject.
        public void LoadPrewarm()
        {
            if (!isActiveAndEnabled)
            {
                pending = true;
                return;
            }
            pending = false;
            var ps = Source;
            var main = ps.main;
            if (!snapshot || snapshot.particles == null || snapshot.particles.Length == 0 ||
                snapshot.space != main.simulationSpace || snapshot.particles.Length > main.maxParticles ||
                main.prewarm)
            {
                Debug.LogWarning("花瓣预热缓存不可用。请关闭原生 Prewarm，检查模拟空间和粒子容量并重新烘焙。", this);
                return;
            }

            int count = snapshot.particles.Length;
            bool hasWeights = snapshot.gravityWeights != null && snapshot.gravityWeights.Length != 0;
            if (hasWeights && (snapshot.gravityWeights.Length != count || ps.customData.enabled))
            {
                Debug.LogWarning("喷发快照需要独占 Custom1。请关闭 Custom Data 并重新烘焙。", this);
                return;
            }
            if (hasWeights)
            {
                customData ??= new System.Collections.Generic.List<Vector4>(count);
                customData.Clear();
            }
            if (buffer == null || buffer.Length < count) buffer = new ParticleSystem.Particle[count];
            bool world = snapshot.space == ParticleSystemSimulationSpace.World;
            var matrix = world ? transform.localToWorldMatrix : Matrix4x4.identity;
            var rotation = world ? transform.rotation : Quaternion.identity;
            bool rotate = rotation != Quaternion.identity;
            bool size3D = main.startSize3D;
            for (int i = 0; i < count; i++)
            {
                var s = snapshot.particles[i];
                var p = new ParticleSystem.Particle {
                    position = matrix.MultiplyPoint3x4(s.position),
                    velocity = rotation * s.velocity,
                    rotation3D = rotate ? (rotation * Quaternion.Euler(s.rotation)).eulerAngles : s.rotation,
                    angularVelocity3D = s.angularVelocity,
                    startColor = s.color, randomSeed = s.seed,
                    startLifetime = s.lifetime, remainingLifetime = s.remaining
                };
                if (size3D) p.startSize3D = s.size;
                else p.startSize = s.size.x;
                buffer[i] = p;
                if (hasWeights) customData.Add(new Vector4(snapshot.gravityWeights[i], 0, 0, 0));
            }
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Play(false);
            if (main.loop) ps.time = Mathf.Repeat(snapshot.systemTime, main.duration);
            else ps.time = Mathf.Min(snapshot.systemTime, main.duration);
            ps.SetParticles(buffer, count);
            if (hasWeights) ps.SetCustomParticleData(customData, ParticleSystemCustomData.Custom1);
        }

        internal void ClearPrewarm()
        {
            pending = false;
            if (gameObject.activeInHierarchy)
                Source.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }
}
