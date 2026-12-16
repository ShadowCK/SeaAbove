using System.Collections.Generic;
using ByteDance.PICO.XR;
using UnityEngine;
using UnityEngine.XR;

namespace UpsideDownFishing
{
    /// <summary>
    /// A one-shot haptic effect: an amplitude/frequency envelope plus optional transient taps.
    /// Immutable after construction; build presets once (see <see cref="Hx"/>) and reuse them.
    /// </summary>
    public sealed class HapticFx
    {
        readonly Vector3[] m_Keys;                                   // (time s, amplitude 0..1, frequency Hz)
        Vector3[] m_Taps = System.Array.Empty<Vector3>();            // (time s, amplitude 0..1, frequency Hz)

        public float Duration { get; }
        /// <summary>0..1: how much the continuous bed is suppressed while this effect plays.</summary>
        public float Duck { get; private set; } = 1f;
        /// <summary>Seconds of enforced silence on this hand after the effect ends.</summary>
        public float SilenceAfter { get; private set; }
        public Vector3[] Taps => m_Taps;

        /// <param name="keys">Triplets: time (s), amplitude (0..1), frequency (Hz). Times must ascend.</param>
        public HapticFx(params float[] keys)
        {
            int n = keys.Length / 3;
            m_Keys = new Vector3[Mathf.Max(n, 1)];
            for (int i = 0; i < n; i++) m_Keys[i] = new Vector3(keys[i * 3], keys[i * 3 + 1], keys[i * 3 + 2]);
            Duration = m_Keys[m_Keys.Length - 1].x;
        }

        public HapticFx Tap(float time, float amplitude, float hz)
        {
            var t = new Vector3[m_Taps.Length + 1];
            m_Taps.CopyTo(t, 0);
            t[m_Taps.Length] = new Vector3(Mathf.Clamp(time, 0f, Duration), amplitude, hz);
            m_Taps = t;
            return this;
        }

        public HapticFx WithDuck(float duck) { Duck = Mathf.Clamp01(duck); return this; }
        public HapticFx ThenSilence(float seconds) { SilenceAfter = seconds; return this; }

        public void Sample(float t, out float amp, out float hz)
        {
            hz = m_Keys[0].z;
            amp = 0f;
            if (t < 0f || t > Duration) return;
            for (int i = 1; i < m_Keys.Length; i++)
            {
                var a = m_Keys[i - 1];
                var b = m_Keys[i];
                if (t > b.x) continue;
                float u = b.x > a.x ? (t - a.x) / (b.x - a.x) : 1f;
                amp = Mathf.Lerp(a.y, b.y, u);
                hz = Mathf.Lerp(a.z, b.z, u);
                return;
            }
            amp = m_Keys[m_Keys.Length - 1].y;
            hz = m_Keys[m_Keys.Length - 1].z;
        }
    }

    /// <summary>
    /// Controller haptics for the whole game. Each hand has one mixer with two layers:
    ///   * a continuous <b>bed</b> (<see cref="SetBed"/>, refreshed every frame by the caller,
    ///     fades out if not refreshed), e.g. line tension, optionally as a pulse train;
    ///   * one-shot <b>effects</b> (<see cref="Play"/>) that duck the bed while they play, so
    ///     events are never cut off by the continuous feedback.
    ///
    /// Output backends, best first:
    ///   1. <see cref="Backend.Parametric"/>: PICO XR_EXT_haptic_parametric single-shot effects refreshed every 20 ms
    ///      (PXR_HapticParametric; Project Swan). Amplitude + frequency envelopes + transients.
    ///   2. <see cref="Backend.PicoImpulse"/>: PXR_Input.SendHapticImpulse with frequency (50..500 Hz).
    ///   3. <see cref="Backend.UnityImpulse"/>: UnityEngine.XR InputDevice impulse (no frequency).
    /// Frequency guidance (PICO docs): soft/heavy 50–100 Hz, mid ~170 Hz, hard/mechanical ~300 Hz.
    /// </summary>
    public class Haptics : MonoBehaviour
    {
        public enum Backend { None, Parametric, PicoImpulse, UnityImpulse }

