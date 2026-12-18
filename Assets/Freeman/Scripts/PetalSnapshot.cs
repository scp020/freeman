using UnityEngine;

namespace Freeman
{
    // Store public particle properties instead of Unity's private, platform-dependent struct layout.
    [PreferBinarySerialization]
    public sealed class PetalSnapshot : ScriptableObject
    {
        [System.Serializable]
        public struct State
        {
            public Vector3 position, velocity, rotation, angularVelocity, size;
            public Color32 color;
            public uint seed;
            public float lifetime, remaining;
        }

        public ParticleSystemSimulationSpace space;
        public float seconds;
        public float systemTime;
        public State[] particles;
        // Optional Custom1.x for one-shot bursts. Older continuous snapshots have no weights.
        public float[] gravityWeights;
    }
}
