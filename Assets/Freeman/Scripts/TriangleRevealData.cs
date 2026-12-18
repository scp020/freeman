using UnityEngine;

namespace Freeman
{
    // Instances translated along the road share one sorted mesh per LOD and orientation.
    [PreferBinarySerialization]
    public sealed class TriangleRevealData : ScriptableObject
    {
        [System.Serializable]
        public class Part
        {
            public Mesh source, sorted;
            public Vector3 axis;
            public float min, max;
            public Section[] sections;
        }

        [System.Serializable]
        public struct Section
        {
            public float[] depths;
        }

        public Part[] parts;
        public float startZ, length;

        public Part Find(Mesh source, Vector3 axis)
        {
            foreach (var part in parts)
                if (part.source == source && (part.axis - axis).sqrMagnitude < 1e-8f)
                    return part;
            return null;
        }
    }
}
