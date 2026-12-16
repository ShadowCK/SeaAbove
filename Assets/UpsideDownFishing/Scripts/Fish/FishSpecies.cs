using System.Collections.Generic;
using UnityEngine;

namespace UpsideDownFishing
{
    public enum Rarity { Common, Uncommon, Rare, Legendary }
    public enum BodyShape { Classic, Round, Eel, Ray, Whale }

    /// <summary>Static data for one fish species. All species are original designs for this game.</summary>
    public class FishSpecies
    {
        public string id;
        public string englishName;
        public string chineseName;
        /// <summary>Name shown to players, in the current language.</summary>
        public string displayName => Loc.T(englishName, chineseName);
        public Rarity rarity;
        public BodyShape shape;
        public Color topColor, bellyColor, finColor;
        public Color emission = Color.black;
        public float length = 0.3f;      // metres
        public float swimSpeed = 0.35f;
        public float strength = 0.5f;    // pull force 0..1+
        public float stamina = 4f;       // seconds of full-tension fighting to tire it out
        public float spawnWeight = 1f;
        public int coins = 10;
        public int unlockAfterCatches;   // total catches before it starts spawning
        public int minRodTier;           // rod tier needed to attract it
        /// <summary>Beginner fish: bites quickly, keeps biting after a missed strike, fights
        /// briefly and gently and hardly ever throws the hook or snaps the line.</summary>
        public bool beginner;
        /// <summary>0..1 fight difficulty: bite window, snap grace, move speed, hook loss, hints (see FishFight.DifficultyOf).</summary>
        public float difficulty;
        public string descriptionEn, descriptionZh;
        public string description => Loc.T(descriptionEn, descriptionZh);
        public string tankNoteEn, tankNoteZh;
        public string tankNote => Loc.T(tankNoteEn, tankNoteZh);

