using UnityEngine;
using UnityEngine.Rendering;
#if ENABLE_PICO_XR_SDK
using ByteDance.PICO.XR;
#endif

namespace UpsideDownFishing
{
    /// <summary>
    /// Matches the virtual layer to the real room's lighting. PICO light estimation gives an environment
    /// cubemap of the room (applied as the custom reflection by <c>PXR_LightEstimationManager</c>); each
    /// time it updates, the 1x1 top mip of its six faces is read back asynchronously (6 pixels, no stall)
    /// and turned into a room exposure + colour tint, published as the global <c>_UDF_RoomLight</c>
    /// (UDF_RoomTint in UDF_Underwater.hlsl). The cubemap has no absolute scale we can trust, so exposure is
    /// relative to an adapted reference level, like an eye: it rises quickly toward brighter readings and
    /// drifts down slowly (~100 s), so turning the lights off dims fish, rod and sea, and a single bright
    /// reading (looking at a lamp) cannot keep the whole scene dark.
    /// Without light estimation (editor, unsupported device) the tint stays neutral.
    /// </summary>
    public class RoomLight : MonoBehaviour
    {
        static readonly int RoomLightId = Shader.PropertyToID("_UDF_RoomLight");
        // the water surface reflects the room cubemap (unity_SpecCube0) only once a real estimate exists
        static readonly int RoomEnvOnId = Shader.PropertyToID("_UDF_RoomEnvOn");

        [Tooltip("Darkest the virtual layer gets in a dim room (fraction of full brightness).")]
        public float minExposure = 0.6f;
        [Tooltip("How much of the room's colour cast is applied (0 = none, 1 = full).")]
        public float tintAmount = 0.3f;

        Color m_Current = Color.white, m_Target = Color.white;
        float m_RefLum;
        bool m_Pending, m_InFlight;
        float m_PendingAt;

        void Awake()
        {
            Publish(Color.white);
            Shader.SetGlobalFloat(RoomEnvOnId, 0f);
        }

        void OnDestroy()
        {
            Shader.SetGlobalColor(RoomLightId, new Color(1, 1, 1, 0));
            Shader.SetGlobalFloat(RoomEnvOnId, 0f);
        }

#if ENABLE_PICO_XR_SDK && !UNITY_EDITOR
        void Start() => gameObject.AddComponent<PXR_LightEstimationManager>();
        void OnEnable() => PXR_Manager.LightEstimationUpdated += OnEstimateUpdated;
        void OnDisable() => PXR_Manager.LightEstimationUpdated -= OnEstimateUpdated;

        // the manager queries and copies the new cubemap first; read it a moment later
        void OnEstimateUpdated() { m_Pending = true; m_PendingAt = Time.unscaledTime + 0.5f; }
#endif

        void Update()
        {
            if (m_Pending && !m_InFlight && Time.unscaledTime >= m_PendingAt)
            {
                m_Pending = false;
                RequestReadback();
            }
            // ease, so a light switch fades the scene over a second instead of popping
            m_Current = Color.Lerp(m_Current, m_Target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 1.5f));
            Publish(m_Current);
        }

        void RequestReadback()
        {
            var rt = RenderSettings.customReflectionTexture as RenderTexture;
            if (rt == null || rt.dimension != TextureDimension.Cube || !SystemInfo.supportsAsyncGPUReadback) return;
            int mip = Mathf.Max(0, rt.mipmapCount - 1);
            m_InFlight = true;
            AsyncGPUReadback.Request(rt, mip, 0, 1, 0, 1, 0, 6, TextureFormat.RGBAFloat, OnReadback);
        }

        void OnReadback(AsyncGPUReadbackRequest req)
        {
            m_InFlight = false;
            if (req.hasError || this == null) return;
            Color sum = Color.black;
            for (int face = 0; face < 6; face++) sum += req.GetData<Color>(face)[0];
            Color avg = sum / 6f;
            float lum = 0.2126f * avg.r + 0.7152f * avg.g + 0.0722f * avg.b;
            if (!(lum > 1e-5f)) return;   // also rejects NaN
            Shader.SetGlobalFloat(RoomEnvOnId, 1f);   // the cubemap holds the real room now

            // adapted reference: half-way up toward a brighter reading, ~10 % per reading back down (readings
            // arrive every ~15 s)
            if (m_RefLum <= 0f) m_RefLum = lum;
            else m_RefLum = lum > m_RefLum ? Mathf.Lerp(m_RefLum, lum, 0.5f) : Mathf.Lerp(m_RefLum, lum, 0.1f);
            float exposure = Mathf.Clamp(Mathf.Pow(lum / m_RefLum, 0.45f), minExposure, 1f);
            // colour cast with the brightness divided out, kept within a sane range
            var tint = new Color(Mathf.Clamp(avg.r / lum, 0.8f, 1.25f), Mathf.Clamp(avg.g / lum, 0.8f, 1.25f), Mathf.Clamp(avg.b / lum, 0.8f, 1.25f));
            tint = Color.Lerp(Color.white, tint, tintAmount);
            m_Target = tint * exposure;
            Debug.Log($"[UDF] RoomLight avg=({avg.r:F3},{avg.g:F3},{avg.b:F3}) lum={lum:F3} ref={m_RefLum:F3} exposure={exposure:F2} tint=({tint.r:F2},{tint.g:F2},{tint.b:F2})");
        }

        static void Publish(Color c) => Shader.SetGlobalColor(RoomLightId, new Color(c.r, c.g, c.b, 1f));
    }
}