        const float DefaultMinHz = 50f, DefaultMaxHz = 500f;
        const double SampleStep = 0.005;           // envelope resolution inside an effect
        const float TapFloor = 0.15f;              // transients need a non-zero carrier (PICO docs)
        const double TapFloorWindow = 0.015;
        const double BedTimeout = 0.12;            // bed fades if the caller stops refreshing it
        const double QuietToStop = 0.2;            // stop refreshing after this much silence
        const int MaxVoices = 16, MaxTaps = 32;
        const long NsPerSec = 1_000_000_000L;
        const string PrefKey = "udf.haptics.intensity";

        public static Backend Active { get; private set; }

        static float s_Intensity = 1f;
        /// <summary>Global strength multiplier (0..1.5), saved per device.</summary>
        public static float Intensity
        {
            get => s_Intensity;
            set
            {
                s_Intensity = Mathf.Clamp(value, 0f, 1.5f);
                try { PlayerPrefs.SetFloat(PrefKey, s_Intensity); } catch { }
            }
        }

        // ------------------------------------------------------------------ public API

        public static void Play(Hand hand, HapticFx fx, float gain = 1f)
        {
            if (s_Instance == null || fx == null || gain <= 0f) return;
            s_Instance.AddVoice(s_Instance.m_Ch[(int)hand], fx, gain);
        }

        public static void PlayBoth(HapticFx fx, float gain = 1f)
        {
            Play(Hand.Left, fx, gain);
            Play(Hand.Right, fx, gain);
        }

        /// <summary>Simple constant pulse with a short attack/release (allocates; prefer presets).</summary>
        public static void Pulse(Hand hand, float amplitude, float seconds, float hz = 150f)
        {
            float d = Mathf.Max(seconds, 0.03f);
            Play(hand, new HapticFx(0f, amplitude, hz, 0.01f, amplitude, hz, d - 0.01f, amplitude, hz, d, 0f, hz));
        }

        /// <summary>
        /// Continuous layer; call every frame while it should play. <paramref name="pulseHz"/> &gt; 0
        /// turns it into a pulse train (on for <paramref name="duty"/> of each period). Within one
        /// frame the strongest caller wins.
        /// </summary>
        public static void SetBed(Hand hand, float amplitude, float hz, float pulseHz = 0f, float duty = 0.5f)
        {
            if (s_Instance == null) return;
            var c = s_Instance.m_Ch[(int)hand];
            if (c.bedFrame == Time.frameCount && amplitude < c.bedAmp) return;
            c.bedFrame = Time.frameCount;
            c.bedAmp = Mathf.Clamp01(amplitude);
            c.bedHz = hz;
            c.bedPulseHz = Mathf.Max(0f, pulseHz);
            c.bedDuty = Mathf.Clamp01(duty);
            c.bedStamp = Now;
        }

        /// <summary>Cut everything on this hand and keep it silent for a while.</summary>
        public static void Silence(Hand hand, float seconds)
        {
            if (s_Instance == null) return;
            var c = s_Instance.m_Ch[(int)hand];
            c.voices.Clear();
            c.bedAmp = 0f;
            c.silenceFrom = Now;
            c.silenceUntil = Now + seconds;
        }

        // ------------------------------------------------------------------ internals

        sealed class Voice { public HapticFx fx; public double start; public float gain; }

        sealed class Channel
        {
            public readonly int index;                 // 0 = left, 1 = right (PICO hand ids)
            public readonly List<Voice> voices = new List<Voice>();
            public float bedAmp, bedHz = 100f, bedPulseHz, bedDuty = 0.5f;
            public double bedStamp = -10, bedPhase;
            public int bedFrame = -1;
            public double silenceFrom, silenceUntil;
            // parametric refresh
            public bool streaming;
            public double renderTime, quiet;
            public readonly Dictionary<int, XrHapticParametricPointEXT[]> ampBuf = new Dictionary<int, XrHapticParametricPointEXT[]>();
            public readonly Dictionary<int, XrHapticParametricPointEXT[]> freqBuf = new Dictionary<int, XrHapticParametricPointEXT[]>();
            public readonly List<XrHapticParametricTransientEXT> taps = new List<XrHapticParametricTransientEXT>();
            // impulse fallback
            public double lastSample, sentAt, holdUntil;
            public float sentAmp, sentHz;
            public bool on;
            public Channel(int i) { index = i; }
        }

        static Haptics s_Instance;
        static double Now => Time.unscaledTimeAsDouble;

