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
    /// small nameplate appears at the aquarium edge.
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
        TextMesh m_Hint, m_CardName, m_CardCoins;
        Transform m_CardDiscovery;
        FishingStateSticker m_ActionSticker;
        string m_HintSrc;
        Transform m_HintRoot, m_CardRoot, m_BookRoot;
        float m_CardTimer;
        bool m_BookOpen;
        readonly Queue<string> m_Toasts = new Queue<string>();
        (FishingFeedback Icon, string Caption, string Fallback, float Until) m_FishingNotice;
        bool m_FishingNoticeShown;
        string m_GeneralNotice;
        float m_GeneralNoticeUntil;
        (FishingAction Action, FishingFeedback Feedback, bool Mirrored) m_RequestedCue = (FishingAction.None, FishingFeedback.None, false);
        float m_CueSince, m_NextRoutineCue;
        bool m_RoutineCueAdmitted;
        const float CueSettleTime = 0.32f, RoutineCueInterval = 0.85f;
        RarityBadge m_CardBadge;
        CollectionBook m_LogBook;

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
        TankFishNameplate m_TankNameplate;

        void Start()
        {
            // Fredoka SemiBold (SIL OFL, see Resources/Fonts/Fredoka-OFL.txt); builtin font as a safety net
            // Noto Sans SC for Chinese (see Loc); builtin font as a safety net
            m_Font = Loc.Font;
            m_HintRoot = new GameObject("HintRoot").transform;
            m_HintRoot.SetParent(transform, false);
            m_Hint = MakeText("Hint", m_HintRoot, Vector3.zero, 0.0045f, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.95f));
            m_ActionSticker = FishingStateSticker.Create(m_HintRoot, new Vector3(0, 0.13f, -0.002f), 0.2f, 26);

            BuildCatchCard();

            // ---- fish log on the left wrist (Y): a card grid with live models, see CollectionBook
            m_BookRoot = new GameObject("CollectionBook").transform;
            m_BookRoot.SetParent(leftHand, false);
            // Float the panel above the hand: centred on the controller, the (opaque, depth-writing) glove
            // sat in front of the cards and hid them. 0.21 m up puts the tilted panel's bottom edge (footer
            // included, ~0.14 m below its centre) clear of the glove's top; 0.04 m forward keeps it off the wrist.
            m_BookRoot.localPosition = new Vector3(-0.06f, 0.21f, 0.04f);
            m_BookRoot.localRotation = Quaternion.Euler(30, 0, 0);
            m_LogBook = CollectionBook.Create(m_BookRoot, collection, m_Font);
            m_BookRoot.gameObject.SetActive(false);
            BuildBookTag();
            m_SeenSpecies = collection.Data.caught.Count;
            try { m_BookUsed = PlayerPrefs.GetInt(BookUsedKey, 0) == 1; } catch { }

            m_TankNameplate = gameObject.AddComponent<TankFishNameplate>();
            m_TankNameplate.Init(m_Font);

            // ---- fight gauges: fish stamina next to the fish, line tension next to the rod
            gameObject.AddComponent<FightGauges>().Init(head, rod, m_Font);

            rod.Feedback += ShowToast;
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
            if (rod != null) { rod.Feedback -= ShowToast; rod.Landed -= ShowCatchCard; }
            if (carrier != null) { carrier.Stored -= ShowCatchCard; carrier.Message -= ShowToast; carrier.Released -= m_OnReleased; }
            if (collection != null) { collection.Unlocked -= m_OnUnlocked; collection.RodChanged -= m_OnRodChanged; }
            if (m_BookRoot != null) Destroy(m_BookRoot.gameObject);   // lives on the left hand, not under the HUD
            if (m_OnTopText != null) { Font.textureRebuilt -= OnFontTextureRebuilt; Destroy(m_OnTopText); }
        }

        void BuildBookTag()
        {
            m_TagRoot = new GameObject("BookTag").transform;
            m_TagRoot.SetParent(transform, false);
            const float W = 0.1f, H = 0.028f;
            OceanSticker.Frame("Tag", m_TagRoot, Vector2.zero, W, H, H * 0.5f, OceanSticker.Cream, 0.002f, 6);
            // the Y key as a round button
            float kx = -W * 0.5f + H * 0.5f + 0.002f;
            CollectionBook.Panel("Key", m_TagRoot, new Vector2(kx, 0f), H - 0.006f, H - 0.006f, (H - 0.006f) * 0.5f, OceanSticker.Yellow, 0.001f, 10);
            var key = MakeText("KeyText", m_TagRoot, new Vector3(kx, 0f, 0f), 0.0024f, TextAnchor.MiddleCenter, OceanSticker.Ink);
            key.font = Loc.FontFor(Language.English); key.GetComponent<MeshRenderer>().sharedMaterial = key.font.material;
            key.GetComponent<MeshRenderer>().sortingOrder = 11;
            key.text = "Y";
            var label = MakeText("Label", m_TagRoot, new Vector3(kx + H * 0.5f + 0.002f, 0f, 0f), 0.0024f, TextAnchor.MiddleLeft, OceanSticker.Ink);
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

        void ShowToast(string msg) => m_Toasts.Enqueue(msg);

        static bool IsCorrection(FishingFeedback icon) => icon == FishingFeedback.Timing
            || icon == FishingFeedback.LineSnapped || icon == FishingFeedback.Escaped;

        void ShowToast(FishingFeedback icon, string caption, string fallback)
        {
            // Successful counters already have their own sound and haptics during a fight.
            if (icon == FishingFeedback.Perfect && caption.Length == 0 && rod.CurrentState == FishingRod.State.Fighting) return;
            float now = Time.unscaledTime;
            if (!IsCorrection(icon) && now < m_FishingNotice.Until && IsCorrection(m_FishingNotice.Icon)) return;
            m_FishingNotice = (icon, caption, fallback, now + (IsCorrection(icon) ? 2.5f : 1.4f));
            m_FishingNoticeShown = false;
        }

        void UpdateHints(float now)
        {
            string roomMsg = room.CurrentStatus == RoomUnderstanding.Status.Ready ? "" : room.StatusMessage;
            string carryHint = carrier != null ? carrier.Hint : "";
            bool roomOrCarry = !string.IsNullOrEmpty(roomMsg) || !string.IsNullOrEmpty(carryHint);
            bool menu = rod.inputLocked || m_BookOpen;
            var rodState = rod.CurrentState;
            bool observingTank = m_TankNameplate.IsVisible && (rodState == FishingRod.State.Idle || rodState == FishingRod.State.Waiting);
            string hint = !string.IsNullOrEmpty(roomMsg) ? roomMsg : roomOrCarry ? carryHint : menu || observingTank ? "" : rod.Hint;

            bool rodHint = !roomOrCarry && !menu && !string.IsNullOrEmpty(hint);
            var action = rodHint ? rod.HintAction : FishingAction.None;
            bool bite = rodHint && rod.CurrentState == FishingRod.State.Bite;
            bool fighting = rod.CurrentState == FishingRod.State.Fighting;
            if (bite)
            {
                action = FishingAction.SetHookDown;
                hint = Loc.T("Yank the rod down to set the hook", "向下猛提竿，扎稳鱼钩");
            }
            // The side-pull arrow is the only instructional sticker during a fight.
            if (fighting && action != FishingAction.PullLeft) action = FishingAction.None;
            var feedback = rodHint ? rod.HintFeedback : FishingFeedback.None;
            var fight = rod.CurrentFight;
            bool mirror = action == FishingAction.PullLeft && fight != null && fight.SideDir < 0;
            bool urgent = bite || action == FishingAction.CastRelease || action == FishingAction.PullLeft;
            bool primary = (action != FishingAction.None && action != FishingAction.CastHold) || feedback == FishingFeedback.FishOut;
            bool fightInstruction = fighting && !string.IsNullOrEmpty(hint);

            var request = (action, feedback, mirror);
            if (request != m_RequestedCue)
            {
                // Drop the previous instruction immediately; only a stable new routine cue can take its place.
                m_RequestedCue = request;
                m_CueSince = now;
                m_RoutineCueAdmitted = false;
            }

            bool canShowNotice = !roomOrCarry && !menu && !primary && !fightInstruction;
            if (!canShowNotice && m_FishingNoticeShown)
            {
                m_FishingNotice = default;
                m_FishingNoticeShown = false;
            }
            var notice = m_FishingNotice;
            float noticeTimeLeft = notice.Until - now;
            bool showFishingNotice = canShowNotice && noticeTimeLeft > 0f && (m_FishingNoticeShown || noticeTimeLeft >= 0.7f);
            if (canShowNotice && !showFishingNotice && now >= m_GeneralNoticeUntil && m_Toasts.Count > 0)
            {
                m_GeneralNotice = m_Toasts.Dequeue();
                m_GeneralNoticeUntil = now + 2.5f;
            }
            bool showGeneralNotice = canShowNotice && !showFishingNotice && now < m_GeneralNoticeUntil;

            if (showFishingNotice)
            {
                m_FishingNoticeShown = true;
                bool displayed = !fighting && m_ActionSticker.ShowFeedback(notice.Icon);
                if (fighting) m_ActionSticker.ShowAction(FishingAction.None);
                hint = displayed ? notice.Caption : notice.Fallback;
            }
            else if (showGeneralNotice)
            {
                m_ActionSticker.ShowAction(FishingAction.None);
                hint = m_GeneralNotice;
            }
            else
            {
                bool hasCue = action != FishingAction.None || feedback != FishingFeedback.None;
                bool immediate = urgent || feedback == FishingFeedback.FishOut;
                bool ready = hasCue && (immediate || m_RoutineCueAdmitted || (now - m_CueSince >= CueSettleTime && now >= m_NextRoutineCue));
                if (ready && !immediate && !m_RoutineCueAdmitted)
                {
                    m_RoutineCueAdmitted = true;
                    m_NextRoutineCue = now + RoutineCueInterval;
                }

                if (!ready) m_ActionSticker.ShowAction(FishingAction.None);
                else
                {
                    bool displayed = feedback == FishingFeedback.None
                        ? m_ActionSticker.ShowAction(action, mirror)
                        : m_ActionSticker.ShowFeedback(feedback);
                    if (displayed && feedback == FishingFeedback.FishOut) hint = "";
                    if (displayed && feedback == FishingFeedback.Waiting)
                        hint = Loc.T("Grip the crank to twitch the lure or reel in", "握住摇把可抖动鱼饵或收线");
                }
            }

            if (hint != m_HintSrc) { m_HintSrc = hint; m_Hint.text = Wrap(hint, 46); }
        }

        /// <summary>Word-wraps plain text (TextMesh has no wrapping) at about <paramref name="width"/> characters.</summary>
        static string Wrap(string text, int width) => Loc.Wrap(text, width);

        void BuildCatchCard()
        {
            m_CardRoot = new GameObject("CatchCard").transform;
            m_CardRoot.SetParent(transform, false);
            OceanSticker.Frame("Card", m_CardRoot, Vector2.zero, 0.42f, 0.17f, 0.03f, OceanSticker.Cream, 0.009f, 0);
            var sticker = FishingStateSticker.Create(m_CardRoot, new Vector3(-0.118f, 0f, -0.002f), 0.17f, 8);
            sticker.ShowFeedback(FishingFeedback.FishOut);
            m_CardName = MakeText("FishName", m_CardRoot, new Vector3(0.07f, 0.033f, 0), 0.0056f, TextAnchor.MiddleCenter, OceanSticker.Ink);
            m_CardBadge = new RarityBadge(m_CardRoot, m_Font, 0.0026f);
            m_CardBadge.Root.localPosition = new Vector3(0.07f, -0.009f, -0.001f);
            OceanSticker.Frame("Reward", m_CardRoot, new Vector2(0.07f, -0.049f), 0.214f, 0.035f, 0.0175f, OceanSticker.Coral, 0.003f, 5);
            m_CardCoins = MakeText("Coins", m_CardRoot, new Vector3(0.07f, -0.049f, 0), 0.004f, TextAnchor.MiddleCenter, OceanSticker.Ink);

            m_CardDiscovery = new GameObject("FirstDiscovery").transform;
            m_CardDiscovery.SetParent(m_CardRoot, false);
            var titlePos = new Vector2(0.05f, 0.106f);
            OceanSticker.Frame("New", m_CardDiscovery, titlePos, 0.178f, 0.043f, 0.019f, OceanSticker.Yellow, 0.006f, 5);
            MakeText("NewLabel", m_CardDiscovery, titlePos, 0.0045f, TextAnchor.MiddleCenter, OceanSticker.Ink).text =
                Loc.T("New!", "新发现！");
            var promptPos = new Vector2(0f, -0.112f);
            OceanSticker.Frame("Log", m_CardDiscovery, promptPos, 0.188f, 0.034f, 0.017f, OceanSticker.Mint, 0.004f, 5);
            MakeText("LogLabel", m_CardDiscovery, promptPos, 0.0031f, TextAnchor.MiddleCenter, OceanSticker.Ink).text =
                Loc.T("Y · Fish Log", "Y · 查看图鉴");
            DrawOnTop(m_CardRoot);
            m_CardRoot.gameObject.SetActive(false);
        }

        Material m_OnTopText;

        /// <summary>
        /// The catch card pops up right where the fish was dropped — usually next to / under the tank,
        /// whose frame, water and glass would hide it in the depth test. Draw every part with ZTest
        /// Always (draw order already comes from the sortingOrders, all above the tank's).
        /// </summary>
        void DrawOnTop(Transform root)
        {
            const float Always = (float)UnityEngine.Rendering.CompareFunction.Always;
            if (m_OnTopText == null)
            {
                m_OnTopText = new Material(m_Font.material) { name = "HUDTextOnTop" };
                m_OnTopText.SetFloat("unity_GUIZTestMode", Always);   // GUI/Text Shader: ZTest [unity_GUIZTestMode]
                Font.textureRebuilt += OnFontTextureRebuilt;
            }
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mat = mr.sharedMaterial;
                if (mat == null) continue;
                if (mat == m_Font.material) mr.sharedMaterial = m_OnTopText;
                else if (mat.HasProperty("_ZTest")) mat.SetFloat("_ZTest", Always);   // per-panel Glow materials
            }
        }

        void OnFontTextureRebuilt(Font f)
        {
            if (f == m_Font && m_OnTopText != null) m_OnTopText.mainTexture = f.material.mainTexture;
        }

        void SetCatchCardContent(FishSpecies sp, bool firstDiscovery)
        {
            m_CardName.text = sp.displayName;
            m_CardName.characterSize = 0.0056f;
            float width = m_CardName.GetComponent<MeshRenderer>().localBounds.size.x;
            if (width > 0.222f) m_CardName.characterSize *= 0.222f / width;
            m_CardCoins.text = Loc.T($"+{sp.coins} coins", $"+{sp.coins} 金币");
            m_CardBadge.Set(sp.rarity);
            m_CardDiscovery.gameObject.SetActive(firstDiscovery);
        }

        void ShowCatchCard(FishAgent fish)
        {
            var sp = fish.Species;
            m_CardRoot.gameObject.SetActive(true);
            SetCatchCardContent(sp, collection.Data.Count(sp.id) == 1);
            m_CardTimer = 4f;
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

            UpdateHints(Time.unscaledTime);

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
            if (XRInput.PrimaryDown(Hand.Left))
            {
                // a rescan rebuilds the sea (every fish in it): never while a fish is on the line or in hand
                var rs = rod.CurrentState;
                bool canRescan = (rs == FishingRod.State.Idle || rs == FishingRod.State.Waiting) && (carrier == null || carrier.Held == null);
                if (canRescan) { room.Rescan(); ShowToast(Loc.T("Rescanning your room...", "正在重新扫描房间……")); }
                else ShowToast(Loc.T("Finish with this fish before rescanning the room", "先处理完这条鱼，再重新扫描房间"));
            }
            if (m_BookRoot.gameObject.activeSelf != m_BookOpen) m_BookRoot.gameObject.SetActive(m_BookOpen);
            if (m_BookOpen && XRInput.PrimaryDown(Hand.Right)) { LanguageRequested?.Invoke(); return; }

            UpdateTankGaze(Time.unscaledDeltaTime);
        }

        // ------------------------------------------------------------------ aquarium

        void UpdateTankGaze(float dt)
        {
            var state = rod.CurrentState;
            bool usable = !m_BookOpen && !rod.inputLocked && (carrier == null || carrier.Held == null)
                && state != FishingRod.State.Charging && state != FishingRod.State.Bite && state != FishingRod.State.Fighting;
            m_TankNameplate.Tick(head, aquarium, usable, dt);
        }
    }
}
