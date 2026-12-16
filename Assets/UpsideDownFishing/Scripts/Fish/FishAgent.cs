using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// One fish. In the ceiling sea it swims belly-up (the sea is inverted); once landed it
    /// flips upright and floats around the real room, steering around furniture.
    /// </summary>
    public class FishAgent : MonoBehaviour
    {
        public enum State { Swimming, Approaching, Nibbling, Hooked, Landing, Floating, Escaping, Held, Released }

        /// <summary>Every live fish (small list; used to find loose fish near the hand).</summary>
        public static readonly System.Collections.Generic.List<FishAgent> All = new System.Collections.Generic.List<FishAgent>();
        void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
            if (m_Mat != null) m_Mat.SetFloat(SwimSpeedId, 0f);          // back from the tank: UpdateBody drives the tail again
        }
        void OnDisable()
        {
            All.Remove(this);
            // asleep (e.g. living in the aquarium): hand the tail back to the shader's own clock, body straight
            if (m_Mat != null)
            {
                m_Mat.SetFloat(SwimSpeedId, m_BaseSwimSpeed);
                m_Mat.SetFloat(SwimAmpId, m_BaseAmp);
                m_Mat.SetFloat(BendId, 0f);
                m_Mat.SetFloat(RollId, 0f);
            }
        }

        /// <summary>Out of the sea and free in the room (can be grabbed by hand).</summary>
        public bool IsLoose => CurrentState == State.Landing || CurrentState == State.Floating;

        public FishSpecies Species { get; private set; }
        public State CurrentState { get; private set; }
        public float Stamina { get; set; }

        CeilingWater m_Water;
        RoomModel m_Room;
        Transform m_Head;
        Vector3 m_Target;
        Vector3 m_Velocity;
        float m_Speed;
        float m_RetargetTimer;
        float m_StateTime;
        Vector3 m_UpVector = Vector3.down;
        Vector3 m_LurePos;
        int m_Nibbles;
        float m_EscapeUntil;
        float m_PeckClock, m_PeckInterval;
        bool m_Faked;
        int m_InstanceId;
        Material m_InstanceMat;

        void Awake() => m_InstanceId = GetInstanceID();
        void OnDestroy() { if (m_InstanceMat != null) Destroy(m_InstanceMat); }

        // body motion (see UpdateBody): tail beat follows the real speed, the body curves and banks in turns
        Material m_Mat;
        float m_BaseAmp, m_BaseSwimSpeed, m_TailPhase, m_Bend, m_Roll, m_ActualSpeed, m_YawRate;
        Vector3 m_PrevPos, m_PrevFwd;
        bool m_HasPrev;
        // burst-and-coast: a few strong tail beats, then a glide
        float m_SpeedMul = 1f, m_SpeedMulTarget = 1f, m_BurstTimer;
        bool m_Bursting;
        static readonly int SwimPhaseId = Shader.PropertyToID("_SwimPhase"), SwimAmpId = Shader.PropertyToID("_SwimAmp"),
                            SwimSpeedId = Shader.PropertyToID("_SwimSpeed"), BendId = Shader.PropertyToID("_Bend"), RollId = Shader.PropertyToID("_Roll");

        public const int RoomLayer = 30;

        public System.Action<FishAgent> Bit;      // raised when the fish truly bites
        public System.Action<FishAgent> Nibbled;  // small tug
        public System.Action<FishAgent> FakeBit;  // looks like a bite (bobber dips) but only one thump: a trap for early yanks

        public void Init(FishSpecies sp, CeilingWater water, Transform head)
        {
            Species = sp;
            m_Water = water;
            m_Room = water.Room;
            m_Head = head;
            Stamina = sp.stamina;
            m_Speed = sp.swimSpeed * Random.Range(0.8f, 1.2f);
            var p = m_Room.RandomPointInside(0.3f);
            float r0 = Random.value;
            transform.position = new Vector3(p.x, Mathf.Lerp(WaterMinY, WaterMaxY, r0 * r0), p.y);
            transform.rotation = Quaternion.LookRotation(Random.onUnitSphere.Flat(), m_UpVector);
            m_Mat = GetComponent<MeshRenderer>().material;
            m_InstanceMat = m_Mat;                    // per-fish copy: destroyed with the fish
            m_BaseAmp = m_Mat.GetFloat(SwimAmpId);
            m_BaseSwimSpeed = m_Mat.GetFloat(SwimSpeedId);
            m_Mat.SetFloat(SwimSpeedId, 0f);          // the tail phase is driven from here (UpdateBody)
            m_TailPhase = Random.value * 10f;
            m_BurstTimer = Random.Range(0f, 2f);
            PickWaterTarget();
            SetState(State.Swimming);
        }

        float WaterMinY => m_Water.SurfaceY + 0.12f + Species.length * 0.3f;
        // stay in the bright band under the surface; deeper they would vanish into the blue
        float WaterMaxY => Mathf.Max(WaterMinY + 0.2f, m_Water.SurfaceY + CeilingWater.ShallowBand - Species.length * 0.3f);

        void SetState(State s) { CurrentState = s; m_StateTime = 0; }

        public bool CanBeAttracted => CurrentState == State.Swimming && Time.time > m_EscapeUntil;

        public void AttractTo(Vector3 lure)
        {
            m_LurePos = lure;
            // cautious (harder) fish test the bait more before committing
            float d = FishFight.DifficultyOf(Species);
            m_Nibbles = Species.beginner ? Random.Range(0, 2) : d < 0.5f ? Random.Range(1, 3) : Random.Range(2, 6);
            m_Faked = false;
            SetState(State.Approaching);
        }

        public void LoseInterest(float cooldown = 4f)
        {
            if (CurrentState == State.Approaching || CurrentState == State.Nibbling)
            {
                m_EscapeUntil = Time.time + cooldown;
                SetState(State.Swimming);
                PickWaterTarget();
            }
        }

        public void Hook() => SetState(State.Hooked);

        /// <summary>Fish broke free during the fight: dart away.</summary>
        public void Escape()
        {
            m_EscapeUntil = Time.time + 10f;
            Stamina = Species.stamina;
            SetState(State.Escaping);
            PickWaterTarget();
            m_Speed = Species.swimSpeed * 2.5f;
        }

        /// <summary>Called by the rod while hooked: the fight logic owns the position.</summary>
        public void DriveHooked(Vector3 pos, Vector3 lookDir, float thrash)
        {
            transform.position = pos;
            if (lookDir.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(lookDir, m_UpVector), Time.deltaTime * 8f);
            transform.Rotate(0, Mathf.Sin(Time.time * 25f) * thrash * 25f, 0, Space.Self);
        }

        /// <summary>Taken out of the sim: the line or a hand drives the transform.</summary>
        public void Hold()
        {
            SetState(State.Held);
            m_UpVector = Vector3.up;
            gameObject.layer = 0;
        }

        /// <summary>Slipped out of the hand: tumbles away and then floats around the room.</summary>
        public void ReleaseLoose(Vector3 velocity)
        {
            SetState(State.Landing);
            m_UpVector = Vector3.up;
            m_Velocity = velocity;
        }

        /// <summary>Raised when a released fish reaches the ceiling sea again.</summary>
        public System.Action<FishAgent> ReturnedToSea;
        bool m_ReleaseSplashed;

        /// <summary>Released back to the wild: it floats up out of the room, splashes into the ceiling sea
        /// and swims off with the school (it won't take a lure again for a while).</summary>
        public void Release(Vector3 velocity)
        {
            SetState(State.Released);
            m_UpVector = Vector3.up;
            m_Velocity = velocity;
            m_ReleaseSplashed = false;
            gameObject.layer = 0;
        }

        void UpdateReleased()
        {
            float dt = Time.deltaTime;
            // the ceiling sea draws it home: rise, while the toss drifts out sideways
            m_Velocity += Vector3.up * 3.5f * dt;
            float damp = Mathf.Exp(-1.5f * dt);
            m_Velocity.x *= damp; m_Velocity.z *= damp;
            m_Velocity.y = Mathf.Clamp(m_Velocity.y, -1.5f, 2.2f);
            var pos = transform.position + m_Velocity * dt;
            var xz = m_Room.ClampInside(new Vector2(pos.x, pos.z), 0.1f + Species.length * 0.3f);
            pos = new Vector3(xz.x, pos.y, xz.y);
            transform.position = pos;

            // nose toward where it is going, wriggling like it swims
            Vector3 dir = m_Velocity.sqrMagnitude > 0.01f ? m_Velocity.normalized : Vector3.up;
            Vector3 upHint = Mathf.Abs(dir.y) > 0.9f ? transform.up : (m_ReleaseSplashed ? Vector3.down : Vector3.up);
            if (Mathf.Abs(Vector3.Dot(upHint, dir)) > 0.98f) upHint = transform.right;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir, upHint), dt * 5f);
            transform.Rotate(0, Mathf.Sin(m_StateTime * 18f) * 30f * dt, 0, Space.Self);

            if (!m_ReleaseSplashed && pos.y >= m_Water.SurfaceY)
            {
                m_ReleaseSplashed = true;
                var surf = new Vector3(pos.x, m_Water.SurfaceY, pos.z);
                SplashFx.Play(surf, Mathf.Lerp(0.6f, 1.1f, Species.length));
                CeilingWater.AddRipple(surf);
                m_UpVector = Vector3.down;
                m_Velocity *= 0.4f;
                ReturnedToSea?.Invoke(this);
            }
            if ((m_ReleaseSplashed && pos.y >= WaterMinY) || m_StateTime > 6f)
            {
                transform.position = new Vector3(pos.x, Mathf.Clamp(pos.y, WaterMinY, WaterMaxY), pos.z);
                m_UpVector = Vector3.down;
                m_EscapeUntil = Time.time + 15f;
                Stamina = Species.stamina;
                SetState(State.Escaping);
                PickWaterTarget();
                m_Speed = Species.swimSpeed * 2f;
            }
        }

        /// <summary>Pulled out through the surface into the room.</summary>
        public void Land()
        {
            SetState(State.Landing);
            m_UpVector = Vector3.up;
            m_Velocity = Vector3.down * 1.2f + Random.insideUnitSphere * 0.3f;
            gameObject.layer = 0;
        }

        void Update()
        {
            if (m_Room == null) return;
            m_StateTime += Time.deltaTime;
            switch (CurrentState)
            {
                case State.Swimming:
                case State.Escaping:
                    if (CurrentState == State.Escaping && m_StateTime > 2.5f) { m_Speed = Species.swimSpeed; SetState(State.Swimming); }
                    m_RetargetTimer -= Time.deltaTime;
                    if (m_RetargetTimer <= 0 || (m_Target - transform.position).sqrMagnitude < 0.04f) PickWaterTarget();
                    UpdateBurstCoast();
                    Steer(m_Target, m_Speed * m_SpeedMul, 2.0f);
                    break;

                case State.Approaching:
                {
                    Vector3 ahead = m_LurePos + Vector3.up * (Species.length * 0.6f);
                    Steer(ahead, Species.beginner ? Mathf.Max(m_Speed, 0.35f) * 1.2f : m_Speed * 0.8f, 2.5f);
                    if ((transform.position - ahead).sqrMagnitude < 0.01f) { SetState(State.Nibbling); m_PeckClock = 0f; m_PeckInterval = 1.2f; }
                    if (m_StateTime > 12f) LoseInterest();
                    break;
                }

                case State.Nibbling:
                {
                    // dart in and out of the lure; easy fish peck in an even rhythm, harder ones irregularly
                    m_PeckClock += Time.deltaTime;
                    if (m_PeckClock >= m_PeckInterval)
                    {
                        m_PeckClock = 0f;
                        float d = FishFight.DifficultyOf(Species);
                        m_PeckInterval = d >= 0.5f ? Random.Range(0.7f, 2.2f) : Random.Range(1.2f, 1.6f);
                        if (m_Nibbles-- > 0)
                        {
                            if (!m_Faked && d >= 0.5f && Random.value < 0.3f) { m_Faked = true; FakeBit?.Invoke(this); }
                            else Nibbled?.Invoke(this);
                        }
                        else Bit?.Invoke(this);
                    }
                    Vector3 basePos = m_LurePos + Vector3.up * (Species.length * 0.6f);
                    Vector3 toLure = (m_LurePos - basePos).normalized;
                    transform.position = Vector3.Lerp(transform.position, basePos + toLure * (m_PeckClock < 0.25f ? 0.08f : 0f), Time.deltaTime * 10f);
                    FaceDir(m_LurePos - transform.position, 6f);
                    break;
                }

                case State.Hooked:
                    break;

                case State.Released:
                    UpdateReleased();
                    break;

                case State.Landing:
                    // pop out of the water, then decelerate and start floating
                    m_Velocity = Vector3.Lerp(m_Velocity, Vector3.zero, Time.deltaTime * 1.5f);
                    transform.position += m_Velocity * Time.deltaTime;
                    transform.Rotate(Vector3.right, 360f * Time.deltaTime * Mathf.Clamp01(1.2f - m_StateTime), Space.Self);
                    if (m_StateTime > 1.2f) { SetState(State.Floating); m_Speed = Species.swimSpeed * 0.5f; PickRoomTarget(); }
                    break;

                case State.Floating:
                    m_RetargetTimer -= Time.deltaTime;
                    if (m_RetargetTimer <= 0 || (m_Target - transform.position).sqrMagnitude < 0.05f) PickRoomTarget();
                    SteerInRoom();
                    break;
            }
        }

        /// <summary>Real fish rarely cruise at a constant speed: a burst of beats, then a glide.</summary>
        void UpdateBurstCoast()
        {
            m_BurstTimer -= Time.deltaTime;
            if (m_BurstTimer <= 0f)
            {
                m_Bursting = !m_Bursting;
                m_SpeedMulTarget = m_Bursting ? Random.Range(1.4f, 1.9f) : Random.Range(0.45f, 0.7f);
                m_BurstTimer = m_Bursting ? Random.Range(0.35f, 0.7f) : Random.Range(0.8f, 2.2f);
            }
            m_SpeedMul = Mathf.Lerp(m_SpeedMul, m_SpeedMulTarget, 1f - Mathf.Exp(-Time.deltaTime * (m_Bursting ? 6f : 1.5f)));
        }

        /// <summary>Something hit the water nearby (the bobber): dart away from it.</summary>
        public void Startle(Vector3 from, float radius)
        {
            if (CurrentState != State.Swimming) return;
            Vector3 away = transform.position - from;
            away.y = 0f;
            float d = away.magnitude;
            if (d > radius) return;
            away = d > 1e-3f ? away / d : Random.onUnitSphere.Flat();
            var p = transform.position + away * Random.Range(0.8f, 1.4f);
            var xz = m_Room.ClampInside(new Vector2(p.x, p.z), 0.25f + Species.length * 0.5f);
            m_Target = new Vector3(xz.x, transform.position.y, xz.y);
            m_RetargetTimer = Random.Range(2f, 4f);
            m_Bursting = true;
            m_SpeedMul = m_SpeedMulTarget = Mathf.Lerp(3.2f, 2.2f, d / Mathf.Max(radius, 1e-3f));
            m_BurstTimer = 0.6f;
        }

        void LateUpdate() => UpdateBody();

        /// <summary>
        /// Swimming body motion from the fish's actual movement: the tail beats faster and wider the faster it
        /// goes (almost still while gliding), the body curves into a turn and banks into it. Hooked / held fish
        /// beat hard and straighten out (the fight code adds its own thrash).
        /// </summary>
        void UpdateBody()
        {
            if (m_Mat == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Vector3 pos = transform.position, fwd = transform.forward;
            if (!m_HasPrev) { m_PrevPos = pos; m_PrevFwd = fwd; m_HasPrev = true; }
            float speed = Mathf.Min((pos - m_PrevPos).magnitude / dt, 10f);
            float yaw = Vector3.SignedAngle(m_PrevFwd, fwd, transform.up) * Mathf.Deg2Rad / dt;
            m_PrevPos = pos; m_PrevFwd = fwd;
            m_ActualSpeed = Mathf.Lerp(m_ActualSpeed, speed, 1f - Mathf.Exp(-dt * 8f));
            m_YawRate = Mathf.Lerp(m_YawRate, Mathf.Clamp(yaw, -6f, 6f), 1f - Mathf.Exp(-dt * 6f));

            bool free = CurrentState != State.Hooked && CurrentState != State.Held && CurrentState != State.Landing;
            float cruise = Mathf.Max(Species.swimSpeed, 0.05f);
            float k = free ? Mathf.Clamp01(m_ActualSpeed / (cruise * 1.8f)) : 1f;
            float turn = free ? Mathf.Abs(m_YawRate) : 0f;
            float beatHz = free ? Mathf.Lerp(0.5f, 3.2f, k) + turn * 0.25f : 4f;
            float ampK = free ? Mathf.Lerp(0.3f, 1.25f, k) + Mathf.Min(turn * 0.12f, 0.4f) : 1.3f;
            m_TailPhase += beatHz * 2f * Mathf.PI * dt;
            if (m_TailPhase > 1000f) m_TailPhase -= 200f * Mathf.PI;   // keep float precision, same phase

            float L = Mathf.Max(Species.length, 0.05f);
            float bendTarget = free ? Mathf.Clamp(m_YawRate * 1.2f, -4f, 4f) * Mathf.Clamp(0.3f / L, 0.4f, 1.5f) : 0f;
            float rollTarget = free ? Mathf.Clamp(-m_YawRate * 0.22f, -0.5f, 0.5f) : 0f;
            m_Bend = Mathf.Lerp(m_Bend, bendTarget, 1f - Mathf.Exp(-dt * 5f));
            m_Roll = Mathf.Lerp(m_Roll, rollTarget, 1f - Mathf.Exp(-dt * 4f));

            m_Mat.SetFloat(SwimPhaseId, m_TailPhase);
            m_Mat.SetFloat(SwimAmpId, m_BaseAmp * ampK);
            m_Mat.SetFloat(BendId, m_Bend);
            m_Mat.SetFloat(RollId, m_Roll);
        }

        void PickWaterTarget()
        {
            var p = m_Room.RandomPointInside(0.25f + Species.length * 0.5f);
            // favour the bright shallows right under the surface (where the player sees them)
            float r = Random.value;
            m_Target = new Vector3(p.x, Mathf.Lerp(WaterMinY, WaterMaxY, r * r * r), p.y);
            m_RetargetTimer = Random.Range(3f, 7f);
        }

        void PickRoomTarget()
        {
            for (int i = 0; i < 10; i++)
            {
                var p = m_Room.RandomPointInside(0.4f);
                var t = new Vector3(p.x, Random.Range(m_Room.floorY + 0.6f, m_Room.ceilingY - 0.45f), p.y);
                if (!Physics.CheckSphere(t, 0.25f, 1 << RoomLayer)) { m_Target = t; break; }
            }
            m_RetargetTimer = Random.Range(5f, 10f);
        }

        void Steer(Vector3 target, float speed, float turnRate)
        {
            Vector3 desired = (target - transform.position);
            if (desired.sqrMagnitude > 1e-4f) FaceDir(desired, turnRate);
            transform.position += transform.forward * speed * Time.deltaTime;
            // stay in the sea volume
            var pos = transform.position;
            pos.y = Mathf.Clamp(pos.y, WaterMinY, WaterMaxY);
            var xz = m_Room.ClampInside(new Vector2(pos.x, pos.z), 0.1f + Species.length * 0.3f);
            transform.position = new Vector3(xz.x, pos.y, xz.y);
        }

        void SteerInRoom()
        {
            Vector3 desired = (m_Target - transform.position).normalized;
            // obstacle avoidance against room furniture
            if (Physics.SphereCast(transform.position, Species.length * 0.4f, transform.forward, out var hit, 0.6f, 1 << RoomLayer))
                desired = Vector3.Reflect(transform.forward, hit.normal) + hit.normal;
            // keep a polite distance from the player's head
            if (m_Head != null)
            {
                Vector3 away = transform.position - m_Head.position;
                if (away.sqrMagnitude < 0.25f) desired += away.normalized * 2f;
            }
            FaceDir(desired, 1.5f);
            float bob = Mathf.Sin(Time.time * 1.3f + m_InstanceId) * 0.03f;
            transform.position += (transform.forward * m_Speed + Vector3.up * bob) * Time.deltaTime;
            var pos = transform.position;
            pos.y = Mathf.Clamp(pos.y, m_Room.floorY + 0.3f, m_Room.ceilingY - 0.3f);
            var xz = m_Room.ClampInside(new Vector2(pos.x, pos.z), 0.25f);
            transform.position = new Vector3(xz.x, pos.y, xz.y);
        }

        void FaceDir(Vector3 dir, float rate)
        {
            if (dir.sqrMagnitude < 1e-6f) return;
            var look = Quaternion.LookRotation(dir.normalized, m_UpVector);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, Time.deltaTime * rate);
        }
    }

    static class VecExt
    {
        public static Vector3 Flat(this Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized; }
    }
}