        readonly Channel[] m_Ch = { new Channel(0), new Channel(1) };
        readonly XrHapticParametricTransientEXT[][] m_TapBuf = new XrHapticParametricTransientEXT[MaxTaps + 1][];
        // Each refresh submits one single-shot (NONE) effect covering the next m_FrameSec; the runtime
        // replaces the previous effect (stopTrack/startTrack in the controller service), so output is
        // continuous and always rendered from "now". Streaming INTERMEDIATE frames were tried first and
        // are rejected by the Swan runtime (VALIDATION_FAILURE) in real use, so they are not used.
        const double RefreshSec = 0.02;
        double m_FrameSec = 0.05;            // >= RefreshSec * 2 and >= the runtime's minimum first-frame duration
        float m_MinHz = DefaultMinHz, m_MaxHz = DefaultMaxHz;
        int m_ApplyFailures, m_ProbeAttempts, m_FailureLogs;
        float m_ProbeTimer;
        static readonly System.Comparison<XrHapticParametricTransientEXT> s_CompareTaps = (a, b) => a.time.CompareTo(b.time);
        readonly HashSet<PxrResult> m_LoggedErrors = new HashSet<PxrResult>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (s_Instance != null) return;
            var go = new GameObject("Haptics");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<Haptics>();
        }

        void Awake()
        {
            try { s_Intensity = Mathf.Clamp(PlayerPrefs.GetFloat(PrefKey, 1f), 0f, 1.5f); } catch { }
            Active = Application.platform == RuntimePlatform.Android ? Backend.PicoImpulse : Backend.UnityImpulse;
        }

        void Start() => ProbeParametric();

        /// <summary>The XR session may not be up on the first frame, so the probe retries for a few seconds.</summary>
        void ProbeParametric()
        {
            if (Application.platform != RuntimePlatform.Android) { Log(); return; }
            m_ProbeAttempts++;
            bool supported = false;
            PxrResult r;
            try { r = PXR_HapticParametric.GetSupported(ref supported); }
            catch (System.Exception e) { Debug.LogWarning($"[Haptics] parametric probe threw: {e.Message}"); m_ProbeAttempts = 99; Log(); return; }
            if (r == PxrResult.SUCCESS && supported)
            {
                var p = new PxrHapticParametricProperties();
                if (PXR_HapticParametric.GetProperties(1, ref p) == PxrResult.SUCCESS)
                {
                    if (p.minimumFirstFrameDuration > 0) m_FrameSec = System.Math.Max(m_FrameSec, (double)p.minimumFirstFrameDuration / NsPerSec);
                    if (p.minFrequencyHz > 0f && p.maxFrequencyHz > p.minFrequencyHz)
                    {
                        m_MinHz = Mathf.Max(DefaultMinHz, p.minFrequencyHz);
                        m_MaxHz = Mathf.Min(DefaultMaxHz, p.maxFrequencyHz);
                        if (m_MaxHz <= m_MinHz) { m_MinHz = p.minFrequencyHz; m_MaxHz = p.maxFrequencyHz; }
                    }
                }
                Active = Backend.Parametric;
                m_ProbeAttempts = 99;
                Log();
            }
            else if (r == PxrResult.SUCCESS || m_ProbeAttempts >= 8)
            {
                m_ProbeAttempts = 99;     // definitively unsupported (or never answered): keep the impulse backend
                Log();
            }
        }

        void Log() => Debug.Log($"[Haptics] backend={Active} refresh={RefreshSec * 1000:0}ms frame={m_FrameSec * 1000:0}ms (one-shot) range={m_MinHz:0}-{m_MaxHz:0}Hz intensity={s_Intensity:0.00}");

        void AddVoice(Channel c, HapticFx fx, float gain)
        {
            double now = Now;
            // start now and force a refresh this frame: the new single-shot effect replaces the current one
            double start = now;
            if (c.renderTime > now) c.renderTime = now;
            if (c.voices.Count >= MaxVoices) c.voices.RemoveAt(0);
            c.voices.Add(new Voice { fx = fx, start = start, gain = gain });
            if (fx.SilenceAfter > 0f)
            {
                c.silenceFrom = start + fx.Duration;
                c.silenceUntil = c.silenceFrom + fx.SilenceAfter;
            }
        }

