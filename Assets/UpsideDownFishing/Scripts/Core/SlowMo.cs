using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// Slow motion for highlight moments (a hooked fish leaping out of the sea).
    /// Runs on unscaled (real) time with a ramp-in → hold → ramp-out curve; <see cref="Release"/>
    /// ends it early (the player's bow snaps time back to normal). Physics step follows the time
    /// scale; the previous values are always restored (also on pause / destroy).
    ///
    /// <see cref="Amount"/> (0 = normal, 1 = fully slowed) drives the audio and visual dressing.
    /// Head tracking is unaffected by Time.timeScale, and anything that measures the player's own
    /// movement (rod tip speed, crank rate) uses unscaled time, so the player's body stays real-time.
    /// </summary>
    public class SlowMo : MonoBehaviour
    {
        enum Phase { Idle, In, Hold, Out }

        static SlowMo s_Instance;
        Phase m_Phase;
        float m_T, m_In, m_Hold, m_Out, m_Scale = 1f, m_BaseFixed = 0.02f, m_From = 1f, m_Current = 1f;

        public static bool Active => s_Instance != null && s_Instance.m_Phase != Phase.Idle;
        /// <summary>0 = normal speed … 1 = at the slow-motion target.</summary>
        public static float Amount => s_Instance == null || s_Instance.m_Scale >= 1f ? 0f
            : Mathf.Clamp01((1f - s_Instance.m_Current) / (1f - s_Instance.m_Scale));
        /// <summary>Raised when the hold ends or <see cref="Release"/> is called (time starts speeding up again).</summary>
        public static event System.Action Released;

        static SlowMo Get()
        {
            if (s_Instance == null)
            {
                var go = new GameObject("SlowMo");
                DontDestroyOnLoad(go);
                s_Instance = go.AddComponent<SlowMo>();
            }
            return s_Instance;
        }

        /// <summary>Ease to <paramref name="scale"/> over <paramref name="easeIn"/>, hold, ease back out (all real seconds).</summary>
        public static void Play(float scale, float easeIn, float hold, float easeOut) => Get().Begin(scale, easeIn, hold, easeOut);

        /// <summary>Short light version (kept for simple callers).</summary>
        public static void Trigger(float realSeconds = 0.3f, float scale = 0.45f) => Play(scale, 0.06f, Mathf.Max(0f, realSeconds - 0.18f), 0.12f);

        /// <summary>End the slow motion now, easing back to normal over <paramref name="easeOut"/> real seconds.</summary>
        public static void Release(float easeOut = 0.12f)
        {
            if (s_Instance == null || s_Instance.m_Phase == Phase.Idle || s_Instance.m_Phase == Phase.Out) return;
            s_Instance.StartOut(easeOut);
        }

        void Begin(float scale, float easeIn, float hold, float easeOut)
        {
            if (m_Phase == Phase.Idle) m_BaseFixed = Time.fixedDeltaTime;
            m_Scale = Mathf.Clamp(scale, 0.05f, 1f);
            m_In = Mathf.Max(0.01f, easeIn); m_Hold = Mathf.Max(0f, hold); m_Out = Mathf.Max(0.01f, easeOut);
            m_From = m_Current;
            m_T = 0f;
            m_Phase = Phase.In;
        }

        void StartOut(float easeOut)
        {
            m_Out = Mathf.Max(0.01f, easeOut);
            m_From = m_Current;
            m_T = 0f;
            m_Phase = Phase.Out;
            Released?.Invoke();
        }

        void Update()
        {
            if (m_Phase == Phase.Idle) return;
            m_T += Time.unscaledDeltaTime;
            switch (m_Phase)
            {
                case Phase.In:
                    Apply(Mathf.Lerp(m_From, m_Scale, Ease(m_T / m_In)));
                    if (m_T >= m_In) { m_T = 0f; m_Phase = Phase.Hold; }
                    break;
                case Phase.Hold:
                    Apply(m_Scale);
                    if (m_T >= m_Hold) StartOut(m_Out);
                    break;
                case Phase.Out:
                    Apply(Mathf.Lerp(m_From, 1f, Ease(m_T / m_Out)));
                    if (m_T >= m_Out) Restore();
                    break;
            }
        }

        static float Ease(float k) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(k));

        void Apply(float ts)
        {
            m_Current = ts;
            Time.timeScale = ts;
            Time.fixedDeltaTime = m_BaseFixed * ts;
        }

        void Restore()
        {
            if (m_Phase == Phase.Idle) return;
            m_Phase = Phase.Idle;
            m_Current = 1f;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = m_BaseFixed;
        }

        void OnApplicationPause(bool paused) { if (paused) Restore(); }
        void OnDisable() => Restore();
        void OnDestroy() { Restore(); if (s_Instance == this) s_Instance = null; }
    }
}
