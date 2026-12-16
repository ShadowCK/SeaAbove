using UnityEngine;
using UnityEngine.Rendering;

namespace UpsideDownFishing
{
    /// <summary>A single shared exhibit label, anchored beside the tank while a fish is inspected.</summary>
    internal sealed class TankFishNameplate : MonoBehaviour
    {
        const float CardW = 0.31f, CardH = 0.105f, Padding = 0.017f;
        const float NoticeSeconds = 0.35f, RevealSeconds = 0.8f, LookAwaySeconds = 0.65f;
        const int TextPixels = 64, PlateOrder = 12;
        static readonly Color Ink = new Color(0.055f, 0.09f, 0.17f);
        static readonly Color Ivory = new Color(1f, 0.965f, 0.87f);
        static readonly Color Teal = new Color(0.35f, 0.78f, 0.71f);
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        Transform m_Card, m_Tank;
        TextMesh m_Name, m_Note, m_Rarity;
        LineRenderer m_Leader;
        Material m_Material, m_RarityMaterial;
        Mesh m_PlateMesh, m_RarityMesh;
        TankFish m_Focus, m_Displayed;
        float m_FocusSeconds, m_AwaySeconds, m_Show, m_Scale;
        Vector3 m_Anchor;

        public bool IsVisible => m_Show > 0f;

        public void Init(Font font)
        {
            m_Card = new GameObject("TankFishCard").transform;
            m_Card.SetParent(transform, false);

            var plate = new MeshKit();
            CollectionBook.RoundRect(plate, Vector2.zero, CardW, CardH, 0.018f, Ink);
            CollectionBook.RoundRect(plate, Vector2.zero, CardW - 0.006f, CardH - 0.006f, 0.015f, Teal);
            CollectionBook.RoundRect(plate, Vector2.up * 0.002f, CardW - 0.006f, CardH - 0.010f, 0.015f, Ivory);
            m_PlateMesh = plate.Build("TankNameplate");
            m_Material = UDFAssets.Glow_(Color.white);
            m_Material.SetFloat("_ZTest", (float)CompareFunction.Always);
            MeshKit.Spawn("Plate", m_PlateMesh, m_Material, m_Card).GetComponent<MeshRenderer>().sortingOrder = PlateOrder;

            const float pillWidth = 0.077f, pillY = 0.023f;
            float pillX = CardW * 0.5f - Padding - pillWidth * 0.5f;
            var pill = CollectionBook.Panel("RarityPill", m_Card, new Vector2(pillX, pillY), pillWidth, 0.023f,
                0.0115f, Teal, -0.001f, PlateOrder + 1);
            m_RarityMesh = pill.GetComponent<MeshFilter>().sharedMesh;
            m_RarityMaterial = pill.GetComponent<MeshRenderer>().sharedMaterial;
            m_RarityMaterial.SetFloat("_ZTest", (float)CompareFunction.Always);

            float left = Padding - CardW * 0.5f;
            m_Name = Label("Name", font, new Vector2(left, pillY), TextAnchor.MiddleLeft);
            m_Rarity = Label("Rarity", font, new Vector2(pillX, pillY), TextAnchor.MiddleCenter);
            m_Note = Label("Note", font, new Vector2(left, -0.015f), TextAnchor.MiddleLeft);

            var leader = new GameObject("FishLeader");
            leader.transform.SetParent(m_Card, false);
            m_Leader = leader.AddComponent<LineRenderer>();
            m_Leader.useWorldSpace = true;
            m_Leader.positionCount = 3;
            m_Leader.numCornerVertices = 2;
            m_Leader.numCapVertices = 3;
            m_Leader.startColor = m_Leader.endColor = Ivory;
            m_Leader.sharedMaterial = m_Material;
            m_Leader.sortingOrder = PlateOrder - 1;
            m_Leader.shadowCastingMode = ShadowCastingMode.Off;
            m_Leader.receiveShadows = false;
            m_Card.gameObject.SetActive(false);
        }

        TextMesh Label(string name, Font font, Vector2 position, TextAnchor anchor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_Card, false);
            go.transform.localPosition = new Vector3(position.x, position.y, -0.003f);
            var text = go.AddComponent<TextMesh>();
            text.font = font;
            text.fontSize = TextPixels;
            text.anchor = anchor;
            text.alignment = anchor == TextAnchor.MiddleCenter ? TextAlignment.Center : TextAlignment.Left;
            text.lineSpacing = 0.9f;
            text.color = Ink;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = font.material;
            renderer.sortingOrder = PlateOrder + 2;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return text;
        }

        public void Tick(Camera head, Aquarium aquarium, bool enabled, float dt)
        {
            Transform tank = aquarium != null ? aquarium.Tank : null;
            if (!enabled || tank == null || aquarium.FishCount == 0 || (head.transform.position - tank.position).sqrMagnitude >= 9f)
            {
                ClearFocus();
                return;
            }

            if (m_Show > 0f && (m_Tank != tank || m_Displayed == null || !m_Displayed.Grabbable)) ClearFocus();
            var view = head.transform;
            TankFish lookedAt = m_Displayed != null && LookingAtCard() ? m_Displayed : ClosestFish(aquarium);
            if (lookedAt != m_Focus)
            {
                m_Focus = lookedAt;
                m_FocusSeconds = 0f;
            }
            if (m_Focus != null)
            {
                m_FocusSeconds += dt;
                if (m_FocusSeconds >= NoticeSeconds) m_Focus.Watch(view.position);
            }
            m_AwaySeconds = lookedAt != null && lookedAt == m_Displayed ? 0f : m_AwaySeconds + dt;

            if (m_Focus != null && m_FocusSeconds >= RevealSeconds && m_Displayed != m_Focus)
            {
                if (m_Displayed == null || m_Show <= 0.01f) PlaceAnchor(tank, view, m_Focus);
                m_Displayed = m_Focus;
                m_AwaySeconds = 0f;
                SetSpecies(m_Displayed.Species);
            }

            bool show = m_Displayed != null && m_AwaySeconds < LookAwaySeconds;
            m_Show = Mathf.MoveTowards(m_Show, show ? 1f : 0f, dt * (show ? 6f : 4f));
            if (m_Show <= 0f)
            {
                m_Displayed = null;
                m_Tank = null;
                if (m_Card.gameObject.activeSelf) m_Card.gameObject.SetActive(false);
                return;
            }

            m_Card.position = tank.TransformPoint(m_Anchor);
            Vector3 forward = m_Card.position - view.position;
            if (forward.sqrMagnitude > 1e-5f) m_Card.rotation = Quaternion.LookRotation(forward, view.up);
            m_Card.localScale = Vector3.one * (m_Scale * Mathf.Lerp(0.88f, 1f, Mathf.SmoothStep(0f, 1f, m_Show)));
            UpdateLeader(view.position);
            if (!m_Card.gameObject.activeSelf) m_Card.gameObject.SetActive(true);
        }

