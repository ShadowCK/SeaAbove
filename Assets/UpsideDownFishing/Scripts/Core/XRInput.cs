using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace UpsideDownFishing
{
    public enum Hand { Left, Right }

    /// <summary>
    /// Thin wrapper over UnityEngine.XR.InputDevices for PICO controllers, with an
    /// optional editor simulator (see <see cref="EditorSimulator"/>) that overrides values
    /// when no headset is connected.
    /// </summary>
    public static class XRInput
    {
        public struct HandState
        {
            public bool tracked;
            public Vector3 localPosition;     // in tracking space (Camera Offset)
            public Quaternion localRotation;
            public Vector3 localVelocity;
            public float trigger;
            public float grip;
            public bool primaryButton;        // A / X
            public bool secondaryButton;      // B / Y
            public Vector2 stick;
        }

        static readonly List<InputDevice> s_Devices = new List<InputDevice>();
        static InputDevice s_LeftDevice, s_RightDevice;
        static bool s_EventsBound;
        static bool s_LeftDirty = true, s_RightDirty = true;
        static int s_LeftNextProbeFrame, s_RightNextProbeFrame;
        static HandState s_Left, s_Right, s_PrevLeft, s_PrevRight;
        static int s_Frame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            if (s_EventsBound)
            {
                InputDevices.deviceConnected -= OnDeviceChanged;
                InputDevices.deviceDisconnected -= OnDeviceChanged;
                s_EventsBound = false;
            }
            s_LeftDevice = default;
            s_RightDevice = default;
            s_LeftDirty = s_RightDirty = true;
            s_LeftNextProbeFrame = s_RightNextProbeFrame = 0;
            s_Left = s_Right = s_PrevLeft = s_PrevRight = default;
            s_Frame = -1;
            SimulatedSource = null;
        }

        static void EnsureEventsBound()
        {
            if (s_EventsBound) return;
            s_EventsBound = true;
            InputDevices.deviceConnected += OnDeviceChanged;
            InputDevices.deviceDisconnected += OnDeviceChanged;
        }

        static void OnDeviceChanged(InputDevice _)
        {
            s_LeftDirty = true;
            s_RightDirty = true;
        }

        /// <summary>
        /// Returns the cached controller <see cref="InputDevice"/> without calling
        /// <c>InputDevices.GetDevicesAtXRNode</c> every frame (which allocates in Unity 6 XRModule).
        /// </summary>
        internal static InputDevice GetDevice(Hand hand)
        {
            EnsureEventsBound();
            if (hand == Hand.Left)
            {
                if (s_LeftDevice.isValid && !s_LeftDirty) return s_LeftDevice;
                if (s_LeftDirty || Time.frameCount >= s_LeftNextProbeFrame)
                {
                    s_LeftDirty = false;
                    s_Devices.Clear();
                    InputDevices.GetDevicesAtXRNode(XRNode.LeftHand, s_Devices);
                    s_LeftDevice = s_Devices.Count > 0 ? s_Devices[0] : default;
                    s_LeftNextProbeFrame = Time.frameCount + 30;
                }
                return s_LeftDevice;
            }
            else
            {
                if (s_RightDevice.isValid && !s_RightDirty) return s_RightDevice;
                if (s_RightDirty || Time.frameCount >= s_RightNextProbeFrame)
                {
                    s_RightDirty = false;
                    s_Devices.Clear();
                    InputDevices.GetDevicesAtXRNode(XRNode.RightHand, s_Devices);
                    s_RightDevice = s_Devices.Count > 0 ? s_Devices[0] : default;
                    s_RightNextProbeFrame = Time.frameCount + 30;
                }
                return s_RightDevice;
            }
        }

        /// <summary>Set by the editor simulator; when non-null it replaces device input.</summary>
        public static System.Func<Hand, HandState> SimulatedSource;

        public static HandState Get(Hand hand)
        {
            Refresh();
            return hand == Hand.Left ? s_Left : s_Right;
        }

        public static bool PrimaryDown(Hand hand)
        {
            Refresh();
            return hand == Hand.Left ? s_Left.primaryButton && !s_PrevLeft.primaryButton
                                     : s_Right.primaryButton && !s_PrevRight.primaryButton;
        }

        public static bool SecondaryDown(Hand hand)
        {
            Refresh();
            return hand == Hand.Left ? s_Left.secondaryButton && !s_PrevLeft.secondaryButton
                                     : s_Right.secondaryButton && !s_PrevRight.secondaryButton;
        }

        /// <summary>Legacy constant pulse; routed through <see cref="Haptics"/> so it mixes with everything else.</summary>
        public static void Haptic(Hand hand, float amplitude, float seconds, float hz = 150f)
            => Haptics.Pulse(hand, amplitude, seconds, hz);

        static void Refresh()
        {
            if (s_Frame == Time.frameCount) return;
            s_Frame = Time.frameCount;
            s_PrevLeft = s_Left;
            s_PrevRight = s_Right;
            if (SimulatedSource != null)
            {
                s_Left = SimulatedSource(Hand.Left);
                s_Right = SimulatedSource(Hand.Right);
                return;
            }
            s_Left = Read(Hand.Left);
            s_Right = Read(Hand.Right);
        }

        static HandState Read(Hand hand)
        {
            var s = new HandState { localRotation = Quaternion.identity };
            var d = GetDevice(hand);
            if (!d.isValid) return s;
            d.TryGetFeatureValue(CommonUsages.isTracked, out s.tracked);
            d.TryGetFeatureValue(CommonUsages.devicePosition, out s.localPosition);
            d.TryGetFeatureValue(CommonUsages.deviceRotation, out s.localRotation);
            d.TryGetFeatureValue(CommonUsages.deviceVelocity, out s.localVelocity);
            d.TryGetFeatureValue(CommonUsages.trigger, out s.trigger);
            d.TryGetFeatureValue(CommonUsages.grip, out s.grip);
            d.TryGetFeatureValue(CommonUsages.primaryButton, out s.primaryButton);
            d.TryGetFeatureValue(CommonUsages.secondaryButton, out s.secondaryButton);
            d.TryGetFeatureValue(CommonUsages.primary2DAxis, out s.stick);
            if (!s.tracked && s.localPosition != Vector3.zero) s.tracked = true;
            return s;
        }
    }
}
