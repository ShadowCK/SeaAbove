using UnityEngine;

namespace UpsideDownFishing
{
    /// <summary>
    /// The free (left) hand: a cartoon fishing glove (navy + gold, Tripo models baked into the hand's
    /// frame by UDFModelImport.ImportGlove: fingers +Z, back of the hand +Y, origin mid-hand).
    /// Poses, picked from what the hand is doing:
    ///   Crank – pinching the reel's crank knob (the pinch sits on the knob)
    ///   Hold  – C-grip around a fish
    ///   Fist  – squeezing the grip
    ///   Open  – relaxed
    /// A missing pose model falls back to the fist.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class GloveVisual : MonoBehaviour
    {
        public enum Pose { Open, Fist, Crank, Hold }

        const string Dir = "UDF/Models/Glove/";
        static readonly string[] Names = { "GloveOpen", "GloveFist", "GloveCrank", "GloveHold" };

        public Hand hand = Hand.Left;
        public FishCarrier carrier;
        public Pose Current { get; private set; } = Pose.Open;

        readonly Mesh[] m_Mesh = new Mesh[4];
        readonly Material[] m_Mat = new Material[4];
        Vector3 m_PinchPoint;                 // mesh-local point between thumb and index (Crank pose)
        MeshFilter m_Filter;
        MeshRenderer m_Renderer;
        ReelCrank m_Crank;
        bool m_CrankSearched, m_Squeezed;
        float m_Pop;

        /// <summary>Creates the glove under <paramref name="parent"/>, or returns null when the base models are missing.</summary>
        public static GloveVisual Create(Transform parent)
        {
            var meshes = new Mesh[4]; var mats = new Material[4];
            for (int i = 0; i < 4; i++)
            {
                meshes[i] = Resources.Load<Mesh>(Dir + Names[i] + "Mesh");
                mats[i] = Resources.Load<Material>(Dir + Names[i]);
            }
            if (meshes[0] == null || meshes[1] == null || mats[0] == null || mats[1] == null) return null;

            var go = new GameObject("LeftGlove");
            go.transform.SetParent(parent, false);
            // the controller sits in the palm, thumb on top of it: roll the hand a little onto its
            // side (back of the hand toward the outside), forearm coming in from slightly below
            go.transform.localPosition = new Vector3(0f, -0.01f, -0.025f);
            go.transform.localRotation = Quaternion.Euler(-12f, 0f, 35f);
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>();
            var g = go.AddComponent<GloveVisual>();
            for (int i = 0; i < 4; i++)
            {
                bool ok = meshes[i] != null && mats[i] != null;
                g.m_Mesh[i] = ok ? meshes[i] : meshes[1];
                g.m_Mat[i] = ok ? mats[i] : mats[1];
            }
            if (meshes[2] != null) g.m_PinchPoint = FrontPoint(meshes[2]);
            g.Apply(Pose.Open);
            return g;
        }

        /// <summary>Centroid of the frontmost vertices (the pinching fingertips).</summary>
        static Vector3 FrontPoint(Mesh m)
        {
            if (!m.isReadable) return new Vector3(0f, 0f, m.bounds.max.z * 0.85f);
            var v = m.vertices;
            float zMax = m.bounds.max.z, cut = zMax - m.bounds.size.z * 0.08f;
            Vector3 s = Vector3.zero; int n = 0;
            foreach (var p in v) if (p.z > cut) { s += p; n++; }
            return n > 0 ? s / n : new Vector3(0, 0, zMax);
        }

        void Awake()
        {
            m_Filter = GetComponent<MeshFilter>();
            m_Renderer = GetComponent<MeshRenderer>();
            m_Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Renderer.receiveShadows = false;
        }

        void Update()
        {
            if (!m_CrankSearched || (m_Crank == null && Time.frameCount % 60 == 0))
            {
                m_CrankSearched = true;
                foreach (var c in FindObjectsByType<ReelCrank>(FindObjectsSortMode.None)) if (c.hand == hand) m_Crank = c;
            }
            var s = XRInput.Get(hand);
            // hysteresis so a half-pressed grip doesn't flicker between poses
            m_Squeezed = m_Squeezed ? s.grip > 0.35f : s.grip > 0.55f;

            Pose want = m_Crank != null && m_Crank.Grabbed ? Pose.Crank
                      : carrier != null && carrier.Held != null ? Pose.Hold
                      : m_Squeezed ? Pose.Fist : Pose.Open;
            if (want != Current) { Apply(want); m_Pop = 1f; }

            // a tiny squash when the pose changes, so the swap reads as a motion
            if (m_Pop > 0f)
            {
                m_Pop = Mathf.MoveTowards(m_Pop, 0f, Time.unscaledDeltaTime * 8f);
                float k = 1f + Mathf.Sin(m_Pop * Mathf.PI) * 0.06f;
                transform.localScale = new Vector3(k, 2f - k, k);
            }
        }

        void LateUpdate()
        {
            // ReelCrank parks this transform on the knob: put the pinch (not the middle of the hand) there
            if (Current == Pose.Crank && m_Crank != null && m_Crank.Grabbed)
                transform.position -= transform.TransformVector(m_PinchPoint);
        }

        void Apply(Pose p)
        {
            Current = p;
            if (m_Filter == null) Awake();
            m_Filter.sharedMesh = m_Mesh[(int)p];
            m_Renderer.sharedMaterial = m_Mat[(int)p];
        }
    }
}