        bool Silenced(Channel c, double t) => t >= c.silenceFrom && t < c.silenceUntil;

        bool BedLive(Channel c, double t) => c.bedAmp > 0.001f && t <= c.bedStamp + BedTimeout + m_FrameSec;

        /// <summary>Mixed output at time <paramref name="t"/>; call in increasing time order (advances the bed phase).</summary>
        void Mix(Channel c, double t, double dt, out float amp, out float hz)
        {
            amp = 0f;
            hz = 150f;
            if (c.bedPulseHz > 0f) { c.bedPhase += dt * c.bedPulseHz; c.bedPhase -= System.Math.Floor(c.bedPhase); }
            if (Silenced(c, t)) return;
            float duck = 0f;
            for (int i = 0; i < c.voices.Count; i++)
            {
                var v = c.voices[i];
                float lt = (float)(t - v.start);
                if (lt < 0f || lt > v.fx.Duration) continue;
                v.fx.Sample(lt, out float a, out float h);
                a *= v.gain;
                duck = Mathf.Max(duck, v.fx.Duck);
                if (a > amp) { amp = a; hz = h; }
            }
            if (BedLive(c, t))
            {
                float b = c.bedAmp * (1f - duck);
                if (c.bedPulseHz > 0f && c.bedPhase >= c.bedDuty) b = 0f;
                if (b > amp) { amp = b; hz = c.bedHz; }
            }
            amp = Mathf.Clamp01(amp * s_Intensity);
        }

        void LateUpdate()
        {
            if (m_ProbeAttempts < 8)
            {
                m_ProbeTimer -= Time.unscaledDeltaTime;
                if (m_ProbeTimer <= 0f) { m_ProbeTimer = 0.5f; ProbeParametric(); }
            }

            double now = Now;
            bool simulated = XRInput.SimulatedSource != null;
            for (int h = 0; h < 2; h++)
            {
                var c = m_Ch[h];
                if (simulated || s_Intensity <= 0f)
                {
                    c.voices.Clear();
                    c.lastSample = now;
                    continue;
                }
                if (Active == Backend.Parametric) UpdateParametric(c, now);
                else UpdateImpulse(c, now);

                for (int i = c.voices.Count - 1; i >= 0; i--)
                    if (c.voices[i].start + c.voices[i].fx.Duration < now - 0.01) c.voices.RemoveAt(i);
            }
        }

        // ------------------------------------------------------------------ parametric (single-shot refresh)

        void UpdateParametric(Channel c, double now)
        {
            bool active = c.voices.Count > 0 || BedLive(c, now);
            if (!c.streaming)
            {
                if (!active) return;
                c.streaming = true;
                c.renderTime = now;
                c.quiet = 0;
            }
            if (c.renderTime <= now)
            {
                c.renderTime = now;
                var r = Submit(c, m_FrameSec, RefreshSec);
                if (r == PxrResult.SUCCESS) m_ApplyFailures = 0;
                // SESSION_NOT_FOCUSED (headset off, system menu) is a pause, not a failure
                else if (r != PxrResult.SESSION_NOT_FOCUSED && ++m_ApplyFailures >= 10)
                {
                    Debug.LogWarning($"[Haptics] parametric haptics keep failing ({r}); falling back to PXR_Input.SendHapticImpulse");
                    Active = Backend.PicoImpulse;
                }
            }
            if (!active && c.quiet >= QuietToStop) c.streaming = false;
        }

