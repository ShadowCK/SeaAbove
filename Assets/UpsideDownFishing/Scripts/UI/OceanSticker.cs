using UnityEngine;

namespace UpsideDownFishing
{
    internal static class OceanSticker
    {
        internal static readonly Color Ink = new Color32(22, 37, 68, 255);
        internal static readonly Color Cream = new Color32(255, 241, 208, 255);
        internal static readonly Color Mint = new Color32(157, 228, 216, 255);
        internal static readonly Color Teal = new Color32(78, 200, 188, 255);
        internal static readonly Color Yellow = new Color32(255, 198, 57, 255);
        internal static readonly Color Coral = new Color32(255, 128, 103, 255);

        internal static MeshRenderer Frame(string name, Transform parent, Vector2 center, float width,
            float height, float radius, Color fill, float edge, int order)
        {
            CollectionBook.Panel(name + "Paper", parent, center, width + edge * 2, height + edge * 2,
                radius + edge, Cream, 0.006f, order);
            CollectionBook.Panel(name + "Ink", parent, center, width, height, radius, Ink, 0.005f, order + 1);
            return CollectionBook.Panel(name, parent, center, width - edge, height - edge,
                radius - edge * 0.5f, fill, 0.004f, order + 2).GetComponent<MeshRenderer>();
        }
    }
}