        public static readonly List<FishSpecies> All = new List<FishSpecies>
        {
            new FishSpecies { id = "mochi_fish", englishName = "Mochi Fish", chineseName = "麻薯鱼", rarity = Rarity.Common, shape = BodyShape.Round,
                topColor = new Color(1f, 0.72f, 0.68f), bellyColor = new Color(1f, 0.96f, 0.9f), finColor = new Color(0.55f, 0.9f, 0.9f),
                length = 0.2f, swimSpeed = 0.3f, strength = 0.18f, stamina = 1.5f, spawnWeight = 8, coins = 3, beginner = true,
                descriptionEn = "Round, slow and always hungry. Once it bites, it never lets go. A beginner's best friend.",
                descriptionZh = "圆滚滚、慢吞吞，永远吃不饱。一旦咬钩就绝不松口，是新手最好的朋友。",
                tankNoteEn = "Round, slow, and always hungry.", tankNoteZh = "圆滚滚、慢吞吞，永远吃不饱。" },
            new FishSpecies { id = "bubble_guppy", englishName = "Bubble Guppy", chineseName = "泡泡孔雀鱼", rarity = Rarity.Common, difficulty = 0.2f, shape = BodyShape.Classic,
                topColor = new Color(1f, 0.55f, 0.2f), bellyColor = new Color(1f, 0.9f, 0.6f), finColor = new Color(1f, 0.35f, 0.4f),
                length = 0.22f, swimSpeed = 0.45f, strength = 0.35f, stamina = 2.5f, spawnWeight = 10, coins = 5,
                descriptionEn = "Blows heart-shaped bubbles and loves to circle the ceiling lights.",
                descriptionZh = "会吐爱心形状的泡泡，最喜欢绕着天花板的灯打转。",
                tankNoteEn = "Blows heart-shaped bubbles.", tankNoteZh = "会吐出爱心形状的泡泡。" },
            new FishSpecies { id = "cloud_minnow", englishName = "Cloud Minnow", chineseName = "云朵小鱼", rarity = Rarity.Common, difficulty = 0.25f, shape = BodyShape.Classic,
                topColor = new Color(0.55f, 0.8f, 1f), bellyColor = Color.white, finColor = new Color(0.85f, 0.95f, 1f),
                length = 0.18f, swimSpeed = 0.55f, strength = 0.3f, stamina = 2f, spawnWeight = 10, coins = 5,
                descriptionEn = "A little puff of cloud. Once caught, it drifts lazily around the room.",
                descriptionZh = "一小团软软的云。钓上来以后，会在房间里懒洋洋地飘来飘去。",
                tankNoteEn = "Drifts like a little cloud.", tankNoteZh = "像一小团云一样慢悠悠地飘。" },
            new FishSpecies { id = "lantern_puff", englishName = "Lantern Puff", chineseName = "灯笼河豚", rarity = Rarity.Uncommon, difficulty = 0.45f, shape = BodyShape.Round,
                topColor = new Color(1f, 0.85f, 0.25f), bellyColor = new Color(1f, 0.98f, 0.8f), finColor = new Color(1f, 0.6f, 0.2f), emission = new Color(0.25f, 0.18f, 0.02f),
                length = 0.26f, swimSpeed = 0.25f, strength = 0.5f, stamina = 4f, spawnWeight = 5, coins = 15, unlockAfterCatches = 3,
                descriptionEn = "Glows warm from the inside and puffs up with a pop when pulled from the water.",
                descriptionZh = "身体里透出暖暖的光，被拉出水面时会“啵”地一下鼓起来。",
                tankNoteEn = "Glows like a tiny lantern.", tankNoteZh = "像一盏小灯笼，透着暖暖的光。" },
            new FishSpecies { id = "ribbon_eel", englishName = "Ribbon Eel", chineseName = "缎带鳗", rarity = Rarity.Uncommon, difficulty = 0.55f, shape = BodyShape.Eel,
                topColor = new Color(0.65f, 0.4f, 1f), bellyColor = new Color(1f, 0.75f, 0.95f), finColor = new Color(1f, 0.5f, 0.85f),
                length = 0.6f, swimSpeed = 0.4f, strength = 0.65f, stamina = 5f, spawnWeight = 4, coins = 20, unlockAfterCatches = 5,
                descriptionEn = "Swims like a silk ribbon, tying itself into bows.",
                descriptionZh = "游起来像一条丝带，还会把自己打成蝴蝶结。",
                tankNoteEn = "Ties itself into ribbon bows.", tankNoteZh = "游着游着就把自己打成了蝴蝶结。" },
            new FishSpecies { id = "moon_koi", englishName = "Moon Koi", chineseName = "月光锦鲤", rarity = Rarity.Rare, difficulty = 0.7f, shape = BodyShape.Classic,
                topColor = new Color(1f, 0.97f, 0.92f), bellyColor = new Color(1f, 0.6f, 0.55f), finColor = new Color(1f, 0.85f, 0.85f), emission = new Color(0.08f, 0.08f, 0.1f),
                length = 0.42f, swimSpeed = 0.3f, strength = 0.75f, stamina = 6f, spawnWeight = 2, coins = 50, unlockAfterCatches = 8, minRodTier = 1,
                descriptionEn = "Only found in upside-down waters. Legend says it brings good luck.",
                descriptionZh = "只在颠倒的水域里才能找到。传说它会带来好运。",
                tankNoteEn = "Legend says it brings good luck.", tankNoteZh = "传说它会带来好运。" },
            new FishSpecies { id = "starlight_ray", englishName = "Starlight Ray", chineseName = "星光鳐", rarity = Rarity.Rare, difficulty = 0.85f, shape = BodyShape.Ray,
                topColor = new Color(0.15f, 0.2f, 0.55f), bellyColor = new Color(0.7f, 0.85f, 1f), finColor = new Color(0.3f, 0.45f, 0.95f), emission = new Color(0.05f, 0.1f, 0.25f),
                length = 0.5f, swimSpeed = 0.35f, strength = 0.85f, stamina = 7f, spawnWeight = 1.5f, coins = 70, unlockAfterCatches = 12, minRodTier = 1,
                descriptionEn = "Its back is covered in stars. Floating in your room, it looks like a tiny night sky.",
                descriptionZh = "背上缀满了星星。漂浮在你的房间里，就像一小片夜空。",
                tankNoteEn = "Carries a little night sky on its back.", tankNoteZh = "背上驮着一小片星空。" },
            new FishSpecies { id = "crystal_whalelet", englishName = "Crystal Whalelet", chineseName = "水晶小鲸", rarity = Rarity.Legendary, difficulty = 1f, shape = BodyShape.Whale,
                topColor = new Color(0.4f, 0.95f, 0.95f), bellyColor = new Color(0.9f, 1f, 1f), finColor = new Color(0.55f, 1f, 0.9f), emission = new Color(0.05f, 0.2f, 0.2f),
                length = 0.8f, swimSpeed = 0.2f, strength = 1.0f, stamina = 10f, spawnWeight = 0.5f, coins = 200, unlockAfterCatches = 20, minRodTier = 2,
                descriptionEn = "Guardian of the sea above. Extremely rare.",
                descriptionZh = "头顶之海的守护者，极其罕见。",
                tankNoteEn = "Guardian of the sea above.", tankNoteZh = "头顶之海的小小守护者。" },
        };

        public static FishSpecies Get(string id) => All.Find(s => s.id == id);

        public static Color RarityColor(Rarity r) => r switch
        {
            Rarity.Common => new Color(0.85f, 0.9f, 0.95f),
            Rarity.Uncommon => new Color(0.45f, 1f, 0.55f),
            Rarity.Rare => new Color(0.4f, 0.7f, 1f),
            _ => new Color(1f, 0.75f, 0.2f),
        };

        public static string RarityName(Rarity r) => r switch
        {
            Rarity.Common => Loc.T("Common", "普通"), Rarity.Uncommon => Loc.T("Uncommon", "少见"),
            Rarity.Rare => Loc.T("Rare", "稀有"), _ => Loc.T("Legendary", "传说"),
        };
    }
}
