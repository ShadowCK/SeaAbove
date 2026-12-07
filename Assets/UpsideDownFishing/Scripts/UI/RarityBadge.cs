using UnityEngine;
using UnityEngine.Rendering;

namespace UpsideDownFishing
{
    /// <summary>
    /// Rarity tag drawn as a small pill in the rarity colour: one star per tier (1 = Common …
    /// 4 = Legendary) plus the rarity name in dark ink. The stars are meshes because Fredoka has
    /// no ★ glyph. Built in the parent's local XY plane, readable from -Z like the TextMesh HUD.
    /// </summary>
    public class RarityBadge
    {
        static readonly Color Ink = new Color(0.07f, 0.13f, 0.3f);

        readonly Transform m_Root;
        readonly TextMesh m_Text;
        readonly MeshFilter m_Pill, m_Stars;
        readonly float m_CharSize, m_PivotX;
        int m_Shown = -1;

        public Transform Root => m_Root;

        /// <param name="charSize">TextMesh characterSize of the label (the whole badge scales with it).</param>
        /// <param name="pivotX">0 = root at the badge's left end, 0.5 = centre, 1 = right end.</param>
        /// <param name="alwaysOnTop">ZTest Always, for cards that must read through glass.</param>
        public RarityBadge(Transform parent, Font font, float charSize, float pivotX = 0.5f, int sortingOrder = 11, bool alwaysOnTop = false)
        {
            m_Root = new GameObject("RarityBadge").transform;
            m_Root.SetParent(parent, false);
            m_CharSize = charSize;
            m_PivotX = pivotX;
            m_Pill = Part("Pill", sortingOrder, alwaysOnTop, 0.0005f);
            m_Stars = Part("Stars", sortingOrder + 1, alwaysOnTop, 0f);

            var tgo = new GameObject("Label");
            tgo.transform.SetParent(m_Root, false);
            m_Text = tgo.AddComponent<TextMesh>();
            m_Text.font = font;
            m_Text.fontSize = 64;
            m_Text.characterSize = charSize;
            m_Text.anchor = TextAnchor.MiddleLeft;
            m_Text.alignment = TextAlignment.Left;
            m_Text.color = Ink;
            var mr = tgo.GetComponent<MeshRenderer>();
            mr.sharedMaterial = font.material;
            mr.sortingOrder = sortingOrder + 1;
        }

        MeshFilter Part(string name, int order, bool onTop, float z)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_Root, false);
            go.transform.localPosition = new Vector3(0f, 0f, z);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            var mat = UDFAssets.Glow_(Color.white);
            if (onTop) mat.SetFloat("_ZTest", (float)CompareFunction.Always);
            mr.sharedMaterial = mat;
            mr.sortingOrder = order;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return mf;
        }

        public void SetActive(bool on) { if (m_Root.gameObject.activeSelf != on) m_Root.gameObject.SetActive(on); }

        public void Set(Rarity r)
        {
            if ((int)r == m_Shown) return;
            m_Shown = (int)r;

            string label = FishSpecies.RarityName(r).ToUpperInvariant();
            int stars = (int)r + 1;
            float lh = 6.4f * m_CharSize;   // TextMesh: world size = font px (64) * characterSize * 0.1
            float h = lh * 1.05f, pad = h * 0.5f, rOut = lh * 0.3f, step = rOut * 2.15f, gap = rOut * 0.9f;
            float starsW = stars * step - (step - 2f * rOut);
            float w = pad + starsW + gap + TextWidth(label) + pad;
            float x0 = -w * m_PivotX;

            var pill = new MeshKit();
            Pill(pill, new Vector2(x0 + w * 0.5f, 0f), w, h, FishSpecies.RarityColor(r));
            Replace(m_Pill, pill.Build("RarityPill"));

            var sk = new MeshKit();
            for (int i = 0; i < stars; i++)
                Star(sk, new Vector2(x0 + pad + rOut + i * step, 0f), rOut, Ink);
            Replace(m_Stars, sk.Build("RarityStars"));

            m_Text.text = label;
            m_Text.transform.localPosition = new Vector3(x0 + pad + starsW + gap, 0f, 0f);
        }

        static void Replace(MeshFilter mf, Mesh mesh)
        {
            if (mf.sharedMesh != null) Object.Destroy(mf.sharedMesh);
            mf.sharedMesh = mesh;
        }

        float TextWidth(string s)
        {
            var font = m_Text.font;
            font.RequestCharactersInTexture(s, 64, FontStyle.Normal);
            float px = 0f;
            foreach (char c in s)
                if (font.GetCharacterInfo(c, out var ci, 64, FontStyle.Normal)) px += ci.advance;
            return px * m_CharSize * 0.1f;
        }

        static void Pill(MeshKit k, Vector2 c, float w, float h, Color col)
        {
            float r = h * 0.5f, half = Mathf.Max(0f, w * 0.5f - r);
            int center = k.Add(new Vector3(c.x, c.y, 0f), col, Vector3.back);
            const int seg = 10;
            int first = k.v.Count;
            for (int i = 0; i <= seg; i++)   // right cap, bottom → top
            {
                float a = Mathf.Deg2Rad * (-90f + 180f * i / seg);
                k.Add(new Vector3(c.x + half + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r, 0f), col, Vector3.back);
            }
            for (int i = 0; i <= seg; i++)   // left cap, top → bottom
            {
                float a = Mathf.Deg2Rad * (90f + 180f * i / seg);
                k.Add(new Vector3(c.x - half + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r, 0f), col, Vector3.back);
            }
            int last = k.v.Count;
            for (int i = first; i < last; i++) k.Tri(center, i, i + 1 == last ? first : i + 1);
        }

        static void Star(MeshKit k, Vector2 c, float r, Color col)
        {
            int center = k.Add(new Vector3(c.x, c.y, 0f), col, Vector3.back);
            int first = k.v.Count;
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                float rr = i % 2 == 0 ? r : r * 0.45f;
                k.Add(new Vector3(c.x + Mathf.Cos(a) * rr, c.y + Mathf.Sin(a) * rr, 0f), col, Vector3.back);
            }
            for (int i = 0; i < 10; i++) k.Tri(center, first + i, first + (i + 1) % 10);
        }
    }
}
