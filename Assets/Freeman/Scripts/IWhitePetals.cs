using UnityEngine;

namespace Freeman
{
    // Allows Freeman.Runtime to drive an effect implemented in Assembly-CSharp.
    public interface IWhitePetals
    {
        bool Paused { get; set; }
        float BakedDuration { get; }
        int NearCount { get; }
        int FarCount { get; }
        void PrepareMesh();
        void ReleaseMesh();
        void SetTime(double seconds);
        void ResumePlayback();
        void SetLOD(bool enabled, Transform viewer = null);
    }
}
