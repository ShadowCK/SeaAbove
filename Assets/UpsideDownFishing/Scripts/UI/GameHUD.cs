using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// Minimal world-space HUD built from TextMesh + quads (no TMP import required):
    /// gaze-following hint line, the fight gauges (<see cref="FightGauges"/>: a stamina capsule by
    /// the fish and a curved tension gauge by the rod), catch cards, toasts, and the fish log on the
    /// left wrist (<see cref="CollectionBook"/>, toggle with Y; right A there asks for the language again).
    ///
    /// Aquarium gaze (eye tracking, head gaze as fallback) — read-only info, so a dwell is enough, no click:
    /// the fish you look at notices you, swims to the glass and faces you; keep looking (~0.8 s) and a
    /// small name card appears beside it.
    /// </summary>
    public class GameHUD : MonoBehaviour
    {
        public Camera head;
        public FishingRod rod;
        public CollectionManager collection;
        public RoomUnderstanding room;
        public Transform leftHand;
        public SfxBank sfx;
        public FishCarrier carrier;
        public Aquarium aquarium;

        Font m_Font;
        TextMesh m_Hint, m_Toast, m_Card;
        string m_HintSrc;
        Transform m_HintRoot, m_CardRoot, m_BookRoot;
        float m_ToastTimer, m_CardTimer;
        bool m_BookOpen;
        readonly Queue<string> m_Toasts = new Queue<string>();
        RarityBadge m_CardBadge, m_TankBadge;   // pill tags on the top edge of each card
        CollectionBook m_LogBook;
        const float CardH = 0.32f;
        static int CardWrap => Loc.IsChinese ? 36 : 34;   // catch card text width (size 40 lines)

        // ---- "Y  Fish Log" tag above the left controller: shown while the player looks at their left hand,
        // with a dot when species were caught since the log was last opened
        const string BookUsedKey = "udf.bookOpened";
        Transform m_TagRoot, m_TagDot;
        float m_TagShow;
        int m_SeenSpecies;
        bool m_BookUsed;   // opened at least once (ever): until then the tag is easier to notice

        /// <summary>Raised when the player asks to change the language (right A with the fish log open).</summary>
        public event System.Action LanguageRequested;

        // event handlers, kept to unsubscribe when the HUD is rebuilt (language change)
        System.Action<FishAgent, bool> m_OnReleased;
        System.Action<string> m_OnUnlocked;
        System.Action<RodDef> m_OnRodChanged;

        // ---- aquarium gaze
        TankFish m_TankFocus;
        readonly GazeDwell m_TankDwell = new GazeDwell();
        float m_TankFocusTime;
        Transform m_TankCardRoot;
        TextMesh m_TankCard;
        float m_TankCardShow;
        string m_TankCardSpeciesId;
        int m_TankCardCount = -1;

        void Start()
        {
            // Fredoka SemiBold (SIL OFL, see Resources/Fonts/Fredoka-OFL.txt); builtin font as a safety net
            // Noto Sans SC for Chinese (see Loc); builtin font as a safety net
            m_Font = Loc.Font;
            m_HintRoot = new GameObject("HintRoot").transform;
            m_HintRoot.SetParent(transform, false);
            m_Hint = MakeText("Hint", m_HintRoot, Vector3.zero, 0.0045f, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.95f));
            m_Toast = MakeText("Toast", m_HintRoot, new Vector3(0, 0.12f, 0), 0.006f, TextAnchor.MiddleCenter, new Color(1f, 0.95f, 0.6f));

            m_CardRoot = new GameObject("CatchCard").transform;
            m_CardRoot.SetParent(transform, false);
            var cardBg = new MeshKit(); cardBg.Box(Vector3.zero, new Vector3(0.42f, CardH, 0.004f), new Color(0.08f, 0.15f, 0.35f, 0.85f));
            MeshKit.Spawn("CardBg", cardBg.Build("CardBg"), UDFAssets.Glow_(Color.white), m_CardRoot).transform.localPosition = new Vector3(0, 0, 0.004f);
            m_Card = MakeText("CardText", m_CardRoot, Vector3.zero, 0.0055f, TextAnchor.MiddleCenter, Color.white);
            m_CardBadge = new RarityBadge(m_CardRoot, m_Font, 0.0045f);
            m_CardBadge.Root.localPosition = new Vector3(0f, CardH * 0.5f, -0.002f);   // straddles the top edge
            m_CardRoot.gameObject.SetActive(false);

            // ---- fish log on the left wrist (Y): a card grid with live models, see CollectionBook
            m_BookRoot = new GameObject("CollectionBook").transform;
            m_BookRoot.SetParent(leftHand, false);
            m_BookRoot.localPosition = new Vector3(-0.06f, -0.005f, -0.005f);
            m_BookRoot.localRotation = Quaternion.Euler(30, 0, 0);
            m_LogBook = CollectionBook.Create(m_BookRoot, collection, m_Font);
            m_BookRoot.gameObject.SetActive(false);
            BuildBookTag();
            m_SeenSpecies = collection.Data.caught.Count;
            try { m_BookUsed = PlayerPrefs.GetInt(BookUsedKey, 0) == 1; } catch { }

            // ---- aquarium fish name card (shown when a tank fish is looked at)
            m_TankCardRoot = new GameObject("TankFishCard").transform;
            m_TankCardRoot.SetParent(transform, false);
            var tcBg = new MeshKit(); tcBg.Box(Vector3.zero, new Vector3(0.26f, 0.11f, 0.003f), new Color(0.08f, 0.15f, 0.35f, 0.82f));
            var tcMat = UDFAssets.Glow_(Color.white);
            tcMat.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);   // readable through the tank glass
            var tcGo = MeshKit.Spawn("Bg", tcBg.Build("TankCardBg"), tcMat, m_TankCardRoot);
            tcGo.transform.localPosition = new Vector3(0, 0, 0.003f);
            tcGo.GetComponent<MeshRenderer>().sortingOrder = 9;
            m_TankCard = MakeText("Text", m_TankCardRoot, Vector3.zero, 0.0042f, TextAnchor.MiddleCenter, Color.white);
            m_TankCard.richText = true;
            m_TankBadge = new RarityBadge(m_TankCardRoot, m_Font, 0.0034f, 0.5f, 11, true);
            m_TankBadge.Root.localPosition = new Vector3(0f, 0.055f, -0.002f);
            m_TankCardRoot.gameObject.SetActive(false);

            // ---- fight gauges: fish stamina next to the fish, line tension next to the rod
            gameObject.AddComponent<FightGauges>().Init(head, rod, m_Font);

            rod.Message += ShowToast;
            rod.Landed += ShowCatchCard;
            if (carrier != null)
            {
                carrier.Stored += ShowCatchCard;
                carrier.Message += ShowToast;
                m_OnReleased = (f, fresh) =>
                {
                    if (fresh) ShowCatchCard(f);
                    ShowToast(Loc.T($"Released the {f.Species.displayName}. Back to the sea above!", $"放生了{f.Species.displayName}，回到头顶的海里去吧！"));
                };
                carrier.Released += m_OnReleased;
            }
            m_OnUnlocked = msg => { ShowToast(msg); sfx?.Play(SfxBank.Unlock, head.transform.position); };
            m_OnRodChanged = r => ShowToast(Loc.T($"Equipped: {r.displayName}", $"已装备：{r.displayName}"));
            collection.Unlocked += m_OnUnlocked;
            collection.RodChanged += m_OnRodChanged;
        }

        void OnDestroy()
        {
            if (rod != null) { rod.Message -= ShowToast; rod.Landed -= ShowCatchCard; }
            if (carrier != null) { carrier.Stored -= ShowCatchCard; carrier.Message -= ShowToast; carrier.Released -= m_OnReleased; }
            if (collection != null) { collection.Unlocked -= m_OnUnlocked; collection.RodChanged -= m_OnRodChanged; }
            if (m_BookRoot != null) Destroy(m_BookRoot.gameObject);   // lives on the left hand, not under the HUD
        }

        void BuildBookTag()
        {
            m_TagRoot = new GameObject("BookTag").transform;
            m_TagRoot.SetParent(transform, false);
            const float W = 0.1f, H = 0.028f;
            CollectionBook.Panel("Rim", m_TagRoot, Vector2.zero, W + 0.003f, H + 0.003f, (H + 0.003f) * 0.5f, new Color(0.95f, 0.76f, 0.33f, 0.9f), 0.003f, 8);
            CollectionBook.Panel("Bg", m_TagRoot, Vector2.zero, W, H, H * 0.5f, new Color(0.05f, 0.1f, 0.25f, 0.92f), 0.002f, 9);
            // the Y key as a round button
            float kx = -W * 0.5f + H * 0.5f + 0.002f;
            CollectionBook.Panel("Key", m_TagRoot, new Vector2(kx, 0f), H - 0.006f, H - 0.006f, (H - 0.006f) * 0.5f, new Color(0.95f, 0.76f, 0.33f), 0.001f, 10);
            var key = MakeText("KeyText", m_TagRoot, new Vector3(kx, 0f, 0f), 0.0024f, TextAnchor.MiddleCenter, new Color(0.07f, 0.12f, 0.28f));
            key.font = Loc.FontFor(Language.English); key.GetComponent<MeshRenderer>().sharedMaterial = key.font.material;
            key.GetComponent<MeshRenderer>().sortingOrder = 11;
            key.text = "Y";
            var label = MakeText("Label", m_TagRoot, new Vector3(kx + H * 0.5f + 0.002f, 0f, 0f), 0.0024f, TextAnchor.MiddleLeft, Color.white);
            label.text = Loc.T("Fish Log", "钓鱼图鉴");
            // "new entries" dot on the top-right corner
            m_TagDot = CollectionBook.Panel("NewDot", m_TagRoot, new Vector2(W * 0.5f - 0.002f, H * 0.5f - 0.002f), 0.011f, 0.011f, 0.0055f, new Color(1f, 0.38f, 0.32f), 0f, 12).transform;
            m_TagRoot.localScale = Vector3.one * 0.01f;
            m_TagRoot.gameObject.SetActive(false);
        }

        void UpdateBookTag(float dt)
        {
            int caughtSpecies = collection.Data.caught.Count;
            if (m_BookOpen) m_SeenSpecies = caughtSpecies;
            bool fresh = caughtSpecies > m_SeenSpecies;

            // shown while the left controller is in view (a controller legend), always more visible with news
            Transform h = head.transform;
            bool tracked = leftHand != null && leftHand.gameObject.activeInHierarchy && leftHand.position != Vector3.zero;
            Vector3 pos = tracked ? leftHand.position + Vector3.up * 0.07f : Vector3.zero;
            bool inView = tracked && Vector3.Angle(h.forward, pos - h.position) < (fresh || !m_BookUsed ? 45f : 30f);
            bool show = inView && !m_BookOpen && (carrier == null || carrier.Held == null);
            m_TagShow = Mathf.MoveTowards(m_TagShow, show ? 1f : 0f, dt * (show ? 5f : 6f));
            bool tagActive = m_TagShow > 0.01f;
            if (m_TagRoot.gameObject.activeSelf != tagActive) m_TagRoot.gameObject.SetActive(tagActive);
            if (!tagActive) return;

            m_TagRoot.position = pos;
            m_TagRoot.rotation = Quaternion.LookRotation(pos - h.position, Vector3.up);
            float s = Mathf.SmoothStep(0f, 1f, m_TagShow);
            m_TagRoot.localScale = Vector3.one * Mathf.Max(0.01f, s);
            if (m_TagDot.gameObject.activeSelf != fresh) m_TagDot.gameObject.SetActive(fresh);
            if (fresh) m_TagDot.localScale = Vector3.one * (1f + 0.18f * Mathf.Sin(Time.time * 6f));
        }

        TextMesh MakeText(string name, Transform parent, Vector3 pos, float size, TextAnchor anchor, Color c)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = m_Font;
            tm.fontSize = 64;
            tm.characterSize = size;
            tm.anchor = anchor;
            tm.alignment = anchor == TextAnchor.UpperLeft ? TextAlignment.Left : TextAlignment.Center;
            tm.color = c;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = m_Font.material;
            mr.sortingOrder = 10;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return tm;
        }

        static void SetText(TextMesh tm, string s) { if (tm.text != s) tm.text = s; }

        void ShowToast(string msg) { m_Toasts.Enqueue(msg); }

        /// <summary>Word-wraps plain text (TextMesh has no wrapping) at about <paramref name="width"/> characters.</summary>
        static string Wrap(string text, int width) => Loc.Wrap(text, width);

        void ShowCatchCard(FishAgent fish)
        {
            var sp = fish.Species;
            int count = collection.Data.Count(sp.id);
            m_CardBadge.Set(sp.rarity);
            m_Card.richText = true;
            m_Card.text = $"{(count == 1 ? Loc.T("<color=#FFD54A>NEW!</color>\n", "<color=#FFD54A>新发现！</color>\n") : "")}<size=90>{sp.displayName}</size>\n" +
                          $"<color=#FFE08A>{Loc.T($"+{sp.coins} coins", $"+{sp.coins} 金币")}</color>\n<size=40>{Wrap(sp.description, CardWrap)}</size>" +
                          (count == 1 ? $"\n<size=40><color=#9FD3FF>{Wrap(Loc.T("New in your Fish Log! Press left Y", "已记入图鉴！按左手 Y 键查看"), CardWrap)}</color></size>" : "");
            m_CardTimer = 4f;
            m_CardRoot.gameObject.SetActive(true);
            Vector3 fwd = head.transform.forward.Flat();
            m_CardRoot.position = head.transform.position + fwd * 0.75f + Vector3.up * 0.05f;
            m_CardRoot.rotation = Quaternion.LookRotation(fwd);
            m_CardRoot.localScale = Vector3.one * 0.01f;
        }

        void Update()
        {
            if (head == null) return;
            Transform h = head.transform;
            Vector3 eye = h.position;
            {
                // lazy-follow in front of the gaze, slightly below its centre (works looking up too)
                Vector3 right = h.right; right.y = 0;
                if (right.sqrMagnitude < 1e-4f) right = Vector3.right;
                right.Normalize();
                Vector3 target = eye + Quaternion.AngleAxis(16f, right) * h.forward * 1.1f;
                m_HintRoot.position = Vector3.Lerp(m_HintRoot.position, target, Time.deltaTime * 3f);
                m_HintRoot.rotation = Quaternion.Slerp(m_HintRoot.rotation, Quaternion.LookRotation(m_HintRoot.position - eye, h.up), Time.deltaTime * 5f);
            }

            string roomMsg = room.CurrentStatus == RoomUnderstanding.Status.Ready ? "" : room.StatusMessage;
            string carryHint = carrier != null ? carrier.Hint : "";
            string hint = !string.IsNullOrEmpty(roomMsg) ? roomMsg : !string.IsNullOrEmpty(carryHint) ? carryHint : rod.Hint;
            if (hint != m_HintSrc) { m_HintSrc = hint; m_Hint.text = Wrap(hint, 46); }

            // toasts
            if (m_ToastTimer > 0f) m_ToastTimer -= Time.deltaTime;
            if (m_ToastTimer <= 0f)
            {
                if (m_Toasts.Count > 0) { m_Toast.text = Wrap(m_Toasts.Dequeue(), 40); m_ToastTimer = 2.5f; }
                else if (m_Toast.text.Length > 0) m_Toast.text = "";
            }

            // catch card pop
            if (m_CardTimer > 0)
            {
                m_CardTimer -= Time.deltaTime;
                float s = Mathf.SmoothStep(0, 1, Mathf.Clamp01((4f - m_CardTimer) * 5f)) * Mathf.Clamp01(m_CardTimer * 4f);
                m_CardRoot.localScale = Vector3.one * Mathf.Max(0.01f, s);
                if (m_CardTimer <= 0) m_CardRoot.gameObject.SetActive(false);
            }

            // collection book
            if (XRInput.SecondaryDown(Hand.Left))
            {
                m_BookOpen = !m_BookOpen;
                if (m_BookOpen && !m_BookUsed) { m_BookUsed = true; try { PlayerPrefs.SetInt(BookUsedKey, 1); PlayerPrefs.Save(); } catch { } }
            }
            UpdateBookTag(Time.unscaledDeltaTime);
            if (XRInput.PrimaryDown(Hand.Left)) { room.Rescan(); ShowToast(Loc.T("Rescanning your room...", "正在重新扫描房间……")); }
            if (m_BookRoot.gameObject.activeSelf != m_BookOpen) m_BookRoot.gameObject.SetActive(m_BookOpen);
            if (m_BookOpen && XRInput.PrimaryDown(Hand.Right)) { LanguageRequested?.Invoke(); return; }

            UpdateTankGaze(Time.unscaledDeltaTime);
        }

        // ------------------------------------------------------------------ aquarium

        void UpdateTankGaze(float dt)
        {
            Transform h = head.transform;
            bool usable = aquarium != null && aquarium.Tank != null && aquarium.FishCount > 0 && !m_BookOpen
                          && rod.CurrentState != FishingRod.State.Fighting && (carrier == null || carrier.Held == null)
                          && Vector3.Distance(h.position, aquarium.Tank.position) < 3f;
            TankFish best = null;
            if (usable)
            {
                // the fish closest to the gaze (relative to its own tolerance); the current one is sticky
                float bestScore = 1f;
                foreach (var tf in aquarium.Fish)
                {
                    if (tf == null || !tf.Grabbable) continue;
                    Vector3 c = tf.transform.position;
                    float score = GazeProvider.AngleTo(c) / GazeProvider.ToleranceFor(c, tf.Length * 0.5f);
                    if (tf == m_TankFocus) score /= 1.4f;
                    if (score < bestScore) { bestScore = score; best = tf; }
                }
            }
            if (best != null && best != m_TankFocus)
            {
                // gaze moved to another fish: start over with that one
                m_TankFocus = best;
                m_TankFocusTime = 0f;
                m_TankDwell.Reset();
            }
            bool looking = m_TankFocus != null && best == m_TankFocus;
            // noticed after 0.35 s; a glance away of under 0.5 s doesn't break it
            bool watching = m_TankFocus != null && m_TankDwell.Update(looking, dt, 0.35f, 0.5f);
            if (looking) m_TankFocusTime += dt;
            if (watching) m_TankFocus.Watch(h.position);
            else if (!looking) { m_TankFocus = null; m_TankFocusTime = 0f; }

            // name card after a longer look
            bool card = watching && m_TankFocusTime > 0.8f;
            m_TankCardShow = Mathf.MoveTowards(m_TankCardShow, card ? 1f : 0f, dt * (card ? 6f : 4f));
            bool cardActive = m_TankCardShow > 0.01f && m_TankFocus != null;
            if (m_TankCardRoot.gameObject.activeSelf != cardActive) m_TankCardRoot.gameObject.SetActive(cardActive);
            if (!cardActive) return;

            var f = m_TankFocus;
            var sp = f.Species;
            int n = collection.Data.Count(sp.id);
            if (sp.id != m_TankCardSpeciesId || n != m_TankCardCount)
            {
                m_TankCardSpeciesId = sp.id;
                m_TankCardCount = n;
                m_TankBadge.Set(sp.rarity);
                SetText(m_TankCard, $"<size=80><b>{sp.displayName}</b></size>\n{Loc.T("Caught", "已钓到")} x{n}");
            }
            // just above the fish, pulled toward the viewer so it sits in front of the glass
            Vector3 fp = f.transform.position;
            Vector3 toEye = (h.position - fp).normalized;
            Vector3 target = fp + toEye * 0.28f + Vector3.up * (f.Length * 0.4f + 0.07f);
            m_TankCardRoot.position = m_TankCardShow < 0.05f ? target : Vector3.Lerp(m_TankCardRoot.position, target, 1f - Mathf.Exp(-dt * 8f));
            m_TankCardRoot.rotation = Quaternion.LookRotation(m_TankCardRoot.position - h.position, Vector3.up);
            float s = Mathf.SmoothStep(0f, 1f, m_TankCardShow);
            m_TankCardRoot.localScale = Vector3.one * Mathf.Max(0.01f, s * Vector3.Distance(h.position, m_TankCardRoot.position) * 0.9f);
        }
    }
}
