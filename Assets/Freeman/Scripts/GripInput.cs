using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using InputDevice = UnityEngine.InputSystem.InputDevice;
using CommonUsages = UnityEngine.InputSystem.CommonUsages;

namespace Freeman
{
    // Both callbacks run in Unity's input loop on the main thread. No polling
    // loop, FixedUpdate resampling or SDK pose prediction.
    internal sealed class GripInput : IDisposable
    {
        sealed class Source
        {
            internal readonly Transform Controller;
            internal XRController Device;
            internal Matrix4x4 Origin;
            internal PoseControl Pose;
            internal Vector3Control Velocity, Angular;
            internal double LastEvent;

            internal Source(Transform controller) => Controller = controller;
            internal void Bind(XRController device)
            {
                Device = device;
                Pose = device.TryGetChildControl<PoseControl>("devicePose");
                Velocity = device.TryGetChildControl<Vector3Control>("deviceVelocity");
                Angular = device.TryGetChildControl<Vector3Control>("deviceAngularVelocity");
            }

            internal Matrix4x4 TrackingSpace => Controller.parent ? Controller.parent.localToWorldMatrix : Matrix4x4.identity;

            internal bool Read(InputEventPtr e, double seconds, out GripSample sample)
            {
                sample = default;
                Vector3 position, velocity = default, angular = default;
                Quaternion rotation;
                bool tracked;
                if (Pose != null && Pose.ReadValueFromEvent(e, out var pose))
                {
                    tracked = pose.isTracked && ((int)pose.trackingState & 3) == 3;
                    position = pose.position;
                    rotation = pose.rotation;
                    velocity = pose.velocity;
                    angular = pose.angularVelocity;
                }
                else
                {
                    // Legacy PXR layouts and split delta reports. ReadValue()
                    // still contains the preceding state during onEvent.
                    bool hasPosition = Device.devicePosition.ReadValueFromEvent(e, out position);
                    bool hasRotation = Device.deviceRotation.ReadValueFromEvent(e, out rotation);
                    bool hasValid = Device.isTracked.ReadValueFromEvent(e, out float valid);
                    bool hasFlags = Device.trackingState.ReadValueFromEvent(e, out int flags);
                    if (!hasValid) valid = Device.isTracked.ReadValue();
                    if (!hasFlags) flags = Device.trackingState.ReadValue();
                    tracked = valid > .5f && (flags & 3) == 3;
                    if (!hasPosition && !hasRotation && (tracked || !(hasValid || hasFlags))) return false;
                    if (!hasPosition) position = Device.devicePosition.ReadValue();
                    if (!hasRotation) rotation = Device.deviceRotation.ReadValue();
                    Velocity?.ReadValueFromEvent(e, out velocity);
                    Angular?.ReadValueFromEvent(e, out angular);
                }
                tracked &= Controller.gameObject.activeInHierarchy && Quaternion.Dot(rotation, rotation) > .5f;
                var point = Origin.MultiplyPoint3x4(position + rotation * new Vector3(0, 0, .08f));
                sample = new GripSample(seconds, point, rotation, tracked, velocity, angular);
                return true;
            }
        }

        readonly Source[] sources;
        readonly List<XRInputSubsystem> subsystems = new();
        internal readonly TimedHandBuffer Queue = new();
        double offset, since, syncTime;
        bool running;

        internal GripInput(Transform left, Transform right)
        {
            sources = new[] { new Source(left), new Source(right) };
            InputSystem.onEvent += Capture;
            InputSystem.onDeviceChange += DeviceChanged;
            SubsystemManager.GetSubsystems(subsystems);
            foreach (var system in subsystems) system.trackingOriginUpdated += Recenter;
        }

        public void Dispose()
        {
            InputSystem.onEvent -= Capture;
            InputSystem.onDeviceChange -= DeviceChanged;
            foreach (var system in subsystems) system.trackingOriginUpdated -= Recenter;
            Stop();
        }

        internal void Start(double seconds, double realtime)
        {
            offset = seconds - realtime;
            syncTime = realtime;
            running = true;
            Reset(realtime);
        }

        internal void Stop()
        {
            running = false;
            Queue.Reset();
        }

        internal void Sync(double seconds, double realtime)
        {
            // DSP can step by entire buffers. Correct slow oscillator drift
            // without quantising the intervals inside a delivered event batch.
            double rate = Math.Max(0, realtime - syncTime) * .002;
            offset += Math.Clamp(seconds - realtime - offset, -rate, rate);
            syncTime = realtime;
        }

        internal void Reset(double realtime)
        {
            since = realtime;
            Queue.Reset();
            foreach (var source in sources)
            {
                source.LastEvent = double.NegativeInfinity;
                source.Device = null;
                if (source.Controller) source.Origin = source.TrackingSpace;
            }
        }

        void Recenter(XRInputSubsystem _) => Reset(Time.realtimeSinceStartupAsDouble);

        void DeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (!running || change is not (InputDeviceChange.Removed or InputDeviceChange.Disconnected or
                InputDeviceChange.UsageChanged or InputDeviceChange.Disabled or InputDeviceChange.SoftReset or
                InputDeviceChange.HardReset)) return;
            // Preserve queued events from the unaffected controller.
            for (int hand = 0; hand < sources.Length; hand++)
            {
                var source = sources[hand];
                if (device != source.Device) continue;
                source.LastEvent = Time.realtimeSinceStartupAsDouble;
                Queue.Push(hand, new GripSample(source.LastEvent + offset, default, default, false));
                source.Device = null;
            }
        }

        void Capture(InputEventPtr e, InputDevice device)
        {
            if (!running || device is not XRController controller ||
                (e.type != StateEvent.Type && e.type != DeltaStateEvent.Type) || e.time < since) return;
            int hand = -1;
            foreach (var usage in controller.usages)
            {
                if (usage == CommonUsages.LeftHand) hand = 0;
                else if (usage == CommonUsages.RightHand) hand = 1;
            }
            if (hand < 0) return;
            var source = sources[hand];
            if (!source.Controller) return;
            if (source.Origin != source.TrackingSpace) Reset(e.time);
            if (source.Device != controller)
            {
                if (source.Device != null && source.Device.enabled && Queue.Tracked(hand)) return;
                source.Bind(controller);
            }
            if (!source.Read(e, e.time + offset, out var sample)) return;
            if (e.time == source.LastEvent && sample.Tracked) return;
            source.LastEvent = e.time;
            Queue.Push(hand, sample);
        }
    }
}
