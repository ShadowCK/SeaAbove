using System;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// A small world-space window about the player's room (same look and input as <see cref="LanguageWindow"/>):
    ///  * <see cref="RoomUnderstanding.RoomPrompt.ScanNeeded"/>: no room is stored yet. Explains why, then opens the
    ///    system room scan (one button; starts by itself after a short countdown).
    ///  * <see cref="RoomUnderstanding.RoomPrompt.ScanFailed"/>: no usable room (scan cancelled / failed / incomplete).
    ///    The player picks "Scan room" or "Use simulated room".
    ///   Select : look at a button (eye / head gaze) or push either stick left / right
    ///   Confirm: pull either trigger, or press right A (left X stays the HUD's rescan)
    /// Calls <see cref="Done"/> (true = scan) once confirmed, then removes itself.
    /// </summary>
    public class RoomScanWindow : MonoBehaviour
    {
        public Camera head;
        public SfxBank sfx;
        public RoomUnderstanding.RoomPrompt mode;
        public event Action<bool> Done;

        const float Distance = 0.9f;
        const float PanelW = 0.5f, PanelH = 0.31f;
        const float BtnH = 0.075f, BtnY = -0.045f;
        const float AutoStartSeconds = 6f;

        Transform m_Root;
        Transform[] m_Btn;
        MeshRenderer[] m_BtnBg;
        TextMesh m_CountdownLabel;
        float m_BtnW;
        int m_Selected;              // 0 = scan (default), 1 = simulated room
        bool m_Placed, m_Recentering, m_Armed, m_Closing, m_Result;
        float m_Appear, m_StickX, m_Countdown;
        int m_LastGaze = -1, m_LastSecond = -1;

        bool TwoChoices => mode == RoomUnderstanding.RoomPrompt.ScanFailed;

        void Start()
        {
            m_Root = new GameObject("RoomScanWindow").transform;
            m_Root.SetParent(transform, false);
            var font = Loc.Font;

            OceanSticker.Frame("Panel", m_Root, Vector2.zero, PanelW, PanelH, 0.027f, OceanSticker.Mint, 0.009f, 0);
            BuildRoomSticker();

            bool failed = TwoChoices;
            Text("Title", m_Root, new Vector3(0.018f, 0.105f, 0), 0.0045f, font, OceanSticker.Ink).text = failed
                ? Loc.T("We couldn't find your room", "未识别到你的房间")
                : Loc.T("Let's scan your room", "先来扫描你的房间");
            Text("Body", m_Root, new Vector3(0, 0.042f, 0), 0.0027f, font, OceanSticker.Ink).text = failed
                ? Loc.T("Scan it so the sea sits right on your ceiling\nand the fish swim around your furniture.",
                        "扫描房间后，海面会贴合你的天花板，\n鱼也会绕开你的家具。")
                : Loc.T("The sea will sit right on your ceiling and the fish\nswim around your furniture. The system scan opens next.",
                        "这样海面会贴合你的天花板，鱼也会绕开你的家具。\n接下来会打开系统的房间扫描。");

            var labels = failed
                ? new[] { Loc.T("Scan room", "扫描房间"), Loc.T("Simulated room", "使用模拟房间") }
                : new[] { Loc.T("Scan now", "立即扫描") };
            int n = labels.Length;
            m_BtnW = n == 2 ? 0.2f : 0.24f;
            m_Btn = new Transform[n]; m_BtnBg = new MeshRenderer[n];
            for (int i = 0; i < n; i++)
            {
                var b = new GameObject("Button" + i).transform;
                b.SetParent(m_Root, false);
                b.localPosition = new Vector3(n == 2 ? (i == 0 ? -0.112f : 0.112f) : 0f, BtnY, 0f);
                m_BtnBg[i] = OceanSticker.Frame("Button", b, Vector2.zero, m_BtnW, BtnH, 0.022f, OceanSticker.Cream, 0.005f, 7);
                Text("Label", b, Vector3.zero, i == 0 ? 0.0042f : 0.0037f, font, OceanSticker.Ink).text = labels[i];
                m_Btn[i] = b;
            }
            var footer = Text("Footer", m_Root, new Vector3(0, -0.118f, 0), 0.00255f, font, OceanSticker.Ink);
            if (failed)
                footer.text = Loc.T("Trigger / right A: confirm · Left X: rescan later",
                                    "扳机 / 右手 A 确认 · 左手 X 可稍后重扫");
            else
                m_CountdownLabel = footer;
            m_Countdown = failed ? 0f : AutoStartSeconds;
            if (!failed) UpdateCountdownLabel();
            m_Root.localScale = Vector3.one * 0.01f;
            Refresh();
        }

        void BuildRoomSticker()
        {
            var center = new Vector2(-0.196f, 0.105f);
            OceanSticker.Frame("RoomSticker", m_Root, center, 0.044f, 0.044f, 0.022f, OceanSticker.Yellow, 0.004f, 4);
            var icon = new MeshKit();
            var ink = OceanSticker.Ink;
            int left = icon.Add(new Vector3(-0.013f, 0f, 0f), ink, Vector3.back);
            int top = icon.Add(new Vector3(0f, 0.012f, 0f), ink, Vector3.back);
            int right = icon.Add(new Vector3(0.013f, 0f, 0f), ink, Vector3.back);
            icon.Tri(left, top, right);
            CollectionBook.RoundRect(icon, new Vector2(0f, -0.004f), 0.018f, 0.014f, 0.002f, ink);
            var roof = MeshKit.Spawn("RoomIcon", icon.Build("RoomIcon"), UDFAssets.Glow_(Color.white), m_Root);
            roof.transform.localPosition = center;
            roof.GetComponent<MeshRenderer>().sortingOrder = 7;
            CollectionBook.Panel("Door", m_Root, center + new Vector2(0f, -0.007f), 0.0055f, 0.008f,
                0.0013f, OceanSticker.Cream, -0.001f, 8);
        }

        static TextMesh Text(string name, Transform parent, Vector3 pos, float size, Font font, Color c)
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
            tm.color = c;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = font.material;
            mr.sortingOrder = 10;
            return tm;
        }

        void Refresh()
        {
            for (int i = 0; i < m_Btn.Length; i++)
            {
                bool hot = m_Selected == i;
                Color fill = hot ? OceanSticker.Yellow : (i == 0 ? OceanSticker.Teal : OceanSticker.Cream);
                m_BtnBg[i].sharedMaterial.SetColor("_BaseColor", fill);
                m_Btn[i].localScale = Vector3.one * (hot ? 1.06f : 1f);
            }
        }

        void UpdateCountdownLabel()
        {
            int seconds = Mathf.CeilToInt(Mathf.Max(0f, m_Countdown));
            if (seconds == m_LastSecond) return;
            m_LastSecond = seconds;
            m_CountdownLabel.text = Loc.T($"Starts automatically in {seconds}s · Trigger / right A to start now",
                                        $"{seconds} 秒后自动开始 · 扳机 / 右手 A 立即开始");
        }

        void Select(int i, Hand hand)
        {
            if (i == m_Selected || i < 0 || i >= m_Btn.Length) return;
            m_Selected = i;
            Refresh();
            Haptics.Play(hand, Hx.Hover);
        }

        void Update()
        {
            if (head == null || m_Root == null) return;
            float dt = Time.unscaledDeltaTime;
            Transform h = head.transform;

            // keep the window in front of the player: placed once, re-centred when it drifts far out of view
            Vector3 fwd = h.forward; fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 target = h.position + fwd * Distance + Vector3.down * 0.05f;
            if (!m_Placed && h.position != Vector3.zero) { m_Root.position = target; m_Placed = true; }
            if (m_Placed)
            {
                float off = Vector3.Angle(fwd, Vector3.ProjectOnPlane(m_Root.position - h.position, Vector3.up));
                float distErr = Mathf.Abs(Vector3.Distance(m_Root.position, h.position) - Distance);
                if (off > 40f || distErr > 0.4f) m_Recentering = true;
                if (m_Recentering)
                {
                    m_Root.position = Vector3.Lerp(m_Root.position, target, 1f - Mathf.Exp(-dt * 3f));
                    if (Vector3.Distance(m_Root.position, target) < 0.03f) m_Recentering = false;
                }
            }
            m_Root.rotation = Quaternion.LookRotation(m_Root.position - h.position, Vector3.up);

            // pop in / out
            m_Appear = Mathf.MoveTowards(m_Appear, m_Closing ? 0f : 1f, dt * (m_Closing ? 5f : 3f));
            m_Root.localScale = Vector3.one * Mathf.Max(0.01f, Mathf.SmoothStep(0f, 1f, m_Appear));
            if (m_Closing)
            {
                if (m_Appear <= 0f) { Done?.Invoke(m_Result); Destroy(gameObject); }
                return;
            }
            if (m_Appear < 0.6f) return;

            // the "scan needed" notice starts the scan by itself after a short countdown
            if (!TwoChoices)
            {
                m_Countdown -= dt;
                UpdateCountdownLabel();
                if (m_Countdown <= 0f) { Confirm(Hand.Right); return; }
            }

            // gaze: whichever button the gaze crosses
            int gaze = -1;
            var hit = GazeProvider.HitPlane(m_Root.position, m_Root.forward);
            if (hit.HasValue)
            {
                Vector3 p = m_Root.InverseTransformPoint(hit.Value);
                for (int i = 0; i < m_Btn.Length; i++)
                {
                    Vector3 c = m_Btn[i].localPosition;
                    if (Mathf.Abs(p.x - c.x) < m_BtnW * 0.5f + 0.01f && Mathf.Abs(p.y - c.y) < BtnH * 0.5f + 0.01f) gaze = i;
                }
            }
            if (gaze >= 0 && gaze != m_LastGaze) Select(gaze, Hand.Right);
            m_LastGaze = gaze;

            // sticks
            var l = XRInput.Get(Hand.Left); var r = XRInput.Get(Hand.Right);
            float sx = Mathf.Abs(r.stick.x) > Mathf.Abs(l.stick.x) ? r.stick.x : l.stick.x;
            if (Mathf.Abs(m_StickX) < 0.6f && Mathf.Abs(sx) >= 0.6f)
                Select(sx < 0 ? 0 : 1, Mathf.Abs(r.stick.x) >= Mathf.Abs(l.stick.x) ? Hand.Right : Hand.Left);
            m_StickX = sx;

            // confirm (the trigger must be released once first, so a held trigger doesn't confirm instantly)
            bool trigger = l.trigger > 0.55f || r.trigger > 0.55f;
            bool pulled = m_Armed && trigger;
            if (!trigger) m_Armed = true;
            bool rightA = XRInput.PrimaryDown(Hand.Right);
            if (pulled || rightA)
                Confirm(r.trigger > 0.55f || rightA ? Hand.Right : Hand.Left);
        }

        void Confirm(Hand hand)
        {
            if (m_Closing) return;
            m_Closing = true;
            m_Result = m_Selected == 0;
            Haptics.Play(hand, Hx.Grab);
            if (head != null) sfx?.Play(SfxBank.Unlock, head.transform.position, 0.6f);
        }

        /// <summary>Close without a choice (e.g. a real room arrived meanwhile). <see cref="Done"/> is not raised.</summary>
        public void Dismiss()
        {
            Done = null;
            m_Closing = true;
        }

        /// <summary>Testing: choose without input.</summary>
        public void DebugChoose(bool scan)
        {
            if (m_Closing) return;
            m_Selected = scan ? 0 : 1;
            Confirm(Hand.Right);
        }
    }
}
