using UnityEngine;
#if ENABLE_PICO_XR_SDK
using ByteDance.PICO.XR;
#endif

namespace UpsideDownFishing
{
    /// <summary>
    /// Where the player is looking, in world space. Uses PICO eye tracking when the headset has it
    /// (and it is enabled + calibrated), otherwise falls back to the head's forward direction, so
    /// every gaze feature keeps working without eye tracking.
    ///
    /// Gaze is only ever used to *inform* (highlight, show info, fade HUD in); it never triggers an
    /// action by itself. Raw eye data is used live and never stored.
    ///
    /// Smoothing: adaptive. Small jitter (fixations) is smoothed heavily, big jumps (saccades) pass
    /// almost unfiltered, so the gaze feels steady yet responsive. Brief dropouts (blinks) hold the
    /// last ray for <see cref="HoldOnLoss"/> s before falling back to head gaze.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class GazeProvider : MonoBehaviour
    {
        public Camera head;

        /// <summary>World-space gaze ray (origin at the eyes).</summary>
        public static Ray Ray { get; private set; } = new Ray(Vector3.zero, Vector3.forward);
        /// <summary>True when <see cref="Ray"/> comes from the eyes (or the editor mouse), false for head gaze.</summary>
        public static bool IsEyeTracked { get; private set; }
        public static bool Exists => s_Instance != null;

        /// <summary>Editor: returns a simulated eye ray (the mouse), or null to use head gaze.</summary>
        public static System.Func<Ray?> SimulatedSource;

        const float HoldOnLoss = 0.2f, RetryInterval = 2f;
        static GazeProvider s_Instance;
        Vector3 m_Dir = Vector3.forward;
        float m_LostTime = 999f;
#if ENABLE_PICO_XR_SDK && !UNITY_EDITOR
        float m_RetryTimer;
        bool m_EyeApiOk = true;
#endif

        void Awake()
        {
            s_Instance = this;
#if ENABLE_PICO_XR_SDK && !UNITY_EDITOR
            // the eye-tracking getters check this flag; the feature itself comes from
            // PXR_ProjectSetting.eyeTracking (set by UpsideDownFishing > Setup Project)
            if (PXR_Manager.Instance != null) PXR_Manager.Instance.eyeTracking = true;
#endif
        }

        void OnDestroy() { if (s_Instance == this) s_Instance = null; }

        void LateUpdate()
        {
            if (head == null) return;
            Transform h = head.transform;
            float dt = Time.unscaledDeltaTime;

            bool eye = TryEyeRay(h, out Ray raw);
            if (eye) m_LostTime = 0f;
            else
            {
                m_LostTime += dt;
                if (m_LostTime < HoldOnLoss && IsEyeTracked) return;   // blink: keep the last ray
                raw = new Ray(h.position, h.forward);
            }

            if (eye != IsEyeTracked) m_Dir = raw.direction;           // switching source: snap
            IsEyeTracked = eye;

            // adaptive smoothing: the bigger the jump, the less filtering
            float ang = Vector3.Angle(m_Dir, raw.direction);
            float rate = eye ? Mathf.Lerp(10f, 80f, Mathf.InverseLerp(1.5f, 8f, ang)) : 40f;
            m_Dir = Vector3.Slerp(m_Dir, raw.direction, 1f - Mathf.Exp(-rate * dt)).normalized;
            Ray = new Ray(raw.origin, m_Dir);
        }

        bool TryEyeRay(Transform h, out Ray ray)
        {
            ray = default;
            if (SimulatedSource != null)
            {
                var r = SimulatedSource();
                if (r.HasValue) { ray = r.Value; return true; }
                return false;
            }
#if ENABLE_PICO_XR_SDK && !UNITY_EDITOR
            // the SDK logs an error on every failed call: when it fails, only retry every few seconds
            if (!m_EyeApiOk)
            {
                m_RetryTimer -= Time.unscaledDeltaTime;
                if (m_RetryTimer > 0f) return false;
            }
            if (PXR_Manager.Instance == null || !PXR_Manager.Instance.eyeTracking) return false;
            if (PXR_EyeTracking.GetCombineEyeGazeVector(out Vector3 dir) && dir.sqrMagnitude > 0.25f)
            {
                PXR_EyeTracking.GetCombineEyeGazePoint(out Vector3 origin);
                m_EyeApiOk = true;
                // both are in the camera's local space
                ray = new Ray(h.TransformPoint(origin), h.TransformDirection(dir.normalized));
                return true;
            }
            m_EyeApiOk = false;
            m_RetryTimer = RetryInterval;
#endif
            return false;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Angle (deg) between the gaze and the direction to a world point.</summary>
        public static float AngleTo(Vector3 worldPoint) => Vector3.Angle(Ray.direction, worldPoint - Ray.origin);

        /// <summary>
        /// Angular tolerance (deg) for "looking at" something of world radius <paramref name="radius"/>
        /// at <paramref name="point"/>: its apparent size plus a margin for eye-tracking error
        /// (head gaze gets a wider margin: people don't point their head precisely).
        /// </summary>
        public static float ToleranceFor(Vector3 point, float radius, float margin = -1f)
        {
            if (margin < 0f) margin = IsEyeTracked ? 3f : 6f;
            float d = Mathf.Max(0.05f, Vector3.Distance(Ray.origin, point));
            return Mathf.Atan2(radius, d) * Mathf.Rad2Deg + margin;
        }

        public static bool IsLookingAt(Vector3 point, float radius, float margin = -1f) => AngleTo(point) < ToleranceFor(point, radius, margin);

        /// <summary>Where the gaze crosses a plane, or null when it is parallel / behind.</summary>
        public static Vector3? HitPlane(Vector3 planePoint, Vector3 planeNormal)
        {
            var plane = new Plane(planeNormal, planePoint);
            return plane.Raycast(Ray, out float t) && t > 0f ? Ray.GetPoint(t) : (Vector3?)null;
        }
    }

    /// <summary>
    /// Dwell with hysteresis: becomes <see cref="On"/> after the target has been looked at for
    /// <c>enter</c> s and turns off only after it has been looked away from for <c>exit</c> s,
    /// so tracking noise and quick glances away don't make things flicker.
    /// </summary>
    public class GazeDwell
    {
        public bool On { get; private set; }
        float m_In, m_Out;

        public bool Update(bool looking, float dt, float enter, float exit)
        {
            if (looking) { m_In += dt; m_Out = 0f; if (m_In >= enter) On = true; }
            else { m_Out += dt; m_In = 0f; if (m_Out >= exit) On = false; }
            return On;
        }

        public void Reset() { On = false; m_In = m_Out = 0f; }
    }
}