        /// <summary>
        /// Renders [renderTime, renderTime + duration] as one single-shot effect and submits it.
        /// Only <paramref name="advance"/> seconds are committed (renderTime and the bed phase move by
        /// that much): the next refresh re-renders the overlap and replaces this effect.
        /// </summary>
        PxrResult Submit(Channel c, double duration, double advance)
        {
            double t0 = c.renderTime;
            int count = Mathf.Max(2, (int)System.Math.Round(duration / SampleStep) + 1);
            long durNs = (long)(duration * NsPerSec);
            var amps = Buffer(c.ampBuf, count);
            var freqs = Buffer(c.freqBuf, count);

            // transients that fall in this frame
            c.taps.Clear();
            double t1 = t0 + duration;
            for (int i = 0; i < c.voices.Count && c.taps.Count < MaxTaps; i++)
            {
                var v = c.voices[i];
                var taps = v.fx.Taps;
                for (int k = 0; k < taps.Length && c.taps.Count < MaxTaps; k++)
                {
                    double at = v.start + taps[k].x;
                    if (at < t0 || at >= t1 || Silenced(c, at)) continue;
                    c.taps.Add(new XrHapticParametricTransientEXT
                    {
                        time = (long)((at - t0) * NsPerSec),
                        amplitude = Mathf.Clamp01(taps[k].y * v.gain * s_Intensity),
                        frequency = NormHz(taps[k].z),
                    });
                }
            }
            if (c.taps.Count > 1) c.taps.Sort(s_CompareTaps);
            for (int i = 1; i < c.taps.Count; i++)
                if (c.taps[i].time <= c.taps[i - 1].time) { var tp = c.taps[i]; tp.time = c.taps[i - 1].time + 1000; c.taps[i] = tp; }
            while (c.taps.Count > 0 && c.taps[c.taps.Count - 1].time > durNs) c.taps.RemoveAt(c.taps.Count - 1);

            float peak = 0f;
            double prev = t0;   // t0 was the previous frame's last sample: don't advance the bed phase twice
            double tCommit = t0 + advance;
            double phaseAtCommit = c.bedPhase;
            bool committed = false;
            for (int i = 0; i < count; i++)
            {
                double ts = i == count - 1 ? t1 : t0 + i * SampleStep;
                Mix(c, ts, ts - prev, out float a, out float hz);
                prev = ts;
                if (!committed && ts >= tCommit - 1e-6) { committed = true; phaseAtCommit = c.bedPhase; }
                long tns = (i == count - 1 ? durNs : (long)(i * SampleStep * NsPerSec));
                for (int k = 0; k < c.taps.Count; k++)
                    if (System.Math.Abs(c.taps[k].time - tns) <= (long)(TapFloorWindow * NsPerSec)) { a = Mathf.Max(a, TapFloor); break; }
                if (ts < tCommit + 1e-6) peak = Mathf.Max(peak, a);
                amps[i] = new XrHapticParametricPointEXT { time = tns, value = a };
                freqs[i] = new XrHapticParametricPointEXT { time = tns, value = NormHz(hz) };
            }
            c.bedPhase = phaseAtCommit;

            c.quiet = peak < 0.005f && c.taps.Count == 0 ? c.quiet + advance : 0;
            c.renderTime = tCommit;

            var vib = new PxrHapticParametricVibration
            {
                amplitudePoints = amps,
                frequencyPoints = freqs,
                transients = c.taps.Count > 0 ? TapArray(c.taps) : null,
                minFrequencyHz = m_MinHz,
                maxFrequencyHz = m_MaxHz,
                streamFrameType = XrHapticParametricStreamFrameTypeEXT.XR_HAPTIC_PARAMETRIC_STREAM_FRAME_TYPE_NONE_EXT,
            };
            var r = PXR_HapticParametric.Apply(c.index, vib);
            if (r != PxrResult.SUCCESS && (m_LoggedErrors.Add(r) || ++m_FailureLogs <= 5))
                Debug.LogWarning($"[Haptics] Apply failed: {r} hand={c.index} lag={(Now - t0) * 1000:0}ms points={count} taps={c.taps.Count} dur={duration * 1000:0}ms");
            return r;
        }

        float NormHz(float hz) => Mathf.Clamp01((hz - m_MinHz) / (m_MaxHz - m_MinHz));

        static XrHapticParametricPointEXT[] Buffer(Dictionary<int, XrHapticParametricPointEXT[]> cache, int count)
        {
            if (!cache.TryGetValue(count, out var b)) { b = new XrHapticParametricPointEXT[count]; cache[count] = b; }
            return b;
        }

        XrHapticParametricTransientEXT[] TapArray(List<XrHapticParametricTransientEXT> taps)
        {
            var b = m_TapBuf[taps.Count] ??= new XrHapticParametricTransientEXT[taps.Count];
            for (int i = 0; i < taps.Count; i++) b[i] = taps[i];
            return b;
        }

        // ------------------------------------------------------------------ impulse fallback

