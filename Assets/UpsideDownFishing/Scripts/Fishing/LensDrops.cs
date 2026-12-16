using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// Water splashed onto the headset's "visor": a few drops that land with a little splat, cling,
    /// then slide down leaving a wet trail and dry off. Head-locked (child of the camera) at a
    /// comfortable focus distance, kept out of the very centre of view so they never block the
    /// action. Runs on real time (the visor is in the player's world, not the slowed-down sea).
    /// </summary>
    public class LensDrops : MonoBehaviour
    {
        const float Depth = 0.3f;              // m in front of the eyes
        const int Max = 20;

        struct Drop { public Vector2 pos; public float size, age, life, slideDelay, speed, wobble, startY; }

        static LensDrops s_Instance;
        readonly List<Drop> m_Drops = new List<Drop>();
        Mesh m_Mesh;
        MeshRenderer m_Renderer;
        readonly List<Vector3> m_V = new List<Vector3>();
        readonly List<Vector2> m_UV = new List<Vector2>();
        readonly List<Color> m_C = new List<Color>();
        readonly List<int> m_T = new List<int>();

        /// <summary>Splash <paramref name="count"/> drops onto the visor (biased toward <paramref name="fromWorld"/>'s side).</summary>
        public static void Splash(int count, Vector3? fromWorld = null)
        {
            var cam = Camera.main;
            if (cam == null || count <= 0) return;
            if (s_Instance == null || s_Instance.transform.parent != cam.transform)
            {
                if (s_Instance != null) Destroy(s_Instance.gameObject);
                var go = new GameObject("LensDrops");
                go.transform.SetParent(cam.transform, false);
                s_Instance = go.AddComponent<LensDrops>();
            }
            Vector2 bias = Vector2.zero;
            if (fromWorld.HasValue)
            {
                Vector3 local = cam.transform.InverseTransformPoint(fromWorld.Value);
                bias = new Vector2(local.x, local.y) * 0.15f;
            }
            for (int i = 0; i < count; i++) s_Instance.Add(bias);
        }

        void Awake()
        {
            m_Mesh = new Mesh { name = "LensDrops" };
            m_Mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = m_Mesh;
            m_Renderer = gameObject.AddComponent<MeshRenderer>();
            m_Renderer.sharedMaterial = UDFAssets.New(UDFAssets.LensDrop);
            m_Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Renderer.receiveShadows = false;
            m_Renderer.enabled = false;
        }

        void OnDestroy()
        {
            if (s_Instance == this) s_Instance = null;
            if (m_Mesh != null) Destroy(m_Mesh);
            if (m_Renderer != null && m_Renderer.sharedMaterial != null) Destroy(m_Renderer.sharedMaterial);
        }

        void Add(Vector2 bias)
        {
            if (m_Drops.Count >= Max) m_Drops.RemoveAt(0);
            // a ring around the centre of view (|p| 0.05..0.13 m at 0.3 m ≈ 10..23°), a bit low
            Vector2 p;
            int guard = 0;
            do
            {
                float ang = Random.Range(0f, Mathf.PI * 2f);
                float r = Random.Range(0.05f, 0.13f);
                p = new Vector2(Mathf.Cos(ang) * r * 1.25f, Mathf.Sin(ang) * r * 0.9f - 0.015f) + bias;
            } while (p.magnitude < 0.05f && ++guard < 8);
            float size = Random.Range(0.008f, 0.02f);
            // cling for a moment, then creep down slowly (bigger drops run faster), dry off after a while
            m_Drops.Add(new Drop
            {
                pos = p, startY = p.y, size = size, age = 0f, life = Random.Range(5f, 8f),
                slideDelay = Random.Range(0.5f, 1.6f), speed = Random.Range(0.006f, 0.014f) * (size / 0.012f),
                wobble = Random.Range(0f, 10f),
            });
        }

        void LateUpdate()
        {
            if (m_Drops.Count == 0)
            {
                if (m_Renderer.enabled) m_Renderer.enabled = false;
                return;
            }
            float dt = Time.unscaledDeltaTime;
            for (int i = m_Drops.Count - 1; i >= 0; i--)
            {
                var d = m_Drops[i];
                d.age += dt;
                if (d.age > d.slideDelay)
                {
                    // slides down in little stick-slip jerks, wandering sideways a touch
                    float jerk = Mathf.Max(0f, 0.35f + 0.65f * Mathf.Sin((d.age + d.wobble) * 4f));
                    float ramp = Mathf.Clamp01((d.age - d.slideDelay) / 1.2f);   // gathers speed as it starts to run
                    d.pos.y -= d.speed * jerk * ramp * dt;
                    d.pos.x += Mathf.Sin((d.age + d.wobble) * 2.3f) * 0.002f * dt;
                }
                if (d.age >= d.life) { m_Drops.RemoveAt(i); continue; }
                m_Drops[i] = d;
            }
            bool active = m_Drops.Count > 0;
            if (m_Renderer.enabled != active) m_Renderer.enabled = active;
            if (active) Build();
        }

        void Build()
        {
            m_V.Clear(); m_UV.Clear(); m_C.Clear(); m_T.Clear();
            foreach (var d in m_Drops)
            {
                // splat in: overshoots then settles; fades as it dries
                float k = d.age / 0.12f;
                float pop = d.age < 0.12f ? Mathf.Lerp(0.3f, 1.15f, k) : Mathf.Lerp(1.15f, 1f, Mathf.Clamp01((d.age - 0.12f) / 0.15f));
                float fade = Mathf.Clamp01((d.life - d.age) / 1.5f) * Mathf.Clamp01(d.age / 0.05f);
                float slid = Mathf.Max(0f, d.startY - d.pos.y);
                // a running drop stretches a little and leaves a wet streak back to where it landed
                float w = d.size * pop, dropH = d.size * pop * (2.8f + Mathf.Min(slid * 8f, 0.5f));   // teardrop: ~1.4x taller than wide
                float trail = Mathf.Min(slid, 0.07f);
                float h = dropH + trail;
                Vector3 c = new Vector3(d.pos.x, d.pos.y, Depth);
                Vector3 bl = c + new Vector3(-w, -dropH * 0.5f, 0), br = c + new Vector3(w, -dropH * 0.5f, 0);
                Vector3 tl = bl + new Vector3(0, h, 0), tr = br + new Vector3(0, h, 0);
                int b = m_V.Count;
                m_V.Add(bl); m_V.Add(br); m_V.Add(tr); m_V.Add(tl);
                m_UV.Add(new Vector2(0, 0)); m_UV.Add(new Vector2(1, 0)); m_UV.Add(new Vector2(1, 1)); m_UV.Add(new Vector2(0, 1));
                var col = new Color(dropH / h, trail > 0.002f ? 1f : 0f, 1f, fade);
                m_C.Add(col); m_C.Add(col); m_C.Add(col); m_C.Add(col);
                m_T.Add(b); m_T.Add(b + 2); m_T.Add(b + 1); m_T.Add(b); m_T.Add(b + 3); m_T.Add(b + 2);
            }
            m_Mesh.Clear();
            m_Mesh.SetVertices(m_V); m_Mesh.SetUVs(0, m_UV); m_Mesh.SetColors(m_C); m_Mesh.SetTriangles(m_T, 0);
            m_Mesh.bounds = new Bounds(new Vector3(0, 0, Depth), Vector3.one);
        }
    }
}
