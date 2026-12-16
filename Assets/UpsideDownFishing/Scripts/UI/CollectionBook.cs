using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// The fish log on the left wrist (toggled with Y by <see cref="GameHUD"/>): a sticker panel with
    ///  * a header: title, coins, species progress bar, current rod;
    ///  * a 4 x 2 grid of species cards: a live (gently swimming) model of each caught fish in a frame of
    ///    its rarity colour with the catch count, a dark silhouette and "???" for the ones still missing;
    ///  * a row of decoration chips (lit when unlocked);
    ///  * a detail panel beside it for the card / chip the player looks at (gaze dwell, no click): a larger
    ///    turning model, rarity, catch count, biggest catch, coins and description, or how to find it.
    /// Built in its local XY plane, readable from -Z like the rest of the TextMesh HUD.
    /// </summary>
    public class CollectionBook : MonoBehaviour
    {
        // layout (m)
        const float W = 0.38f, Top = 0.14f, Bottom = -0.148f;
        const float CardW = 0.084f, CardH = 0.088f, Gap = 0.007f;
        const float Row0Y = 0.036f, RowStep = CardH + Gap;
        const float ChipY = -0.131f, ChipH = 0.022f;
        const float DetailW = 0.2f, DetailH = 0.27f;
        static int DescW => Loc.IsChinese ? 24 : 26;   // detail text wrap width (a CJK char counts 2)

        static readonly Color CardBg = new Color32(44, 98, 137, 255);
        static readonly Color CardBgLocked = new Color32(38, 66, 104, 255);
        static readonly Color FrameLocked = new Color32(165, 200, 205, 255);
        static readonly Color Muted = new Color(0.62f, 0.72f, 0.88f);

        CollectionManager m_Collection;
        Font m_Font;

        class Card
        {
            public FishSpecies sp;
            public Vector2 pos;
            public MeshRenderer frame, bg;
            public Transform model;          // pivot of the shown model (live or silhouette)
            public GameObject live, shadow;
            public TextMesh name, count;
            public int shownCount = -1;
        }
        class Chip { public DecorDef def; public Vector2 pos; public MeshRenderer bg; public TextMesh label; public int shown = -1; }

        readonly List<Card> m_Cards = new List<Card>();
        readonly List<Chip> m_Chips = new List<Chip>();
        TextMesh m_Title, m_Coins, m_Progress, m_Rod, m_DecorTitle, m_Footer;
        Transform m_ProgressFill, m_HighlightCard, m_HighlightChip;
        static Material s_Silhouette;

        // detail panel
        Transform m_DetailRoot, m_DetailPivot;
        TextMesh m_DetailName, m_DetailText;
        RarityBadge m_DetailBadge;
        int m_DetailShown = -1;
        GameObject m_DetailModel;

        // gaze: 0..cards-1 = species, then decoration chips
        int m_Gaze = -1, m_Candidate = -1;
        float m_CandidateTime, m_LostTime;
        int m_ShownCoins = -1, m_ShownFound = -1;
        string m_ShownRodId;

        public static CollectionBook Create(Transform parent, CollectionManager collection, Font font)
        {
            var go = new GameObject("FishLog");
            go.transform.SetParent(parent, false);
            var b = go.AddComponent<CollectionBook>();
            b.m_Collection = collection;
            b.m_Font = font;
            b.Build();
            return b;
        }

        // ------------------------------------------------------------------ building

        void Build()
        {
            var t = transform;
            OceanSticker.Frame("Panel", t, new Vector2(0, (Top + Bottom) * 0.5f),
                W, Top - Bottom, 0.018f, OceanSticker.Mint, 0.006f, 0);

            // header
            float left = -W * 0.5f + 0.016f, right = W * 0.5f - 0.016f;
            m_Title = Text("Title", t, new Vector3(left, 0.119f, 0), 0.0042f, TextAnchor.MiddleLeft, OceanSticker.Ink);
            m_Title.text = Loc.T("<b>Fish Log</b>", "<b>钓鱼图鉴</b>");
            m_Coins = Text("Coins", t, new Vector3(right, 0.119f, 0), 0.0032f, TextAnchor.MiddleRight, OceanSticker.Ink);
            Coin(t, new Vector2(right - 0.05f, 0.119f));
            float barW = 0.15f, barY = 0.096f;
            Panel("BarTrack", t, new Vector2(left + barW * 0.5f, barY), barW, 0.008f, 0.004f, OceanSticker.Ink, 0.002f, 3);
            m_ProgressFill = Panel("BarFill", t, new Vector2(left, barY), 1f, 0.006f, 0.003f, OceanSticker.Yellow, 0.001f, 4, pivotLeft: true).transform;
            m_ProgressFill.localScale = new Vector3(0.001f, 1, 1);
            m_Progress = Text("Progress", t, new Vector3(left + barW + 0.008f, barY, 0), 0.0024f, TextAnchor.MiddleLeft, OceanSticker.Ink);
            m_Rod = Text("Rod", t, new Vector3(right, barY, 0), 0.0021f, TextAnchor.MiddleRight, OceanSticker.Ink);

            // species cards
            for (int i = 0; i < FishSpecies.All.Count; i++)
            {
                int col = i % 4, row = i / 4;
                var c = new Card { sp = FishSpecies.All[i], pos = new Vector2(ColX(col), Row0Y - row * RowStep) };
                var root = new GameObject("Card_" + c.sp.id).transform;
                root.SetParent(t, false);
                root.localPosition = c.pos;
                c.frame = Panel("Frame", root, Vector2.zero, CardW, CardH, 0.01f, FrameLocked, 0.0025f, 4).GetComponent<MeshRenderer>();
                c.bg = Panel("Bg", root, Vector2.zero, CardW - 0.004f, CardH - 0.004f, 0.008f, CardBgLocked, 0.002f, 5).GetComponent<MeshRenderer>();
                c.model = new GameObject("Model").transform;
                c.model.SetParent(root, false);
                c.model.localPosition = new Vector3(0, 0.011f, -0.014f);
                c.live = SpawnFish(c.sp, c.model, 0.057f, false);
                c.shadow = SpawnFish(c.sp, c.model, 0.057f, true);
                c.name = Text("Name", root, new Vector3(0, -0.03f, 0), 0.0017f, TextAnchor.MiddleCenter, Color.white);
                c.count = Text("Count", root, new Vector3(CardW * 0.5f - 0.006f, CardH * 0.5f - 0.009f, 0), 0.0018f, TextAnchor.MiddleRight, new Color(1f, 0.9f, 0.6f));
                m_Cards.Add(c);
            }

            // decorations
            m_DecorTitle = Text("DecorTitle", t, new Vector3(left, ChipY + 0.0185f, 0), 0.0021f, TextAnchor.MiddleLeft, OceanSticker.Ink);
            m_DecorTitle.text = Loc.T("Room decorations", "房间装饰");
            for (int i = 0; i < CollectionManager.Decor.Count; i++)
            {
                var ch = new Chip { def = CollectionManager.Decor[i], pos = new Vector2(ColX(i), ChipY) };
                var root = new GameObject("Chip_" + ch.def.id).transform;
                root.SetParent(t, false);
                root.localPosition = ch.pos;
                ch.bg = Panel("Bg", root, Vector2.zero, CardW, ChipH, ChipH * 0.5f, CardBgLocked, 0.002f, 5).GetComponent<MeshRenderer>();
                ch.label = Text("Label", root, Vector3.zero, 0.0016f, TextAnchor.MiddleCenter, Color.white);
                m_Chips.Add(ch);
            }

            Panel("FooterPaper", t, new Vector2(0, Bottom - 0.013f), W, 0.019f, 0.0095f, OceanSticker.Cream, 0.003f, 3);
            m_Footer = Text("Footer", t, new Vector3(0, Bottom - 0.013f, 0), 0.00175f, TextAnchor.MiddleCenter, OceanSticker.Ink);
            m_Footer.text = Loc.T("Look at an entry for details   ·   Left X: rescan room   ·   Right A: language",
                                  "看向条目查看详情　·　左手 X：重新扫描房间　·　右手 A：切换语言");

            // gaze highlight: a gold glow around the looked-at card / chip
            var hl = OceanSticker.Yellow;
            m_HighlightCard = Panel("HighlightCard", t, Vector2.zero, CardW + 0.008f, CardH + 0.008f, 0.013f, hl, 0.0028f, 3).transform;
            m_HighlightChip = Panel("HighlightChip", t, Vector2.zero, CardW + 0.008f, ChipH + 0.008f, ChipH * 0.5f + 0.004f, hl, 0.0028f, 3).transform;
            m_HighlightCard.gameObject.SetActive(false);
            m_HighlightChip.gameObject.SetActive(false);

            BuildDetail();
        }

        static float ColX(int col) => -1.5f * (CardW + Gap) + col * (CardW + Gap);

        void BuildDetail()
        {
            m_DetailRoot = new GameObject("Detail").transform;
            m_DetailRoot.SetParent(transform, false);
            m_DetailRoot.localPosition = new Vector3(W * 0.5f + 0.012f + DetailW * 0.5f, 0f, 0f);
            OceanSticker.Frame("Detail", m_DetailRoot, Vector2.zero, DetailW, DetailH, 0.018f, OceanSticker.Cream, 0.006f, 0);
            Panel("Stage", m_DetailRoot, new Vector2(0, 0.075f), DetailW - 0.024f, 0.09f, 0.012f, CardBg, 0.002f, 3);
            m_DetailPivot = new GameObject("ModelPivot").transform;
            m_DetailPivot.SetParent(m_DetailRoot, false);
            m_DetailPivot.localPosition = new Vector3(0, 0.075f, -0.03f);
            m_DetailName = Text("Name", m_DetailRoot, new Vector3(0, 0.015f, 0), 0.0034f, TextAnchor.MiddleCenter, OceanSticker.Ink);
            m_DetailBadge = new RarityBadge(m_DetailRoot, m_Font, 0.0021f, 0.5f);
            m_DetailBadge.Root.localPosition = new Vector3(0, -0.006f, -0.001f);
            m_DetailText = Text("Text", m_DetailRoot, new Vector3(-DetailW * 0.5f + 0.014f, -0.022f, 0), 0.00215f, TextAnchor.UpperLeft, OceanSticker.Ink);
            m_DetailRoot.gameObject.SetActive(false);
        }

        GameObject SpawnFish(FishSpecies sp, Transform pivot, float fit, bool silhouette)
        {
            var mesh = FishBuilder.GetMesh(sp);
            if (silhouette && s_Silhouette == null) s_Silhouette = UDFAssets.Toon_(new Color(0.03f, 0.06f, 0.15f));
            var mat = silhouette ? s_Silhouette : FishBuilder.GetMaterial(sp);
            var go = MeshKit.Spawn(silhouette ? "Silhouette" : "Fish", mesh, mat, pivot);
            var b = mesh.bounds;
            float s = fit / Mathf.Max(b.size.x, b.size.y, b.size.z);
            // side view, head to the right
            var rot = Quaternion.Euler(0f, 90f, 0f);
            go.transform.localRotation = rot;
            go.transform.localScale = Vector3.one * s;
            go.transform.localPosition = -(rot * b.center) * s;
            var mr = go.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        TextMesh Text(string name, Transform parent, Vector3 pos, float size, TextAnchor anchor, Color c)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = m_Font;
            tm.fontSize = 64;
            tm.characterSize = size;
            tm.anchor = anchor;
            tm.alignment = anchor == TextAnchor.UpperLeft || anchor == TextAnchor.MiddleLeft ? TextAlignment.Left
                         : anchor == TextAnchor.MiddleRight ? TextAlignment.Right : TextAlignment.Center;
            tm.color = c;
            tm.richText = true;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = m_Font.material;
            mr.sortingOrder = 10;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return tm;
        }

        /// <summary>A flat rounded rectangle (own material, so it can be re-tinted) in the local XY plane.</summary>
        internal static GameObject Panel(string name, Transform parent, Vector2 c, float w, float h, float r, Color col, float z, int order, bool pivotLeft = false)
        {
            var k = new MeshKit();
            RoundRect(k, pivotLeft ? new Vector2(w * 0.5f, 0f) : Vector2.zero, w, h, r, Color.white);
            var go = MeshKit.Spawn(name, k.Build(name), UDFAssets.Glow_(col), parent);
            go.transform.localPosition = new Vector3(c.x, c.y, z);
            var mr = go.GetComponent<MeshRenderer>();
            mr.sortingOrder = order;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        internal static void RoundRect(MeshKit k, Vector2 c, float w, float h, float r, Color col)
        {
            r = Mathf.Min(r, w * 0.5f, h * 0.5f);
            int center = k.Add(new Vector3(c.x, c.y, 0f), col, Vector3.back);
            const int seg = 6;
            int first = k.v.Count;
            Vector2 half = new Vector2(w * 0.5f - r, h * 0.5f - r);
            Vector2[] corners = { new Vector2(half.x, half.y), new Vector2(-half.x, half.y), new Vector2(-half.x, -half.y), new Vector2(half.x, -half.y) };
            for (int q = 0; q < 4; q++)
                for (int i = 0; i <= seg; i++)
                {
                    float a = (q * 90f + i * 90f / seg) * Mathf.Deg2Rad;
                    Vector2 p = c + corners[q] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                    k.Add(new Vector3(p.x, p.y, 0f), col, Vector3.back);
                }
            int n = k.v.Count - first;
            for (int i = 0; i < n; i++) k.Tri(center, first + (i + 1) % n, first + i);
        }

        static void Coin(Transform parent, Vector2 c)
        {
            var k = new MeshKit();
            Disc(k, Vector2.zero, 0.0085f, new Color(0.8f, 0.55f, 0.15f));
            var go = MeshKit.Spawn("Coin", k.Build("Coin"), UDFAssets.Glow_(Color.white), parent);
            go.transform.localPosition = new Vector3(c.x, c.y, -0.0005f);
            go.GetComponent<MeshRenderer>().sortingOrder = 6;
            var k2 = new MeshKit();
            Disc(k2, Vector2.zero, 0.0065f, new Color(1f, 0.82f, 0.32f));
            Disc(k2, new Vector2(-0.002f, 0.0022f), 0.0018f, new Color(1f, 0.96f, 0.75f));
            var go2 = MeshKit.Spawn("CoinFace", k2.Build("CoinFace"), UDFAssets.Glow_(Color.white), parent);
            go2.transform.localPosition = new Vector3(c.x, c.y, -0.001f);
            go2.GetComponent<MeshRenderer>().sortingOrder = 7;
        }

        static void Disc(MeshKit k, Vector2 c, float r, Color col)
        {
            int center = k.Add(new Vector3(c.x, c.y, 0f), col, Vector3.back);
            const int seg = 20;
            int first = k.v.Count;
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                k.Add(new Vector3(c.x + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r, 0f), col, Vector3.back);
            }
            for (int i = 0; i < seg; i++) k.Tri(center, first + (i + 1) % seg, first + i);
        }

        static void Tint(MeshRenderer mr, Color c) => mr.sharedMaterial.SetColor("_BaseColor", c);

        static void SetText(TextMesh tm, string s) { if (tm.text != s) tm.text = s; }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            if (m_Collection == null) return;
            Refresh();
            UpdateGaze(Time.unscaledDeltaTime);
            Animate();
        }

        void OnDisable() { if (m_DetailRoot != null) ShowEntry(-1); m_Candidate = -1; }

        void Refresh()
        {
            var d = m_Collection.Data;
            int total = FishSpecies.All.Count, found = 0;
            for (int i = 0; i < m_Cards.Count; i++) if (d.Count(m_Cards[i].sp.id) > 0) found++;
            if (d.coins != m_ShownCoins)
            {
                m_ShownCoins = d.coins;
                SetText(m_Coins, d.coins.ToString());
            }
            if (found != m_ShownFound)
            {
                m_ShownFound = found;
                SetText(m_Progress, $"{found} / {total}");
                float frac = total > 0 ? (float)found / total : 0f;
                m_ProgressFill.localScale = new Vector3(Mathf.Max(0.001f, 0.15f * frac), 1f, 1f);
            }
            var curRod = m_Collection.CurrentRod;
            if (curRod.id != m_ShownRodId)
            {
                m_ShownRodId = curRod.id;
                SetText(m_Rod, Loc.T($"Rod: {curRod.displayName} (B)", $"鱼竿：{curRod.displayName}（B）"));
            }

            for (int i = 0; i < m_Cards.Count; i++)
            {
                var c = m_Cards[i];
                int n = d.Count(c.sp.id);
                if (n == c.shownCount) continue;
                c.shownCount = n;
                bool have = n > 0;
                c.live.SetActive(have);
                c.shadow.SetActive(!have);
                Tint(c.frame, have ? FishSpecies.RarityColor(c.sp.rarity) : FrameLocked);
                Tint(c.bg, have ? CardBg : CardBgLocked);
                c.name.text = have ? Loc.Wrap(c.sp.displayName, 13) : "???";
                c.name.color = have ? Color.white : Muted;
                c.count.text = have ? "x" + n : "";
            }
            for (int i = 0; i < m_Chips.Count; i++)
            {
                var ch = m_Chips[i];
                int have = d.unlockedDecor.Contains(ch.def.id) ? 1 : 0;
                if (have == ch.shown) continue;
                ch.shown = have;
                Tint(ch.bg, have == 1 ? OceanSticker.Teal : CardBgLocked);
                ch.label.text = ch.def.displayName;
                ch.label.color = have == 1 ? OceanSticker.Ink : Muted;
            }
        }

        void Animate()
        {
            float t = Time.unscaledTime;
            for (int i = 0; i < m_Cards.Count; i++)
            {
                var m = m_Cards[i].model;
                bool focus = i == m_Gaze;
                float yaw = Mathf.Sin(t * 0.9f + i * 1.3f) * (focus ? 35f : 18f);
                m.localRotation = Quaternion.Euler(0f, yaw, Mathf.Sin(t * 1.4f + i) * 4f);
                m.localPosition = new Vector3(0f, 0.011f + Mathf.Sin(t * 1.7f + i * 0.7f) * 0.0015f, -0.014f);
                float s = focus ? 1.12f : 1f;
                m.localScale = Vector3.Lerp(m.localScale, Vector3.one * s, Time.unscaledDeltaTime * 10f);
            }
            if (m_DetailPivot != null) m_DetailPivot.localRotation = Quaternion.Euler(0f, t * 45f, 0f);
        }

        /// <summary>Editor preview: refresh from the data and show entry <paramref name="entry"/>'s details (no gaze).</summary>
        public void PreviewFrame(int entry) { Refresh(); ShowEntry(entry); Animate(); }

        // ------------------------------------------------------------------ gaze + detail

        const int GazeOnDetail = -2;

        /// <summary>Index of the card / chip under the gaze, <see cref="GazeOnDetail"/> when reading the open
        /// detail panel, or -1.</summary>
        int EntryUnderGaze()
        {
            var hit = GazeProvider.HitPlane(transform.position, transform.forward);
            if (!hit.HasValue) return -1;
            Vector3 p = transform.InverseTransformPoint(hit.Value);
            if (m_DetailRoot.gameObject.activeSelf)
            {
                Vector3 c = m_DetailRoot.localPosition;
                // a small margin, so the gap between the log and the detail panel does not count as "away"
                if (Mathf.Abs(p.x - c.x) < DetailW * 0.5f + 0.02f && Mathf.Abs(p.y - c.y) < DetailH * 0.5f + 0.01f) return GazeOnDetail;
            }
            for (int i = 0; i < m_Cards.Count; i++)
                if (Mathf.Abs(p.x - m_Cards[i].pos.x) < CardW * 0.5f + Gap * 0.5f && Mathf.Abs(p.y - m_Cards[i].pos.y) < CardH * 0.5f + Gap * 0.5f) return i;
            for (int i = 0; i < m_Chips.Count; i++)
                if (Mathf.Abs(p.x - m_Chips[i].pos.x) < CardW * 0.5f + Gap * 0.5f && Mathf.Abs(p.y - m_Chips[i].pos.y) < ChipH * 0.5f + 0.004f) return m_Cards.Count + i;
            return -1;
        }

        void UpdateGaze(float dt)
        {
            // hysteresis: a new entry must hold the gaze for a moment; losing all entries clears after a while
            int e = EntryUnderGaze();
            if (e == GazeOnDetail)
            {
                // reading the details: keep the current entry, whatever the eyes crossed on the way here
                m_Candidate = -1; m_CandidateTime = 0f; m_LostTime = 0f;
                ShowEntry(m_Gaze);
                return;
            }
            if (e != m_Candidate) { m_Candidate = e; m_CandidateTime = 0f; }
            m_CandidateTime += dt;
            // while details are open, switching needs a real look (0.3 s), so the cards the eyes sweep over
            // on the way to the detail panel do not replace it
            if (e >= 0 && e != m_Gaze && m_CandidateTime > (m_Gaze < 0 ? 0.2f : 0.3f)) m_Gaze = e;
            if (e < 0) { m_LostTime += dt; if (m_LostTime > 0.6f) m_Gaze = -1; }
            else m_LostTime = 0f;
            ShowEntry(m_Gaze);
        }

        /// <summary>Highlights entry <paramref name="e"/> (-1 = none) and shows its details. Also used by the preview.</summary>
        public void ShowEntry(int e)
        {
            m_Gaze = e;
            bool on = e >= 0;
            bool isCard = on && e < m_Cards.Count;
            bool showCard = on && isCard;
            bool showChip = on && !isCard;
            if (m_HighlightCard.gameObject.activeSelf != showCard) m_HighlightCard.gameObject.SetActive(showCard);
            if (m_HighlightChip.gameObject.activeSelf != showChip) m_HighlightChip.gameObject.SetActive(showChip);
            if (m_DetailRoot.gameObject.activeSelf != on) m_DetailRoot.gameObject.SetActive(on);
            if (!on) { m_DetailShown = -1; return; }
            Vector2 pos = isCard ? m_Cards[e].pos : m_Chips[e - m_Cards.Count].pos;
            (isCard ? m_HighlightCard : m_HighlightChip).localPosition = new Vector3(pos.x, pos.y, 0.0028f);

            var d = m_Collection.Data;
            int key = e * 1000 + (isCard ? d.Count(m_Cards[e].sp.id) : (d.unlockedDecor.Contains(m_Chips[e - m_Cards.Count].def.id) ? 1 : 0));
            if (key == m_DetailShown) return;
            m_DetailShown = key;
            if (m_DetailModel != null) Destroy(m_DetailModel);
            m_DetailModel = null;
            if (isCard) ShowSpecies(m_Cards[e].sp);
            else ShowDecor(m_Chips[e - m_Cards.Count].def);
        }

        void ShowSpecies(FishSpecies sp)
        {
            var d = m_Collection.Data;
            int n = d.Count(sp.id);
            var entry = d.caught.Find(x => x.id == sp.id);
            m_DetailModel = SpawnFish(sp, m_DetailPivot, 0.13f, n == 0);
            m_DetailBadge.SetActive(n > 0);
            if (n > 0)
            {
                m_DetailBadge.Set(sp.rarity);
                m_DetailName.text = $"<b>{sp.displayName}</b>";
                int cm = entry != null ? Mathf.RoundToInt(entry.biggest * 100f) : 0;
                m_DetailText.text =
                    Loc.T($"Caught <b>x{n}</b>    Biggest <b>{cm} cm</b>\n<b>{sp.coins}</b> coins each",
                          $"已钓到 <b>x{n}</b>    最大 <b>{cm} 厘米</b>\n每条 <b>{sp.coins}</b> 金币") +
                    "\n\n" + Loc.Wrap(sp.description, DescW);
                return;
            }
            m_DetailName.text = "<b>???</b>";
            string hint;
            if (d.totalCatches < sp.unlockAfterCatches)
                hint = Loc.T($"Starts showing up after {sp.unlockAfterCatches} catches ({d.totalCatches} so far).",
                             $"累计钓到 {sp.unlockAfterCatches} 条鱼后出现（目前 {d.totalCatches} 条）。");
            else if (d.rodTier < sp.minRodTier)
            {
                string rodName = CollectionManager.Rods[Mathf.Clamp(sp.minRodTier, 0, CollectionManager.Rods.Count - 1)].displayName;
                hint = Loc.T($"Only bites on the {rodName} or better.", $"要用{rodName}或更好的鱼竿，它才会咬钩。");
            }
            else hint = Loc.T("It's out there in the sea above. Keep casting!", "它就在头顶的海里，继续抛竿吧！");
            m_DetailText.text = $"<b>{Loc.T("Not caught yet", "还没钓到")}</b>\n\n" + Loc.Wrap(hint, DescW);
        }

        void ShowDecor(DecorDef dec)
        {
            bool have = m_Collection.Data.unlockedDecor.Contains(dec.id);
            m_DetailBadge.SetActive(false);
            m_DetailName.text = $"<b>{dec.displayName}</b>";
            m_DetailText.text = have
                ? Loc.T("<b>Unlocked!</b>\n\nIt's in your room now.", "<b>已解锁！</b>\n\n它已经出现在你的房间里了。")
                : $"<b>{Loc.T("Locked", "未解锁")}</b>\n\n" + Loc.Wrap(Loc.T("To unlock: ", "解锁条件：") + dec.requirement, DescW);
        }
    }
}
