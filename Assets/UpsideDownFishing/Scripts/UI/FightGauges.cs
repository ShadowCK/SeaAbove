using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// The fight UI: two small frosted-glass capsules instead of a panel of bars.
    ///  * Fish capsule, floating just left of the hooked fish: fish icon + cyan stamina bar.
    ///  * Line capsule, standing beside the rod: hook icon (turns red while the hook is working loose)
    ///    over a curved tension gauge filling bottom → top, green → yellow → red (about to snap).
    ///    The faint track shows the slack zone (amber, bottom) and the danger zone (red, top); a white
    ///    notch marks where the drag starts giving line. "Drag n%" shows briefly when the drag changes.
    /// Content is laid out in "metres at 1 m" and scaled by distance, so both keep the same apparent
    /// size wherever the fish / rod are; they draw on top of the room (ZTest Always).
    ///
    /// Gaze (eye tracking only): each capsule rests semi-transparent and turns fully opaque while the
    /// player looks at it, so it stays out of the way of the fish. A capsule is always fully shown
    /// for its first seconds and whenever it carries a warning (line about to snap or slack, hook
    /// working loose, line going out, fish nearly done). Move / drag labels never fade. With head
    /// gaze only (no eye tracker) nothing fades.
    /// </summary>
    public class FightGauges : MonoBehaviour
    {
        const float ZoneLoose = 0.15f, ZoneDanger = 0.85f;
        const int Order = 20;   // above every world transparent (water, glass, particles)

        // fish capsule (1 m units)
        const float FishW = 0.23f, FishH = 0.062f, BarX0 = -0.046f, BarW = 0.142f, BarH = 0.02f;
        // line capsule + arc gauge (1 m units): arc = part of a circle whose centre sits lower-left
        const float LineW = 0.1f, LineH = 0.25f, LineScale = 1.6f;   // shown 1.6x (it sits close, by the rod)
        static readonly Vector2 ArcC = new Vector2(-0.18f, -0.065f);
        const float ArcR = 0.2f, ArcA0 = -10f, ArcA1 = 35f, ArcT0 = 0.016f, ArcT1 = 0.026f;

        static readonly Color Green = new Color(0.35f, 0.92f, 0.45f), Lime = new Color(0.8f, 0.95f, 0.3f),
            Yellow = new Color(1f, 0.8f, 0.22f), Red = new Color(1f, 0.28f, 0.25f), Cyan = new Color(0.45f, 0.93f, 1f);

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly System.Func<float, Color> s_TensionColorFn = TensionColor;

        Camera m_Head;
        FishingRod m_Rod;
        Transform m_FishRoot, m_LineRoot, m_DragTick;
        Mesh m_StaminaMesh, m_TensionMesh;
        Material m_LineGlass, m_FishGlass, m_HookIcon;
        TextMesh m_MoveText, m_DragText;
        float m_ShownTension, m_ShownStamina, m_LastDrag, m_DragTextTimer, m_Appear;
        float m_LastStaminaW = -1f, m_LastTensionU = -1f;
        int m_LastDragPct = -1;
        bool m_LastDragSlipping, m_LastDragVisible;
        string m_LastMoveLabel = "";
        bool m_Was;
        readonly List<Vector3> m_BufV = new List<Vector3>(128);
        readonly List<Color> m_BufC = new List<Color>(128);
        readonly List<int> m_BufT = new List<int>(256);
        readonly List<Vector3> m_OutlinePts = new List<Vector3>(40);
        readonly Vector2[] m_CornerBuf = new Vector2[4];
        readonly List<Object> m_OwnedResources = new List<Object>();

        // ---- gaze fade
        const float RestAlpha = 0.3f, IntroSeconds = 2.5f;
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
            m_FishGlass = HudMat(Color.white);
            Spawn("Glass", Glass(FishW, FishH), m_FishGlass, m_FishRoot, 0);
            Icon("FishIcon", "UDF/Icons/FishIcon", m_FishRoot, new Vector3(-0.077f, 0, 0), 0.05f);
            Spawn("Track", Capsule(new Mesh(), BarW, BarH, new Color(0.05f, 0.16f, 0.3f, 0.45f)), HudMat(Color.white), m_FishRoot, 1)
                .transform.localPosition = new Vector3(BarX0 + BarW * 0.5f, 0, 0);
            m_StaminaMesh = new Mesh { name = "StaminaFill" };
            m_StaminaMesh.MarkDynamic();
            m_OwnedResources.Add(m_StaminaMesh);
            Spawn("Fill", m_StaminaMesh, HudMat(Color.white), m_FishRoot, 2);
            m_MoveText = Text("Move", font, m_FishRoot, new Vector3(0, -0.058f, 0), 0.0026f);

            // ---- line capsule
            m_LineRoot = new GameObject("LineGauge").transform;
            m_LineRoot.SetParent(transform, false);
            m_LineGlass = HudMat(Color.white);
            Spawn("Glass", Glass(LineW, LineH), m_LineGlass, m_LineRoot, 0);
            m_HookIcon = Icon("HookIcon", "UDF/Icons/HookIcon", m_LineRoot, new Vector3(0, 0.086f, 0), 0.055f);
            var track = new Mesh { name = "TensionTrack" };
            Arc(track, 1f, u => u < ZoneLoose ? new Color(1f, 0.75f, 0.3f, 0.38f) : u > ZoneDanger ? new Color(1f, 0.35f, 0.3f, 0.26f) : new Color(1f, 1f, 1f, 0.3f));
            m_OwnedResources.Add(track);
            Spawn("Track", track, HudMat(Color.white), m_LineRoot, 1);
            m_TensionMesh = new Mesh { name = "TensionFill" };
            m_TensionMesh.MarkDynamic();
            m_OwnedResources.Add(m_TensionMesh);
            Spawn("Fill", m_TensionMesh, HudMat(Color.white), m_LineRoot, 2);
            var tick = new MeshKit();
            tick.Box(Vector3.zero, new Vector3(ArcT1 + 0.014f, 0.0045f, 0.001f), Color.white);
            m_DragTick = Spawn("DragTick", tick.Build("DragTick"), HudMat(new Color(1f, 1f, 1f, 0.95f)), m_LineRoot, 3).transform;
            m_DragText = Text("Drag", font, m_LineRoot, new Vector3(0, -0.148f, 0), 0.0024f);

            CollectMats(m_FishRoot, m_FishMats);
            CollectMats(m_LineRoot, m_LineMats);
            m_FishRoot.gameObject.SetActive(false);
            m_LineRoot.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            for (int i = 0; i < m_OwnedResources.Count; i++)
                if (m_OwnedResources[i] != null) Destroy(m_OwnedResources[i]);
            m_OwnedResources.Clear();
            for (int i = 0; i < m_FishMats.Count; i++) if (m_FishMats[i] != null) Destroy(m_FishMats[i]);
            for (int i = 0; i < m_LineMats.Count; i++) if (m_LineMats[i] != null) Destroy(m_LineMats[i]);
        }

        void CollectMats(Transform root, List<Material> list)
        {
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr.GetComponent<TextMesh>() != null) continue;   // labels keep full opacity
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
        float GazeFade(float current, GazeDwell dwell, Transform root, float radiusAt1m, bool important, float dt)
        {
            float target = 1f;
            if (GazeProvider.IsEyeTracked && m_FightTime > IntroSeconds && !important)
            {
                float radius = radiusAt1m * root.localScale.x;   // root scale = distance * pop
                bool looking = GazeProvider.IsLookingAt(root.position, radius, 4f);
                target = dwell.Update(looking, dt, 0.08f, 0.7f) ? 1f : RestAlpha;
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

        static GameObject Spawn(string name, Mesh mesh, Material mat, Transform parent, int order)
        {
            var go = MeshKit.Spawn(name, mesh, mat, parent);
            go.GetComponent<MeshRenderer>().sortingOrder = Order + order;
            return go;
        }

        static Material Icon(string name, string tex, Transform parent, Vector3 pos, float size)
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

        List<Vector3> Outline(float w, float h, float r, int perCorner = 8)
        {
            var pts = new List<Vector3>(4 * (perCorner + 1));
            FillOutline(pts, w, h, r, perCorner);
            return pts;
        }

        /// <summary>Frosted glass capsule: pale fill brighter at the top, white rim, soft outer edge.</summary>
        Mesh Glass(float w, float h)
        {
            float r = Mathf.Min(w, h) * 0.5f;
            const float rim = 0.0035f, soft = 0.005f;
            var inner = Outline(w - rim * 2f, h - rim * 2f, r - rim);
            var edge = Outline(w, h, r);
            var outer = Outline(w + soft * 2f, h + soft * 2f, r + soft);
            var k = new MeshKit();
            Color Fill(float y) => Color.Lerp(new Color(0.62f, 0.8f, 0.95f, 0.3f), new Color(0.88f, 0.96f, 1f, 0.42f), Mathf.InverseLerp(-h * 0.5f, h * 0.5f, y));
            int centre = k.Add(Vector3.zero, Fill(0), Vector3.back);
            int n = inner.Count, i0 = k.v.Count;
            foreach (var p in inner) k.Add(p, Fill(p.y), Vector3.back);
            int e0 = k.v.Count;
            foreach (var p in edge) k.Add(p, new Color(1f, 1f, 1f, 0.75f), Vector3.back);
            int o0 = k.v.Count;
            foreach (var p in outer) k.Add(p, new Color(1f, 1f, 1f, 0f), Vector3.back);
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                k.Tri(centre, i0 + j, i0 + i);
                k.Tri(i0 + i, i0 + j, e0 + j); k.Tri(i0 + i, e0 + j, e0 + i);
                k.Tri(e0 + i, e0 + j, o0 + j); k.Tri(e0 + i, o0 + j, o0 + i);
            }
            var mesh = k.Build("GlassCapsule");
            m_OwnedResources.Add(mesh);
            return mesh;
        }

        /// <summary>Solid capsule (centre origin + optional offsetX), written into an existing mesh with zero GC.</summary>
        Mesh Capsule(Mesh m, float w, float h, Color c, float offsetX = 0f)
        {
            w = Mathf.Max(w, h);
            FillOutline(m_OutlinePts, w, h, h * 0.5f, 6);
            m_BufV.Clear(); m_BufC.Clear(); m_BufT.Clear();
            m_BufV.Add(new Vector3(offsetX, 0f, 0f));
            m_BufC.Add(c);
            int count = m_OutlinePts.Count;
            for (int i = 0; i < count; i++)
            {
                var p = m_OutlinePts[i];
                m_BufV.Add(new Vector3(p.x + offsetX, p.y, p.z));
                m_BufC.Add(c);
            }
            for (int i = 0; i < count; i++) { m_BufT.Add(0); m_BufT.Add(1 + (i + 1) % count); m_BufT.Add(1 + i); }
            m.Clear();
            m.SetVertices(m_BufV); m.SetColors(m_BufC); m.SetTriangles(m_BufT, 0);
            m.RecalculateBounds();
            return m;
        }

        static float ArcAngle(float u) => Mathf.Lerp(ArcA0, ArcA1, u) * Mathf.Deg2Rad;
        static Vector3 ArcPoint(float u, float radius)
        {
            float a = ArcAngle(u);
            return new Vector3(ArcC.x + Mathf.Cos(a) * radius, ArcC.y + Mathf.Sin(a) * radius, 0);
        }

        /// <summary>The curved gauge band from u = 0 (bottom) to u1, coloured per position, round-ended (zero GC).</summary>
        void Arc(Mesh m, float u1, System.Func<float, Color> col)
        {
            m_BufV.Clear(); m_BufC.Clear(); m_BufT.Clear();
            u1 = Mathf.Clamp01(u1);
            int seg = Mathf.Max(1, Mathf.CeilToInt(40 * u1));
            for (int i = 0; i <= seg; i++)
            {
                float u = u1 * i / seg;
                float th = Mathf.Lerp(ArcT0, ArcT1, u) * 0.5f;
                m_BufV.Add(ArcPoint(u, ArcR - th)); m_BufV.Add(ArcPoint(u, ArcR + th));
                var cc = col(u); m_BufC.Add(cc); m_BufC.Add(cc);
                if (i < seg) { int b = i * 2; m_BufT.Add(b); m_BufT.Add(b + 1); m_BufT.Add(b + 3); m_BufT.Add(b); m_BufT.Add(b + 3); m_BufT.Add(b + 2); }
            }
            AddArcCap(0f, -1f, col(0f));
            AddArcCap(u1, 1f, col(u1));
            m.Clear();
            m.SetVertices(m_BufV); m.SetColors(m_BufC); m.SetTriangles(m_BufT, 0);
            m.RecalculateBounds();
        }

        void AddArcCap(float u, float dirSign, Color capCol)
        {
            float th = Mathf.Lerp(ArcT0, ArcT1, u) * 0.5f;
            Vector3 centre = ArcPoint(u, ArcR);
            float a = ArcAngle(u);
            var tangent = new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0) * dirSign;
            var normal = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
            int ci = m_BufV.Count; m_BufV.Add(centre); m_BufC.Add(capCol);
            const int n = 8;
            for (int i = 0; i <= n; i++)
            {
                float b = Mathf.PI * i / n;
                m_BufV.Add(centre + (normal * Mathf.Cos(b) + tangent * Mathf.Sin(b)) * th); m_BufC.Add(capCol);
                if (i < n) { m_BufT.Add(ci); m_BufT.Add(ci + 1 + i); m_BufT.Add(ci + 2 + i); }
            }
        }

        static Color TensionColor(float u)
        {
            if (u < 0.55f) return Color.Lerp(Green, Lime, u / 0.55f);
            if (u < ZoneDanger) return Color.Lerp(Lime, Yellow, (u - 0.55f) / (ZoneDanger - 0.55f));
            return Color.Lerp(Yellow, Red, (u - ZoneDanger) / (1f - ZoneDanger));
        }

        static string MoveLabel(FishFight f)
        {
            if (f.Phase == FightPhase.Tired) return Loc.T("<color=#8CFF9A>TIRED</color>", "<color=#8CFF9A>没力气了</color>");
            switch (f.Move)
            {
                case FishMove.Rush: return Loc.T("<color=#FF8A65>RUN!</color>", "<color=#FF8A65>冲刺！</color>");
                case FishMove.Rest: return Loc.T("<color=#8CFF9A>RESTING</color>", "<color=#8CFF9A>休息中</color>");
                case FishMove.SideRun: return Loc.T("<color=#FFD54A>SIDE RUN!</color>", "<color=#FFD54A>侧冲！</color>");
                case FishMove.HeadShake: return Loc.T("<color=#FFD54A>HEAD SHAKE!</color>", "<color=#FFD54A>甩头！</color>");
                case FishMove.Jump: return Loc.T("<color=#FF5252>JUMP!</color>", "<color=#FF5252>跳跃！</color>");
                default: return "";
            }
        }

        // ------------------------------------------------------------------ per frame

        void LateUpdate()
        {
            if (m_Head == null || m_Rod == null) return;
            bool fighting = m_Rod.CurrentState == FishingRod.State.Fighting && m_Rod.HookedFish != null && m_Rod.HookedFish.Species != null;
            if (m_FishRoot.gameObject.activeSelf != fighting) m_FishRoot.gameObject.SetActive(fighting);
            if (m_LineRoot.gameObject.activeSelf != fighting) m_LineRoot.gameObject.SetActive(fighting);
            if (!fighting) { m_Was = false; m_Appear = 0f; m_FightTime = 0f; m_FishAlpha = m_LineAlpha = 1f; m_LastStaminaW = -1f; m_LastTensionU = -1f; return; }

            float dt = Time.deltaTime;
            m_FightTime += Time.unscaledDeltaTime;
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

            // line capsule: beside the rod, about halfway out to the tip, just clear of it on its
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
            m_ShownStamina = m_Appear < 0.05f ? stamina : Mathf.Lerp(m_ShownStamina, stamina, 1f - Mathf.Exp(-dt * 6f));
            float fw = Mathf.Max(BarH, BarW * m_ShownStamina);
            if (Mathf.Abs(fw - m_LastStaminaW) > 0.0005f)
            {
                m_LastStaminaW = fw;
                Capsule(m_StaminaMesh, fw, BarH * 0.78f, Cyan, BarX0 + fw * 0.5f);
            }
            string moveLabel = fight != null ? MoveLabel(fight) : "";
            if (moveLabel != m_LastMoveLabel) { m_LastMoveLabel = moveLabel; m_MoveText.text = moveLabel; }

            // tension: the raw value jumps every frame (bursts, head shakes): show a calm gauge
            float raw = Mathf.Clamp01(m_Rod.Tension);
            if (m_Appear < 0.05f) m_ShownTension = raw;
            float smoothed = Mathf.Lerp(m_ShownTension, raw, 1f - Mathf.Exp(-dt * 5f));
            m_ShownTension = Mathf.MoveTowards(m_ShownTension, smoothed, dt * 0.7f);
            float t = m_ShownTension;
            float arcU = Mathf.Max(0.02f, t);
            if (Mathf.Abs(arcU - m_LastTensionU) > 0.002f)
            {
                m_LastTensionU = arcU;
                Arc(m_TensionMesh, arcU, s_TensionColorFn);
            }
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 12f);
            SetTint(m_LineGlass,
                t > ZoneDanger ? Color.Lerp(Color.white, new Color(1f, 0.45f, 0.42f), 0.5f + 0.5f * pulse)
                : t < ZoneLoose ? Color.Lerp(Color.white, new Color(1f, 0.85f, 0.5f), 0.3f) : Color.white);

            // drag notch: where the spool starts slipping
            float dragU = Mathf.Clamp01(m_Rod.DragLimit);
            bool showTick = m_Rod.DragLimit <= 1f;
            if (m_DragTick.gameObject.activeSelf != showTick) m_DragTick.gameObject.SetActive(showTick);
            m_DragTick.localPosition = ArcPoint(dragU, ArcR) + Vector3.back * 0.0005f;
            m_DragTick.localRotation = Quaternion.Euler(0, 0, ArcAngle(dragU) * Mathf.Rad2Deg);

            // hook icon: red and blinking while the hook is working loose
            float hold = fight != null ? Mathf.Clamp01(fight.HookHold) : 1f;
            SetTint(m_HookIcon, hold < 0.35f ? Color.Lerp(Color.white, Red, 0.4f + 0.6f * pulse) : Color.white);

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
            bool lineWarn = t > ZoneDanger || t < ZoneLoose || hold < 0.35f || m_Rod.DragSlipping || m_DragTextTimer > 0f;
            bool fishWarn = stamina < 0.12f || (fight != null && fight.Move == FishMove.Jump);
            m_FishAlpha = GazeFade(m_FishAlpha, m_FishDwell, m_FishRoot, FishW * 0.5f, fishWarn, Time.unscaledDeltaTime);
            m_LineAlpha = GazeFade(m_LineAlpha, m_LineDwell, m_LineRoot, LineH * 0.5f, lineWarn, Time.unscaledDeltaTime);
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
