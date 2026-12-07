using System;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// The first thing the player sees: a small world-space window in front of them to pick the
    /// game language (English / 中文). The last choice is pre-selected.
    ///   Select : look at a button (eye / head gaze, the mouse in the editor) or push either stick left / right
    ///   Confirm: pull either trigger, or press A / X
    /// Calls <see cref="Done"/> once the choice is confirmed, then removes itself.
    /// </summary>
    public class LanguageWindow : MonoBehaviour
    {
        public Camera head;
        public SfxBank sfx;
        public event Action Done;

        const float Distance = 0.9f;
        const float PanelW = 0.46f, PanelH = 0.3f;
        const float BtnW = 0.18f, BtnH = 0.085f, BtnX = 0.105f, BtnY = -0.01f;
        static readonly Color PanelCol = new Color(0.06f, 0.12f, 0.3f, 0.88f);
        static readonly Color BtnCol = new Color(0.14f, 0.26f, 0.55f, 0.9f);
        static readonly Color BtnHot = new Color(1f, 0.82f, 0.32f, 0.95f);
        static readonly Color Gold = new Color(1f, 0.88f, 0.5f);

        Transform m_Root;
        Transform[] m_Btn = new Transform[2];
        MeshRenderer[] m_BtnBg = new MeshRenderer[2];
        TextMesh[] m_BtnText = new TextMesh[2];
        TextMesh m_Footer;
        Language m_Selected;
        bool m_Placed, m_Recentering, m_Armed, m_Closing;
        float m_Appear, m_StickX;
        int m_LastGaze = -1;

        void Start()
        {
            m_Selected = Loc.Current;
            m_Root = new GameObject("LanguageWindow").transform;
            m_Root.SetParent(transform, false);

            var bg = new MeshKit(); bg.Box(Vector3.zero, new Vector3(PanelW, PanelH, 0.004f), PanelCol);
            MeshKit.Spawn("Bg", bg.Build("LangBg"), UDFAssets.Glow_(Color.white), m_Root).transform.localPosition = new Vector3(0, 0, 0.006f);

            var cjk = Loc.FontFor(Language.Chinese);
            Text("Title", m_Root, new Vector3(0, 0.095f, 0), 0.0052f, cjk, Gold).text = "Language  ·  语言";

            for (int i = 0; i < 2; i++)
            {
                var b = new GameObject(i == 0 ? "English" : "Chinese").transform;
                b.SetParent(m_Root, false);
                b.localPosition = new Vector3(i == 0 ? -BtnX : BtnX, BtnY, 0f);
                var box = new MeshKit(); box.Box(Vector3.zero, new Vector3(BtnW, BtnH, 0.004f), Color.white);
                var go = MeshKit.Spawn("Bg", box.Build("LangBtn"), UDFAssets.Glow_(Color.white), b);
                go.transform.localPosition = new Vector3(0, 0, 0.002f);
                m_BtnBg[i] = go.GetComponent<MeshRenderer>();
                m_BtnBg[i].sortingOrder = 9;
                var lang = (Language)i;
                m_BtnText[i] = Text("Label", b, Vector3.zero, 0.0068f, Loc.FontFor(lang), Color.white);
                m_BtnText[i].text = i == 0 ? "English" : "中文";
                m_Btn[i] = b;
            }
            m_Footer = Text("Footer", m_Root, new Vector3(0, -0.105f, 0), 0.0028f, cjk, new Color(0.75f, 0.85f, 1f));
            m_Root.localScale = Vector3.one * 0.01f;
            Refresh();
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
            for (int i = 0; i < 2; i++)
            {
                bool hot = (int)m_Selected == i;
                SetTint(m_BtnBg[i], hot ? BtnHot : BtnCol);
                m_BtnText[i].color = hot ? new Color(0.07f, 0.13f, 0.3f) : Color.white;
                m_Btn[i].localScale = Vector3.one * (hot ? 1.06f : 1f);
            }
            m_Footer.font = Loc.FontFor(m_Selected);
            m_Footer.GetComponent<MeshRenderer>().sharedMaterial = m_Footer.font.material;
            m_Footer.text = m_Selected == Language.Chinese
                ? "看向一种语言，扣动扳机确认\n（也可以推摇杆选择，按 A / X 确认）"
                : "Look at a language and pull the trigger\n(or push a stick to choose, press A / X to confirm)";
        }

        static void SetTint(MeshRenderer mr, Color c)
        {
            mr.sharedMaterial.SetColor("_BaseColor", c);   // each button has its own material instance
        }

        void Select(Language lang, Hand hand)
        {
            if (lang == m_Selected) return;
            m_Selected = lang;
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
                if (m_Appear <= 0f) { Done?.Invoke(); Destroy(gameObject); }
                return;
            }
            if (m_Appear < 0.6f) return;

            // gaze: whichever button the gaze crosses
            int gaze = -1;
            var hit = GazeProvider.HitPlane(m_Root.position, m_Root.forward);
            if (hit.HasValue)
            {
                Vector3 p = m_Root.InverseTransformPoint(hit.Value);
                for (int i = 0; i < 2; i++)
                {
                    Vector3 c = m_Btn[i].localPosition;
                    if (Mathf.Abs(p.x - c.x) < BtnW * 0.5f + 0.01f && Mathf.Abs(p.y - c.y) < BtnH * 0.5f + 0.01f) gaze = i;
                }
            }
            if (gaze >= 0 && gaze != m_LastGaze) Select((Language)gaze, Hand.Right);
            m_LastGaze = gaze;

            // sticks
            var l = XRInput.Get(Hand.Left); var r = XRInput.Get(Hand.Right);
            float sx = Mathf.Abs(r.stick.x) > Mathf.Abs(l.stick.x) ? r.stick.x : l.stick.x;
            if (Mathf.Abs(m_StickX) < 0.6f && Mathf.Abs(sx) >= 0.6f)
                Select(sx < 0 ? Language.English : Language.Chinese, Mathf.Abs(r.stick.x) >= Mathf.Abs(l.stick.x) ? Hand.Right : Hand.Left);
            m_StickX = sx;

            // confirm (the trigger must be released once first, so a held trigger doesn't confirm instantly)
            bool trigger = l.trigger > 0.55f || r.trigger > 0.55f;
            bool pulled = m_Armed && trigger;
            if (!trigger) m_Armed = true;
            bool primary = XRInput.PrimaryDown(Hand.Left) || XRInput.PrimaryDown(Hand.Right);
            if (pulled || primary)
            {
                Hand hand = r.trigger > 0.55f || XRInput.PrimaryDown(Hand.Right) ? Hand.Right : Hand.Left;
                Confirm(hand);
            }
        }

        void Confirm(Hand hand)
        {
            m_Closing = true;
            Loc.Set(m_Selected);
            Haptics.Play(hand, Hx.Grab);
            sfx?.Play(SfxBank.Unlock, head.transform.position, 0.6f);
        }

        /// <summary>Testing: pick a language and confirm without input.</summary>
        public void DebugChoose(Language lang)
        {
            if (m_Closing) return;
            m_Selected = lang;
            if (m_Root != null) Refresh();
            Confirm(Hand.Right);
        }
    }
}
