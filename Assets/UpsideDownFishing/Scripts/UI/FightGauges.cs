using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// Fish stamina is shown in four slots beside the fish. The line gauge uses a pointer over three
    /// fixed ranges: slack, safe, and near breaking. The inner notch marks the drag threshold.
    /// Content is laid out in "metres at 1 m" and scaled by distance, so both keep the same apparent
    /// size wherever the fish / rod are; they draw on top of the room (ZTest Always).
    ///
    /// Gaze (eye tracking only): each gauge rests semi-transparent and turns fully opaque while the
    /// player looks at it. A gauge is always fully shown
    /// for its first seconds and whenever it carries a warning (line about to snap or slack, hook
    /// working loose, line going out, fish nearly done). The drag label never fades. With head
    /// gaze only (no eye tracker) nothing fades.
    /// </summary>
    public class FightGauges : MonoBehaviour
    {
        const float ZoneLoose = 0.15f, ZoneDanger = 0.85f;
        const int Order = 20;   // above every world transparent (water, glass, particles)

        // Dimensions in metres at a viewing distance of one metre.
        const float FishW = 0.19f, FishH = 0.045f;
        const int StaminaSlots = 4;
        const float StaminaX0 = -0.041f, SlotW = 0.026f, SlotH = 0.019f, SlotGap = 0.005f;
        const float LineW = 0.105f, LineH = 0.25f, LineScale = 1.45f;
        static readonly Vector2 ArcC = new Vector2(-0.18f, -0.065f);
        const float ArcR = 0.2f, ArcA0 = -10f, ArcA1 = 35f, ArcHalfW = 0.014f;

        static readonly Color Navy = new Color(0.07f, 0.13f, 0.22f), Rim = new Color(0.63f, 0.81f, 0.84f),
            Cream = new Color(1f, 0.97f, 0.86f), Amber = new Color(1f, 0.68f, 0.2f),
            Green = new Color(0.22f, 0.87f, 0.55f), Red = new Color(1f, 0.33f, 0.31f),
            Cyan = new Color(0.22f, 0.90f, 1f), EmptySlot = new Color(0.27f, 0.38f, 0.48f);

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        Camera m_Head;
        FishingRod m_Rod;
        Transform m_FishRoot, m_LineRoot, m_TensionPointer, m_DragTick;
        Mesh m_StaminaMesh;
        Material m_HookIcon;
        TextMesh m_DragText;
        float m_ShownTension, m_ShownStamina, m_LastDrag, m_DragTextTimer, m_Appear;
        float m_LastStamina = -1f;
        int m_LastDragPct = -1;
        bool m_LastDragSlipping, m_LastDragVisible;
        bool m_Was;
        readonly List<Vector3> m_BufV = new List<Vector3>(128);
        readonly List<Color> m_BufC = new List<Color>(128);
        readonly List<int> m_BufT = new List<int>(256);
        readonly List<Vector3> m_OutlinePts = new List<Vector3>(40);
        readonly Vector2[] m_CornerBuf = new Vector2[4];
        readonly List<Mesh> m_OwnedMeshes = new List<Mesh>();

        // ---- gaze fade
        const float IntroSeconds = 2.5f;
        readonly List<Material> m_FishMats = new List<Material>(), m_LineMats = new List<Material>();
        readonly Dictionary<Material, Color> m_Tint = new Dictionary<Material, Color>();
        readonly GazeDwell m_FishDwell = new GazeDwell(), m_LineDwell = new GazeDwell();
        float m_FishAlpha = 1f, m_LineAlpha = 1f, m_FightTime;

        public void Init(Camera head, FishingRod rod, Font font)
        {
            m_Head = head;
            m_Rod = rod;
            m_LastDrag = rod.Drag;

            // ---- fish capsule
            m_FishRoot = new GameObject("FishGauge").transform;
            m_FishRoot.SetParent(transform, false);
            Spawn("StaminaPanel", BuildStaminaPanel(), HudMat(Color.white), m_FishRoot, 0);
            Icon("FishIcon", "UDF/Icons/FishIcon", m_FishRoot, new Vector3(-0.065f, 0, 0), 0.035f);
            m_StaminaMesh = new Mesh { name = "StaminaFill" };
            m_StaminaMesh.MarkDynamic();
            Spawn("StaminaFill", m_StaminaMesh, HudMat(Color.white), m_FishRoot, 2);

            // ---- line capsule
            m_LineRoot = new GameObject("LineGauge").transform;
            m_LineRoot.SetParent(transform, false);
            m_HookIcon = Icon("HookIcon", "UDF/Icons/HookIcon", m_LineRoot, new Vector3(-0.014f, 0.083f, 0), 0.031f);
            Spawn("TensionTrack", BuildTensionTrack(), HudMat(Color.white), m_LineRoot, 1);
            m_TensionPointer = Spawn("TensionPointer", BuildTensionPointer(), HudMat(Color.white), m_LineRoot, 3).transform;
            var tick = new MeshKit();
            tick.Box(Vector3.zero, new Vector3(0.014f, 0.004f, 0.001f), Navy);
            tick.Box(Vector3.back * 0.001f, new Vector3(0.011f, 0.0018f, 0.001f), Rim);
            m_DragTick = Spawn("DragTick", tick.Build("DragTick"), HudMat(Color.white), m_LineRoot, 2).transform;
            m_DragText = Text("Drag", font, m_LineRoot, new Vector3(0, -0.148f, 0), 0.0024f);

            CollectMats(m_FishRoot, m_FishMats);
            CollectMats(m_LineRoot, m_LineMats);
            m_FishRoot.gameObject.SetActive(false);
            m_LineRoot.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            for (int i = 0; i < m_OwnedMeshes.Count; i++)
                if (m_OwnedMeshes[i] != null) Destroy(m_OwnedMeshes[i]);
            m_OwnedMeshes.Clear();
            for (int i = 0; i < m_FishMats.Count; i++) if (m_FishMats[i] != null) Destroy(m_FishMats[i]);
            for (int i = 0; i < m_LineMats.Count; i++) if (m_LineMats[i] != null) Destroy(m_LineMats[i]);
        }

        void CollectMats(Transform root, List<Material> list)
        {
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr.GetComponent<TextMesh>() != null) continue;   // the drag label keeps full opacity
                var m = mr.sharedMaterial;
                if (m == null || !m.HasProperty("_BaseColor") || m_Tint.ContainsKey(m)) continue;
                m_Tint[m] = m.GetColor("_BaseColor");
                list.Add(m);
            }
        }

        /// <summary>Sets a material's tint; the gaze fade is applied on top of it.</summary>
        void SetTint(Material m, Color c) => m_Tint[m] = c;

        void ApplyAlpha(List<Material> mats, float alpha)
        {
            for (int i = 0; i < mats.Count; i++)
            {
                var m = mats[i];
                var c = m_Tint[m];
                c.a *= alpha;
                m.SetColor(BaseColorId, c);
            }
        }

        /// <summary>Fade a capsule toward opaque when looked at (or flagged important), translucent otherwise.</summary>
        float GazeFade(float current, GazeDwell dwell, Transform root, float radiusAt1m, float restAlpha, bool important, float dt)
        {
            float target = 1f;
            if (GazeProvider.IsEyeTracked && m_FightTime > IntroSeconds && !important)
            {
                float radius = radiusAt1m * root.localScale.x;   // root scale = distance * pop
                bool looking = GazeProvider.IsLookingAt(root.position, radius, 4f);
                target = dwell.Update(looking, dt, 0.08f, 0.7f) ? 1f : restAlpha;
            }
            else dwell.Reset();
            return Mathf.MoveTowards(current, target, dt * (target > current ? 8f : 2.5f));
        }

        // ------------------------------------------------------------------ building

        static Material HudMat(Color c)
        {
            var m = UDFAssets.Glow_(c);
            m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            return m;
        }

        GameObject Spawn(string name, Mesh mesh, Material mat, Transform parent, int order)
        {
            m_OwnedMeshes.Add(mesh);
            var go = MeshKit.Spawn(name, mesh, mat, parent);
            go.GetComponent<MeshRenderer>().sortingOrder = Order + order;
            return go;
        }

        Material Icon(string name, string tex, Transform parent, Vector3 pos, float size)
        {
            var k = new MeshKit();
            float s = size * 0.5f;
            int a = k.Add(new Vector3(-s, -s, 0), Color.white, Vector3.back, new Vector2(0, 0));
            int b = k.Add(new Vector3(s, -s, 0), Color.white, Vector3.back, new Vector2(1, 0));
            int c = k.Add(new Vector3(s, s, 0), Color.white, Vector3.back, new Vector2(1, 1));
            int d = k.Add(new Vector3(-s, s, 0), Color.white, Vector3.back, new Vector2(0, 1));
            k.Tri(a, c, b); k.Tri(a, d, c);
            var mat = UDFAssets.New(UDFAssets.Icon);
            mat.SetTexture("_BaseMap", Resources.Load<Texture2D>(tex));
            Spawn(name, k.Build(name), mat, parent, 5).transform.localPosition = pos + Vector3.back * 0.001f;
            return mat;
        }

        static TextMesh Text(string name, Font font, Transform parent, Vector3 pos, float size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.fontSize = 64;
            tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.richText = true;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = font.material;
            mr.sortingOrder = Order + 10;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return tm;
        }

        /// <summary>Outline of a rounded rectangle (centre origin), counter-clockwise.</summary>
        void FillOutline(List<Vector3> pts, float w, float h, float r, int perCorner = 8)
        {
            pts.Clear();
            float hx = w * 0.5f - r, hy = h * 0.5f - r;
            m_CornerBuf[0] = new Vector2(hx, hy);
            m_CornerBuf[1] = new Vector2(-hx, hy);
            m_CornerBuf[2] = new Vector2(-hx, -hy);
            m_CornerBuf[3] = new Vector2(hx, -hy);
            for (int c = 0; c < 4; c++)
                for (int i = 0; i <= perCorner; i++)
                {
                    float a = (c * 90f + i * 90f / perCorner) * Mathf.Deg2Rad;
                    pts.Add(new Vector3(m_CornerBuf[c].x + Mathf.Cos(a) * r, m_CornerBuf[c].y + Mathf.Sin(a) * r, 0));
                }
        }

        Mesh BuildStaminaPanel()
        {
            ClearMeshBuffers();
            AddPill(0f, FishW, FishH, Rim);
            AddPill(0f, FishW - 0.006f, FishH - 0.006f, Navy);
            AddStaminaSlots(1f, EmptySlot);
            var mesh = new Mesh { name = "StaminaPanel" };
            WriteMesh(mesh);
            return mesh;
        }

        void AddStaminaSlots(float stamina, Color color)
        {
            for (int i = 0; i < StaminaSlots; i++)
            {
                float width = SlotW * Mathf.Clamp01(stamina * StaminaSlots - i);
                if (width <= 0.0001f) break;
                float left = StaminaX0 + i * (SlotW + SlotGap);
                AddPill(left + width * 0.5f, width, SlotH, color);
            }
        }

        void AddPill(float centreX, float width, float height, Color color)
        {
            FillOutline(m_OutlinePts, width, height, Mathf.Min(width, height) * 0.5f, 5);
            int centre = m_BufV.Count;
            m_BufV.Add(new Vector3(centreX, 0f, 0f));
            m_BufC.Add(color);
            for (int i = 0; i < m_OutlinePts.Count; i++)
            {
                Vector3 point = m_OutlinePts[i];
                point.x += centreX;
                m_BufV.Add(point);
                m_BufC.Add(color);
                m_BufT.Add(centre);
                m_BufT.Add(centre + 1 + (i + 1) % m_OutlinePts.Count);
                m_BufT.Add(centre + 1 + i);
            }
        }

        void ClearMeshBuffers()
        {
            m_BufV.Clear();
            m_BufC.Clear();
            m_BufT.Clear();
        }

        void WriteMesh(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(m_BufV);
            mesh.SetColors(m_BufC);
            mesh.SetTriangles(m_BufT, 0);
            mesh.RecalculateBounds();
        }

        static float ArcAngle(float u) => Mathf.Lerp(ArcA0, ArcA1, u) * Mathf.Deg2Rad;

        static Vector3 ArcPoint(float u, float radius)
        {
            float a = ArcAngle(u);
            return new Vector3(ArcC.x + Mathf.Cos(a) * radius, ArcC.y + Mathf.Sin(a) * radius, 0);
        }

        static Mesh BuildTensionTrack()
        {
            var k = new MeshKit();
            const float gap = 0.012f;
            AddBand(k, 0f, 1f, ArcHalfW + 0.005f, Rim);
            AddBand(k, 0f, 1f, ArcHalfW + 0.0025f, Navy);
            AddBand(k, 0f, ZoneLoose - gap, ArcHalfW, Amber);
            AddBand(k, ZoneLoose + gap, ZoneDanger - gap, ArcHalfW, Green);
            AddBand(k, ZoneDanger + gap, 1f, ArcHalfW, Red);
            for (int i = 0; i < 3; i++)
            {
                AddStripe(k, 0.028f + i * 0.039f);
                AddStripe(k, ZoneDanger + 0.031f + i * 0.039f);
            }
            return k.Build("TensionTrack");
        }

        static void AddBand(MeshKit k, float from, float to, float halfWidth, Color color)
        {
            int start = k.v.Count;
            int steps = Mathf.Max(1, Mathf.CeilToInt(32f * (to - from)));
            for (int i = 0; i <= steps; i++)
            {
                float u = Mathf.Lerp(from, to, i / (float)steps);
                k.Add(ArcPoint(u, ArcR - halfWidth), color, Vector3.back);
                k.Add(ArcPoint(u, ArcR + halfWidth), color, Vector3.back);
                if (i == 0) continue;
                int previous = start + (i - 1) * 2;
                k.Tri(previous, previous + 1, previous + 3);
                k.Tri(previous, previous + 3, previous + 2);
            }
            if (from == 0f) AddCap(k, from, halfWidth, -1f, color);
            if (to == 1f) AddCap(k, to, halfWidth, 1f, color);
        }

        static void AddCap(MeshKit k, float u, float radius, float direction, Color color)
        {
            float angle = ArcAngle(u);
            var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            var tangent = new Vector3(-radial.y, radial.x, 0f) * direction;
            Vector3 centre = ArcPoint(u, ArcR);
            int origin = k.Add(centre, color, Vector3.back);
            const int steps = 8;
            for (int i = 0; i <= steps; i++)
            {
                float a = i * Mathf.PI / steps;
                var point = centre + radius * (radial * Mathf.Cos(a) + tangent * Mathf.Sin(a));
                int edge = k.Add(point, color, Vector3.back);
                if (i > 0) k.Tri(origin, edge - 1, edge);
            }
        }

        static void AddStripe(MeshKit k, float u)
        {
            const float skew = 0.015f, width = 0.012f;
            int a = k.Add(ArcPoint(u - skew, ArcR - ArcHalfW), Navy, Vector3.back);
            int b = k.Add(ArcPoint(u + skew, ArcR + ArcHalfW), Navy, Vector3.back);
            int c = k.Add(ArcPoint(u + skew + width, ArcR + ArcHalfW), Navy, Vector3.back);
            int d = k.Add(ArcPoint(u - skew + width, ArcR - ArcHalfW), Navy, Vector3.back);
            k.Tri(a, b, c);
            k.Tri(a, c, d);
        }

        static Mesh BuildTensionPointer()
        {
            var k = new MeshKit();
            int a = k.Add(Vector3.zero, Navy, Vector3.back);
            int b = k.Add(new Vector3(0.027f, 0.013f, 0), Navy, Vector3.back);
            int c = k.Add(new Vector3(0.027f, -0.013f, 0), Navy, Vector3.back);
            k.Tri(a, b, c);
            int tip = k.Add(new Vector3(0.004f, 0, 0), Cream, Vector3.back);
            int upper = k.Add(new Vector3(0.024f, 0.009f, 0), Cream, Vector3.back);
            int lower = k.Add(new Vector3(0.024f, -0.009f, 0), Cream, Vector3.back);
            k.Tri(tip, upper, lower);
            return k.Build("TensionPointer");
        }

        // ------------------------------------------------------------------ per frame

        void LateUpdate()
        {
            if (m_Head == null || m_Rod == null) return;
            bool fighting = m_Rod.CurrentState == FishingRod.State.Fighting && m_Rod.HookedFish != null && m_Rod.HookedFish.Species != null;
            if (m_FishRoot.gameObject.activeSelf != fighting) m_FishRoot.gameObject.SetActive(fighting);
            if (m_LineRoot.gameObject.activeSelf != fighting) m_LineRoot.gameObject.SetActive(fighting);
            if (!fighting) { m_Was = false; m_Appear = 0f; m_FightTime = 0f; m_FishAlpha = m_LineAlpha = 1f; m_LastStamina = -1f; return; }

            float dt = Time.deltaTime;
            float hudDt = Time.unscaledDeltaTime;
            bool opening = !m_Was;
            m_FightTime += hudDt;
            Transform h = m_Head.transform;
            Vector3 eye = h.position, right = h.right, up = h.up;
            var fish = m_Rod.HookedFish;
            var fight = m_Rod.CurrentFight;
            m_Appear = Mathf.MoveTowards(m_Appear, 1f, dt * 5f);
            float pop = Mathf.SmoothStep(0.6f, 1f, m_Appear);

            // fish capsule: just left of the fish, a touch below its centre
            Vector3 fp = fish.transform.position;
            float df = Vector3.Distance(eye, fp);
            Vector3 fishTarget = fp - right * (FishW * 0.5f * df + fish.Species.length * 0.6f + 0.02f * df) - up * 0.012f * df;
            Place(m_FishRoot, fishTarget, eye, up, pop, dt, 10f);

            // Line gauge: beside the rod, about halfway out to the tip, just clear of it on its
            // right-hand side as seen from the eye (however the rod is tilted)
            Vector3 grip = m_Rod.transform.position, tip = m_Rod.TipWorld;
            Vector3 along = Vector3.Lerp(grip, tip, 0.55f);
            float dl = Vector3.Distance(eye, along);
            Vector3 view = (along - eye) / Mathf.Max(dl, 1e-4f);
            Vector3 rodDir = Vector3.ProjectOnPlane(tip - grip, view);
            Vector3 side = rodDir.sqrMagnitude > 1e-6f ? Vector3.Cross(view, rodDir).normalized : right;
            if (Vector3.Dot(side, right) < 0f) side = -side;
            Place(m_LineRoot, along + side * ((LineW * 0.5f * LineScale + 0.05f) * dl), eye, up, pop * LineScale, dt, 12f);
            m_Was = true;

            // stamina
            float stamina = Mathf.Clamp01(fish.Stamina / Mathf.Max(0.01f, fish.Species.stamina));
            m_ShownStamina = opening ? stamina : Mathf.Lerp(m_ShownStamina, stamina, 1f - Mathf.Exp(-hudDt * 9f));
            float visibleStamina = stamina == 0f && m_ShownStamina < 0.004f ? 0f : m_ShownStamina;
            if (Mathf.Abs(visibleStamina - m_LastStamina) > 0.004f || (visibleStamina == 0f && m_LastStamina != 0f))
            {
                m_LastStamina = visibleStamina;
                ClearMeshBuffers();
                AddStaminaSlots(visibleStamina, Cyan);
                WriteMesh(m_StaminaMesh);
            }

            // Smooth movement within a zone, but show danger as soon as the real tension enters it.
            float raw = Mathf.Clamp01(m_Rod.Tension);
            m_ShownTension = opening ? raw : Mathf.Lerp(m_ShownTension, raw, 1f - Mathf.Exp(-hudDt * 12f));
            if (raw >= ZoneDanger) m_ShownTension = Mathf.Max(m_ShownTension, ZoneDanger + 0.012f);
            if (raw <= ZoneLoose) m_ShownTension = Mathf.Min(m_ShownTension, ZoneLoose - 0.012f);
            m_TensionPointer.localPosition = ArcPoint(m_ShownTension, ArcR + ArcHalfW + 0.004f);
            m_TensionPointer.localRotation = Quaternion.Euler(0, 0, ArcAngle(m_ShownTension) * Mathf.Rad2Deg);

            // drag notch: where the spool starts slipping
            float dragU = Mathf.Clamp01(m_Rod.DragLimit);
            bool showTick = m_Rod.DragLimit <= 1f;
            if (m_DragTick.gameObject.activeSelf != showTick) m_DragTick.gameObject.SetActive(showTick);
            m_DragTick.localPosition = ArcPoint(dragU, ArcR - ArcHalfW - 0.005f);
            m_DragTick.localRotation = Quaternion.Euler(0, 0, ArcAngle(dragU) * Mathf.Rad2Deg);

            // Hook icon changes color while the hook is working loose.
            float hold = fight != null ? Mathf.Clamp01(fight.HookHold) : 1f;
            SetTint(m_HookIcon, hold < 0.35f ? Red : Color.white);

            // drag readout: shown for a moment after the drag is changed, and while line is going out
            if (!Mathf.Approximately(m_Rod.Drag, m_LastDrag)) { m_DragTextTimer = 1.6f; m_LastDrag = m_Rod.Drag; }
            m_DragTextTimer -= dt;
            int pct = Mathf.RoundToInt(m_Rod.Drag * 100f);
            bool dragSlipping = m_Rod.DragSlipping;
            bool dragVisible = dragSlipping || m_DragTextTimer > 0f;
            if (dragVisible != m_LastDragVisible || (dragVisible && (dragSlipping != m_LastDragSlipping || pct != m_LastDragPct)))
            {
                m_LastDragVisible = dragVisible;
                m_LastDragSlipping = dragSlipping;
                m_LastDragPct = pct;
                m_DragText.text = dragSlipping ? Loc.T($"<color=#FFB74A>Line out</color>  <color=#66F2FF>Drag {pct}%</color>", $"<color=#FFB74A>出线中</color>  <color=#66F2FF>卸力 {pct}%</color>")
                                : dragVisible ? Loc.T($"<color=#66F2FF>Drag {pct}%</color>", $"<color=#66F2FF>卸力 {pct}%</color>") : "";
            }

            // gaze fade (warnings always show at full strength)
            bool lineWarn = raw >= ZoneDanger || raw <= ZoneLoose || hold < 0.35f || dragSlipping || m_DragTextTimer > 0f;
            bool fishWarn = stamina < 0.12f || (fight != null && fight.Move == FishMove.Jump);
            m_FishAlpha = GazeFade(m_FishAlpha, m_FishDwell, m_FishRoot, FishW * 0.5f, 0.48f, fishWarn, hudDt);
            m_LineAlpha = GazeFade(m_LineAlpha, m_LineDwell, m_LineRoot, LineH * 0.5f, 0.65f, lineWarn, hudDt);
            ApplyAlpha(m_FishMats, m_FishAlpha);
            ApplyAlpha(m_LineMats, m_LineAlpha);
        }

        void Place(Transform root, Vector3 target, Vector3 eye, Vector3 up, float pop, float dt, float follow)
        {
            root.position = !m_Was ? target : Vector3.Lerp(root.position, target, 1f - Mathf.Exp(-dt * follow));
            root.rotation = Quaternion.LookRotation(root.position - eye, up);
            root.localScale = Vector3.one * (Vector3.Distance(eye, root.position) * pop);
        }
    }
}