        TankFish ClosestFish(Aquarium aquarium)
        {
            TankFish best = null;
            float bestScore = 1f;
            foreach (var fish in aquarium.Fish)
            {
                if (fish == null || !fish.Grabbable || fish.Species == null) continue;
                Vector3 point = fish.transform.position;
                float score = GazeProvider.AngleTo(point) / GazeProvider.ToleranceFor(point, fish.Length * 0.5f);
                if (fish == m_Focus) score /= 1.4f;
                if (score < bestScore) { bestScore = score; best = fish; }
            }
            return best;
        }

        bool LookingAtCard()
        {
            if (!m_Card.gameObject.activeSelf) return false;
            var hit = GazeProvider.HitPlane(m_Card.position, m_Card.forward);
            if (!hit.HasValue) return false;
            Vector3 point = m_Card.InverseTransformPoint(hit.Value);
            return Mathf.Abs(point.x) <= CardW * 0.5f + 0.018f && Mathf.Abs(point.y) <= CardH * 0.5f + 0.018f;
        }

        void PlaceAnchor(Transform tank, Transform view, TankFish fish)
        {
            m_Tank = tank;
            Vector3 eye = tank.InverseTransformPoint(view.position);
            Vector3 fishPoint = tank.InverseTransformPoint(fish.transform.position);
            float readerRight = Vector3.Dot(view.right, tank.right) >= 0f ? 1f : -1f;
            float side = Mathf.Abs(fishPoint.x) > 0.12f ? Mathf.Sign(fishPoint.x) : readerRight;
            float front = eye.z >= 0f ? 1f : -1f;
            var edge = new Vector3(side * Aquarium.W * 0.5f, Aquarium.H * 0.72f, front * (Aquarium.D * 0.5f + 0.06f));
            m_Scale = Mathf.Clamp(Vector3.Distance(view.position, tank.TransformPoint(edge)) * 0.9f, 0.72f, 1.75f);
            m_Anchor = edge + Vector3.right * (side * (CardW * m_Scale * 0.5f + 0.035f));
        }

        void UpdateLeader(Vector3 eye)
        {
            Vector3 fish = m_Displayed.transform.position;
            float side = Mathf.Sign(Vector3.Dot(fish - m_Card.position, m_Card.right));
            Vector3 start = m_Card.TransformPoint(new Vector3(side * CardW * 0.49f, 0.005f, 0f));
            Vector3 toEye = (eye - fish).normalized;
            Vector3 towardCard = Vector3.ProjectOnPlane(start - fish, toEye).normalized;
            Vector3 end = fish + towardCard * (m_Displayed.Length * 0.22f);
            m_Leader.startWidth = m_Leader.endWidth = 0.0028f * m_Scale;
            m_Leader.SetPosition(0, start);
            m_Leader.SetPosition(1, start + m_Card.right * (side * Mathf.Min(0.08f, Vector3.Distance(start, end) * 0.2f)));
            m_Leader.SetPosition(2, end);
        }

        void SetSpecies(FishSpecies species)
        {
            FitLabel(m_Name, species.displayName, 0.0047f, 0.19f);
            FitLabel(m_Rarity, FishSpecies.RarityName(species.rarity), 0.0028f, 0.068f);
            m_RarityMaterial.SetColor(BaseColor, Color.Lerp(Teal, FishSpecies.RarityColor(species.rarity), 0.65f));
            FitLabel(m_Note, Loc.Wrap(species.tankNote, 37) ?? "", 0.0035f, CardW - 2f * Padding);
        }

        static void FitLabel(TextMesh label, string value, float size, float width)
        {
            label.font.RequestCharactersInTexture(value, TextPixels, FontStyle.Normal);
            float line = 0f, widest = 0f;
            foreach (char c in value)
            {
                if (c == '\n') { widest = Mathf.Max(widest, line); line = 0f; }
                else if (label.font.GetCharacterInfo(c, out var glyph, TextPixels, FontStyle.Normal)) line += glyph.advance * 0.1f;
            }
            widest = Mathf.Max(widest, line);
            label.characterSize = widest > 0f ? Mathf.Min(size, width / widest) : size;
            label.text = value;
        }

        void ClearFocus()
        {
            m_Displayed = m_Focus = null;
            m_Tank = null;
            m_FocusSeconds = m_AwaySeconds = m_Show = 0f;
            if (m_Card.gameObject.activeSelf) m_Card.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            Destroy(m_PlateMesh);
            Destroy(m_RarityMesh);
            Destroy(m_Material);
            Destroy(m_RarityMaterial);
        }
    }
}