        void UpdateImpulse(Channel c, double now)
        {
            double dt = now - c.lastSample;
            if (dt < 0 || dt > 0.25) dt = 0;

            float tapAmp = 0f, tapHz = 150f;
            for (int i = 0; i < c.voices.Count; i++)
            {
                var v = c.voices[i];
                foreach (var tp in v.fx.Taps)
                {
                    double at = v.start + tp.x;
                    if (at <= c.lastSample || at > now || Silenced(c, at)) continue;
                    float a = tp.y * v.gain * s_Intensity;
                    if (a > tapAmp) { tapAmp = a; tapHz = tp.z; }
                }
            }
            Mix(c, now, dt, out float amp, out float hz);
            c.lastSample = now;

            if (tapAmp > 0f)
            {
                Send(c, Mathf.Max(Mathf.Clamp01(tapAmp), amp), 0.03f, tapHz, now);
                c.holdUntil = now + 0.03;
                return;
            }
            if (now < c.holdUntil) return;
            if (amp > 0.01f)
            {
                if (!c.on || Mathf.Abs(amp - c.sentAmp) > 0.04f || Mathf.Abs(hz - c.sentHz) > 10f || now - c.sentAt > 0.025)
                    Send(c, amp, 0.04f, hz, now);
            }
            else if (c.on) Send(c, 0f, 0f, hz, now);
        }

