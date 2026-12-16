using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// The anti-gravity fishing rod (right hand).
    ///   Idle    : hold trigger, flick the rod forward and release to cast. The bobber sails out in a long
    ///             arc and "falls" up into the ceiling sea (anti-gravity builds up after the release).
    ///   Waiting : bobber hangs under the ceiling surface, lure dangles up into the sea.
    ///   Bite    : bobber is yanked into the water — jerk the rod down (or pull trigger) to hook.
    ///   Fight   : trigger = reel. Keep the tension in the green; too much snaps the line,
    ///             slack for too long lets the fish shake free. Pull it down through the surface.
    /// </summary>
    public class FishingRod : MonoBehaviour
    {
        public enum State { Idle, Charging, Flying, Waiting, Bite, Fighting, Retrieving, Landed }

        public CeilingWater water;
        public FishSchool school;
        public CollectionManager collection;
        public SfxBank sfx;
        public Hand hand = Hand.Right;

        public float rodLength = 1.1f;
        public float antiGravity = 5.5f;
        [Tooltip("Seconds after the release over which anti-gravity builds up: the bobber first sails out, then curves up.")]
        public float antiGravityRamp = 0.35f;
        public float maxLineLength = 7f;

        [Tooltip("The free hand that turns the reel crank (and its visual, snapped to the knob).")]
        public Transform leftHand;
        public Transform leftHandVisual;
        [Tooltip("Takes landed fish off the hook with the free hand and into the aquarium.")]
        public FishCarrier carrier;
        [Tooltip("Line retrieved per crank turn (m) for the base rod; scaled by the rod's reelSpeed.")]
        public float linePerTurn = 0.2f;

        public State CurrentState { get; private set; }
        public float Tension { get; private set; }
        /// <summary>World position of the (bent) rod tip, updated every frame.</summary>
        public Vector3 TipWorld => m_TipWorld;
        /// <summary>Drag knob 0 (loose) .. 1 (locked). Left thumbstick up/down.</summary>
        public float Drag { get; private set; } = 0.5f;
        /// <summary>Tension (0..1 = line strength) at which the spool starts slipping.</summary>
        public float DragLimit => Mathf.Lerp(0.38f, 1.15f, Drag);
        public bool DragSlipping { get; private set; }
        public ReelCrank Crank => m_Crank;
        public float LineLength { get; private set; }
        public FishAgent HookedFish { get; private set; }
        public string Hint { get; private set; } = "";
        public FishingAction HintAction { get; private set; } = FishingAction.None;
        /// <summary>Ignore the trigger / rod switching (e.g. while the language window is open).</summary>
        [System.NonSerialized] public bool inputLocked;
        public System.Action<FishAgent> Landed;
        public event System.Action<FishingFeedback, string, string> Feedback;
        public FishingFeedback HintFeedback
        {
            get
            {
                if (CurrentState == State.Landed && m_Dangle != null && m_StateTime < DangleTime)
                    return FishingFeedback.FishOut;
                if (CurrentState == State.Waiting && (m_Crank == null || !m_Crank.Grabbed))
                    return FishingFeedback.Waiting;
                return FishingFeedback.None;
            }
        }

        // visuals
        Camera m_Cam;
        Camera MainCam => m_Cam != null ? m_Cam : (m_Cam = Camera.main);
        MeshFilter m_RodMesh;
        MeshRenderer m_RodRenderer;
        Transform m_Bobber, m_Lure, m_Reel;
        LineRenderer m_Line, m_Leader;
        Vector3 m_TipWorld;
        Vector3 m_BobberVel;
        float m_StateTime;
        float m_BiteWindow, m_BiteWindowTotal;
        float m_FakeDip;              // seconds left of a fake-bite bobber dip
        bool m_PointingAtFish;        // rod tip aimed straight down the line: no rod cushion
        float m_OverTension;
        Vector3 m_FishWander;
        float m_WanderTimer;
        Vector3 m_RetrieveFrom;
        readonly Queue<(Vector3 p, float t)> m_TipHistory = new Queue<(Vector3, float)>();
        readonly List<Vector3> m_Path = new List<Vector3>();
        readonly List<float> m_Radii = new List<float>();
        bool m_TriggerWasDown;

        void Start()
        {
            BuildVisuals();
            school.FishNibbled += OnNibble;
            school.FishBit += OnBite;
            school.FishFakeBit += OnFakeBite;
            collection.RodChanged += _ => ApplyRodLook();
            ApplyRodLook();
            SetState(State.Idle);
        }

        void BuildVisuals()
        {
            var rodGo = new GameObject("RodMesh");
            rodGo.transform.SetParent(transform, false);
            m_RodMesh = rodGo.AddComponent<MeshFilter>();
            m_RodMesh.sharedMesh = new Mesh { name = "Rod" };
            m_RodMesh.sharedMesh.MarkDynamic();
            m_RodRenderer = rodGo.AddComponent<MeshRenderer>();
            m_RodRenderer.sharedMaterial = UDFAssets.Toon_(Color.white);
            m_RodRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_RodRenderer.receiveShadows = false;

            if (TryBuildRealisticRod())
            {
                var knob = new Material(m_BlankMat); knob.SetColor("_BaseColor", new Color(0.09f, 0.09f, 0.1f)); knob.SetFloat("_Smoothness", 0.35f);
                BuildCrank(m_Reel.parent, m_Model.crankPivot, m_Model.crankSide, m_GuideMat, knob);
                BuildTackle();
                return;
            }

            var reel = new MeshKit();
            reel.Ellipsoid(Vector3.zero, new Vector3(0.035f, 0.035f, 0.02f), new Color(0.95f, 0.95f, 1f), new Color(0.7f, 0.75f, 0.85f), 6, 10);
            reel.Box(new Vector3(0.03f, 0, 0), new Vector3(0.03f, 0.008f, 0.008f), new Color(1f, 0.85f, 0.3f));
            m_Reel = MeshKit.Spawn("Reel", reel.Build("Reel"), UDFAssets.Toon_(Color.white), transform).transform;
            m_Reel.localPosition = new Vector3(0, -0.04f, 0.12f);
            m_Reel.localRotation = Quaternion.Euler(0, 90, 0);
            BuildCrank(transform, m_Reel.localPosition + new Vector3(-0.022f, 0, 0), -1f, UDFAssets.Toon_(new Color(0.9f, 0.9f, 0.95f)), UDFAssets.Toon_(new Color(1f, 0.85f, 0.3f)));
            BuildTackle();
        }

        ReelCrank m_Crank;

        void BuildCrank(Transform parent, Vector3 localPos, float side, Material armMat, Material knobMat)
        {
            var go = new GameObject("ReelCrank");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            m_Crank = go.AddComponent<ReelCrank>();
            m_Crank.side = side;
            m_Crank.hand = hand == Hand.Right ? Hand.Left : Hand.Right;
            m_Crank.handTransform = leftHand;
            m_Crank.handVisual = leftHandVisual;
            m_Crank.Build(armMat, knobMat);
            m_Crank.Tick += () => sfx?.Play(SfxBank.Reel, m_Crank.KnobPosition, DragSlipping ? 0.12f : 0.22f);
        }

        void BuildTackle()
        {
            // Tripo models (same glossy style as the fish); simple primitives as a fallback
            var bobModel = TackleModels.Get("bobber", 0.075f);
            if (bobModel != null)
                m_Bobber = MeshKit.Spawn("Bobber", bobModel.mesh, new Material(bobModel.material), null).transform;
            else
            {
                var bob = new MeshKit();
                bob.Ellipsoid(new Vector3(0, 0.012f, 0), new Vector3(0.025f, 0.02f, 0.025f), Color.white, Color.white, 5, 10);
                bob.Ellipsoid(new Vector3(0, -0.01f, 0), new Vector3(0.026f, 0.022f, 0.026f), new Color(1f, 0.3f, 0.35f), new Color(1f, 0.3f, 0.35f), 5, 10);
                bob.Tube(new[] { new Vector3(0, 0.03f, 0), new Vector3(0, 0.065f, 0) }, new[] { 0.004f, 0.002f }, new Color(1f, 0.85f, 0.3f), 5);
                m_Bobber = MeshKit.Spawn("Bobber", bob.Build("Bobber"), UDFAssets.Toon_(Color.white), null).transform;
            }

            var lureModel = TackleModels.Get("lure", 0.055f);
            if (lureModel != null)
                m_Lure = MeshKit.Spawn("Lure", lureModel.mesh, new Material(lureModel.material), null).transform;
            else
            {
                var lure = new MeshKit();
                lure.Ellipsoid(Vector3.zero, new Vector3(0.012f, 0.018f, 0.012f), new Color(1f, 0.95f, 0.6f), new Color(1f, 0.6f, 0.3f), 4, 8);
                m_Lure = MeshKit.Spawn("Lure", lure.Build("Lure"), UDFAssets.Toon_(Color.white, new Color(0.5f, 0.35f, 0.1f)), null).transform;
            }

            m_Line = CreateLine("FishingLine", 0.0025f, new Color(1f, 1f, 1f, 0.85f), 28);
            m_Leader = CreateLine("Leader", 0.0015f, new Color(1f, 1f, 1f, 0.6f), 2);
        }

        LineRenderer CreateLine(string name, float width, Color c, int points)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = points;
            lr.widthMultiplier = width;
            lr.sharedMaterial = UDFAssets.Glow_(Color.white);
            lr.startColor = lr.endColor = c;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        void ApplyRodLook()
        {
            m_RodLookDirty = true;
            RebuildRodMesh(0, Vector3.zero);
        }

        void OnDestroy()
        {
            if (m_Bobber) Destroy(m_Bobber.gameObject);
            if (m_Lure) Destroy(m_Lure.gameObject);
            if (m_RodMesh != null && m_RodMesh.sharedMesh != null) Destroy(m_RodMesh.sharedMesh);
            if (m_BlankMat != null) Destroy(m_BlankMat);
            if (m_GuideMat != null) Destroy(m_GuideMat);
            if (m_WrapMat != null) Destroy(m_WrapMat);
        }

        void SetState(State s)
        {
            CurrentState = s;
            HintAction = FishingAction.None;
            m_StateTime = 0;
            if (s != State.Fighting && m_Crank != null) m_Crank.load = 0f;
        }

        // -----------------------------------------------------------------

        void Update()
        {
            HintAction = FishingAction.None;
            if (water == null || water.Room == null) return;
            var input = XRInput.Get(hand);
            bool triggerDown = input.trigger > 0.55f;
            // while locked the trigger counts as held, so a press that closes a menu doesn't start a cast
            if (inputLocked) m_TriggerWasDown = true;
            bool triggerPressed = triggerDown && !m_TriggerWasDown;
            bool triggerReleased = !triggerDown && m_TriggerWasDown && !inputLocked;
            m_TriggerWasDown = triggerDown;
            m_StateTime += Time.deltaTime;

            if (!inputLocked && XRInput.SecondaryDown(hand) && (CurrentState == State.Idle || CurrentState == State.Charging))
                collection.CycleRod();

            Vector3 tip = ComputeTip();
            TrackTip(tip);
            var rod = collection.CurrentRod;

            switch (CurrentState)
            {
                case State.Idle:
                    Hint = XRInput.SimulatedSource != null
                        ? ActionHint(FishingAction.CastHold, "Hold the left mouse button", "按住鼠标左键")
                        : ActionHint(FishingAction.CastHold, "Hold the trigger", "按住扳机");
                    ParkBobberAtTip(tip);
                    ShowCastPreview(false, tip);
                    if (triggerPressed) SetState(State.Charging);
                    break;

                case State.Charging:
                    Hint = XRInput.SimulatedSource != null
                        ? ActionHint(FishingAction.CastRelease, "Flick the mouse up and release at the fastest point", "向上快速甩鼠标，在最快时松开左键")
                        : ActionHint(FishingAction.CastRelease, "Flick the rod forward and release at the fastest point", "向前甩竿，在最快时松开扳机");
                    ParkBobberAtTip(tip);
                    ShowCastPreview(true, tip);
                    // the rod "loads" as it is flicked: a low hum that grows with how far the blank is bent
                    Haptics.SetBed(hand, 0.08f + 0.6f * Mathf.Clamp01(m_FlexOffset.magnitude / (rodLength * 0.15f)), 120f);
                    if (triggerReleased) { Hint = ""; ShowCastPreview(false, tip); Cast(tip); }
                    break;

                case State.Flying:
                    Hint = "";
                    FlyBobber();
                    break;

                case State.Waiting:
                {
                    // a few slow crank turns twitch the lure (fish notice movement);
                    // two full turns reel it back in
                    float turns = m_Crank != null ? m_Crank.ConsumeTurns() : 0f;
                    if (m_StateTime < 0.4f) { turns = 0; m_WaitTurns = 0; }
                    m_WaitTurns += turns;
                    if (turns > 0.05f) m_Twitch = Mathf.Max(m_Twitch, 0.6f);
                    Hint = m_Crank != null && m_Crank.Grabbed ? Loc.T("Crank slowly to twitch the lure... two full turns reels it in", "慢慢摇轮让鱼饵抖动……摇满两圈就收线")
                         : Loc.T("Waiting for a bite... (grab the crank with your left hand to twitch / reel in)", "等鱼咬钩……（左手握住摇把，可以抖动鱼饵或收线）");
                    m_FakeDip -= Time.deltaTime;
                    FloatBobber(m_FakeDip > 0f ? 0.06f : 0f);
                    school.UpdateLure(m_Lure.position, true);
                    // yanking while a fish is only testing the bait scares it off
                    var tester = school.Engaged;
                    if (tester != null && tester.CurrentState == FishAgent.State.Nibbling && m_StateTime > 0.4f && -VerticalTipSpeed() > 0.9f)
                    {
                        ReportFeedback(FishingFeedback.Timing, Loc.T("Too early! Wait for two strong pulses", "提竿早了，等到两下强震再提竿"));
                        if (!tester.Species.beginner)
                        {
                            school.Spook();
                            CeilingWater.AddRipple(m_Bobber.position);
                            sfx?.Play(SfxBank.Splash, m_Bobber.position, 0.4f);
                            Haptics.Play(hand, Hx.Spooked);
                        }
                        m_StateTime = 0f;   // one message per yank
                        break;
                    }
                    if (m_WaitTurns >= 2f || (triggerPressed && m_StateTime > 0.4f)) StartRetrieve();
                    break;
                }

                case State.Bite:
                    HintAction = FishingAction.SetHookDown;
                    Hint = Loc.T("Fish on! Yank the rod DOWN to set the hook!", "上钩了！把鱼竿猛地往下一拉，扎稳鱼钩！");
                    m_BiteWindow -= Time.deltaTime;
                    FloatBobber(0.12f);
                    Haptics.SetBed(hand, 0.35f, 80f, 5f, 0.4f);   // the fish tugging: yank now
                    float downSpeed = -VerticalTipSpeed();
                    bool easyBite = school.Engaged != null && school.Engaged.Species.beginner;
                    if (downSpeed > (easyBite ? 0.6f : 0.9f))
                    {
                        // when in the window the yank came decides how well the hook is set
                        float into = m_BiteWindowTotal > 0f ? 1f - Mathf.Max(0f, m_BiteWindow) / m_BiteWindowTotal : 0.5f;
                        var sp0 = school.Engaged != null ? school.Engaged.Species : null;
                        var q = sp0 == null || sp0.beginner ? FishFight.HookSet.Good
                              : into <= FishFight.PerfectFraction(sp0) ? FishFight.HookSet.Perfect
                              : into >= 1f - FishFight.LateFraction ? FishFight.HookSet.Late
                              : FishFight.HookSet.Good;
                        StartFight(q);
                    }
                    else if (m_BiteWindow <= 0 && easyBite)
                    {
                        // a beginner fish doesn't let go: it keeps nibbling and bites again
                        ReportFeedback(FishingFeedback.Timing, Loc.T("Still nibbling. Yank on the next bite!", "鱼还在啃饵，下次咬钩再提竿！"));
                        SetState(State.Waiting);
                    }
                    else if (m_BiteWindow <= 0)
                    {
                        ReportFeedback(FishingFeedback.Timing, Loc.T("Too late! Yank as soon as it bites", "提竿晚了，下次咬钩就提竿"));
                        school.ReleaseEngaged(false);
                        SetState(State.Waiting);
                    }
                    break;

                case State.Fighting:
                    Fight(tip, input.trigger, rod);
                    break;

                case State.Retrieving:
                {
                    Hint = "";
                    float t = Mathf.Clamp01(m_StateTime / 0.5f);
                    m_Bobber.position = Vector3.Lerp(m_RetrieveFrom, tip, t * t);
                    m_Lure.position = m_Bobber.position + Vector3.up * 0.05f;
                    if (t >= 1) SetState(State.Idle);
                    break;
                }

                case State.Landed:
                    Hint = "";
                    UpdateLanded(tip);
                    break;
            }

            if (CurrentState != State.Waiting && CurrentState != State.Bite) school.UpdateLure(m_Lure.position, false);
            UpdateRodBend();
            UpdateLine(m_BentTip);
            UpdateSpool();
            // the bait wobbles and slowly turns on the leader, like a live shrimp
            if (m_Lure != null && CurrentState != State.Fighting && !(CurrentState == State.Landed && m_Dangle != null))
                m_Lure.rotation = Quaternion.Euler(Mathf.Sin(Time.time * 2.3f) * 14f, Time.time * 35f, Mathf.Sin(Time.time * 3.1f) * 10f);
        }

        Vector3 ComputeTip() => transform.TransformPoint(RodLocalTip(0, Vector3.zero));

        Vector3 RodLocalTip(float bend, Vector3 bendDirLocal)
        {
            // rod points along local +Z, tilted up ~20° from the controller
            Vector3 straight = Quaternion.Euler(-20f, 0, 0) * Vector3.forward * rodLength;
            return straight + bendDirLocal * (bend * rodLength * 0.3f);
        }

        void TrackTip(Vector3 tip)
        {
            // real time: the player's hand speed must not change during slow motion
            m_TipHistory.Enqueue((tip, Time.unscaledTime));
            while (m_TipHistory.Count > 0 && Time.unscaledTime - m_TipHistory.Peek().t > 0.1f) m_TipHistory.Dequeue();
            m_TipWorld = tip;
            TrackSwing(tip);
        }

        // -------------------- swing analysis (casting) --------------------
        // Every frame the rod tip's velocity and acceleration are measured (real time, lightly smoothed
        // against tracking noise). The tip sits ~1.1 m out, so a wrist snap is amplified like a real rod.

        struct SwingSample { public float t; public Vector3 v; public Vector3 a; }
        readonly List<SwingSample> m_Swing = new List<SwingSample>();
        Vector3 m_SwingVel, m_SwingAcc, m_PrevTip;
        float m_PrevTipT;
        bool m_HasPrevTip;

        const float SwingWindow = 0.35f;       // seconds of swing kept for the analysis
        const float ReleaseGraceTime = 0.15f; // late releases begin to lose power after this delay

        void TrackSwing(Vector3 tip)
        {
            float now = Time.unscaledTime;
            float dt = now - m_PrevTipT;
            if (m_HasPrevTip && dt > 1e-4f)
            {
                Vector3 rawV = Vector3.ClampMagnitude((tip - m_PrevTip) / dt, 25f);   // ignore tracking jumps
                Vector3 v = Vector3.Lerp(m_SwingVel, rawV, 1f - Mathf.Exp(-dt / 0.018f));
                Vector3 rawA = Vector3.ClampMagnitude((v - m_SwingVel) / dt, 400f);
                m_SwingAcc = Vector3.Lerp(m_SwingAcc, rawA, 1f - Mathf.Exp(-dt / 0.03f));
                UpdateFlex(tip, dt);
                m_SwingVel = v;
                m_Swing.Add(new SwingSample { t = now, v = v, a = m_SwingAcc });
                int drop = 0;
                while (drop < m_Swing.Count && now - m_Swing[drop].t > SwingWindow) drop++;
                if (drop > 0) m_Swing.RemoveRange(0, drop);
            }
            m_PrevTip = tip; m_PrevTipT = now; m_HasPrevTip = true;
        }

        // -------------------- rod flex --------------------
        // The blank is a damped spring: when the hand accelerates, the tip lags behind and the rod loads
        // (bends back); when the hand stops, the tip whips through and springs back. Static deflection is
        // a / omega^2, so a hard 80 m/s^2 snap bends the tip ~14 cm, about what a light spinning rod does.

        Vector3 m_FlexOffset, m_FlexVel;
        const float FlexOmega = 24f, FlexZeta = 0.22f;
        Vector3 FlexTip => m_TipWorld + m_FlexOffset;

        void UpdateFlex(Vector3 tip, float dt)
        {
            dt = Mathf.Min(dt, 0.05f);
            Vector3 axis = tip - transform.position;
            axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : transform.forward;
            float h = dt * 0.5f;
            for (int k = 0; k < 2; k++)
            {
                Vector3 a = -FlexOmega * FlexOmega * m_FlexOffset - 2f * FlexZeta * FlexOmega * m_FlexVel - m_SwingAcc;
                m_FlexVel += a * h;
                m_FlexOffset += m_FlexVel * h;
            }
            // the blank bends sideways but doesn't stretch or shorten
            m_FlexOffset -= axis * Vector3.Dot(m_FlexOffset, axis);
            m_FlexVel -= axis * Vector3.Dot(m_FlexVel, axis);
            float max = rodLength * 0.3f;
            if (m_FlexOffset.magnitude > max) { m_FlexOffset = m_FlexOffset.normalized * max; m_FlexVel *= 0.5f; }
        }

        struct CastShot
        {
            public Vector3 velocity;   // launch velocity of the bobber
            public float peakSpeed;    // m/s, tip speed at the strongest moment of the swing
            public float snap;         // m/s², how sharply the tip accelerated into that peak
            public float late;         // seconds between the speed peak and the release
            public float rebound;      // m/s, rod tip springing forward at the release
            public float power;        // 0..1
        }

        /// <summary>
        /// Reads the swing that just happened: its peak tip speed (power), how hard the tip was snapped into
        /// that peak (acceleration bonus), the direction of travel around the peak (aim) and the release timing.
        /// The real 3D direction is kept, but the elevation is compressed (the sea is only ~1 m above the tip)
        /// and given a slight downward belly, so anti-gravity always bends the flight into a visible arc.
        /// </summary>
        CastShot SolveCast(Vector3 tip)
        {
            var shot = new CastShot();
            Vector3 rodDir = tip - transform.position;
            Vector3 aimH = new Vector3(rodDir.x, 0, rodDir.z);
            if (aimH.sqrMagnitude < 1e-4f) aimH = new Vector3(transform.forward.x, 0, transform.forward.z);
            if (aimH.sqrMagnitude < 1e-4f) aimH = Vector3.forward;
            aimH.Normalize();

            float now = Time.unscaledTime;
            int peak = -1;
            for (int i = 0; i < m_Swing.Count; i++)
                if (now - m_Swing[i].t <= SwingWindow && (peak < 0 || m_Swing[i].v.sqrMagnitude > m_Swing[peak].v.sqrMagnitude)) peak = i;
            shot.peakSpeed = peak >= 0 ? m_Swing[peak].v.magnitude : 0f;

            Vector3 dir;
            if (shot.peakSpeed < 1.2f)
            {
                // no real swing: a gentle lob where the rod points
                dir = aimH;
                shot.late = 0f;
            }
            else
            {
                // direction: speed-weighted mean of the velocity while it was near its peak
                Vector3 sum = Vector3.zero;
                for (int i = 0; i < m_Swing.Count; i++)
                {
                    float sp = m_Swing[i].v.magnitude;
                    if (sp >= shot.peakSpeed * 0.7f && Mathf.Abs(m_Swing[i].t - m_Swing[peak].t) <= 0.12f) sum += m_Swing[i].v * sp;
                }
                dir = sum.sqrMagnitude > 1e-6f ? sum.normalized : m_Swing[peak].v.normalized;
                // snap: strongest acceleration along that direction in the 0.2 s that built up the peak
                for (int i = 0; i <= peak; i++)
                    if (m_Swing[peak].t - m_Swing[i].t <= 0.2f) shot.snap = Mathf.Max(shot.snap, Vector3.Dot(m_Swing[i].a, dir));
                shot.late = now - m_Swing[peak].t;
            }

            // aim: the swing's own heading; a near-vertical flick borrows the rod's heading
            Vector3 h = new Vector3(dir.x, 0, dir.z);
            float hLen = h.magnitude;
            Vector3 heading = hLen > 1e-3f ? h / hLen : aimH;
            if (hLen < 0.5f) heading = Vector3.Slerp(aimH, heading, hLen / 0.5f).normalized;
            float elev = Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)) * Mathf.Rad2Deg;
            elev = Mathf.Clamp(elev * 0.45f - 6f, -30f, 28f);
            if (shot.peakSpeed < 1.2f) elev = -10f;

            // power: peak tip speed plus a bonus for a sharp snap; a late release (after the rod has
            // already stopped) loses some of it
            float snap01 = Mathf.InverseLerp(15f, 90f, shot.snap);
            // letting go while the loaded rod springs forward adds its rebound to the throw
            shot.rebound = shot.peakSpeed >= 1.2f ? Mathf.Max(0f, Vector3.Dot(m_FlexVel, dir)) : 0f;
            float timing01 = 1f - Mathf.InverseLerp(ReleaseGraceTime, 0.35f, shot.late);
            float speed = (shot.peakSpeed * 0.85f + snap01 * 2.5f + Mathf.Min(shot.rebound, 4f) * 0.35f) * Mathf.Lerp(0.65f, 1f, timing01);
            speed = Mathf.Clamp(speed, 2.2f, 9f);
            shot.power = Mathf.InverseLerp(2.2f, 9f, speed);
            float er = elev * Mathf.Deg2Rad;
            shot.velocity = (heading * Mathf.Cos(er) + Vector3.up * Mathf.Sin(er)) * speed;
            return shot;
        }

        Vector3 TipVelocity()
        {
            if (m_TipHistory.Count < 2) return Vector3.zero;
            var first = m_TipHistory.Peek();
            float dt = Time.unscaledTime - first.t;
            return dt > 1e-4f ? (m_TipWorld - first.p) / dt : Vector3.zero;
        }

        float VerticalTipSpeed() => TipVelocity().y;

        void ParkBobberAtTip(Vector3 tip)
        {
            m_Bobber.position = FlexTip + Vector3.up * 0.05f;
            m_Bobber.rotation = Quaternion.identity;
            m_Lure.position = m_Bobber.position + Vector3.up * 0.06f;
        }

        /// <summary>One flight step (shared by the real flight and the aiming preview). Returns true at splashdown.</summary>
        bool StepBobber(ref Vector3 p, ref Vector3 vel, float flightTime, float dt)
        {
            // anti-gravity: things fall up toward the ceiling sea, after a short "throw" phase
            float ramp = antiGravityRamp > 0f ? Mathf.SmoothStep(0f, 1f, flightTime / antiGravityRamp) : 1f;
            vel += Vector3.up * antiGravity * ramp * dt;
            vel.x *= 1f - 0.45f * dt; vel.z *= 1f - 0.45f * dt;   // air drag on the throw
            vel.y *= 1f - 0.6f * dt;
            p += vel * dt;
            var room = water.Room;
            // walls: bounce softly back inside the ceiling outline
            var xz = new Vector2(p.x, p.z);
            if (!room.Contains(xz, 0.1f))
            {
                var c = room.ClampInside(xz, 0.12f);
                p.x = c.x; p.z = c.y;
                vel.x *= -0.3f; vel.z *= -0.3f;
            }
            float surf = water.SurfaceYAt(p.x, p.z) - 0.02f;   // the waves, not the flat plane
            if (p.y >= surf) { p.y = surf; return true; }
            return false;
        }

        void Cast(Vector3 tip)
        {
            var shot = SolveCast(tip);
            m_BobberVel = shot.velocity;
            m_Bobber.position = FlexTip;
            sfx?.Play(SfxBank.Cast, tip);
            Haptics.Play(hand, Hx.Cast, Mathf.Lerp(0.55f, 1f, shot.power));
            Debug.Log($"[UDF] Cast peak={shot.peakSpeed:F2}m/s snap={shot.snap:F0}m/s2 late={shot.late * 1000f:F0}ms " +
                      $"rebound={shot.rebound:F2}m/s power={shot.power:F2} launch={shot.velocity.magnitude:F2}m/s " +
                      $"elev={Mathf.Asin(Mathf.Clamp(shot.velocity.normalized.y, -1f, 1f)) * Mathf.Rad2Deg:F0}deg");
            SetState(State.Flying);
        }

        // ---- aiming preview while charging: a fading arc and a ring where the bobber will land
        LineRenderer m_PreviewArc, m_PreviewRing;
        readonly Vector3[] m_PreviewArr = new Vector3[96];
        readonly Vector3[] m_PreviewRingArr = new Vector3[33];

        void ShowCastPreview(bool show, Vector3 tip)
        {
            if (m_PreviewArc == null)
            {
                m_PreviewArc = CreateLine("CastPreview", 0.006f, Color.white, 2);
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.95f, 0.7f), 0f), new GradientColorKey(new Color(0.7f, 0.95f, 1f), 1f) },
                          new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.25f), new GradientAlphaKey(0.35f, 1f) });
                m_PreviewArc.colorGradient = g;
                m_PreviewRing = CreateLine("CastTarget", 0.008f, new Color(1f, 0.92f, 0.55f, 0.75f), 33);
            }
            if (m_PreviewArc.enabled != show) m_PreviewArc.enabled = show;
            if (!show)
            {
                if (m_PreviewRing.enabled) m_PreviewRing.enabled = false;
                return;
            }

            // exactly where letting go right now would send it (same swing analysis as the real cast)
            Vector3 vel = SolveCast(tip).velocity;
            Vector3 p = FlexTip;
            int count = 0;
            m_PreviewArr[count++] = p;
            const float dt = 1f / 60f;
            bool landed = false;
            for (int i = 1; i < 240 && !landed; i++)
            {
                landed = StepBobber(ref p, ref vel, i * dt, dt);
                if ((i % 3 == 0 || landed) && count < m_PreviewArr.Length) m_PreviewArr[count++] = p;
            }
            m_PreviewArc.positionCount = count;
            m_PreviewArc.SetPositions(m_PreviewArr);

            if (m_PreviewRing.enabled != landed) m_PreviewRing.enabled = landed;
            if (landed)
            {
                float r = 0.13f + 0.015f * Mathf.Sin(Time.unscaledTime * 5f);
                float y = water.SurfaceYAt(p.x, p.z) - 0.025f;
                for (int i = 0; i < 33; i++)
                {
                    float a = i / 32f * Mathf.PI * 2f;
                    m_PreviewRingArr[i] = new Vector3(p.x + Mathf.Cos(a) * r, y, p.z + Mathf.Sin(a) * r);
                }
                m_PreviewRing.SetPositions(m_PreviewRingArr);
            }
        }

        void FlyBobber()
        {
            Vector3 p = m_Bobber.position;
            Vector3 impactVel = m_BobberVel;
            bool splashed = StepBobber(ref p, ref m_BobberVel, m_StateTime, Time.deltaTime);
            m_Bobber.position = p;
            // in the air the bobber turns into its flight path, the bait trailing behind it
            Vector3 vdir = m_BobberVel.sqrMagnitude > 0.25f ? m_BobberVel.normalized : Vector3.up;
            m_Bobber.rotation = Quaternion.Slerp(m_Bobber.rotation, Quaternion.FromToRotation(Vector3.up, vdir), 1f - Mathf.Exp(-Time.deltaTime * 10f));
            m_Lure.position = p - vdir * 0.06f;
            if (splashed)
            {
                // how hard it hits decides the splash, the sound, the thump in the hand and how deep it plunges
                float impact = impactVel.magnitude;
                float k = Mathf.InverseLerp(1.5f, 7f, impact);
                SplashFx.Play(p, Mathf.Lerp(0.2f, 0.75f, k));
                sfx?.Play(SfxBank.Splash, p, Mathf.Lerp(0.45f, 1f, k));
                Haptics.Play(hand, Hx.Splashdown, Mathf.Lerp(0.5f, 1f, k));
                CeilingWater.AddRipple(p);
                school.Startle(p, Mathf.Lerp(0.35f, 0.9f, k));   // a hard landing scatters nearby fish
                m_FloatBase = p;
                m_SettleY = 0f;
                m_SettleVel = Mathf.Max(0f, impactVel.y) * 0.12f + impact * 0.05f;   // + = deeper into the (inverted) water
                m_SettleTilt = Mathf.Lerp(12f, 40f, k);
                m_SettleTime = 0f;
                Vector3 hv = new Vector3(impactVel.x, 0f, impactVel.z);
                m_SettleAxis = hv.sqrMagnitude > 1e-4f ? Vector3.Cross(Vector3.up, hv.normalized) : Vector3.right;
                SetState(State.Waiting);
            }
            if (m_StateTime > 4f) StartRetrieve();
        }

        void FloatBobber(float pulledIn)
        {
            Vector3 p = m_Bobber.position;
            float bob = Mathf.Sin(Time.time * 2.2f) * 0.006f;
            float twitch = Mathf.Max(0, m_Twitch) * 0.04f;
            m_Twitch -= Time.deltaTime * 4f;
            // rides the swell (same waves as the shader) plus a small bob of its own
            p.y = water.SurfaceYAt(p.x, p.z) - 0.02f + bob * 0.5f + twitch + pulledIn;
            if ((m_FloatBase - m_Bobber.position).sqrMagnitude > 0.09f) m_FloatBase = m_Bobber.position;
            m_FloatBase = Vector3.Lerp(m_FloatBase, p, Time.deltaTime * 12f);
            // after splashdown: plunges in, pops back out past the waterline and rocks until it settles
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            const float w = 11f, z = 0.28f;
            m_SettleVel += (-w * w * m_SettleY - 2f * z * w * m_SettleVel) * dt;
            m_SettleY += m_SettleVel * dt;
            m_SettleTime += dt;
            m_Bobber.position = m_FloatBase + Vector3.up * m_SettleY;
            float rock = m_SettleTilt * Mathf.Exp(-m_SettleTime * 2.5f) * Mathf.Sin(m_SettleTime * 13f);
            m_Bobber.rotation = Quaternion.AngleAxis(rock, m_SettleAxis) * Quaternion.Euler(180, 0, 0); // hangs upside down under the surface
            m_Lure.position = m_Bobber.position + Vector3.up * (0.28f + Mathf.Sin(Time.time * 1.7f) * 0.02f);
        }
        float m_Twitch;
        Vector3 m_FloatBase, m_SettleAxis = Vector3.right;
        float m_SettleY, m_SettleVel, m_SettleTilt, m_SettleTime;
        float m_WaitTurns;
        float m_DragBuzz;

        void OnNibble(FishAgent f)
        {
            if (CurrentState != State.Waiting) return;
            m_Twitch = 1f;
            CeilingWater.AddRipple(m_Bobber.position);
            Haptics.Play(hand, Hx.Nibble);
            sfx?.Play(SfxBank.Nibble, m_Bobber.position);
        }

        /// <summary>A cautious fish fakes a bite: the bobber dips but there is only ONE thump and no tugging.</summary>
        void OnFakeBite(FishAgent f)
        {
            if (CurrentState != State.Waiting) return;
            m_FakeDip = 0.35f;
            CeilingWater.AddRipple(m_Bobber.position);
            Haptics.Play(hand, Hx.FakeBite);
            sfx?.Play(SfxBank.Bite, m_Bobber.position, 0.6f);
        }

        void OnBite(FishAgent f)
        {
            if (CurrentState != State.Waiting) return;
            m_BiteWindow = m_BiteWindowTotal = FishFight.BiteWindow(f.Species);
            m_FakeDip = 0f;
            CeilingWater.AddRipple(m_Bobber.position);
            Haptics.Play(hand, Hx.Bite);
            sfx?.Play(SfxBank.Bite, m_Bobber.position);
            SetState(State.Bite);
        }

        FishFight m_Fight;
        Vector3 m_MoveTipStart;
        float m_CueTimer;
        /// <summary>The running fight (phases, current move, stamina, hook hold); null when not fighting.</summary>
        public FishFight CurrentFight => m_Fight;

        void StartFight(FishFight.HookSet quality = FishFight.HookSet.Good)
        {
            HookedFish = school.Engaged;
            if (HookedFish == null) { SetState(State.Waiting); return; }
            HookedFish.Hook();
            LineLength = Vector3.Distance(m_TipWorld, HookedFish.transform.position);
            Tension = 0.4f;
            m_OverTension = 0;
            m_FishWander = HookedFish.transform.position;
            m_Fight = new FishFight(HookedFish.Species);
            m_JumpCount = 0;
            m_Fight.MoveStarted += OnMoveStarted;
            m_Fight.MoveEnded += OnMoveEnded;
            m_Fight.JumpPenalty += () =>
            {
                Tension += 0.55f;
                ReportFeedback(FishingFeedback.Timing, Loc.T("Hook loose! Push the rod toward the fish as it jumps", "鱼钩松了，鱼跳时要把竿尖送向它"));
                Haptics.Play(hand, Hx.NoBow);
            };
            m_Fight.ApplyHookSet(quality);
            m_PointingAtFish = false;
            m_SnapHintActive = false;
            OnMoveStarted(m_Fight.Move);
            Haptics.Play(hand, Hx.HookSet, quality == FishFight.HookSet.Perfect ? 1.2f : quality == FishFight.HookSet.Late ? 0.6f : 1f);
            Haptics.Play(ReelHand, Hx.HookSet, 0.5f);
            string name = HookedFish.Species.displayName;
            if (quality == FishFight.HookSet.Perfect)
                ReportFeedback(FishingFeedback.Perfect, name, Loc.T($"Perfect hook set! {name}!", $"完美扎钩！{name}！"));
            else if (quality == FishFight.HookSet.Late)
                ReportFeedback(FishingFeedback.Hooked, Loc.T($"{name} · Keep the line tight!", $"{name} · 保持鱼线绷紧！"),
                    Loc.T($"Barely hooked: {name}. Keep the line tight!", $"勉强钩住了{name}，保持鱼线绷紧！"));
            else
                ReportFeedback(FishingFeedback.Hooked, name, Loc.T($"Hooked: {name}!", $"钩住了{name}！"));
            SetState(State.Fighting);
        }

        /// <summary>The hand on the reel crank (the other hand feels the fish through the rod).</summary>
        Hand ReelHand => m_Crank != null ? m_Crank.hand : (hand == Hand.Left ? Hand.Right : Hand.Left);

        Vector3 HeadRight()
        {
            var cam = MainCam;
            Vector3 r = cam != null ? cam.transform.right : transform.right;
            r.y = 0;
            return r.sqrMagnitude > 1e-4f ? r.normalized : Vector3.right;
        }

        void OnMoveStarted(FishMove m)
        {
            m_MoveTipStart = m_TipWorld;
            m_CueTimer = 0;
            var fish = HookedFish;
            if (fish == null) return;
            Vector3 fp = fish.transform.position;
            Vector3 away = fp - m_TipWorld; away.y = 0; away = away.sqrMagnitude > 1e-4f ? away.normalized : transform.forward;
            switch (m)
            {
                case FishMove.Rush:
                    SetWander(fp + away * 1.4f);
                    sfx?.Play(SfxBank.Reel, fp, 0.3f);
                    Haptics.Play(hand, Hx.Rush);
                    break;
                case FishMove.SideRun:
                    SetWander(fp + HeadRight() * (m_Fight.SideDir * 1.6f));
                    Haptics.Play(hand, Hx.SideRun);
                    break;
                case FishMove.HeadShake:
                    sfx?.Play(SfxBank.Nibble, fp, 0.8f);
                    break;
                case FishMove.Jump:
                    SetWander(fp);   // holds position while winding up
                    break;
            }
        }

        void OnMoveEnded(FishMove m, bool good)
        {
            if (!good || HookedFish == null) return;
            if (m != FishMove.Steady) MarkCountered(m);
            switch (m)
            {
                case FishMove.SideRun: ReportFeedback(FishingFeedback.Perfect, "", Loc.T("Nice side pressure!", "侧压漂亮！")); break;
                case FishMove.HeadShake: ReportFeedback(FishingFeedback.Perfect, "", Loc.T("Held through the head shake!", "顶住了甩头！")); break;
                case FishMove.Jump: ReportFeedback(FishingFeedback.Perfect, "", Loc.T("Perfect bow!", "完美送竿！")); break;
            }
        }

        void SetWander(Vector3 p)
        {
            var c = water.Room.ClampInside(new Vector2(p.x, p.z), 0.3f);
            m_FishWander = new Vector3(c.x, 0, c.y);
            m_WanderTimer = 3f;
        }

        /// <summary>
        /// Line physics around the <see cref="FishFight"/> brain (tension 1.0 = breaking strain):
        ///   * the fish pulls with the current move's force (+ head-shake pulses)
        ///   * cranking retrieves line and adds tension; pumping (rod pulled away) drags it closer
        ///   * above the DRAG setting the spool slips and line pays out; drag too tight -> snap
        ///   * running out of line snaps it; a loose hook (HookHold 0) lets the fish go
        ///   * the fish cannot be landed until it is tired (it fights at the surface instead)
        /// </summary>
        void Fight(Vector3 tip, float trigger, RodDef rod)
        {
            var fish = HookedFish;
            if (fish == null)
            {
                // the fish was destroyed under us (e.g. the room was rebuilt): end the fight cleanly
                if (m_JumpSplashed) FinishJump();
                EndFight(true);
                return;
            }
            var sp = fish.Species;
            var f = m_Fight;
            float dt = Time.deltaTime;
            var other = XRInput.Get(m_Crank != null ? m_Crank.hand : Hand.Left);

            // drag knob on the free hand's thumbstick
            if (Mathf.Abs(other.stick.y) > 0.3f)
            {
                float before = Drag;
                Drag = Mathf.Clamp01(Drag + other.stick.y * dt * 0.45f);
                if (Mathf.FloorToInt(before * 10) != Mathf.FloorToInt(Drag * 10)) { Haptics.Play(ReelHand, Hx.Detent, Mathf.Lerp(0.7f, 1.3f, Drag)); sfx?.Play(SfxBank.Reel, tip, 0.1f); }
            }

            // ---- player actions
            bool cranking = m_Crank != null && m_Crank.Grabbed;
            float turnsPerSec = cranking ? Mathf.Min(m_Crank.TurnsPerSecond, 3.5f) : 0f;
            if (!other.tracked && m_Crank != null && ReelCrank.SimulatedTurnsPerSecond <= 0) { turnsPerSec = trigger * 2f; cranking = trigger > 0.1f; }
            m_Crank?.ConsumeTurns();
            float effort = Mathf.Clamp01(turnsPerSec / 2.2f);
            float reelIn = turnsPerSec * linePerTurn * (rod.reelSpeed / 0.35f);
            float pumping = Mathf.Clamp01(-VerticalTipSpeed() / 2f);
            Vector3 toFish = fish.transform.position - tip;
            float towardFish = toFish.sqrMagnitude > 1e-4f ? Vector3.Dot(TipVelocity(), toFish.normalized) : 0f;
            float sideOffset = Vector3.Dot(tip - m_MoveTipStart, HeadRight());

            // ---- fish brain
            f.Update(new FishFight.Input { dt = dt, effort = effort, tension = Tension, pumping = pumping, sideOffset = sideOffset, towardFish = towardFish, cranking = cranking });
            if (HookedFish == null || m_Fight == null) return;   // a callback ended the fight
            fish.Stamina = f.Stamina * sp.stamina;   // keep the agent in sync
            bool tired = f.Phase == FightPhase.Tired;
            float pull = sp.strength * f.PullFactor;
            float shake = f.ShakePulse * 0.35f * sp.strength;

            // ---- rod angle: the bend of the rod cushions the fish's lunges. Aiming the tip straight
            // down the line (here: up at the fish in the ceiling sea, the instinctive mistake) removes
            // that cushion. Hysteresis 25°/30° so it doesn't flicker at the boundary.
            {
                float ang = Vector3.Angle(tip - transform.position, fish.transform.position - tip);
                m_PointingAtFish = !tired && f.JumpAir < 0f && (m_PointingAtFish ? ang < 30f : ang < 25f);
            }

            // ---- tension
            // reeling itself keeps the line taut (even against a small, weak fish)
            float target = (pull * (0.3f + 0.75f * effort) + pumping * 0.45f * pull + shake) / rod.lineStrength + effort * 0.25f;
            if (f.Move == FishMove.Rush && effort > 0.35f) target += 0.35f * effort;     // cranking into a run
            if (LineLength >= maxLineLength - 0.01f) target += 0.8f;                       // spooled
            Tension = Mathf.MoveTowards(Tension, target, dt * 2.5f);

            float limit = DragLimit;
            DragSlipping = Tension > limit && LineLength < maxLineLength - 0.01f;
            float payout = 0;
            if (DragSlipping)
            {
                payout = (Tension - limit) * 2.2f + pull * 0.2f;
                Tension = Mathf.Lerp(Tension, limit, 1f - Mathf.Exp(-dt * 6f));
                reelIn *= 0.05f;
                m_DragBuzz -= dt * (8f + payout * 30f);
                if (m_DragBuzz <= 0) { m_DragBuzz = 1f; sfx?.Play(SfxBank.Reel, tip, 0.18f); Haptics.Play(ReelHand, Hx.DragZip, Mathf.Lerp(0.7f, 1.2f, Mathf.Clamp01(payout))); }
            }
            // no rod cushion: the fish's pull hits the line directly, faster than the drag can slip
            // (strong fish can snap it on a run; weak fish only make it uncomfortable)
            if (m_PointingAtFish) Tension = Mathf.Max(Tension, (pull * 1.1f + shake) / rod.lineStrength);
            if (f.Move == FishMove.Rest) reelIn *= 1.25f;    // the fish isn't resisting: line comes easily

            // ---- line length; an untired fish refuses to be pulled out (it thrashes at the surface)
            float vertNeeded = water.SurfaceY + 0.05f - tip.y;
            LineLength += (pull * 0.35f * (1f - effort * 0.7f) + payout - reelIn * (1f - pull * 0.4f) - pumping * 0.3f) * dt;
            float minLine = tired ? 0.05f : vertNeeded + 0.25f + 0.6f * Mathf.Clamp01(f.Stamina);
            LineLength = Mathf.Clamp(LineLength, Mathf.Min(minLine, maxLineLength), maxLineLength);
            if (tired && LineLength <= vertNeeded + 0.02f) { LandFish(); return; }

            if (Tension > 1f) m_OverTension += dt; else m_OverTension = Mathf.Max(0, m_OverTension - dt * 0.5f);

            // ---- feedback per move (rod hand = the fish, reel hand = the mechanism)
            // Tension is read from the PULSE RATE (easy to feel), not only from strength.
            // Rest is deliberately silent: the silence itself says "crank now".
            m_CueTimer -= dt;
            if (m_Crank != null) m_Crank.load = Tension;
            if (f.JumpAir >= 0f) { }                                                  // airborne: line goes light
            else if (f.JumpTelegraph)
            {
                // a heartbeat that speeds up, then a held breath just before the leap
                float k = f.MoveTime / FishFight.JumpWindup;
                if (k < 0.85f && m_CueTimer <= 0) { Haptics.Play(hand, Hx.JumpBeat, Mathf.Lerp(0.4f, 1f, k)); m_CueTimer = Mathf.Lerp(0.3f, 0.1f, k); }
            }
            else if (f.Move == FishMove.HeadShake) Haptics.SetBed(hand, 0.85f, 90f, 8f, 0.45f);
            else if (tired) Haptics.SetBed(hand, 0.15f + 0.25f * Tension, 70f, 3f, 0.5f);
            else if (f.Move == FishMove.Rest) { }
            else if (Tension > 0.85f) Haptics.SetBed(hand, 0.9f, 260f, 22f, 0.5f);       // about to snap: harsh and frantic
            else
            {
                float t = Mathf.Clamp01(Tension);
                float rushBoost = f.Move == FishMove.Rush ? 0.15f : 0f;
                Haptics.SetBed(hand, Mathf.Lerp(0.12f, 0.6f, t) + rushBoost, Mathf.Lerp(60f, 110f, t), Mathf.Lerp(3f, 14f, t), 0.5f);
            }
            if (m_PointingAtFish) Haptics.SetBed(hand, 0.95f, 380f, 30f, 0.5f);       // stiff rod: a harsh, wrong-feeling buzz
            m_Reel.Rotate(Vector3.forward, turnsPerSec * 360f * dt, Space.Self);
            Hint = FightHint(f, cranking, other.tracked, tired);

            // ---- fish position: on the line, steered by the current move
            m_WanderTimer -= dt;
            if (m_WanderTimer <= 0)
            {
                var p = water.Room.RandomPointInside(0.3f);
                m_FishWander = new Vector3(p.x, 0, p.y);
                m_WanderTimer = Random.Range(0.8f, 2f);
            }
            Vector3 tipXZ = new Vector3(tip.x, 0, tip.z);
            Vector3 wish = Vector3.ClampMagnitude(m_FishWander - tipXZ, Mathf.Sqrt(Mathf.Max(0, LineLength * LineLength - vertNeeded * vertNeeded)));
            float steer = tired ? 0.5f : (f.Move == FishMove.SideRun || f.Move == FishMove.Rush) ? 2.2f : 1.5f;
            Vector3 fishXZ = Vector3.Lerp(new Vector3(fish.transform.position.x, 0, fish.transform.position.z), tipXZ + wish, dt * steer);
            float horiz = Vector3.Distance(fishXZ, tipXZ);
            float y = tip.y + Mathf.Sqrt(Mathf.Max(vertNeeded * vertNeeded, LineLength * LineLength - horiz * horiz));
            y = Mathf.Clamp(y, water.SurfaceY + 0.05f, water.SeabedY - 0.1f);
            var clamped = water.Room.ClampInside(new Vector2(fishXZ.x, fishXZ.z), 0.15f);
            Vector3 fishPos = new Vector3(clamped.x, y, clamped.y);

            float air = f.JumpAir;
            if (f.JumpTelegraph) fishPos.y = Mathf.Lerp(fishPos.y, water.SurfaceY + 0.12f, f.MoveTime / FishFight.JumpWindup);
            if (air >= 0)
            {
                if (!m_JumpSplashed) BeginJump(fish, fishPos, tip);
                fishPos = UpdateJump(fish, f, air, tip);
            }
            else
            {
                if (m_JumpSplashed) FinishJump();
                m_JumpSplashed = m_JumpReentered = false;
                Vector3 swimDir = fishPos - fish.transform.position;
                float thrash = tired ? 0.2f : f.Move == FishMove.HeadShake ? 1.2f : pull;
                fish.DriveHooked(fishPos, swimDir.sqrMagnitude > 1e-5f ? swimDir : (fishPos - tip), thrash);
            }
            UpdateLineSag(dt, air >= 0f ? JumpSlackTarget(tip, fishPos) : 0f);
            if (Random.value < dt * 2f) CeilingWater.AddRipple(new Vector3(fishPos.x, water.SurfaceY, fishPos.z));
            bool nearSurface = fishPos.y < water.SurfaceY + 0.12f + sp.length * 0.3f;
            if (air < 0 && nearSurface && Random.value < dt * (f.Move == FishMove.HeadShake ? 9f : tired ? 1f : 3f))
                SplashFx.Play(new Vector3(fishPos.x, water.SurfaceY, fishPos.z), Mathf.Lerp(0.25f, 0.7f, sp.strength));

            m_Bobber.position = Vector3.Lerp(m_Bobber.position, fishPos + (tip - fishPos).normalized * 0.3f, dt * 10f);
            m_Lure.position = fishPos;

            // ---- outcomes
            if (m_OverTension > FishFight.SnapGrace(sp) * (m_PointingAtFish ? 0.5f : 1f))
            {
                // say what caused it, so the player knows what to change
                ReportFeedback(FishingFeedback.LineSnapped, m_PointingAtFish ? Loc.T("Snap! Don't point the rod tip at the fish", "线断了！别把竿尖直接对着鱼")
                              : f.Move == FishMove.Rush && cranking ? Loc.T("Snap! Don't crank while it's running", "线断了！鱼冲刺时别摇轮")
                              : Loc.T("Snap! The line was too tight. Loosen the drag", "线断了！鱼线太紧，把卸力调松一点"));
                sfx?.Play(SfxBank.Snap, tip);
                Haptics.Play(hand, Hx.Snap);                // a crack, then a full second of nothing
                Haptics.Play(ReelHand, Hx.Snap, 0.7f);
                EndFight(true);
            }
            else if (f.HookHold <= 0f)
            {
                ReportFeedback(FishingFeedback.Escaped, f.Move == FishMove.Jump ? Loc.T("It threw the hook! Bow toward the fish when it jumps", "它甩掉了鱼钩！鱼跳起来时，要把竿尖送向它")
                              : Loc.T("The line went slack and the hook slipped out. Keep it tight!", "鱼线松了，鱼钩滑脱了。要保持绷紧！"));
                sfx?.Play(SfxBank.Splash, fishPos);
                Haptics.Play(hand, Hx.HookLost);
                EndFight(true);
            }
        }
        bool m_JumpSplashed, m_JumpReentered;

        // ------------------------------------------------------------------ the hero leap
        // The fish bursts out of the ceiling sea and arcs toward the player, hanging at the top of
        // its leap ~1.1-1.6 m in front of their eyes, turned to show its face; time slows right
        // there (that's the bow window). Bowing snaps time back and the fish slaps back into the sea.
        // The first jump of a fight and every jump of a rare+ fish get the full treatment; other
        // jumps a lighter one so it doesn't wear out.

        JumpFx m_JumpFx;
        FishAgent m_JumpFish;
        Vector3 m_JumpS, m_JumpC, m_JumpS2, m_JumpBaseScale;
        bool m_JumpHero, m_JumpSlowStarted, m_BowFired, m_LensSplashed;
        int m_JumpCount;

        // ---- slack line during a leap: the fish flies toward the player, so the line it was
        // pulling taut suddenly has nothing on it and drops (in the air, real gravity). The sag
        // grows at free-fall speed up to what the extra line allows; the slow motion starts when
        // the line visibly hangs. Back in the sea it snaps taut again.
        const float SlowSag = 0.16f;          // m of sag that starts the slow motion
        float m_JumpLineLen, m_LineSag, m_LineSagVel;
        Vector3[] m_LinePts = new Vector3[28];

        /// <summary>How deep the line can hang: arc length L+e over chord L → sag ≈ sqrt(3·L·e/8).</summary>
        float JumpSlackTarget(Vector3 tip, Vector3 fishPos)
        {
            float chord = Vector3.Distance(tip, fishPos);
            float extra = Mathf.Max(0f, m_JumpLineLen - chord);
            return Mathf.Min(0.6f, Mathf.Sqrt(0.375f * Mathf.Max(chord, 0.3f) * extra));
        }

        void UpdateLineSag(float dt, float target)
        {
            if (target > m_LineSag)
            {
                m_LineSagVel += 9.81f * 0.7f * dt;            // falls (a bit of air drag on the thin line)
                m_LineSag = Mathf.Min(target, m_LineSag + m_LineSagVel * dt);
            }
            else
            {
                if (m_LineSag > 0.12f && target <= 0f)
                {
                    Haptics.Play(hand, Hx.Detent, 1.2f);       // the line comes tight again: a tick in the hand
                    m_LineSag = 0.12f;                         // snaps most of the way at once
                }
                m_LineSagVel = 0f;
                m_LineSag = Mathf.MoveTowards(m_LineSag, target, dt * 3.5f);
            }
        }

        static Vector3 Bezier(Vector3 a, Vector3 c, Vector3 b, float t) => (1 - t) * (1 - t) * a + 2 * t * (1 - t) * c + t * t * b;
        static Vector3 BezierTangent(Vector3 a, Vector3 c, Vector3 b, float t) => 2 * (1 - t) * (c - a) + 2 * t * (b - c);

        void BeginJump(FishAgent fish, Vector3 fishPos, Vector3 tip)
        {
            m_JumpSplashed = true;
            m_JumpReentered = false;
            m_JumpSlowStarted = m_BowFired = m_LensSplashed = false;
            m_JumpFish = fish;
            m_JumpBaseScale = fish.transform.localScale;
            var sp = fish.Species;
            m_JumpHero = m_JumpCount == 0 || sp.rarity >= Rarity.Rare;
            m_JumpCount++;
            m_JumpLineLen = Vector3.Distance(tip, fishPos) + 0.05f;
            m_LineSagVel = 0f;

            Vector3 S = new Vector3(fishPos.x, water.SurfaceY, fishPos.z);
            var cam = MainCam;
            Vector3 H = cam != null ? cam.transform.position : transform.position + Vector3.up * 0.4f;
            Vector3 fwd = cam != null ? cam.transform.forward : transform.forward;

            // apex: on the way from the hole toward the eyes, close in front of the face (bigger fish
            // stay a little farther so they still fit in view), just above eye level
            Vector3 toS = S - H;
            Vector3 dir = toS.sqrMagnitude > 1e-4f ? toS.normalized : fwd;
            float near = 0.32f + sp.length * 0.4f;                 // ~0.4 m for a small fish: right in your face
            Vector3 A = H + dir * Mathf.Clamp(toS.magnitude * 0.25f, near, near + 0.12f);
            float top = S.y - 0.2f - sp.length * 0.4f;
            A.y = Mathf.Min(Mathf.Max(A.y, H.y - 0.02f), top);          // at eye level
            var c = water.Room.ClampInside(new Vector2(A.x, A.z), 0.3f);
            A.x = c.x; A.z = c.y;
            if ((A - H).magnitude < near) { A = H + (A - H).normalized * near; A.y = Mathf.Min(A.y, top); }   // never in the face

            Vector3 toTip = tip - S; toTip.y = 0; toTip = toTip.sqrMagnitude > 1e-4f ? toTip.normalized : Vector3.forward;
            m_JumpS = S;
            m_JumpS2 = S + toTip * 0.2f;
            m_JumpC = 2f * A - 0.5f * (m_JumpS + m_JumpS2);   // the curve passes through A at t = 0.5

            SplashFx.Play(S, m_JumpHero ? 2.4f : 1.6f);
            sfx?.Play(SfxBank.Splash, S, 1f, true);
            Haptics.Play(hand, Hx.JumpSplash);
            if (m_JumpFx == null) m_JumpFx = new GameObject("JumpFx").AddComponent<JumpFx>();
            m_JumpFx.Begin(fish, S, m_JumpHero, BezierTangent(m_JumpS, m_JumpC, m_JumpS2, 0f).normalized * 3f);
        }

        Vector3 UpdateJump(FishAgent fish, FishFight f, float air, Vector3 tip)
        {
            var sp = fish.Species;
            Vector3 P = Bezier(m_JumpS, m_JumpC, m_JumpS2, air);
            Vector3 vel = BezierTangent(m_JumpS, m_JumpC, m_JumpS2, air);
            var cam = MainCam;
            Vector3 H = cam != null ? cam.transform.position : P + Vector3.down;

            // time slows once the line has gone slack and hangs (fallback: just before the top)
            if (!m_JumpSlowStarted && ((air >= 0.12f && m_LineSag >= SlowSag) || air >= 0.42f))
            {
                m_JumpSlowStarted = true;
                m_JumpFx.LineShed(m_LinePts, m_Line.positionCount);
                if (m_JumpHero)
                {
                    SlowMo.Play(0.2f, 0.15f, 0.8f, 0.25f);
                    sfx?.Play(SfxBank.SlowIn, H + Vector3.down * 0.1f, 0.9f, true);
                    sfx?.Play(SfxBank.Shimmer, P, 0.5f, true);
                    Haptics.Play(hand, Hx.ApexThump);
                    m_JumpFx.Apex(P, sp.length * 0.9f + 0.1f);
                }
                else
                {
                    SlowMo.Play(0.5f, 0.06f, 0.2f, 0.12f);
                    m_JumpFx.Apex(P, sp.length * 0.7f + 0.05f);
                }
            }
            // so close the spray reaches you: drops land on the visor
            if (!m_LensSplashed && air > 0.2f && air < 0.8f && (P - H).magnitude < 1.1f)
            {
                m_LensSplashed = true;
                LensDrops.Splash(m_JumpHero ? Random.Range(6, 9) : Random.Range(3, 5), P);
                sfx?.Play(SfxBank.Splash, H + (P - H).normalized * 0.15f, 0.25f, true);
            }
            // the bow snaps time back
            if (m_JumpSlowStarted && !m_BowFired && f.Bowed)
            {
                m_BowFired = true;
                SlowMo.Release(0.1f);
                sfx?.Play(SfxBank.BowHit, P, 1f, true);
                Haptics.Play(hand, Hx.BowHit);
                Haptics.Play(ReelHand, Hx.BowHit, 0.6f);
                m_JumpFx.Bow(P, sp.length * 0.6f + 0.05f);
                if ((P - H).magnitude < 1.1f) LensDrops.Splash(Random.Range(2, 4), P);
            }

            // pose: travelling along the arc, turning to show its face (3/4 view, upright) at the top
            float face = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Clamp01(Mathf.Abs(air - 0.5f) * 3.2f));
            Vector3 toHead = H - P;
            Vector3 v = vel.sqrMagnitude > 1e-6f ? vel.normalized : Vector3.down;
            Vector3 side = Vector3.Cross(v, toHead);
            Quaternion travel = Quaternion.LookRotation(v, side.sqrMagnitude > 1e-6f ? side : Vector3.up);
            Vector3 faceDir = Quaternion.AngleAxis(35f, Vector3.up) * toHead.normalized;
            Quaternion facing = Quaternion.LookRotation(faceDir, Vector3.up);
            float wiggle = Mathf.Sin(Time.time * 14f) * Mathf.Lerp(25f, 8f, face);
            fish.transform.rotation = Quaternion.Slerp(travel, facing, face) * Quaternion.Euler(0, wiggle, 0);
            fish.transform.localScale = m_JumpBaseScale * (1f + (m_JumpHero ? 0.2f : 0.08f) * face);
            fish.transform.position = P;
            m_JumpFx.Tick(P - fish.transform.forward * sp.length * 0.45f, P, vel / FishFight.JumpAirTime, sp.length);

            if (air > 0.96f && !m_JumpReentered)
            {
                m_JumpReentered = true;
                SplashFx.Play(m_JumpS2, m_BowFired ? 2f : 1.4f);
                m_JumpFx.Reentry(m_JumpS2, m_JumpHero || m_BowFired);
                sfx?.Play(SfxBank.Splash, m_JumpS2, 1f, true);
                FinishJump();
            }
            return P;
        }

        /// <summary>Back in the sea (or the fight ended mid-air): undo the pose and the effects.</summary>
        void FinishJump()
        {
            if (m_JumpFish != null) m_JumpFish.transform.localScale = m_JumpBaseScale;
            m_JumpFish = null;
            m_JumpFx?.End();
            SlowMo.Release(0.1f);
        }

        // A move counts as learned after it has been countered twice (persisted); until then its
        // hint is shown even on fish that otherwise give no coaching.
        const int LearnedAfter = 2;
        static readonly int[] s_LearnedCounts = { -1, -1, -1, -1, -1, -1 };
        int m_SnapHintPct = -1;
        bool m_SnapHintActive;
        Language m_SnapHintLang;
        string m_SnapHintText;
        static string LearnedKey(FishMove m) => "udf.learned." + m;
        static bool IsLearned(FishMove m)
        {
            int idx = (int)m;
            if ((uint)idx < (uint)s_LearnedCounts.Length)
            {
                if (s_LearnedCounts[idx] < 0)
                {
                    try { s_LearnedCounts[idx] = PlayerPrefs.GetInt(LearnedKey(m), 0); } catch { s_LearnedCounts[idx] = 0; }
                }
                return s_LearnedCounts[idx] >= LearnedAfter;
            }
            try { return PlayerPrefs.GetInt(LearnedKey(m), 0) >= LearnedAfter; } catch { return false; }
        }
        static void MarkCountered(FishMove m)
        {
            int idx = (int)m;
            int next = 1;
            try
            {
                int prev = (uint)idx < (uint)s_LearnedCounts.Length && s_LearnedCounts[idx] >= 0
                    ? s_LearnedCounts[idx]
                    : PlayerPrefs.GetInt(LearnedKey(m), 0);
                next = prev + 1;
                PlayerPrefs.SetInt(LearnedKey(m), next);
            }
            catch { }
            if ((uint)idx < (uint)s_LearnedCounts.Length) s_LearnedCounts[idx] = next;
        }

        string FightHint(FishFight f, bool cranking, bool otherTracked, bool tired)
        {
            HintAction = FishingAction.None;
            int dragPct = Mathf.RoundToInt(Drag * 100);
            bool coach = FishFight.ShowsHints(f.Species);
            m_SnapHintActive = coach && Tension > (m_SnapHintActive ? 0.88f : 0.95f);
            if (m_PointingAtFish && coach) return Loc.T("Don't point the rod tip at the fish! Hold the rod at an angle to the line", "别把竿尖对着鱼！让鱼竿和鱼线保持一个夹角");
            if (m_SnapHintActive)
            {
                if (m_SnapHintPct != dragPct || m_SnapHintLang != Loc.Current || m_SnapHintText == null)
                {
                    m_SnapHintPct = dragPct;
                    m_SnapHintLang = Loc.Current;
                    m_SnapHintText = Loc.T($"Line's about to snap! Reel slower, or push the left stick down to loosen the drag ({dragPct}%)", $"线快断了！摇慢一点，或者把左摇杆往下推调松卸力（{dragPct}%）");
                }
                return m_SnapHintText;
            }
            if (LineLength > maxLineLength * 0.85f) return Loc.T("Almost out of line! Push the left stick up to tighten the drag", "线快放完了！把左摇杆往上推，调紧卸力");
            if (tired) return Loc.T("Reel in and lift the fish out", "收线，把鱼拉出水面");
            if (m_Crank != null && !cranking && otherTracked && (f.Move == FishMove.Steady || f.Move == FishMove.Rest))
                return Loc.T("Grip the crank with your left hand and turn it", "左手按握持键抓摇把，转圈收线");
            // harder fish: no coaching, except for a move the player hasn't mastered yet
            if (!coach && (f.Move == FishMove.Steady || IsLearned(f.Move))) return "";
            switch (f.Move)
            {
                case FishMove.Rush:
                    if (!f.CounterOk) return Loc.T("Stop reeling! The line may snap", "停止摇轮！小心断线");
                    return Loc.T("Stop reeling; keep the rod up", "停止摇轮，把竿举高");
                case FishMove.Rest:
                    return Loc.T("Reel fast now!", "现在快速收线！");
                case FishMove.SideRun:
                    if (f.SideDir > 0)
                        return ActionHint(FishingAction.PullLeft, "Pull the rod to the left", "把鱼竿往左拉");
                    return ActionHint(FishingAction.PullLeft, "Pull the rod to the right", "把鱼竿往右拉");
                case FishMove.HeadShake:
                    return f.CounterOk ? Loc.T("Head shake! Keep the line tight!", "它在甩头！保持鱼线绷紧！") : Loc.T("Line slack! Reel to keep the hook in", "鱼线太松！收线，防止脱钩");
                case FishMove.Jump:
                    return f.JumpTelegraph ? Loc.T("It's about to jump! Get ready to bow", "它要跳了！准备送竿") : Loc.T("Push the rod tip toward the fish", "把竿尖朝鱼送出去");
            }
            if (f.HookHold < 0.4f) return Loc.T("The hook is loosening. Keep the line tight!", "鱼钩在松动，保持鱼线绷紧！");
            return Loc.T("Pull the rod down to drag it closer, reel as you raise it again", "压低鱼竿把鱼拉近，抬竿时顺势收线");
        }

        string ActionHint(FishingAction action, string english, string chinese)
        {
            HintAction = action;
            return Loc.T(english, chinese);
        }

        void ReportFeedback(FishingFeedback kind, string caption, string fallback = null)
        {
            Feedback?.Invoke(kind, caption, fallback ?? caption);
        }

        void EndFight(bool escaped)
        {
            if (m_JumpSplashed && m_JumpFish != null) FinishJump();
            m_JumpSplashed = false;
            m_Fight = null;
            HookedFish = null;
            school.ReleaseEngaged(escaped);
            Tension = 0;
            DragSlipping = false;
            StartRetrieve();
        }

        // ---- landing: the fish bursts out of the sea and dangles on the taut line in a shower
        // of spray (the "hero moment"), then drops free into the room and is registered.
        const float DangleTime = 1.4f;
        FishAgent m_Dangle;
        Vector3 m_DangleFrom;
        float m_DripTimer;

        void LandFish()
        {
            var fish = HookedFish;
            DragSlipping = false;
            m_Fight = null;
            if (fish == null) { SetState(State.Landed); return; }
            m_Dangle = fish;
            m_Hanging = false;
            m_DangleFrom = fish.transform.position;
            Vector3 splash = new Vector3(m_DangleFrom.x, water.SurfaceY, m_DangleFrom.z);
            SplashFx.Play(splash, 1.8f);
            sfx?.Play(SfxBank.Splash, splash);
            Haptics.Play(hand, Hx.LandBurst);
            Tension = 0.6f;
            SetState(State.Landed);

            // the catch moment: the fish bursts out of the sea in slow motion, streaming water
            var sp = fish.Species;
            bool rare = sp.rarity >= Rarity.Rare;
            SlowMo.Play(rare ? 0.2f : 0.28f, 0.08f, rare ? 1.1f : 0.8f, 0.4f);
            Vector3 eye = MainCam != null ? MainCam.transform.position : m_TipWorld;
            sfx?.Play(SfxBank.SlowIn, eye + Vector3.down * 0.1f, 0.9f, true);
            sfx?.Play(SfxBank.Shimmer, m_DangleFrom, 0.6f, true);
            Haptics.Play(ReelHand, Hx.ApexThump, 0.8f);
            if (m_JumpFx == null) m_JumpFx = new GameObject("JumpFx").AddComponent<JumpFx>();
            Vector3 burstDir = (m_TipWorld - splash); burstDir = burstDir.sqrMagnitude > 1e-4f ? burstDir.normalized * 3f : Vector3.down * 3f;
            m_JumpFx.Begin(fish, splash, true, burstDir);
            m_JumpFx.Apex(m_DangleFrom + Vector3.down * 0.08f, sp.length * 0.8f + 0.1f);
            // the fish bursts out of the water right above you: it rains onto the visor
            LensDrops.Splash(rare ? Random.Range(6, 9) : Random.Range(3, 6), m_DangleFrom);
            m_LandFxOn = true;
            m_LandPrev = fish.transform.position;
        }

        bool m_LandFxOn;
        Vector3 m_LandPrev;

        void EndLandFx()
        {
            if (!m_LandFxOn) return;
            m_LandFxOn = false;
            m_JumpFx?.End();
        }

        /// <summary>Debug (editor simulator key H): hook the nearest fish and start a fight.</summary>
        public void DebugHook()
        {
            if (water == null || water.Room == null || CurrentState == State.Fighting || CurrentState == State.Landed) return;
            FishAgent pick = null; float best = float.MaxValue;
            foreach (var f in FindObjectsByType<FishAgent>(FindObjectsSortMode.None))
            {
                if (f.CurrentState != FishAgent.State.Swimming) continue;
                float d = (f.transform.position - m_TipWorld).sqrMagnitude;
                if (d < best) { best = d; pick = f; }
            }
            if (pick == null) return;
            school.DebugEngage(pick);
            StartFight();
        }

        /// <summary>Debug (editor simulator key L): hook the nearest fish and land it right away.</summary>
        public void DebugLand()
        {
            if (water == null || water.Room == null || CurrentState == State.Landed) return;
            FishAgent pick = null; float best = float.MaxValue;
            foreach (var f in FindObjectsByType<FishAgent>(FindObjectsSortMode.None))
            {
                if (f.CurrentState != FishAgent.State.Swimming) continue;
                float d = (f.transform.position - m_TipWorld).sqrMagnitude;
                if (d < best) { best = d; pick = f; }
            }
            if (pick == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            var xz = water.Room.ClampInside(new Vector2(m_TipWorld.x + fwd.x * 0.5f, m_TipWorld.z + fwd.z * 0.5f), 0.3f);
            pick.transform.position = new Vector3(xz.x, water.SurfaceY + 0.12f, xz.y);
            school.DebugEngage(pick);
            pick.Hook();
            HookedFish = pick;
            LandFish();
        }

        void UpdateLanded(Vector3 tip)
        {
            if (m_Dangle == null) { ParkBobberAtTip(tip); if (m_StateTime > 1.2f) SetState(State.Idle); return; }
            float t = m_StateTime, dt = Time.deltaTime;
            var fish = m_Dangle;
            float L = fish.Species.length;
            if (t < DangleTime)
            {
                Hint = Loc.T("It's out!", "出水了！");
                // hook point: from the break-out spot, swung toward the angler on the taut line
                Vector3 surf = new Vector3(m_DangleFrom.x, water.SurfaceY - 0.03f, m_DangleFrom.z);
                float pullIn = Mathf.SmoothStep(0f, 0.3f, t / DangleTime);
                Vector3 hook = Vector3.Lerp(surf, tip, pullIn) + Vector3.down * (0.06f + Mathf.Sin(t * 5f) * 0.015f);
                Vector3 toTip = (tip - hook); toTip.y = 0;
                if (toTip.sqrMagnitude < 1e-4f) toTip = Vector3.forward;
                Vector3 swingAxis = Vector3.Cross(Vector3.up, toTip.normalized);
                float damp = 1f - 0.5f * t / DangleTime;
                Quaternion rot = Quaternion.AngleAxis(Mathf.Sin(t * 13f) * 28f * damp, swingAxis)
                               * Quaternion.LookRotation(Vector3.up, toTip.normalized)            // hangs by the mouth
                               * Quaternion.Euler(0, 0, Mathf.Sin(t * 21f) * 40f * damp);         // body thrash
                fish.transform.rotation = rot;
                fish.transform.position = hook - fish.transform.forward * L * 0.5f;
                m_Lure.position = hook;
                m_Bobber.position = Vector3.Lerp(m_Bobber.position, hook + (tip - hook).normalized * 0.3f, dt * 10f);
                Tension = Mathf.Lerp(0.6f, 0.3f, t / DangleTime);
                m_DripTimer -= dt;
                if (m_DripTimer <= 0) { SplashFx.Drip(fish.transform.position - fish.transform.forward * L * 0.35f); m_DripTimer = 0.09f; }
                if (Random.value < dt * 5f) Haptics.Play(hand, Hx.Flop, Random.Range(0.6f, 1f));
                if (MainCam != null && Random.value < dt * 1.5f && (fish.transform.position - MainCam.transform.position).sqrMagnitude < 0.64f)
                    LensDrops.Splash(1, fish.transform.position);   // a thrashing fish right in your face flicks water at you
                if (m_LandFxOn && m_JumpFx != null)
                {
                    Vector3 p = fish.transform.position;
                    Vector3 v = dt > 1e-5f ? (p - m_LandPrev) / dt : Vector3.zero;
                    m_LandPrev = p;
                    m_JumpFx.Tick(p - fish.transform.forward * L * 0.45f, p, Vector3.ClampMagnitude(v, 3f), L);
                    if (t > DangleTime * 0.7f) EndLandFx();
                }
                return;
            }
            EndLandFx();
            if (carrier == null)
            {
                // no carrier (fallback): register the catch, the fish drops free into the room
                var landed = school.LandEngaged();
                HookedFish = null;
                Tension = 0;
                m_Dangle = null;
                if (landed != null)
                {
                    SplashFx.Drip(landed.transform.position);
                    sfx?.Play(SfxBank.Catch, landed.transform.position);
                    Haptics.Play(hand, Hx.Catch);
                    collection.RegisterCatch(landed.Species, landed.Species.length * Random.Range(0.85f, 1.25f));
                    Landed?.Invoke(landed);
                }
                SetState(State.Landed);
                return;
            }
            UpdateHanging(m_BentTip, fish, dt);
        }

        // ---- after the burst: the fish is reeled up short under the rod tip and swings there on
        // the line (pendulum), until the free hand grabs it (see FishCarrier) and takes it off.
        const float HangLength = 0.3f;
        bool m_Hanging;
        Vector3 m_Mouth, m_MouthVel;
        float m_HangLen0, m_HangTime, m_Thrash;

        void UpdateHanging(Vector3 tip, FishAgent fish, float dt)
        {
            float L = fish.Species.length;
            if (!m_Hanging)
            {
                m_Hanging = true;
                school.TakeEngaged();          // it has left the sea for good
                m_Mouth = m_Lure.position;
                m_MouthVel = Vector3.zero;
                m_HangLen0 = Mathf.Max(Vector3.Distance(m_Mouth, tip), HangLength);
                m_HangTime = 0;
                m_Thrash = 0.4f;
            }
            if (carrier.Held == fish)
            {
                // the hand took it off the hook: wind the empty line back in
                m_Hanging = false;
                m_Dangle = null;
                HookedFish = null;
                Tension = 0;
                Hint = "";
                Haptics.Play(hand, Hx.Grab, 0.6f);         // the line goes slack as the fish comes off
                StartRetrieve();
                return;
            }

            m_HangTime += dt;
            float hang = Mathf.Lerp(m_HangLen0, HangLength, Mathf.SmoothStep(0f, 1f, m_HangTime / 0.9f));
            m_MouthVel += Vector3.down * 6.5f * dt;
            m_MouthVel *= Mathf.Exp(-1.3f * dt);
            m_Mouth += m_MouthVel * dt;
            Vector3 d = m_Mouth - tip;
            float len = d.magnitude;
            if (len > hang && len > 1e-4f)
            {
                Vector3 dir = d / len;
                m_Mouth = tip + dir * hang;
                float outward = Vector3.Dot(m_MouthVel, dir);
                if (outward > 0) m_MouthVel -= dir * outward;
            }
            // now and then it thrashes on the line
            m_Thrash -= dt;
            if (m_Thrash < -Random.Range(1.4f, 3f))
            {
                m_Thrash = 0.5f;
                m_MouthVel += Random.insideUnitSphere * 0.5f;
                Haptics.Play(hand, Hx.Thrash, 0.8f);
                SplashFx.Drip(fish.transform.position);
            }
            float thr = Mathf.Clamp01(m_Thrash * 2f);

            Vector3 up = tip - m_Mouth;
            up = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
            Vector3 face = Vector3.ProjectOnPlane(transform.forward, up);
            if (face.sqrMagnitude < 1e-4f) face = Vector3.ProjectOnPlane(Vector3.forward, up);
            float t = m_HangTime;
            fish.transform.rotation = Quaternion.LookRotation(up, -face.normalized)
                                    * Quaternion.Euler(0, Mathf.Sin(t * 21f) * 35f * thr + Mathf.Sin(t * 2.3f) * 6f, 0);
            fish.transform.position = m_Mouth - fish.transform.forward * L * 0.5f;
            m_Lure.position = m_Mouth;
            m_Bobber.position = Vector3.Lerp(m_Bobber.position, m_Mouth + up * Mathf.Min(0.12f, hang * 0.5f), dt * 10f);
            Tension = 0.22f + thr * 0.15f;
            if (m_HangTime < 2.5f)
            {
                m_DripTimer -= dt;
                if (m_DripTimer <= 0) { SplashFx.Drip(fish.transform.position - fish.transform.forward * L * 0.35f); m_DripTimer = 0.25f; }
            }

            if (m_HangTime > 0.4f) carrier.Offer(fish);
            Hint = carrier.Near == fish ? ActionHint(FishingAction.GrabFish, "Squeeze the grip to grab it!", "按握持键抓鱼！") : Loc.T("Swing the fish close and reach for it with your left hand", "把鱼荡近一点，用左手去抓");
        }

        void StartRetrieve()
        {
            m_RetrieveFrom = m_Bobber.position;
            SetState(State.Retrieving);
        }

        // -------------------- visuals --------------------

        void UpdateLine(Vector3 tip)
        {
            bool show = CurrentState != State.Idle && CurrentState != State.Charging && (CurrentState != State.Landed || m_Dangle != null);
            if (m_Line.enabled != show) m_Line.enabled = show;
            bool showLeader = show && CurrentState != State.Retrieving;
            if (m_Leader.enabled != showLeader) m_Leader.enabled = showLeader;
            if (!m_Bobber.gameObject.activeSelf) m_Bobber.gameObject.SetActive(true);
            SimulateRope(tip, m_Bobber.position, Time.deltaTime);
            if (!show) return;

            Vector3 end = m_Bobber.position;
            // slack line bows UPWARD (anti-gravity), straightens with tension
            float slack = CurrentState == State.Fighting ? (1f - Mathf.Clamp01(Tension)) * 0.25f : 0.2f;
            if (CurrentState == State.Flying || CurrentState == State.Retrieving) slack = 0.05f;
            if (CurrentState != State.Fighting) { m_LineSag = 0f; m_LineSagVel = 0f; }
            float sagK = Mathf.Clamp01(m_LineSag / 0.15f);
            slack *= 1f - sagK;                                   // a dropped line doesn't bow up to the sea
            Vector3 mid = (tip + end) * 0.5f + Vector3.up * slack * Vector3.Distance(tip, end);
            Vector3 chord = end - tip;
            Vector3 flutterDir = Vector3.Cross(chord, Vector3.up);
            flutterDir = flutterDir.sqrMagnitude > 1e-6f ? flutterDir.normalized : Vector3.right;
            int n = m_Line.positionCount;
            if (m_LinePts.Length != n) m_LinePts = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (n - 1f);
                Vector3 a = Vector3.Lerp(tip, mid, t), b = Vector3.Lerp(mid, end, t);
                Vector3 p = Vector3.Lerp(a, b, t);
                if (m_LineSag > 0.001f)
                {
                    float bell = 4f * t * (1f - t);
                    p += Vector3.down * bell * m_LineSag;
                    // a loose line wavers in the air
                    p += flutterDir * Mathf.Sin(t * Mathf.PI * 3f + Time.time * 7f) * bell * m_LineSag * 0.12f;
                }
                if (m_RopeBlend > 0.001f) p = Vector3.Lerp(p, m_Rope[i], m_RopeBlend);
                m_LinePts[i] = p;
            }
            m_Line.SetPositions(m_LinePts);
            m_Leader.SetPosition(0, m_Bobber.position);
            m_Leader.SetPosition(1, m_Lure.position);
        }

        // -------------------- line as a rope --------------------
        // While the bobber flies the line pays out of the spool and trails behind it in the air; while
        // waiting it hangs slack and drifts up (this world's anti-gravity). A Verlet rope pinned at the tip
        // and the bobber; inextensible but free to go slack. The fight keeps its tension-driven curve and the
        // two are cross-faded.

        Vector3[] m_Rope, m_RopePrev;
        float m_LineOut, m_SpoolSpeed, m_RopeBlend, m_SpoolLevel;
        AudioSource m_SpoolSrc;

        bool RopeState => CurrentState == State.Flying || CurrentState == State.Waiting || CurrentState == State.Bite || CurrentState == State.Retrieving;

        void SimulateRope(Vector3 tip, Vector3 end, float dt)
        {
            int n = m_Line.positionCount;
            float dist = Vector3.Distance(tip, end);
            m_RopeBlend = Mathf.MoveTowards(m_RopeBlend, RopeState ? 1f : 0f, Time.deltaTime * 5f);
            if (m_Rope == null || m_Rope.Length != n || CurrentState == State.Idle || CurrentState == State.Charging)
            {
                if (m_Rope == null || m_Rope.Length != n) { m_Rope = new Vector3[n]; m_RopePrev = new Vector3[n]; }
                for (int i = 0; i < n; i++) m_Rope[i] = m_RopePrev[i] = Vector3.Lerp(tip, end, i / (n - 1f));
                m_LineOut = dist; m_SpoolSpeed = 0f;
                return;
            }
            dt = Mathf.Clamp(dt, 1e-4f, 1f / 30f);

            float before = m_LineOut;
            switch (CurrentState)
            {
                case State.Flying: m_LineOut = Mathf.Max(m_LineOut, dist * 1.03f + 0.05f); break;              // the spool gives freely
                case State.Waiting:
                case State.Bite: m_LineOut = Mathf.Clamp(m_LineOut, dist * 1.02f, dist * 1.12f); break;        // a little slack
                case State.Retrieving: m_LineOut = Mathf.Max(dist, Mathf.Min(m_LineOut, dist * 1.01f)); break;
                default: m_LineOut = dist; break;
            }
            m_SpoolSpeed = Mathf.Max(0f, m_LineOut - before) / dt;
            float seg = m_LineOut / (n - 1);

            Vector3 drift = Vector3.up * antiGravity * 0.25f * dt * dt;
            float tNow = Time.time;
            for (int i = 1; i < n - 1; i++)
            {
                Vector3 cur = m_Rope[i];
                Vector3 vel = (cur - m_RopePrev[i]) * 0.985f;                          // air drag
                // a light breeze ripples the line
                Vector3 wind = new Vector3(Mathf.Sin(tNow * 1.3f + i * 0.45f), 0f, Mathf.Cos(tNow * 1.1f + i * 0.37f)) * (0.02f * dt * dt);
                m_RopePrev[i] = cur;
                m_Rope[i] = cur + vel + drift + wind;
            }
            for (int it = 0; it < 10; it++)
            {
                m_Rope[0] = tip; m_Rope[n - 1] = end;
                for (int j = 0; j < n - 1; j++)
                {
                    Vector3 d = m_Rope[j + 1] - m_Rope[j];
                    float len = d.magnitude;
                    if (len <= seg || len < 1e-6f) continue;                          // slack is allowed, stretch is not
                    Vector3 corr = d * ((len - seg) / len);
                    if (j == 0) m_Rope[1] -= corr;
                    else if (j + 1 == n - 1) m_Rope[j] += corr;
                    else { m_Rope[j] += corr * 0.5f; m_Rope[j + 1] -= corr * 0.5f; }
                }
            }
            m_Rope[0] = tip; m_Rope[n - 1] = end;
        }

        /// <summary>Line leaving the spool: a whir that rises with the speed, and a fine buzz in the hand.</summary>
        void UpdateSpool()
        {
            float target = CurrentState == State.Flying ? Mathf.Clamp01(m_SpoolSpeed / 6f) : 0f;
            m_SpoolLevel = Mathf.Lerp(m_SpoolLevel, target, 1f - Mathf.Exp(-Time.deltaTime * (target > m_SpoolLevel ? 25f : 8f)));
            if (m_SpoolSrc == null)
            {
                var go = new GameObject("SpoolWhir");
                go.transform.SetParent(m_Reel != null ? m_Reel : transform, false);
                m_SpoolSrc = go.AddComponent<AudioSource>();
                m_SpoolSrc.clip = MakeSpoolClip();
                m_SpoolSrc.loop = true;
                m_SpoolSrc.playOnAwake = false;
                m_SpoolSrc.spatialBlend = 0.8f;
                m_SpoolSrc.minDistance = 0.3f;
                m_SpoolSrc.maxDistance = 5f;
                m_SpoolSrc.volume = 0f;
            }
            if (m_SpoolLevel > 0.01f)
            {
                if (!m_SpoolSrc.isPlaying) m_SpoolSrc.Play();
                m_SpoolSrc.volume = m_SpoolLevel * 0.45f;
                m_SpoolSrc.pitch = 0.7f + 0.8f * m_SpoolLevel;
                Haptics.SetBed(hand, 0.05f + 0.22f * m_SpoolLevel, 320f);
            }
            else if (m_SpoolSrc.isPlaying) m_SpoolSrc.Stop();
        }

        static AudioClip MakeSpoolClip()
        {
            // 0.5 s loop: whooshy noise, a whirring tone (integer cycles so it loops cleanly) and the line
            // slapping the guides at 60 Hz
            const int rate = 44100, len = rate / 2;
            var data = new float[len];
            var rnd = new System.Random(7);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)rate;
                lp += ((float)rnd.NextDouble() * 2f - 1f - lp) * 0.25f;
                float tone = Mathf.Sin(2f * Mathf.PI * 240f * t) * 0.5f + Mathf.Sin(2f * Mathf.PI * 480f * t) * 0.2f;
                float slap = 0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * 60f * t);
                data[i] = (lp * 0.7f + tone * 0.25f) * slap * 0.6f;
            }
            var clip = AudioClip.Create("SpoolWhir", len, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void UpdateRodBend()
        {
            bool dangling = CurrentState == State.Landed && m_Dangle != null;
            bool loaded = CurrentState == State.Fighting || CurrentState == State.Bite || dangling;
            Vector3 target = Vector3.zero;
            if (loaded)
            {
                float load = CurrentState == State.Bite ? 0.4f
                     : dangling ? (m_Hanging ? 0.3f + Mathf.Clamp01(m_Thrash * 2f) * 0.15f : 0.75f + Mathf.Sin(m_StateTime * 13f) * 0.12f)
                     : m_PointingAtFish ? 0.08f                     // stiff: no cushion
                     : Mathf.Clamp01(Tension) * 0.9f;
                target = transform.InverseTransformDirection((m_Bobber.position - m_TipWorld).normalized) * load;
            }

            // Keep a separate visual spring so fish pulls cannot affect the casting impulse.
            const float omega = 24f, damping = 0.42f;
            float step = Mathf.Min(Time.deltaTime, 0.05f) * 0.5f;
            if ((target - m_LoadBend).sqrMagnitude > 1e-6f || m_LoadBendVelocity.sqrMagnitude > 1e-4f)
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector3 acceleration = (target - m_LoadBend) * (omega * omega)
                                         - m_LoadBendVelocity * (2f * damping * omega);
                    m_LoadBendVelocity += acceleration * step;
                    m_LoadBend += m_LoadBendVelocity * step;
                }
            }
            else
            {
                m_LoadBend = target;
                m_LoadBendVelocity = Vector3.zero;
            }

            Vector3 bendOffset = m_LoadBend;
            if (!loaded)
                bendOffset += transform.InverseTransformDirection(m_FlexOffset) / (rodLength * 0.3f);
            float bend = Mathf.Clamp01(bendOffset.magnitude);
            Vector3 dirLocal = bendOffset.normalized;
            RebuildRodMesh(bend, dirLocal);
            // the line leaves the BENT tip (where the tip-top actually is)
            m_BentTip = transform.TransformPoint(RodLocalTip(bend, dirLocal));
        }

        Vector3 m_BentTip, m_LoadBend, m_LoadBendVelocity;

        // ------------------------------------------------------------------
        // Realistic rod: Tripo-generated butt section (grip + reel seat + spinning reel) plus a
        // procedural tapered carbon blank with guides, thread wraps and a tip-top, which bends.

        static readonly Quaternion k_RodTilt = Quaternion.Euler(-20f, 0, 0);
        static readonly float[] k_GuideT = { 0.16f, 0.33f, 0.49f, 0.63f, 0.76f, 0.88f };
        static readonly float[] k_GuideR = { 0.017f, 0.011f, 0.0075f, 0.0058f, 0.0048f, 0.0042f };
        RodModel m_Model;
        Vector3 m_ButtPos;
        Material m_BlankMat, m_GuideMat, m_WrapMat;
        readonly MeshKit[] m_Kits = { new MeshKit(), new MeshKit(), new MeshKit() };
        readonly List<Vector3> m_RingPts = new List<Vector3>(16);
        readonly List<float> m_RingRads = new List<float>(16);
        readonly Vector3[] m_Seg2Pts = new Vector3[2];
        readonly float[] m_Seg2Rads = new float[2];
        readonly List<Vector3> m_MergedVerts = new List<Vector3>(2048);
        readonly List<Vector3> m_MergedNorms = new List<Vector3>(2048);
        readonly int[] m_SubOffsets = new int[3];
        readonly MeshKit m_FallbackKit = new MeshKit();
        readonly List<Vector3> m_GripPath = new List<Vector3>(4);
        readonly List<float> m_GripRadii = new List<float>(4);
        readonly List<Vector3> m_ShaftPath = new List<Vector3>(12);
        readonly List<float> m_ShaftRadii = new List<float>(12);
        bool m_RodLookDirty = true;
        float m_LastBend = -1f;
        Vector3 m_LastBendDir;

        void AddSeg2(MeshKit k, Vector3 a, Vector3 b, float ra, float rb, int sides)
        {
            m_Seg2Pts[0] = a; m_Seg2Pts[1] = b;
            m_Seg2Rads[0] = ra; m_Seg2Rads[1] = rb;
            k.Tube(m_Seg2Pts, m_Seg2Rads, Color.white, sides);
        }

        bool TryBuildRealisticRod()
        {
            m_Model = RodModel.Load();
            var blank = Resources.Load<Material>("UDF/Models/RodBlank");
            var guide = Resources.Load<Material>("UDF/Models/RodGuide");
            var wrap = Resources.Load<Material>("UDF/Models/RodWrap");
            if (m_Model == null || blank == null || guide == null || wrap == null) { m_Model = null; return false; }

            // grip held in the palm, reel stem just in front of the fingers, on the rod axis
            m_ButtPos = k_RodTilt * new Vector3(0, 0, 0.03f);
            var butt = new GameObject("RodButt");
            butt.transform.SetParent(transform, false);
            butt.transform.localPosition = m_ButtPos;
            butt.transform.localRotation = k_RodTilt;
            butt.AddComponent<MeshFilter>().sharedMesh = m_Model.mesh;
            var mr = butt.AddComponent<MeshRenderer>();
            mr.sharedMaterials = m_Model.materials;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            m_BlankMat = new Material(blank);
            m_GuideMat = new Material(guide);
            m_WrapMat = new Material(wrap);
            m_RodRenderer.sharedMaterials = new[] { m_BlankMat, m_GuideMat, m_WrapMat };
            m_RodRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_RodRenderer.receiveShadows = false;

            // the reel is part of the scanned model; keep an empty pivot so reeling code still works
            m_Reel = new GameObject("ReelPivot").transform;
            m_Reel.SetParent(butt.transform, false);
            return true;
        }

        void RebuildRealisticRod(float bend, Vector3 bendDirLocal, bool updateColors)
        {
            if (updateColors)
            {
                var rod = collection.CurrentRod;
                // glossy navy blank with gold trim; the rod tier shows as a subtle tint + wrap colour
                m_BlankMat.SetColor("_BaseColor", Color.Lerp(new Color(0.03f, 0.06f, 0.2f), rod.color, 0.18f));
                m_WrapMat.SetColor("_BaseColor", Color.Lerp(new Color(0.95f, 0.72f, 0.28f), rod.accent, 0.3f));
            }

            for (int i = 0; i < m_Kits.Length; i++)
            {
                var kit = m_Kits[i];
                kit.v.Clear(); kit.n.Clear(); kit.c.Clear(); kit.uv.Clear(); kit.t.Clear();
            }
            MeshKit blankK = m_Kits[0], guideK = m_Kits[1], wrapK = m_Kits[2];

            // the blank starts a few cm inside the reel seat so the joint is hidden
            Vector3 seatEnd = m_ButtPos + k_RodTilt * m_Model.cutPoint;
            Vector3 start = m_ButtPos + k_RodTilt * (m_Model.cutPoint - new Vector3(0, 0, 0.035f));
            Vector3 tip = RodLocalTip(bend, bendDirLocal);
            Vector3 straightTip = RodLocalTip(0, Vector3.zero);
            Vector3 down0 = k_RodTilt * Vector3.down;
            float r0 = Mathf.Clamp(m_Model.cutRadius * 0.7f, 0.0055f, 0.0095f);

            const int N = 16;
            m_Path.Clear(); m_Radii.Clear();
            for (int i = 0; i <= N; i++)
            {
                float t = i / (float)N;
                m_Path.Add(Vector3.Lerp(start, straightTip, t) + (tip - straightTip) * (t * t));
                m_Radii.Add(Mathf.Lerp(r0, 0.0019f, Mathf.Pow(t, 0.85f)));
            }
            blankK.Tube(m_Path, m_Radii, Color.white, 10);
            // winding check: slim collar where the blank leaves the reel seat
            Vector3 axis0 = (straightTip - start).normalized;
            AddSeg2(blankK, seatEnd - axis0 * 0.004f, seatEnd + axis0 * 0.006f, r0 * 1.3f, r0 * 1.15f, 12);

            // guides hang on the reel side (spinning rod), rings face along the blank
            for (int g = 0; g < k_GuideT.Length; g++)
            {
                float t = k_GuideT[g];
                Vector3 p = PathAt(start, straightTip, tip, t);
                Vector3 fwd = (PathAt(start, straightTip, tip, t + 0.01f) - p).normalized;
                Vector3 down = Vector3.ProjectOnPlane(down0, fwd).normalized;
                Vector3 side = Vector3.Cross(fwd, down);
                float br = Mathf.Lerp(r0, 0.0019f, Mathf.Pow(t, 0.85f));
                float ringR = k_GuideR[g];
                float stand = br + ringR * 0.55f + 0.004f;
                Vector3 c = p + down * (stand + ringR);

                // ring
                m_RingPts.Clear(); m_RingRads.Clear();
                float ringThick = Mathf.Max(0.0008f, ringR * 0.12f);
                for (int s = 0; s <= 14; s++)
                {
                    float a = s / 14f * Mathf.PI * 2f;
                    m_RingPts.Add(c + (down * Mathf.Cos(a) + side * Mathf.Sin(a)) * ringR);
                    m_RingRads.Add(ringThick);
                }
                guideK.Tube(m_RingPts, m_RingRads, Color.white, 5);
                // two-leg frame
                float leg = Mathf.Max(0.0006f, ringR * 0.07f);
                Vector3 top = c - down * ringR;
                AddSeg2(guideK, p + down * br * 0.8f - fwd * ringR * 0.9f, top, leg, leg, 4);
                AddSeg2(guideK, p + down * br * 0.8f + fwd * ringR * 0.5f, top, leg, leg, 4);
                // thread wraps either side of the foot
                float wl = Mathf.Max(0.006f, ringR * 0.7f);
                AddSeg2(wrapK, p - fwd * (ringR * 0.9f + wl), p - fwd * ringR * 0.5f, br * 1.12f, br * 1.12f, 10);
                AddSeg2(wrapK, p + fwd * ringR * 0.3f, p + fwd * (ringR * 0.5f + wl), br * 1.12f, br * 1.12f, 10);
            }
            // hook keeper wrap at the start of the blank and the tip-top
            AddSeg2(wrapK, seatEnd + axis0 * 0.006f, seatEnd + axis0 * 0.026f, r0 * 1.08f, r0 * 1.08f, 10);
            Vector3 tipFwd = (m_Path[N] - m_Path[N - 1]).normalized;
            m_RingPts.Clear(); m_RingRads.Clear();
            Vector3 tDown = Vector3.ProjectOnPlane(down0, tipFwd).normalized, tSide = Vector3.Cross(tipFwd, tDown);
            Vector3 tc = tip + tipFwd * 0.004f;
            for (int s = 0; s <= 10; s++)
            {
                float a = s / 10f * Mathf.PI * 2f;
                m_RingPts.Add(tc + (tDown * Mathf.Cos(a) + tSide * Mathf.Sin(a)) * 0.0032f);
                m_RingRads.Add(0.0007f);
            }
            guideK.Tube(m_RingPts, m_RingRads, Color.white, 4);
            AddSeg2(guideK, tip - tipFwd * 0.006f, tc - tipFwd * 0.001f, 0.0021f, 0.0016f, 6);

            var mesh = m_RodMesh.sharedMesh;
            mesh.Clear();
            m_MergedVerts.Clear();
            m_MergedNorms.Clear();
            for (int k = 0; k < 3; k++)
            {
                m_SubOffsets[k] = m_MergedVerts.Count;
                m_MergedVerts.AddRange(m_Kits[k].v);
                m_MergedNorms.AddRange(m_Kits[k].n);
            }
            mesh.SetVertices(m_MergedVerts); mesh.SetNormals(m_MergedNorms);
            mesh.subMeshCount = 3;
            for (int k = 0; k < 3; k++)
            {
                var tris = m_Kits[k].t;
                int off = m_SubOffsets[k];
                if (off != 0) for (int i = 0; i < tris.Count; i++) tris[i] += off;
                mesh.SetTriangles(tris, k);
            }
            mesh.RecalculateBounds();
        }

        static Vector3 PathAt(Vector3 start, Vector3 straightTip, Vector3 tip, float t)
            => Vector3.Lerp(start, straightTip, t) + (tip - straightTip) * (t * t);

        void RebuildRodMesh(float bend, Vector3 bendDirLocal)
        {
            if (m_RodMesh == null) return;
            bool lookDirty = m_RodLookDirty;
            if (!lookDirty && (bend != 0f || m_LastBend == 0f)
                && Mathf.Abs(bend - m_LastBend) < 0.0015f
                && (bend < 0.001f || (bendDirLocal - m_LastBendDir).sqrMagnitude < 0.0002f))
                return;
            m_RodLookDirty = false;
            m_LastBend = bend;
            m_LastBendDir = bendDirLocal;

            if (m_Model != null) { RebuildRealisticRod(bend, bendDirLocal, lookDirty); return; }
            var rod = collection.CurrentRod;
            m_Path.Clear(); m_Radii.Clear();
            Vector3 handle = new Vector3(0, 0, -0.12f);
            Vector3 tip = RodLocalTip(bend, bendDirLocal);
            Vector3 straightTip = RodLocalTip(0, Vector3.zero);
            const int N = 10;
            for (int i = 0; i <= N; i++)
            {
                float t = i / (float)N;
                Vector3 p = Vector3.Lerp(handle, straightTip, t);
                p += (tip - straightTip) * (t * t); // quadratic bend toward the line
                m_Path.Add(p);
                m_Radii.Add(Mathf.Lerp(0.016f, 0.003f, Mathf.Pow(t, 0.7f)));
            }
            m_FallbackKit.v.Clear(); m_FallbackKit.n.Clear(); m_FallbackKit.c.Clear(); m_FallbackKit.uv.Clear(); m_FallbackKit.t.Clear();
            m_GripPath.Clear(); m_GripRadii.Clear();
            for (int i = 0; i < 3; i++) { m_GripPath.Add(m_Path[i]); m_GripRadii.Add(m_Radii[i]); }
            m_ShaftPath.Clear(); m_ShaftRadii.Clear();
            for (int i = 2; i <= N; i++) { m_ShaftPath.Add(m_Path[i]); m_ShaftRadii.Add(m_Radii[i]); }
            m_FallbackKit.Tube(m_GripPath, m_GripRadii, rod.accent, 8);   // grip
            m_FallbackKit.Tube(m_ShaftPath, m_ShaftRadii, rod.color, 8);
            m_FallbackKit.Ellipsoid(m_Path[N], Vector3.one * 0.008f, rod.accent, rod.accent, 4, 6);
            var mesh = m_RodMesh.sharedMesh;
            mesh.Clear();
            mesh.SetVertices(m_FallbackKit.v); mesh.SetNormals(m_FallbackKit.n); mesh.SetColors(m_FallbackKit.c); mesh.SetTriangles(m_FallbackKit.t, 0);
            mesh.RecalculateBounds();
        }
    }
}
