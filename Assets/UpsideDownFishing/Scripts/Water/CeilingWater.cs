using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// Turns the detected ceiling polygon into an upside-down sea whose SURFACE is the ceiling:
    /// a wavy water surface at ceiling height, and above it a deep sea that fades to blue (no
    /// visible sea floor), with kelp fronds reaching down out of the depths, bubbles drifting
    /// "up" (toward the floor) to the surface, caustics on the real walls and air bubbles in the room.
    /// </summary>
    public class CeilingWater : MonoBehaviour
    {
        [Tooltip("How far the sea extends above the ceiling. Deep enough that it fades to blue: no visible sea floor.")]
        public float depth = 3.2f;
        /// <summary>The bright band above the surface where fish, bubbles and particles live.</summary>
        public const float ShallowBand = 1.3f;
        [Tooltip("Surface sits slightly below the real ceiling so it never z-fights with it.")]
        public float surfaceOffset = 0.03f;
        [Tooltip("Show the shafts of light from the ceiling sea to the room floor.")]
        public bool showLightShaft = true;

        public RoomModel Room { get; private set; }
        public float SurfaceY => Room.ceilingY - surfaceOffset;
        public float SeabedY => SurfaceY + depth;

        static readonly Vector4[] s_Ripples = new Vector4[4];
        static int s_RippleIndex;
        static readonly int RipplesId = Shader.PropertyToID("_UDF_Ripples");
        static readonly int RippleTexId = Shader.PropertyToID("_RippleTex");
        static readonly int LightShaftOriginId = Shader.PropertyToID("_LightShaftOrigin");
        static readonly int ShaftColorId = Shader.PropertyToID("_Color");
        readonly List<Object> m_OwnedResources = new List<Object>();
        Transform m_LightShaft;
        Material m_LightShaftMat;
        static readonly Color LightShaftTint = new Color(0.60f, 0.93f, 1f, 0.14f);

        T Track<T>(T resource) where T : Object
        {
            if (resource != null) m_OwnedResources.Add(resource);
            return resource;
        }

        void ClearOwnedResources()
        {
            for (int i = 0; i < m_OwnedResources.Count; i++)
                if (m_OwnedResources[i] != null) Destroy(m_OwnedResources[i]);
            m_OwnedResources.Clear();
        }

        public void Build(RoomModel room, Transform head = null)
        {
            Room = room;
            foreach (Transform c in transform) Destroy(c.gameObject);
            ClearOwnedResources();
            for (int i = 0; i < 4; i++) s_Ripples[i] = new Vector4(0, 0, 0, -100);
            Shader.SetGlobalVectorArray(RipplesId, s_Ripples);

            var surfaceMat = Track(UDFAssets.New(UDFAssets.CeilingWater));
            m_SurfaceMat = surfaceMat;
            m_RippleBound = false;
            StartRippleJob();
            BindRippleTexture(); // Update binds it once the worker finishes.
            m_WaveL = surfaceMat.GetFloat("_WaveLength"); m_WaveA = surfaceMat.GetFloat("_WaveHeight");
            m_WaveDir = surfaceMat.GetFloat("_WaveDir"); m_WaveChop = surfaceMat.GetFloat("_Choppiness");
            m_WaveTime = surfaceMat.GetFloat("_WaveTimeScale");
            var surfaceMesh = Track(BuildSurface(room.ceilingPolygon, SurfaceY));
            MeshKit.Spawn("WaterSurface", surfaceMesh, surfaceMat, transform);
            BuildLightShaft(room, head);

            var volMat = Track(UDFAssets.New(UDFAssets.WaterVolume));
            volMat.SetFloat("_SurfaceY", SurfaceY);
            volMat.SetFloat("_Depth", depth);
            var volMesh = Track(BuildVolume(room.ceilingPolygon, SurfaceY, SeabedY));
            MeshKit.Spawn("SeaVolume", volMesh, volMat, transform);
            SetSeaGlobals(volMat);

            BuildKelp(room);
            BuildBubbles(room);
            BuildMarineSnow(room);
            BuildWallCaustics(room);
            // BuildFloorCaustics(room);   // needs the _Floor mode of UDF_WallCaustics (not in the current shader)
            BuildAirBubbles(room);
        }

        void BuildLightShaft(RoomModel room, Transform head)
        {
            m_LightShaft = null;
            m_LightShaftMat = null;
            if (room.Height < 1.8f) return;

            Vector2 center = head ? new Vector2(head.position.x, head.position.z) : room.Centroid;
            Vector2 forward = Vector2.up;
            if (head)
            {
                Vector3 facing = head.forward;
                var flatFacing = new Vector2(facing.x, facing.z);
                if (flatFacing.sqrMagnitude > 0.01f) forward = flatFacing.normalized;
            }
            Vector2 side = new Vector2(forward.y, -forward.x);
            const float clearance = 0.48f;
            Vector2 origin = room.ClampInside(center + forward * 1.65f - side * 0.32f, clearance);
            if (!room.Contains(origin, clearance)) return;

            Vector2 landing = room.ClampInside(origin + forward * 0.5f + side * 0.52f, clearance);
            // In a concave room the straight path to the footprint can cross a wall.
            if (!room.Contains(landing, clearance) || !room.Contains((origin + landing) * 0.5f, clearance))
                landing = origin;

            Vector3 foot = new Vector3(landing.x - origin.x, 0f, landing.y - origin.y);
            Vector3 across = new Vector3(side.x, 0f, side.y);
            Vector3 along = new Vector3(forward.x, 0f, forward.y);
            var mesh = new MeshKit();
            // Normalize the height so the ceiling end follows the waves with the floor end fixed.
            AddShaftRibbon(mesh, foot - across * 0.06f, Vector3.up - across * 0.05f, across, 0.19f, 1f);
            AddShaftRibbon(mesh, foot - across * 0.06f, Vector3.up - across * 0.05f, along, 0.16f, 0.55f);
            AddShaftRibbon(mesh, foot + across * 0.20f, Vector3.up + across * 0.08f, across, 0.12f, 0.67f);

            m_LightShaftMat = Track(UDFAssets.New(UDFAssets.WallCaustics));
            m_LightShaftMat.EnableKeyword("_SEA_SHAFT");
            m_LightShaftMat.renderQueue = 3020;
            m_LightShaft = MeshKit.Spawn("SeaLightShaft", Track(mesh.Build("SeaLightShaft")), m_LightShaftMat, transform).transform;
            m_LightShaft.position = new Vector3(origin.x, room.floorY + 0.015f, origin.y);

            // The footprint spreads in the direction of the incoming light.
            var spot = new MeshKit();
            Vector3 spread = foot.sqrMagnitude > 0.01f ? foot.normalized : along;
            Vector3 spreadSide = Vector3.Cross(Vector3.up, spread);
            Vector3 spotCenter = foot + across * 0.035f;
            AddFloorSpot(spot, room, origin, spotCenter, spreadSide * 0.52f, spread * 0.60f, 1f);
            AddFloorSpot(spot, room, origin, spotCenter + spread * 0.56f - spreadSide * 0.29f,
                spreadSide * 0.30f, spread * 0.39f, 0.48f);
            AddFloorSpot(spot, room, origin, spotCenter + spread * 0.42f + spreadSide * 0.43f,
                spreadSide * 0.27f, spread * 0.34f, 0.36f);
            AddFloorSpot(spot, room, origin, spotCenter + spread * 0.93f + spreadSide * 0.12f,
                spreadSide * 0.22f, spread * 0.31f, 0.24f);
            var spotMat = Track(UDFAssets.New(UDFAssets.WallCaustics));
            spotMat.EnableKeyword("_FLOOR_SPOT");
            spotMat.SetColor("_Color", new Color(0.65f, 0.92f, 1f));
            spotMat.SetFloat("_Intensity", 0.18f);
            spotMat.SetFloat("_Glow", 0.05f);
            spotMat.SetFloat("_Scale", 4.6f);
            MeshKit.Spawn("SeaLightFootprint", Track(spot.Build("SeaLightFootprint")), spotMat, m_LightShaft);

            m_SurfaceMat.SetVector(LightShaftOriginId, new Vector4(origin.x, origin.y, 11f, showLightShaft ? 1f : 0f));
            UpdateLightShaft();
        }

        static void AddFloorSpot(MeshKit mesh, RoomModel room, Vector2 origin, Vector3 center, Vector3 x, Vector3 z, float strength)
        {
            var point = origin + new Vector2(center.x, center.z);
            if (!room.Contains(point)) return;
            // Fit the visible ellipse inside the room even when the light lands near a wall.
            float clearance = Geometry.DistanceToPolygonEdge(point, room.ceilingPolygon);
            if (clearance < 0.12f) return;
            float fit = Mathf.Min(1f, (clearance - 0.015f) / Mathf.Max(x.magnitude, z.magnitude));
            x *= fit;
            z *= fit;

            var color = new Color(1f, 1f, 1f, strength);
            int first = mesh.Add(center - x - z, color, null, new Vector2(-1f, -1f));
            mesh.Add(center + x - z, color, null, new Vector2(1f, -1f));
            mesh.Add(center + x + z, color, null, new Vector2(1f, 1f));
            mesh.Add(center - x + z, color, null, new Vector2(-1f, 1f));
            mesh.Tri(first, first + 1, first + 2);
            mesh.Tri(first, first + 2, first + 3);
        }

        static void AddShaftRibbon(MeshKit mesh, Vector3 foot, Vector3 top, Vector3 across, float floorRadius, float strength)
        {
            const int rows = 10, cols = 4;
            for (int row = 0; row <= rows; row++)
            {
                float t = row / (float)rows;
                Vector3 middle = Vector3.Lerp(foot, top, t * 1.035f);
                float radius = Mathf.Lerp(floorRadius, 0.042f, t);
                float floorFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.62f, t));
                float surfaceFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 0.88f, t));
                float fade = floorFade * surfaceFade;
                for (int col = 0; col <= cols; col++)
                {
                    float u = col * (2f / cols) - 1f;
                    float edge = 1f - u * u;
                    int vertex = mesh.Add(middle + across * (radius * u), new Color(1f, 1f, 1f, edge * edge * fade * strength));
                    if (row == 0 || col == 0) continue;
                    int below = vertex - (cols + 1);
                    mesh.Tri(below - 1, below, vertex);
                    mesh.Tri(below - 1, vertex, vertex - 1);
                }
            }
        }

        void UpdateLightShaft()
        {
            if (!m_LightShaft) return;

            Vector3 origin = m_LightShaft.position;
            if (m_LightShaft.gameObject.activeSelf != showLightShaft)
            {
                m_LightShaft.gameObject.SetActive(showLightShaft);
                m_SurfaceMat.SetVector(LightShaftOriginId, new Vector4(origin.x, origin.z, 11f, showLightShaft ? 1f : 0f));
            }
            if (!showLightShaft) return;

            float height = SurfaceYAt(origin.x, origin.z) - origin.y;
            m_LightShaft.localScale = new Vector3(1f, height, 1f);
            Color tint = LightShaftTint;
            tint.a *= 0.90f + 0.10f * Mathf.Sin(Time.time * 1.4f);
            m_LightShaftMat.SetColor(ShaftColorId, tint);
        }

        /// <summary>Thin quads hugging the real walls below the water, lit by additive caustics.</summary>
        void BuildWallCaustics(RoomModel room)
        {
            var poly = room.ceilingPolygon;
            float top = SurfaceY + 0.01f;
            float bottom = Mathf.Max(room.floorY + 0.2f, SurfaceY - 1.4f);
            var k = new MeshKit();
            float along = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                Vector2 e = b - a; float len = e.magnitude;
                if (len < 1e-3f) continue;
                Vector2 inward = new Vector2(-e.y, e.x) / len;           // left normal of a CCW edge
                if (!room.Contains((a + b) * 0.5f + inward * 0.05f, 0f)) inward = -inward;
                Vector2 a2 = a + inward * 0.006f, b2 = b + inward * 0.006f;
                const int rows = 6;
                int s = k.v.Count;
                for (int r = 0; r <= rows; r++)
                {
                    float y = Mathf.Lerp(top, bottom, r / (float)rows);
                    k.Add(new Vector3(a2.x, y, a2.y), Color.white, null, new Vector2(along, SurfaceY - y));
                    k.Add(new Vector3(b2.x, y, b2.y), Color.white, null, new Vector2(along + len, SurfaceY - y));
                }
                for (int r = 0; r < rows; r++) { int i0 = s + r * 2; k.Tri(i0, i0 + 1, i0 + 3); k.Tri(i0, i0 + 3, i0 + 2); }
                along += len;
            }
            var go = MeshKit.Spawn("WallCaustics", Track(k.Build("WallCaustics")), UDFAssets.Base(UDFAssets.WallCaustics), transform);
            go.GetComponent<MeshRenderer>().receiveShadows = false;
        }

        /// <summary>
        /// Soft patches of sea light on the real floor and on top of scanned furniture (additive, like the
        /// wall caustics; the depth occluders hide the floor under the furniture). Vertex red carries the
        /// distance below the water / 4, which dims the light the further down it falls.
        /// </summary>
        void BuildFloorCaustics(RoomModel room)
        {
            var k = new MeshKit();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int s = k.v.Count;
                foreach (var q in new[] { a, b, c, d })
                    k.Add(q, new Color(Mathf.Clamp01((SurfaceY - q.y) / 4f), 0, 0, 1), Vector3.up, new Vector2(q.x, q.z));
                k.Tri(s, s + 1, s + 2); k.Tri(s, s + 2, s + 3);
            }

            // floor: the room outline, just above the real floor
            var poly = room.ceilingPolygon;
            var tris = Geometry.Triangulate(poly);
            float fy = room.floorY + 0.004f;
            var floorCol = new Color(Mathf.Clamp01((SurfaceY - fy) / 4f), 0, 0, 1);
            int f0 = k.v.Count;
            foreach (var pt in poly) k.Add(new Vector3(pt.x, fy, pt.y), floorCol, Vector3.up, pt);
            for (int i = 0; i < tris.Count; i += 3) k.Tri(f0 + tris[i], f0 + tris[i + 1], f0 + tris[i + 2]);

            // furniture: the box face that points up (scene boxes can come in any axis order)
            foreach (var o in room.obstacles)
            {
                Vector3[] ax = { o.rotation * Vector3.right, o.rotation * Vector3.up, o.rotation * Vector3.forward };
                float[] half = { o.size.x * 0.5f, o.size.y * 0.5f, o.size.z * 0.5f };
                int up = 0;
                for (int i = 1; i < 3; i++) if (Mathf.Abs(ax[i].y) > Mathf.Abs(ax[up].y)) up = i;
                if (Mathf.Abs(ax[up].y) < 0.85f) continue;                         // not lying flat
                Vector3 n = ax[up] * Mathf.Sign(ax[up].y);
                Vector3 top = o.center + n * (half[up] + 0.01f);
                if (top.y > SurfaceY - 0.1f) continue;
                int u = (up + 1) % 3, w = (up + 2) % 3;
                Vector3 du = ax[u] * half[u], dw = ax[w] * half[w];
                Quad(top - du - dw, top + du - dw, top + du + dw, top - du + dw);
            }

            var mat = Track(UDFAssets.New(UDFAssets.WallCaustics));
            mat.SetFloat("_Floor", 1f);
            mat.SetFloat("_Intensity", 0.55f);
            mat.SetFloat("_Falloff", 2.6f);
            mat.SetFloat("_Scale", 1.5f);
            mat.renderQueue = 3004;   // before the wall caustics / water
            var go = MeshKit.Spawn("FloorCaustics", Track(k.Build("FloorCaustics")), mat, transform);
            go.GetComponent<MeshRenderer>().receiveShadows = false;
        }

        // ---- shared ripple map: RG = fine slopes (0.5 = flat), B = broad stylized line distance
        // Built on a worker thread (512x512 x 40 waves would hitch the main thread), uploaded when ready.
        const int RippleN = 512;
        static Texture2D s_RippleTex;
        static Color32[] s_RipplePx;
        static System.Threading.Tasks.Task s_RippleJob;
        Material m_SurfaceMat;
        bool m_RippleBound;

        void Awake() => StartRippleJob();

        static void StartRippleJob()
        {
            if (s_RippleJob == null && s_RippleTex == null)
                s_RippleJob = System.Threading.Tasks.Task.Run(() => s_RipplePx = ComputeRipples(RippleN));
        }

        void Update()
        {
            UpdateLightShaft();
            if (s_RippleTex == null && s_RippleJob != null && s_RippleJob.IsCompleted && s_RipplePx != null)
            {
                s_RippleTex = new Texture2D(RippleN, RippleN, TextureFormat.RGBA32, true, true)
                {
                    name = "UDF_CapillaryRipples",
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 8,
                };
                s_RippleTex.SetPixels32(s_RipplePx);
                s_RippleTex.Apply(true, true);   // mip chain (mips average the slope: correct far-away smoothing)
                s_RipplePx = null;
            }
            BindRippleTexture();
        }

        void BindRippleTexture()
        {
            if (m_RippleBound || s_RippleTex == null || m_SurfaceMat == null || !m_SurfaceMat.HasProperty(RippleTexId)) return;
            m_SurfaceMat.SetTexture(RippleTexId, s_RippleTex);
            m_RippleBound = true;
        }

        /// <summary>
        /// Tileable capillary ripples: waves whose wave vectors are whole cycles per tile (seamless wrap), from
        /// broad wavelets to fine ones (6..70 cycles per tile), amplitude falling with frequency. Most are
        /// peaked (exp-sine) so the crests are sharp lines like real wind ripples rather than soft blobs.
        /// </summary>
        static Color32[] ComputeRipples(int N)
        {
            const int Waves = 40;
            var rnd = new System.Random(1234);
            var kx = new int[Waves]; var ky = new int[Waves]; var amp = new float[Waves]; var ph = new float[Waves]; var chop = new float[Waves];
            for (int i = 0; i < Waves; i++)
            {
                float f = Mathf.Lerp(6f, 70f, Mathf.Pow(i / (Waves - 1f), 1.5f));
                // mostly along a prevailing wind, some cross-chop
                float ang = (float)(rnd.NextDouble() < 0.7 ? 0.5 + (rnd.NextDouble() - 0.5) * 1.4 : rnd.NextDouble() * Mathf.PI * 2.0);
                kx[i] = Mathf.RoundToInt(Mathf.Cos(ang) * f);
                ky[i] = Mathf.RoundToInt(Mathf.Sin(ang) * f);
                if (kx[i] == 0 && ky[i] == 0) kx[i] = 6;
                float k = Mathf.Sqrt(kx[i] * kx[i] + ky[i] * ky[i]);
                amp[i] = 1f / Mathf.Pow(k, 1.35f) * (0.6f + 0.8f * (float)rnd.NextDouble());
                ph[i] = (float)rnd.NextDouble() * Mathf.PI * 2f;
                chop[i] = rnd.NextDouble() < 0.75 ? 1.8f : 0f;
            }
            var gx = new float[N * N]; var gy = new float[N * N];
            float max = 1e-6f;
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = x / (float)N, v = y / (float)N, sx = 0f, sy = 0f;
                for (int i = 0; i < Waves; i++)
                {
                    float a = 2f * Mathf.PI * (kx[i] * u + ky[i] * v) + ph[i];
                    // d/da of exp(c(sin a - 1)) = c cos a exp(...); plain sine when c = 0
                    float d = chop[i] > 0f ? chop[i] * Mathf.Cos(a) * Mathf.Exp(chop[i] * (Mathf.Sin(a) - 1f)) : Mathf.Cos(a);
                    float c = d * amp[i];
                    sx += c * kx[i]; sy += c * ky[i];
                }
                gx[y * N + x] = sx; gy[y * N + x] = sy;
                max = Mathf.Max(max, Mathf.Abs(sx), Mathf.Abs(sy));
            }
            // a few extreme crests set the max: normalise to a high percentile instead and clip the rest
            float scale = 1f / (max * 0.6f);
            // Bake a coarse periodic cell-edge field into the unused blue channel. This restores
            // readable stylized wave lines without extra texture samples or per-pixel cell searches.
            const int Cells = 2;
            var sites = new Vector2[Cells * Cells];
            for (int i = 0; i < sites.Length; i++)
                sites[i] = new Vector2(0.2f + (float)rnd.NextDouble() * 0.6f, 0.2f + (float)rnd.NextDouble() * 0.6f);
            var px = new Color32[N * N];
            for (int i = 0; i < px.Length; i++)
            {
                float cx = (i % N) * (Cells / (float)N), cy = (i / N) * (Cells / (float)N);
                int ix = Mathf.FloorToInt(cx), iy = Mathf.FloorToInt(cy);
                float fx = cx - ix, fy = cy - iy, first = 100f, second = 100f;
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    var site = sites[((iy + y + Cells) % Cells) * Cells + (ix + x + Cells) % Cells];
                    float dx = x + site.x - fx, dy = y + site.y - fy;
                    float distance = dx * dx + dy * dy;
                    if (distance < first) { second = first; first = distance; }
                    else if (distance < second) second = distance;
                }
                byte gap = (byte)Mathf.RoundToInt(Mathf.Clamp01(Mathf.Sqrt(second) - Mathf.Sqrt(first)) * 255f);
                px[i] = new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(gx[i] * scale * 0.5f + 0.5f) * 255f),
                                    (byte)Mathf.RoundToInt(Mathf.Clamp01(gy[i] * scale * 0.5f + 0.5f) * 255f), gap, 255);
            }
            return px;
        }

        // ---- CPU copy of the shader's big waves (UDF_CeilingWater.shader: Waves / vert), so things that float
        // on the surface (the bobber) ride the same swell the player sees.
        float m_WaveL = 2.2f, m_WaveA = 0.075f, m_WaveDir = 25f, m_WaveChop = 1.35f, m_WaveTime = 0.7f;

        static void AddWave(Vector2 xz, float dirDeg, float wavelength, float amp, float t, float chop, float timeScale, ref float h)
        {
            float r = dirDeg * Mathf.Deg2Rad;
            float k = 2f * Mathf.PI / wavelength;
            float w = Mathf.Sqrt(9.81f * k) * timeScale;
            float ph = k * (Mathf.Cos(r) * xz.x + Mathf.Sin(r) * xz.y) - w * t;
            h += amp * Mathf.Exp(chop * (Mathf.Sin(ph) - 1f));
        }

        /// <summary>Height of the (displaced) water surface at a point, ignoring the rim lip near the walls.</summary>
        public float SurfaceYAt(float x, float z)
        {
            if (Room == null) return 0f;
            float t = Time.timeSinceLevelLoad, h = 0f, L = m_WaveL, A = m_WaveA, d = m_WaveDir;
            var xz = new Vector2(x, z);
            AddWave(xz, d, L, A, t, m_WaveChop, m_WaveTime, ref h);
            AddWave(xz, d + 38, L * 0.61f, A * 0.55f, t, m_WaveChop, m_WaveTime, ref h);
            AddWave(xz, d - 47, L * 0.43f, A * 0.38f, t, m_WaveChop, m_WaveTime, ref h);
            AddWave(xz, d + 101, L * 0.29f, A * 0.22f, t, m_WaveChop, m_WaveTime, ref h);
            AddWave(xz, d - 152, L * 0.19f, A * 0.13f, t, m_WaveChop, m_WaveTime, ref h);
            return SurfaceY - (h - A * 0.5f);   // the shader displaces toward the viewer (down)
        }

        /// <summary>Shared underwater fog/light (UDF_Underwater.hlsl) matches the sea volume.</summary>
        void SetSeaGlobals(Material volMat)
        {
            Shader.SetGlobalFloat("_UDF_WaterOn", 1f);
            Shader.SetGlobalFloat("_UDF_SurfaceY", SurfaceY);
            Shader.SetGlobalFloat("_UDF_SeaDepth", depth);
            Shader.SetGlobalVector("_UDF_DeepWater", volMat.HasProperty("_DeepWater") ? (Vector4)volMat.GetColor("_DeepWater") : new Vector4(0.015f, 0.1f, 0.17f, 1));
            Shader.SetGlobalVector("_UDF_Absorption", volMat.HasProperty("_Absorption") ? volMat.GetVector("_Absorption") : new Vector4(0.95f, 0.32f, 0.22f, 0));
            // sunlight enters through the surface, which is BELOW the upside-down sea
            Shader.SetGlobalVector("_UDF_SeaLightDir", new Vector3(0.25f, -1f, 0.15f).normalized);
            Shader.SetGlobalVector("_UDF_SeaLightColor", new Color(1f, 1f, 0.94f) * 1.45f);   // sunny shallow reef
        }

        void OnDestroy()
        {
            Shader.SetGlobalFloat("_UDF_WaterOn", 0f);
            ClearOwnedResources();
        }

        /// <summary>Registers an expanding ripple ring on the surface.</summary>
        public static void AddRipple(Vector3 worldPos)
        {
            s_Ripples[s_RippleIndex] = new Vector4(worldPos.x, worldPos.y, worldPos.z, Time.timeSinceLevelLoad);
            s_RippleIndex = (s_RippleIndex + 1) % s_Ripples.Length;
            Shader.SetGlobalVectorArray(RipplesId, s_Ripples);
        }

        public bool IsInsideWaterXZ(Vector3 p, float margin = 0.05f) => Room.Contains(new Vector2(p.x, p.z), margin);

        // ------------------------------------------------------------------

        static Mesh BuildSurface(List<Vector2> poly, float y)
        {
            // Concentric inset rings so uv.y carries the true distance to the wall (foam rim).
            // dense near the wall so the rounded lip (shader) is smooth
            float[] distances = { 0f, 0.03f, 0.07f, 0.12f, 0.19f, 0.28f, 0.4f };
            var rings = new List<List<Vector2>>();
            foreach (var d in distances) rings.Add(d == 0 ? new List<Vector2>(poly) : Geometry.Inset(poly, d));

            var k = new MeshKit();
            int n = poly.Count;
            var ringStart = new List<int>();
            var wallDir = new List<Vector2>();
            for (int r = 0; r < rings.Count; r++)
            {
                ringStart.Add(k.v.Count);
                for (int i = 0; i < rings[r].Count; i++)
                {
                    var p = rings[r][i];
                    k.Add(new Vector3(p.x, y, p.y), Color.white, Vector3.down, new Vector2(0, distances[r]));
                    Vector2 toWall = r == 0 ? poly[i] - rings[1][i] : poly[i] - p;
                    wallDir.Add(toWall.sqrMagnitude > 1e-8f ? toWall.normalized : Vector2.zero);
                }
            }
            for (int r = 0; r < rings.Count - 1; r++)
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    int a = ringStart[r] + i, b = ringStart[r] + j, c = ringStart[r + 1] + j, d = ringStart[r + 1] + i;
                    k.Tri(a, b, c); k.Tri(a, c, d);
                }
            var inner = rings[rings.Count - 1];
            var tris = Geometry.Triangulate(inner);
            int baseIdx = ringStart[rings.Count - 1];
            for (int i = 0; i < tris.Count; i += 3) k.Tri(baseIdx + tris[i], baseIdx + tris[i + 1], baseIdx + tris[i + 2]);
            // interior uv.y should read "far from the wall"
            for (int i = baseIdx; i < k.uv.Count; i++) k.uv[i] = new Vector2(0, 1f);

            // tessellate so the vertex shader's waves have geometry to move
            // (normals & capillaries are analytical per pixel, and rim inset rings are already dense near walls)
            var verts = new List<Vector3>(k.v);
            var uvs = new List<Vector2>(k.uv);
            var idx = new List<int>(k.t);
            Refine(verts, uvs, wallDir, idx, 0.13f, 20000);
            var m = new Mesh { name = "CeilingWaterSurface" };
            if (verts.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(verts);
            var normals = new Vector3[verts.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.down;
            m.SetNormals(normals);
            m.SetUVs(0, uvs);
            m.SetUVs(1, wallDir);
            m.SetTriangles(idx, 0);
            // vertex waves + the rim lip move the surface; pad bounds so it is never culled early
            var bounds = m.bounds; bounds.Expand(new Vector3(0.1f, 0.4f, 0.1f)); m.bounds = bounds;
            return m;
        }

        /// <summary>
        /// Conforming (red-green) refinement: every edge longer than <paramref name="maxEdge"/> is
        /// split at its midpoint, shared between both neighbours, so no T-junction cracks appear
        /// when the vertex shader displaces the surface.
        /// </summary>
        static void Refine(List<Vector3> v, List<Vector2> uv, List<Vector2> uv2, List<int> tris, float maxEdge, int maxVerts)
        {
            float max2 = maxEdge * maxEdge;
            for (int iter = 0; iter < 12 && v.Count < maxVerts; iter++)
            {
                var mid = new Dictionary<long, int>();
                var outT = new List<int>(tris.Count * 2);
                bool any = false;
                bool Long(int a, int b) => (v[a] - v[b]).sqrMagnitude > max2;
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (!mid.TryGetValue(key, out int m))
                    {
                        m = v.Count;
                        v.Add((v[a] + v[b]) * 0.5f);
                        uv.Add((uv[a] + uv[b]) * 0.5f);
                        uv2.Add((uv2[a] + uv2[b]) * 0.5f);
                        mid[key] = m;
                    }
                    return m;
                }
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    bool m0 = Long(a, b), m1 = Long(b, c), m2 = Long(c, a);
                    int marks = (m0 ? 1 : 0) + (m1 ? 1 : 0) + (m2 ? 1 : 0);
                    if (marks == 0) { outT.Add(a); outT.Add(b); outT.Add(c); continue; }
                    any = true;
                    if (marks == 3)
                    {
                        int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                        outT.Add(a); outT.Add(ab); outT.Add(ca);
                        outT.Add(ab); outT.Add(b); outT.Add(bc);
                        outT.Add(ca); outT.Add(bc); outT.Add(c);
                        outT.Add(ab); outT.Add(bc); outT.Add(ca);
                        continue;
                    }
                    // rotate (keeping winding) into a canonical pattern
                    for (int r = 0; r < 3; r++)
                    {
                        bool ok = marks == 1 ? m0 : !m2;   // 1 mark: on ab;  2 marks: ca unmarked
                        if (ok) break;
                        (a, b, c) = (b, c, a);
                        (m0, m1, m2) = (m1, m2, m0);
                    }
                    if (marks == 1)
                    {
                        int ab = Mid(a, b);
                        outT.Add(a); outT.Add(ab); outT.Add(c);
                        outT.Add(ab); outT.Add(b); outT.Add(c);
                    }
                    else
                    {
                        int ab = Mid(a, b), bc = Mid(b, c);
                        outT.Add(ab); outT.Add(b); outT.Add(bc);
                        outT.Add(a); outT.Add(ab); outT.Add(bc);
                        outT.Add(a); outT.Add(bc); outT.Add(c);
                    }
                }
                tris.Clear(); tris.AddRange(outT);
                if (!any) break;
            }
        }

        static Mesh BuildVolume(List<Vector2> poly, float bottom, float top)
        {
            var k = new MeshKit();
            int n = poly.Count;
            // side walls (outward normals; shader culls front so we see the inside)
            for (int i = 0; i < n; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % n];
                Vector3 out3 = new Vector3(b.y - a.y, 0, -(b.x - a.x)).normalized; // right normal of CCW edge = outward
                int i0 = k.Add(new Vector3(a.x, bottom, a.y), Color.white, out3);
                int i1 = k.Add(new Vector3(b.x, bottom, b.y), Color.white, out3);
                int i2 = k.Add(new Vector3(b.x, top, b.y), Color.white, out3);
                int i3 = k.Add(new Vector3(a.x, top, a.y), Color.white, out3);
                k.Tri(i0, i2, i1); k.Tri(i0, i3, i2);
            }
            // top cap (the upside-down seabed), outward = up
            var tris = Geometry.Triangulate(poly);
            int s = k.v.Count;
            foreach (var p in poly) k.Add(new Vector3(p.x, top, p.y), Color.white, Vector3.up);
            for (int i = 0; i < tris.Count; i += 3) k.Tri(s + tris[i], s + tris[i + 2], s + tris[i + 1]);
            return k.Build("SeaVolume");
        }

        /// <summary>
        /// Kelp fronds growing out of the unseen depths: their roots vanish in the deep-water
        /// fog high above, only the long swaying blades reach down toward the surface.
        /// Mostly near the walls so the middle of the ceiling stays open water.
        /// </summary>
        void BuildKelp(RoomModel room)
        {
            var rnd = new System.Random(77);
            float R() => (float)rnd.NextDouble();
            var b = room.HorizontalBounds;
            int clumps = Mathf.Clamp(Mathf.RoundToInt(room.Area * 0.45f), 3, 12);
            var k = new MeshKit();
            Color baseCol = new Color(0.12f, 0.2f, 0.07f), tipCol = new Color(0.5f, 0.62f, 0.18f), redTip = new Color(0.55f, 0.36f, 0.14f);
            for (int c = 0; c < clumps; c++)
            {
                // bias toward the walls: pick a few candidates, keep the one nearest the outline
                Vector2 p = RandomInside(room, b, R, 0.25f);
                for (int tries = 0; tries < 3; tries++)
                {
                    var q = RandomInside(room, b, R, 0.25f);
                    if (!room.Contains(q, 0.7f) && room.Contains(p, 0.7f)) p = q;
                }
                int blades = 3 + (int)(R() * 4);
                for (int i = 0; i < blades; i++)
                {
                    // root far up in the fog; tip 0.15-0.6 m above the surface
                    float tipY = SurfaceY + Mathf.Lerp(0.15f, 0.6f, R());
                    float rootY = SurfaceY + depth * Mathf.Lerp(0.75f, 0.95f, R());
                    float len = rootY - tipY;
                    Vector3 anchor = new Vector3(p.x + (R() - 0.5f) * 0.18f, rootY, p.y + (R() - 0.5f) * 0.18f);
                    float width = Mathf.Lerp(0.04f, 0.085f, R());
                    float yaw = R() * Mathf.PI * 2f, twist = (R() - 0.5f) * 3f, lean = (R() - 0.5f) * 0.25f;
                    Color tip = Color.Lerp(tipCol, redTip, R() * 0.4f);
                    const int S = 16;
                    int start = k.v.Count;
                    for (int s = 0; s <= S; s++)
                    {
                        float t = s / (float)S;
                        float a = yaw + twist * t;
                        Vector3 across = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                        Vector3 bendDir = new Vector3(Mathf.Cos(yaw + 1.3f), 0, Mathf.Sin(yaw + 1.3f));
                        Vector3 centre = anchor + Vector3.down * (t * len) + bendDir * (lean * t * t * len)
                                         + across * Mathf.Sin(t * 14f + c) * 0.012f;            // ruffled edge
                        float w = width * Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0, 1, t)) * Mathf.Sin(Mathf.PI * Mathf.Lerp(0.08f, 0.97f, t));
                        Vector3 nrm = Vector3.Cross(across, Vector3.down).normalized;
                        Color col = Color.Lerp(baseCol, tip, Mathf.SmoothStep(0, 1, t));
                        k.Add(centre - across * w * 0.5f, col, nrm, new Vector2(0, t));
                        k.Add(centre + across * w * 0.5f, col, nrm, new Vector2(1, t));
                    }
                    for (int s = 0; s < S; s++)
                    {
                        int i0 = start + s * 2;
                        k.Tri(i0, i0 + 2, i0 + 1); k.Tri(i0 + 1, i0 + 2, i0 + 3);
                    }
                }
            }
            var mat = Track(UDFAssets.New(UDFAssets.Underwater));
            mat.SetFloat("_UseVertexColor", 1f);
            mat.SetFloat("_Cull", 0f);
            mat.SetFloat("_Sway", 0.16f);
            mat.SetFloat("_SwayFreq", 0.9f);
            mat.SetFloat("_Translucency", 0.7f);
            mat.SetFloat("_Smoothness", 0.45f);
            mat.SetFloat("_Caustics", 0.8f);
            MeshKit.Spawn("Kelp", Track(k.Build("Kelp")), mat, transform);
        }

        void BuildMarineSnow(RoomModel room)
        {
            var go = new GameObject("MarineSnow");
            go.transform.SetParent(transform, false);
            var b = room.HorizontalBounds;
            go.transform.position = new Vector3(b.center.x, SurfaceY + ShallowBand * 0.5f + 0.05f, b.center.z);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 14f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.003f, 0.009f);
            main.startColor = new Color(0.85f, 0.95f, 0.9f, 0.45f);
            main.maxParticles = 260;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = Mathf.Clamp(room.Area * 1.2f, 8f, 26f);
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(b.size.x, ShallowBand, b.size.z);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0.01f, 0.03f);      // slow current
            vel.y = new ParticleSystem.MinMaxCurve(-0.006f, 0.006f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.01f, 0.01f);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.015f; noise.frequency = 0.4f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                      new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.2f), new GradientAlphaKey(1, 0.8f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = Track(UDFAssets.Glow_(Color.white, 1f));
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var clip = go.AddComponent<BubbleClipper>();
            clip.water = this;
            clip.checkInterval = 3;
            clip.phaseOffset = 0;
            ps.Play();
        }

        static Vector2 RandomInside(RoomModel room, Bounds b, System.Func<float> R, float margin)
        {
            for (int i = 0; i < 30; i++)
            {
                var p = new Vector2(Mathf.Lerp(b.min.x, b.max.x, R()), Mathf.Lerp(b.min.z, b.max.z, R()));
                if (room.Contains(p, margin)) return p;
            }
            return room.Centroid;
        }

        void BuildBubbles(RoomModel room)
        {
            var go = new GameObject("Bubbles");
            go.transform.SetParent(transform, false);
            var b = room.HorizontalBounds;
            go.transform.position = new Vector3(b.center.x, SurfaceY + ShallowBand, b.center.z);
            go.transform.rotation = Quaternion.LookRotation(Vector3.down); // emit "up" in the inverted sea = toward the floor
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = ShallowBand / 0.25f;
            main.startSpeed = 0.25f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.045f);
            main.startColor = new Color(0.85f, 1f, 1f, 0.8f);
            main.maxParticles = 200;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = Mathf.Clamp(room.Area * 2f, 6f, 40f);
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(b.size.x, b.size.z, 0.01f);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.05f; noise.frequency = 0.6f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = UDFAssets.Base(UDFAssets.Bubble);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            main.startColor = Color.white;
            var fadeIn = ps.colorOverLifetime; fadeIn.enabled = true;          // emerge out of the deep blue
            var fg = new Gradient();
            fg.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                       new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.35f), new GradientAlphaKey(1, 1) });
            fadeIn.color = fg;
            var clip = go.AddComponent<BubbleClipper>();
            clip.water = this;
            clip.checkInterval = 2;
            clip.phaseOffset = 1;
            ps.Play();
        }

        /// <summary>Air bubbles drifting in the room under the sea and rising into it.</summary>
        void BuildAirBubbles(RoomModel room)
        {
            SplashFx.Init(this);
            var go = new GameObject("AirBubbles");
            go.transform.SetParent(transform, false);
            var b = room.HorizontalBounds;
            float span = Mathf.Min(1.3f, SurfaceY - room.floorY - 0.6f);
            go.transform.position = new Vector3(b.center.x, SurfaceY - 0.15f - span * 0.5f, b.center.z);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(14f, 24f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.055f);
            main.startColor = Color.white;
            main.maxParticles = 60;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = Mathf.Clamp(room.Area * 0.18f, 1.5f, 5f);
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(b.size.x * 0.85f, Mathf.Max(0.2f, span), b.size.z * 0.85f);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.01f, 0.01f);
            vel.y = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);      // rising toward the sea
            vel.z = new ParticleSystem.MinMaxCurve(-0.01f, 0.01f);
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.03f; noise.frequency = 0.5f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                      new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.1f), new GradientAlphaKey(1, 0.9f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = UDFAssets.Base(UDFAssets.Bubble);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var clip = go.AddComponent<BubbleClipper>();
            clip.water = this;
            clip.mode = BubbleClipper.Mode.ReturnToSurface;
            clip.checkInterval = 3;
            clip.phaseOffset = 2;
            ps.Play();
        }
    }

    /// <summary>
    /// Kills particles that cross the water surface or leave the ceiling outline.
    ///   Underwater      : lives in the sea, dies when it reaches the surface (going down)
    ///   ReturnToSurface : lives in the room, dies when it gets back up into the water
    /// </summary>
    public class BubbleClipper : MonoBehaviour
    {
        public enum Mode { Underwater, ReturnToSurface }
        public CeilingWater water;
        public Mode mode = Mode.Underwater;
        public int checkInterval = 1;
        public int phaseOffset;
        ParticleSystem m_Ps;
        ParticleSystem.Particle[] m_Buf;

        void Awake() { m_Ps = GetComponent<ParticleSystem>(); m_Buf = new ParticleSystem.Particle[Mathf.Max(64, m_Ps.main.maxParticles)]; }

        void LateUpdate()
        {
            if (checkInterval > 1 && ((Time.frameCount + phaseOffset) % checkInterval) != 0) return;
            int alive = m_Ps.particleCount;
            if (alive == 0) return;
            if (water == null) water = FindAnyObjectByType<CeilingWater>();
            if (water == null || water.Room == null) return;
            if (m_Buf.Length < alive) m_Buf = new ParticleSystem.Particle[Mathf.Max(alive, m_Ps.main.maxParticles)];
            int n = m_Ps.GetParticles(m_Buf);
            if (n == 0) return;
            float surfaceY = water.SurfaceY;
            bool underwater = mode == Mode.Underwater;
            float yThresh = underwater ? surfaceY + 0.02f : surfaceY + 0.005f;
            bool anyDead = false;
            for (int i = 0; i < n; i++)
            {
                if (m_Buf[i].remainingLifetime <= 0f) continue;
                var p = m_Buf[i].position;
                bool dead = (underwater ? p.y <= yThresh : p.y >= yThresh && m_Buf[i].totalVelocity.y > 0f)
                         || !water.IsInsideWaterXZ(p, 0.02f);
                if (dead)
                {
                    m_Buf[i].remainingLifetime = 0f;
                    anyDead = true;
                }
            }
            if (anyDead) m_Ps.SetParticles(m_Buf, n);
        }
    }
}
