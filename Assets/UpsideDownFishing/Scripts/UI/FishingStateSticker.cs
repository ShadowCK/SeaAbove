using UnityEngine;

namespace UpsideDownFishing
{
    public enum FishingAction { None = -1, Reel, StopReeling, SetHookDown, PullLeft, BowTowardFish, GrabFish, CastHold, CastRelease }

    /// <summary>One world-space quad sampling a frame from a fishing sticker atlas.</summary>
    public sealed class FishingStateSticker : MonoBehaviour
    {
        public enum State { None = -1, Bite, Rush, SideRun, HeadShake, Jump, Tired }

        Mesh m_Mesh;
        Material m_Material;
        Texture2D m_Atlas, m_CastAtlas, m_VisibleAtlas;
        int m_Frame = -1;
        readonly Vector2[] m_Uv = new Vector2[4];

        public static FishingStateSticker Create(Transform parent, Vector3 position, float size, int order, bool actions = false)
        {
            var go = new GameObject("FishingStateSticker");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = Vector3.one * size;
            var sticker = go.AddComponent<FishingStateSticker>();
            sticker.m_Atlas = Resources.Load<Texture2D>(actions ? "UDF/Icons/FishingActions" : "UDF/Icons/FishingStates");
            if (actions) sticker.m_CastAtlas = Resources.Load<Texture2D>("UDF/Icons/FishingCast");
            sticker.m_Mesh = new Mesh { name = "FishingStateSticker" };
            sticker.m_Mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            sticker.m_Mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            sticker.m_Mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = sticker.m_Mesh;
            sticker.m_Material = UDFAssets.New(UDFAssets.Icon);
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = sticker.m_Material;
            renderer.sortingOrder = order;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return sticker;
        }

        public bool ShowAction(FishingAction action, bool mirror = false)
        {
            if (action == FishingAction.CastHold || action == FishingAction.CastRelease)
                return ShowFrame(m_CastAtlas, action == FishingAction.CastHold ? 0 : 1, 1, false);
            return ShowFrame(m_Atlas, (int)action, 3, mirror);
        }

        /// <returns>Whether an image is available for this state.</returns>
        public bool Show(State state, bool mirror = false) => ShowFrame(m_Atlas, (int)state, 3, mirror);

        bool ShowFrame(Texture2D atlas, int frame, int rows, bool mirror)
        {
            bool visible = frame >= 0 && frame < rows * 2 && atlas != null;
            if (visible && (m_Frame != frame || m_VisibleAtlas != atlas))
            {
                m_Frame = frame;
                m_VisibleAtlas = atlas;
                m_Material.SetTexture("_BaseMap", atlas);
                // PNG rows run top-down; mesh UVs run bottom-up. Inset half a texel to avoid bleeding.
                int row = frame / 2, column = frame % 2;
                float x0 = column * 0.5f + 0.5f / atlas.width;
                float x1 = (column + 1) * 0.5f - 0.5f / atlas.width;
                float y0 = 1f - (row + 1f) / rows + 0.5f / atlas.height;
                float y1 = 1f - (float)row / rows - 0.5f / atlas.height;
                m_Uv[0] = new Vector2(x0, y0); m_Uv[1] = new Vector2(x1, y0);
                m_Uv[2] = new Vector2(x1, y1); m_Uv[3] = new Vector2(x0, y1);
                m_Mesh.uv = m_Uv;
            }
            var scale = transform.localScale;
            scale.x = Mathf.Abs(scale.x) * (mirror ? -1f : 1f);
            transform.localScale = scale;
            if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
            return visible;
        }

        void OnDestroy()
        {
            if (m_Mesh != null) Destroy(m_Mesh);
            if (m_Material != null) Destroy(m_Material);
        }
    }
}