        void Send(Channel c, float amp, float seconds, float hz, double now)
        {
            c.on = amp > 0f;
            c.sentAmp = amp;
            c.sentHz = hz;
            c.sentAt = now;
            if (Active == Backend.PicoImpulse)
            {
                var type = c.index == 0 ? PXR_Input.VibrateType.LeftController : PXR_Input.VibrateType.RightController;
                PXR_Input.SendHapticImpulse(type, amp, Mathf.RoundToInt(seconds * 1000f), Mathf.RoundToInt(Mathf.Clamp(hz, 50f, 500f)));
                return;
            }
            var device = XRInput.GetDevice(c.index == 0 ? Hand.Left : Hand.Right);
            if (!device.isValid) return;
            if (amp <= 0f) device.StopHaptics();
            else if (device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse) device.SendHapticImpulse(0, amp, seconds);
        }
    }

    /// <summary>
    /// The game's haptic vocabulary. Low (50–100 Hz) = weight, water, the fish; mid (~170 Hz) =
    /// strikes; high (300+ Hz) = mechanism (ratchet, drag, snapping line).
    /// </summary>
    public static class Hx
    {
        // casting
        public static readonly HapticFx Cast = new HapticFx(0f, 0f, 300f, 0.03f, 0.55f, 260f, 0.12f, 0.2f, 120f, 0.16f, 0f, 100f);
        public static readonly HapticFx Splashdown = new HapticFx(0f, 0.5f, 70f, 0.03f, 0.45f, 65f, 0.14f, 0f, 55f).Tap(0f, 0.6f, 120f);

        // waiting / strike
        public static readonly HapticFx Nibble = new HapticFx(0f, 0.18f, 200f, 0.05f, 0.18f, 200f, 0.06f, 0f, 200f).Tap(0f, 0.55f, 220f);
        public static readonly HapticFx Bite = new HapticFx(
                0f, 1f, 80f, 0.07f, 0.9f, 75f, 0.1f, 0f, 70f, 0.15f, 0f, 70f,
                0.16f, 0.95f, 80f, 0.24f, 0.8f, 75f, 0.3f, 0f, 70f)
            .Tap(0f, 1f, 170f).Tap(0.16f, 1f, 170f);
        // a fake bite: ONE heavy thump, no second beat and no tugging after it
        public static readonly HapticFx FakeBite = new HapticFx(0f, 0.9f, 80f, 0.06f, 0.8f, 75f, 0.1f, 0f, 70f).Tap(0f, 0.9f, 170f);
        // yanked too early: a quick flick away, then nothing
        public static readonly HapticFx Spooked = new HapticFx(0f, 0.6f, 200f, 0.08f, 0.2f, 120f, 0.15f, 0f, 80f).ThenSilence(0.5f);
        public static readonly HapticFx HookSet =new HapticFx(0f, 1f, 90f, 0.06f, 1f, 80f, 0.22f, 0f, 60f).Tap(0f, 1f, 170f);

        // the fight
        public static readonly HapticFx Rush = new HapticFx(0f, 0.25f, 60f, 0.35f, 1f, 90f, 0.5f, 0.7f, 90f, 0.6f, 0f, 80f);
        public static readonly HapticFx SideRun = new HapticFx(0f, 0.75f, 110f, 0.12f, 0.75f, 110f, 0.28f, 0f, 90f).Tap(0f, 0.9f, 170f);
        public static readonly HapticFx JumpBeat = new HapticFx(0f, 0.7f, 60f, 0.04f, 0.5f, 60f, 0.08f, 0f, 60f).Tap(0f, 0.8f, 90f).WithDuck(1f);
        /// <summary>Top of the hero leap, as time slows: one deep, slow thump, then stillness.</summary>
        public static readonly HapticFx ApexThump = new HapticFx(0f, 0.9f, 40f, 0.15f, 0.55f, 35f, 0.45f, 0f, 30f).ThenSilence(0.4f);
        /// <summary>The bow lands: a sharp, bright hit that snaps time back.</summary>
        public static readonly HapticFx BowHit = new HapticFx(0f, 1f, 95f, 0.05f, 1f, 80f, 0.22f, 0f, 60f).Tap(0f, 1f, 210f);
        public static readonly HapticFx JumpSplash = new HapticFx(0f, 1f, 55f, 0.08f, 1f, 60f, 0.35f, 0f, 50f).Tap(0f, 1f, 120f);
        public static readonly HapticFx NoBow = new HapticFx(0f, 1f, 320f, 0.2f, 0.9f, 280f, 0.3f, 0f, 250f)
            .Tap(0f, 1f, 400f).Tap(0.07f, 1f, 400f).Tap(0.14f, 1f, 400f);
        public static readonly HapticFx Snap = new HapticFx(0f, 1f, 350f, 0.05f, 1f, 300f, 0.12f, 0f, 200f).Tap(0f, 1f, 450f).ThenSilence(1f);
        public static readonly HapticFx HookLost = new HapticFx(0f, 0.5f, 80f, 0.25f, 0f, 60f).ThenSilence(0.6f);
        public static readonly HapticFx DragZip = new HapticFx(0f, 0.3f, 380f, 0.02f, 0.3f, 380f, 0.025f, 0f, 380f).Tap(0f, 0.6f, 420f).WithDuck(0f);

        // the reel
        public static readonly HapticFx Ratchet = new HapticFx(0f, 0.15f, 320f, 0.025f, 0.15f, 320f, 0.03f, 0f, 320f).Tap(0f, 0.5f, 340f).WithDuck(0f);
        public static readonly HapticFx Detent = new HapticFx(0f, 0.12f, 260f, 0.02f, 0.12f, 260f, 0.025f, 0f, 260f).Tap(0f, 0.4f, 280f).WithDuck(0f);
        public static readonly HapticFx Grab = new HapticFx(0f, 0.45f, 200f, 0.05f, 0f, 180f).Tap(0f, 0.6f, 220f);

        // landing and handling the fish
        public static readonly HapticFx LandBurst = new HapticFx(0f, 0.9f, 70f, 0.1f, 0.8f, 65f, 0.35f, 0f, 50f).Tap(0f, 1f, 140f);
        public static readonly HapticFx Flop = new HapticFx(0f, 0.5f, 85f, 0.05f, 0.35f, 80f, 0.09f, 0f, 80f).Tap(0f, 0.6f, 110f);
        public static readonly HapticFx Thrash = new HapticFx(
            0f, 0.5f, 85f, 0.04f, 0.1f, 85f, 0.07f, 0.5f, 85f, 0.11f, 0.1f, 85f, 0.14f, 0.45f, 85f, 0.2f, 0f, 80f);
        public static readonly HapticFx Catch = new HapticFx(0f, 0.6f, 150f, 0.06f, 0.5f, 170f, 0.16f, 0f, 200f).Tap(0f, 0.7f, 250f);
        public static readonly HapticFx Hover = new HapticFx(0f, 0.12f, 260f, 0.02f, 0f, 260f).Tap(0f, 0.4f, 280f).WithDuck(0f);
        public static readonly HapticFx TankDrop = new HapticFx(0f, 0.6f, 70f, 0.15f, 0f, 55f).Tap(0f, 0.6f, 110f);
        public static readonly HapticFx Release = new HapticFx(0f, 0.4f, 120f, 0.1f, 0f, 100f);
    }
}
