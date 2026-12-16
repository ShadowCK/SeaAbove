using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// Dressing for a hooked fish's leap out of the ceiling sea (the "hero leap"):
    ///  * water ribbon: a stream of water trailing from the hole in the surface to the fish's tail
    ///  * glints: sparkling droplets that hang in the air during the slow motion
    ///  * light shaft: a soft beam of sea light falling through the hole onto the fish
    ///  * the fish itself turns wet (UDF/Underwater "_Wet": air lighting, Fresnel reflection of the
    ///    sea overhead, sharp highlights, water film, beaded droplets) and gets a brighter rim.
    /// Everything runs on scaled time, so it slows down with <see cref="SlowMo"/>.
    /// </summary>
    public class JumpFx : MonoBehaviour
    {
        const int MaxPoints = 36, ShaftSegs = 20;
        static readonly int WetId = Shader.PropertyToID("_Wet");
        static readonly int RimLightId = Shader.PropertyToID("_RimLight");

        Camera m_Cam;
        FishAgent m_Fish;
        Material m_FishMat;
        bool m_FishHasWet, m_FishHasRim;
        float m_BaseRim, m_Wet, m_WetTarget, m_Rim, m_RimTarget;
        bool m_Hero, m_Airborne;
        Vector3 m_Hole;
        readonly List<Object> m_OwnedResources = new List<Object>();

        // ribbon
        readonly List<Vector3> m_Points = new List<Vector3>();
        Mesh m_RibbonMesh;
        MeshRenderer m_RibbonRenderer;
        float m_RibbonAlpha, m_RibbonWidth;
        readonly List<Vector3> m_V = new List<Vector3>();
        readonly List<Vector2> m_UV = new List<Vector2>();
        readonly List<Color> m_C = new List<Color>();
        readonly List<int> m_T = new List<int>();

        // light shaft
        Mesh m_ShaftMesh;
        MeshRenderer m_ShaftRenderer;
        float m_ShaftAlpha, m_ShaftTarget;

        ParticleSystem m_Glints, m_Spray;

        // rings (foam rings on the surface, shockwaves facing the viewer) + a soft halo behind the fish
        struct Ring { public Vector3 pos, normal; public float r0, r1, t, life, alpha; public bool billboard; public Color color; }
        readonly List<Ring> m_Rings = new List<Ring>();
        Mesh m_RingMesh, m_HaloMesh;
        MeshRenderer m_RingRenderer, m_HaloRenderer;
        float m_Halo;
        Vector3 m_FishPos, m_FishVel;

        void Awake()
        {
            var rib = new GameObject("WaterRibbon");
            rib.transform.SetParent(transform, false);
            m_RibbonMesh = new Mesh { name = "WaterRibbon" };
            m_RibbonMesh.MarkDynamic();
            rib.AddComponent<MeshFilter>().sharedMesh = m_RibbonMesh;
            m_RibbonRenderer = rib.AddComponent<MeshRenderer>();
            var ribMat = UDFAssets.New(UDFAssets.WaterRibbon);
            m_OwnedResources.Add(m_RibbonMesh);
            m_OwnedResources.Add(ribMat);
            m_RibbonRenderer.sharedMaterial = ribMat;
            m_RibbonRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_RibbonRenderer.receiveShadows = false;
            m_RibbonRenderer.enabled = false;

            var shaft = new GameObject("LightShaft");
            shaft.transform.SetParent(transform, false);
            m_ShaftMesh = new Mesh { name = "LightShaft" };
            m_ShaftMesh.MarkDynamic();
            shaft.AddComponent<MeshFilter>().sharedMesh = m_ShaftMesh;
            m_ShaftRenderer = shaft.AddComponent<MeshRenderer>();
            var shaftMat = UDFAssets.Glow_(new Color(0.8f, 0.96f, 1f, 1f));
            m_OwnedResources.Add(m_ShaftMesh);
            m_OwnedResources.Add(shaftMat);
            m_ShaftRenderer.sharedMaterial = shaftMat;
            m_ShaftRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_ShaftRenderer.receiveShadows = false;
            m_ShaftRenderer.enabled = false;

            m_Glints = MakeGlints();
            m_Spray = MakeSpray();
            m_RingRenderer = MakeMeshObject("Rings", UDFAssets.Glow_(Color.white), out m_RingMesh);
            m_HaloRenderer = MakeMeshObject("Halo", UDFAssets.Glow_(Color.white), out m_HaloMesh);
        }

        void OnDestroy()
        {
            for (int i = 0; i < m_OwnedResources.Count; i++)
                if (m_OwnedResources[i] != null) Destroy(m_OwnedResources[i]);
            m_OwnedResources.Clear();
        }

        MeshRenderer MakeMeshObject(string name, Material mat, out Mesh mesh)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            m_OwnedResources.Add(mesh);
            m_OwnedResources.Add(mat);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.enabled = false;
            return r;
        }

        /// <summary>Real water drops (stretched along their motion), pulled back up toward the sea.</summary>
        ParticleSystem MakeSpray()
        {
            var go = new GameObject("Spray");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false; main.playOnAwake = false;
            main.maxParticles = 900;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.45f;   // anti-gravity: back up into the sea
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                      new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 0.75f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            var sprayMat = UDFAssets.Glow_(new Color(0.88f, 0.98f, 1f), 0.6f);
            m_OwnedResources.Add(sprayMat);
            r.sharedMaterial = sprayMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.04f; r.lengthScale = 1.4f;
            go.AddComponent<BubbleClipper>().mode = BubbleClipper.Mode.ReturnToSurface;
            ps.Play();
            return ps;
        }

        ParticleSystem MakeGlints()
        {
            var go = new GameObject("Glints");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false; main.playOnAwake = false;
            main.maxParticles = 300;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.12f;   // the room's anti-gravity: drift back up toward the sea
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var sol = ps.sizeOverLifetime; sol.enabled = true;
            // twinkle: pop in, shimmer, shrink away
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0f), new Keyframe(0.1f, 1f), new Keyframe(0.3f, 0.45f), new Keyframe(0.5f, 1f),
                new Keyframe(0.7f, 0.5f), new Keyframe(0.85f, 0.9f), new Keyframe(1f, 0f)));
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            var mat = UDFAssets.Glow_(Color.white);
            mat.SetFloat("_Star", 1f);
            m_OwnedResources.Add(mat);
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        // ------------------------------------------------------------------ API

        /// <summary>The fish breaks the surface at <paramref name="hole"/>.</summary>
        public void Begin(FishAgent fish, Vector3 hole, bool hero, Vector3 launchDir)
        {
            Clear();
            m_Fish = fish;
            m_Hole = hole;
            m_Hero = hero;
            m_Airborne = true;
            var mr = fish != null ? fish.GetComponent<MeshRenderer>() : null;
            m_FishMat = mr != null ? mr.material : null;
            m_FishHasWet = m_FishMat != null && m_FishMat.HasProperty(WetId);
            m_FishHasRim = m_FishMat != null && m_FishMat.HasProperty(RimLightId);
            m_BaseRim = m_FishHasRim ? m_FishMat.GetFloat(RimLightId) : 0f;
            m_Rim = m_BaseRim;
            m_WetTarget = 1f;
            m_RimTarget = hero ? 0.75f : 0.45f;
            m_Points.Clear();
            m_Points.Add(hole);
            m_RibbonWidth = fish != null ? Mathf.Clamp(fish.Species.length * 0.3f, 0.05f, 0.2f) : 0.08f;
            m_RibbonAlpha = 1f;
            m_RibbonRenderer.enabled = true;
            m_ShaftTarget = hero ? 1f : 0.5f;
            m_ShaftRenderer.enabled = true;
            Glints(hole + Vector3.down * 0.05f, hero ? 24 : 10, 0.25f, 1.2f);
            m_FishPos = hole; m_FishVel = launchDir;

            // a column of water torn out of the sea with the fish
            Vector3 ld = launchDir.sqrMagnitude > 1e-6f ? launchDir.normalized : Vector3.down;
            Spray(hole, ld, hero ? 70 : 35, 0.12f, 1.2f, 3.4f, 0.35f);
            Spray(hole, Vector3.down, hero ? 30 : 15, 0.1f, 0.6f, 1.8f, 0.9f);     // crown thrown wide
            SurfaceRing(hole, 0.05f, hero ? 0.75f : 0.5f, 0.9f, 0.7f);
            SurfaceRing(hole, 0.02f, hero ? 0.45f : 0.3f, 0.6f, 0.5f);
            for (int i = 0; i < 4; i++)
            {
                Vector2 o = Random.insideUnitCircle * 0.25f;
                CeilingWater.AddRipple(hole + new Vector3(o.x, 0, o.y));
            }
        }

        /// <summary>Each airborne frame: where the tail is now.</summary>
        public void Tick(Vector3 tail, Vector3 fishPos, Vector3 fishVel, float fishLen)
        {
            if (!m_Airborne) return;
            m_FishPos = fishPos; m_FishVel = fishVel;
            // water streaming off the body; thrown off along the flight and by the tail beat
            float rate = (m_Hero ? 90f : 50f) * Time.deltaTime;
            int n = Mathf.FloorToInt(rate) + (Random.value < rate - Mathf.Floor(rate) ? 1 : 0);
            var ep = new ParticleSystem.EmitParams();
            for (int i = 0; i < n; i++)
            {
                ep.position = Vector3.Lerp(fishPos, tail, Random.value) + Random.insideUnitSphere * fishLen * 0.18f;
                ep.velocity = fishVel * Random.Range(0.25f, 0.7f) + Random.insideUnitSphere * 0.7f;
                ep.startSize = Random.Range(0.006f, 0.016f);
                ep.startLifetime = Random.Range(0.6f, 1.2f);
                ep.startColor = new Color(1, 1, 1, Random.Range(0.6f, 1f));
                m_Spray.Emit(ep, 1);
            }
            if (m_Points.Count == 0 || (tail - m_Points[m_Points.Count - 1]).sqrMagnitude > 0.025f * 0.025f)
            {
                m_Points.Add(tail);
                if (m_Points.Count > MaxPoints) m_Points.RemoveAt(1);   // keep the hole as the root
            }
            else m_Points[m_Points.Count - 1] = tail;
            // shed a droplet off the stream now and then
            if (m_Points.Count > 2 && Random.value < Time.deltaTime * 20f)
                SplashFx.Drip(m_Points[Random.Range(1, m_Points.Count)]);
        }

        /// <summary>The fish reaches the top of its leap (slow motion starts): a burst of hanging droplets.</summary>
        public void Apex(Vector3 fishPos, float radius)
        {
            Glints(fishPos, m_Hero ? 60 : 20, radius, 0.35f);
            // droplets hanging around the fish, barely moving (they float in the slow motion)
            var ep = new ParticleSystem.EmitParams();
            int n = m_Hero ? 80 : 30;
            for (int i = 0; i < n; i++)
            {
                Vector3 o = Random.insideUnitSphere;
                ep.position = fishPos + o * radius * Random.Range(0.6f, 1.5f);
                ep.velocity = m_FishVel * 0.3f + o * Random.Range(0.1f, 0.5f);
                ep.startSize = Random.Range(0.005f, 0.02f);
                ep.startLifetime = Random.Range(0.8f, 1.6f);
                ep.startColor = new Color(1, 1, 1, Random.Range(0.7f, 1f));
                m_Spray.Emit(ep, 1);
            }
            if (m_Hero) Shockwave(fishPos, radius * 0.6f, radius * 2.6f, 0.45f, new Color(0.85f, 0.97f, 1f), 0.55f);
        }

        /// <summary>A splash of real drops in a cone around <paramref name="dir"/>.</summary>
        void Spray(Vector3 at, Vector3 dir, int n, float jitter, float vMin, float vMax, float spread)
        {
            var ep = new ParticleSystem.EmitParams();
            for (int i = 0; i < n; i++)
            {
                ep.position = at + Random.insideUnitSphere * jitter;
                ep.velocity = (dir + Random.insideUnitSphere * spread).normalized * Random.Range(vMin, vMax);
                ep.startSize = Random.Range(0.006f, 0.02f);
                ep.startLifetime = Random.Range(0.6f, 1.3f);
                ep.startColor = new Color(1, 1, 1, Random.Range(0.6f, 1f));
                m_Spray.Emit(ep, 1);
            }
        }

        /// <summary>The slack line jerks: water flicks off along it.</summary>
        public void LineShed(Vector3[] pts, int count)
        {
            var ep = new ParticleSystem.EmitParams();
            for (int i = 1; i < count - 1; i++)
                for (int k = 0; k < 3; k++)
                {
                    ep.position = Vector3.Lerp(pts[i], pts[i + 1], Random.value);
                    ep.velocity = Random.insideUnitSphere * 0.5f + Vector3.down * 0.3f;
                    ep.startSize = Random.Range(0.004f, 0.01f);
                    ep.startLifetime = Random.Range(0.5f, 0.9f);
                    ep.startColor = new Color(1, 1, 1, 0.9f);
                    m_Spray.Emit(ep, 1);
                }
        }

        /// <summary>The fish slaps back into the sea.</summary>
        public void Reentry(Vector3 hole, bool big)
        {
            Spray(hole, Vector3.down, big ? 60 : 35, 0.1f, 0.8f, 2.6f, 0.75f);
            SurfaceRing(hole, 0.05f, big ? 0.9f : 0.6f, 1.0f, 0.75f);
            SurfaceRing(hole, 0.02f, big ? 0.5f : 0.35f, 0.7f, 0.5f);
            for (int i = 0; i < 5; i++)
            {
                Vector2 o = Random.insideUnitCircle * 0.3f;
                CeilingWater.AddRipple(hole + new Vector3(o.x, 0, o.y));
            }
        }

        void SurfaceRing(Vector3 at, float r0, float r1, float life, float alpha)
            => m_Rings.Add(new Ring { pos = at + Vector3.down * 0.01f, normal = Vector3.up, r0 = r0, r1 = r1, life = life, alpha = alpha, color = new Color(0.92f, 1f, 1f) });

        void Shockwave(Vector3 at, float r0, float r1, float life, Color c, float alpha)
            => m_Rings.Add(new Ring { pos = at, billboard = true, r0 = r0, r1 = r1, life = life, alpha = alpha, color = c });

        /// <summary>The player bowed: a bright spray off the fish.</summary>
        public void Bow(Vector3 fishPos, float radius)
        {
            Glints(fishPos, 40, radius * 0.8f, 1.6f);
            SplashFx.Play(fishPos, 0.6f);
            Spray(fishPos, Vector3.zero, 50, radius * 0.5f, 0.8f, 2.4f, 1f);
            Shockwave(fishPos, radius * 0.4f, radius * 3f, 0.3f, Color.white, 0.8f);
        }

        /// <summary>The fish is back in the sea (or the fight ended mid-air).</summary>
        public void End()
        {
            if (!m_Airborne) return;
            m_Airborne = false;
            m_WetTarget = 0f;
            m_RimTarget = m_BaseRim;
            m_ShaftTarget = 0f;
            // the stream collapses into drops
            for (int i = 1; i < m_Points.Count; i += 2) SplashFx.Drip(m_Points[i]);
        }

        void Clear()
        {
            if (m_FishMat != null) SetFishProps(0f, m_BaseRim);
            m_FishMat = null;
            m_Wet = 0f;
        }

        void Glints(Vector3 centre, int n, float radius, float speed)
        {
            var ep = new ParticleSystem.EmitParams();
            for (int i = 0; i < n; i++)
            {
                Vector3 o = Random.insideUnitSphere;
                ep.position = centre + o * radius;
                ep.velocity = (o.normalized + Random.insideUnitSphere * 0.4f) * Random.Range(0.2f, 1f) * speed;
                ep.startSize = Random.Range(0.012f, 0.032f);
                ep.startLifetime = Random.Range(0.7f, 1.5f);
                ep.startColor = Color.Lerp(Color.white, new Color(0.75f, 0.95f, 1f), Random.value);
                ep.rotation = Random.Range(0f, 360f);
                m_Glints.Emit(ep, 1);
            }
        }

        void SetFishProps(float wet, float rim)
        {
            if (m_FishMat == null) return;
            if (m_FishHasWet) m_FishMat.SetFloat(WetId, wet);
            if (m_FishHasRim) m_FishMat.SetFloat(RimLightId, rim);
        }

        // ------------------------------------------------------------------ per frame

        void LateUpdate()
        {
            if (m_FishMat == null && !m_Airborne && m_RibbonAlpha <= 0.01f && m_Halo <= 0.01f && m_Rings.Count == 0 && m_ShaftAlpha <= 0.01f)
            {
                if (m_RibbonRenderer.enabled) m_RibbonRenderer.enabled = false;
                if (m_HaloRenderer.enabled) m_HaloRenderer.enabled = false;
                if (m_RingRenderer.enabled) m_RingRenderer.enabled = false;
                if (m_ShaftRenderer.enabled) m_ShaftRenderer.enabled = false;
                return;
            }

            float dt = Time.deltaTime;
            // wet skin: soaked the instant it leaves the water, washed off quickly back in the sea
            if (m_FishMat != null)
            {
                m_Wet = Mathf.MoveTowards(m_Wet, m_WetTarget, dt * (m_WetTarget > m_Wet ? 12f : 4f));
                m_Rim = Mathf.MoveTowards(m_Rim, m_RimTarget, dt * 3f);
                SetFishProps(m_Wet, m_Rim);
                if (!m_Airborne && m_Wet <= 0f && Mathf.Approximately(m_Rim, m_BaseRim)) m_FishMat = null;
            }

            if (m_Cam == null) m_Cam = Camera.main;
            if (m_Cam == null) return;
            Vector3 eye = m_Cam.transform.position;

            // ribbon: fades and thins once the fish is back in
            if (!m_Airborne) m_RibbonAlpha = Mathf.MoveTowards(m_RibbonAlpha, 0f, dt * 3.5f);
            bool showRib = m_RibbonAlpha > 0.01f && m_Points.Count > 1;
            if (m_RibbonRenderer.enabled != showRib) m_RibbonRenderer.enabled = showRib;
            if (showRib) BuildRibbon(eye);

            // halo behind the fish while time is slowed
            float haloTarget = m_Airborne && m_Fish != null ? SlowMo.Amount * (m_Hero ? 1f : 0.5f) : 0f;
            m_Halo = Mathf.MoveTowards(m_Halo, haloTarget, Time.unscaledDeltaTime * 4f);
            bool showHalo = m_Halo > 0.01f;
            if (m_HaloRenderer.enabled != showHalo) m_HaloRenderer.enabled = showHalo;
            if (showHalo) BuildHalo(eye);

            for (int i = m_Rings.Count - 1; i >= 0; i--)
            {
                var r = m_Rings[i]; r.t += dt; m_Rings[i] = r;
                if (r.t >= r.life) m_Rings.RemoveAt(i);
            }
            bool showRings = m_Rings.Count > 0;
            if (m_RingRenderer.enabled != showRings) m_RingRenderer.enabled = showRings;
            if (showRings) BuildRings(eye);

            m_ShaftAlpha = Mathf.MoveTowards(m_ShaftAlpha, m_ShaftTarget, dt * (m_ShaftTarget > m_ShaftAlpha ? 5f : 2.5f));
            bool showShaft = m_ShaftAlpha > 0.01f;
            if (m_ShaftRenderer.enabled != showShaft) m_ShaftRenderer.enabled = showShaft;
            if (showShaft) BuildShaft(eye);
        }

        void BuildRibbon(Vector3 eye)
        {
            m_V.Clear(); m_UV.Clear(); m_C.Clear(); m_T.Clear();
            int n = m_Points.Count;
            float thin = m_Airborne ? 1f : Mathf.Lerp(0.4f, 1f, m_RibbonAlpha);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = m_Points[i];
                Vector3 tan = (i < n - 1 ? m_Points[i + 1] : p) - (i > 0 ? m_Points[i - 1] : p);
                if (tan.sqrMagnitude < 1e-8f) tan = Vector3.up;
                Vector3 side = Vector3.Cross(tan, eye - p);
                side = side.sqrMagnitude > 1e-8f ? side.normalized : Vector3.right;
                float u = i / (float)(n - 1);
                float w = m_RibbonWidth * Mathf.Lerp(0.45f, 1f, u) * thin * 0.5f;
                m_V.Add(p - side * w); m_V.Add(p + side * w);
                m_UV.Add(new Vector2(u, 0f)); m_UV.Add(new Vector2(u, 1f));
                var c = new Color(1f, 1f, 1f, m_RibbonAlpha);
                m_C.Add(c); m_C.Add(c);
                if (i < n - 1) { int b = i * 2; m_T.Add(b); m_T.Add(b + 1); m_T.Add(b + 3); m_T.Add(b); m_T.Add(b + 3); m_T.Add(b + 2); }
            }
            m_RibbonMesh.Clear();
            m_RibbonMesh.SetVertices(m_V); m_RibbonMesh.SetUVs(0, m_UV); m_RibbonMesh.SetColors(m_C); m_RibbonMesh.SetTriangles(m_T, 0);
            m_RibbonMesh.RecalculateBounds();
        }

        void BuildRings(Vector3 eye)
        {
            const int Segs = 40;
            m_V.Clear(); m_UV.Clear(); m_C.Clear(); m_T.Clear();
            foreach (var r in m_Rings)
            {
                float k = r.t / r.life;
                float e = 1f - (1f - k) * (1f - k) * (1f - k);          // fast out, slow settle
                float rad = Mathf.Lerp(r.r0, r.r1, e);
                float w = Mathf.Lerp(0.35f, 0.12f, k) * rad + 0.01f;
                float a = r.alpha * (1f - k) * Mathf.Clamp01(k * 12f);
                Vector3 n = r.billboard ? (eye - r.pos).normalized : r.normal;
                Vector3 ax = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Vector3 ay = Vector3.Cross(n, ax);
                int b0 = m_V.Count;
                for (int i = 0; i <= Segs; i++)
                {
                    float ang = i / (float)Segs * Mathf.PI * 2f;
                    Vector3 d = ax * Mathf.Cos(ang) + ay * Mathf.Sin(ang);
                    m_V.Add(r.pos + d * (rad - w)); m_V.Add(r.pos + d * rad); m_V.Add(r.pos + d * (rad + w * 0.6f));
                    m_UV.Add(Vector2.zero); m_UV.Add(Vector2.zero); m_UV.Add(Vector2.zero);
                    var c0 = r.color; c0.a = 0f; var c1 = r.color; c1.a = a;
                    m_C.Add(c0); m_C.Add(c1); m_C.Add(c0);
                    if (i < Segs)
                    {
                        int s = b0 + i * 3;
                        for (int j = 0; j < 2; j++)
                        {
                            int p = s + j;
                            m_T.Add(p); m_T.Add(p + 1); m_T.Add(p + 4); m_T.Add(p); m_T.Add(p + 4); m_T.Add(p + 3);
                        }
                    }
                }
            }
            m_RingMesh.Clear();
            m_RingMesh.SetVertices(m_V); m_RingMesh.SetUVs(0, m_UV); m_RingMesh.SetColors(m_C); m_RingMesh.SetTriangles(m_T, 0);
            m_RingMesh.RecalculateBounds();
        }

        /// <summary>Soft disc of sea light just behind the fish (as seen from the eye).</summary>
        void BuildHalo(Vector3 eye)
        {
            const int Segs = 32;
            Vector3 toFish = m_FishPos - eye;
            Vector3 n = toFish.sqrMagnitude > 1e-6f ? toFish.normalized : Vector3.forward;
            Vector3 c = m_FishPos + n * 0.12f;
            float rad = (m_Fish != null ? m_Fish.Species.length : 0.3f) * 1.3f + 0.15f;
            Vector3 ax = Vector3.Cross(n, Vector3.up).normalized;
            if (ax.sqrMagnitude < 1e-4f) ax = Vector3.right;
            Vector3 ay = Vector3.Cross(n, ax);
            m_V.Clear(); m_UV.Clear(); m_C.Clear(); m_T.Clear();
            var core = new Color(0.8f, 0.97f, 1f, 0.32f * m_Halo);
            var mid = new Color(0.7f, 0.92f, 1f, 0.12f * m_Halo);
            var edge = new Color(0.7f, 0.92f, 1f, 0f);
            m_V.Add(c); m_UV.Add(Vector2.zero); m_C.Add(core);
            for (int i = 0; i <= Segs; i++)
            {
                float ang = i / (float)Segs * Mathf.PI * 2f;
                Vector3 d = ax * Mathf.Cos(ang) + ay * Mathf.Sin(ang);
                m_V.Add(c + d * rad * 0.45f); m_UV.Add(Vector2.zero); m_C.Add(mid);
                m_V.Add(c + d * rad); m_UV.Add(Vector2.zero); m_C.Add(edge);
                if (i < Segs)
                {
                    int s = 1 + i * 2;
                    m_T.Add(0); m_T.Add(s); m_T.Add(s + 2);
                    m_T.Add(s); m_T.Add(s + 1); m_T.Add(s + 3); m_T.Add(s); m_T.Add(s + 3); m_T.Add(s + 2);
                }
            }
            m_HaloMesh.Clear();
            m_HaloMesh.SetVertices(m_V); m_HaloMesh.SetUVs(0, m_UV); m_HaloMesh.SetColors(m_C); m_HaloMesh.SetTriangles(m_T, 0);
            m_HaloMesh.RecalculateBounds();
        }

        /// <summary>A soft cone of light from the hole down to the fish; bright along its axis, fading at the silhouette.</summary>
        void BuildShaft(Vector3 eye)
        {
            Vector3 top = m_Hole;
            Vector3 target = m_Fish != null && m_Airborne ? m_Fish.transform.position : top + Vector3.down * 0.8f;
            Vector3 axis = target - top;
            float len = Mathf.Max(0.4f, axis.magnitude + 0.35f);
            axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.down;
            float r0 = 0.12f, r1 = 0.32f;
            Vector3 a = Vector3.Cross(axis, Vector3.right);
            if (a.sqrMagnitude < 1e-4f) a = Vector3.Cross(axis, Vector3.forward);
            a.Normalize();
            Vector3 b = Vector3.Cross(axis, a);

            m_V.Clear(); m_UV.Clear(); m_C.Clear(); m_T.Clear();
            float baseA = 0.16f * m_ShaftAlpha;
            for (int i = 0; i <= ShaftSegs; i++)
            {
                float ang = i / (float)ShaftSegs * Mathf.PI * 2f;
                Vector3 radial = a * Mathf.Cos(ang) + b * Mathf.Sin(ang);
                Vector3 p0 = top + radial * r0, p1 = top + axis * len + radial * r1;
                // facing the eye = looking through the middle of the beam: bright; silhouette: fade
                Vector3 mid = (p0 + p1) * 0.5f;
                float facing = Mathf.Abs(Vector3.Dot(radial, (eye - mid).normalized));
                float k = facing * facing;
                m_V.Add(p0); m_V.Add(p1);
                m_UV.Add(new Vector2(0, 0)); m_UV.Add(new Vector2(0, 1));
                m_C.Add(new Color(1f, 1f, 1f, baseA * k)); m_C.Add(new Color(1f, 1f, 1f, 0f));
                if (i < ShaftSegs) { int s = i * 2; m_T.Add(s); m_T.Add(s + 1); m_T.Add(s + 3); m_T.Add(s); m_T.Add(s + 3); m_T.Add(s + 2); }
            }
            m_ShaftMesh.Clear();
            m_ShaftMesh.SetVertices(m_V); m_ShaftMesh.SetUVs(0, m_UV); m_ShaftMesh.SetColors(m_C); m_ShaftMesh.SetTriangles(m_T, 0);
            m_ShaftMesh.RecalculateBounds();
        }
    }
}
