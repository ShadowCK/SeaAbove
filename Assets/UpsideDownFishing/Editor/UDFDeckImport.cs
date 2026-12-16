using System.Linq;
using UnityEditor;
using UnityEngine;

namespace UpsideDownFishing.EditorTools
{
    /// <summary>Imports the custom oak deck with an opaque mobile PBR material.</summary>
    public static class UDFDeckImport
    {
        public const string DeckDir = "Assets/UpsideDownFishing/Resources/UDF/Models/Deck";
        const string ModelPath = DeckDir + "/WoodenDeck_CustomOak.obj";
        const string MaterialPath = DeckDir + "/WoodenDeck_CustomOak.mat";

        [MenuItem("UpsideDownFishing/Import Wooden Deck Model", priority = 47)]
        public static void ImportMenu() => Debug.Log(Import());

        static Texture2D ImportTexture(string name, bool normal, bool srgb, bool alpha)
        {
            string path = DeckDir + "/" + name + ".png";
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = srgb;
            importer.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = false; // Packed alpha is smoothness, not transparency.
            importer.maxTextureSize = 1024;
            importer.mipmapEnabled = true;
            importer.isReadable = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.anisoLevel = 4;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android", overridden = true, maxTextureSize = 1024,
                format = TextureImporterFormat.ASTC_6x6
            });
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        public static string Import()
        {
            var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (importer == null || shader == null) return "Wooden deck model or URP Lit shader missing";
            var color = ImportTexture("WoodenDeck_WeatheredBaseColor", false, true, false);
            var normal = ImportTexture("WoodenDeck_Normal", true, false, false);
            var metallicSmoothness = ImportTexture("WoodenDeck_MetallicSmoothness", false, false, true);
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null) { material = new Material(shader); AssetDatabase.CreateAsset(material, MaterialPath); }
            Undo.RecordObject(material, "Configure wooden deck PBR material");
            material.shader = shader;
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BaseMap", color);
            material.SetTexture("_BumpMap", normal);
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_MetallicGlossMap", metallicSmoothness);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", 0.72f); // Preserve the map's variation with a drier finish.
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            material.SetFloat("_Surface", 0f);
            material.SetColor("_EmissionColor", Color.black);
            material.DisableKeyword("_EMISSION");
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);

            importer.globalScale = 1f;
            importer.isReadable = true; // TackleModels bakes and fits this mesh once at runtime.
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.SaveAndReimport();
            foreach (var source in AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Material>())
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source.name), material);
            importer.SaveAndReimport();
            return "Wooden deck PBR imported: opaque URP Lit, 1K ASTC textures, normal and packed smoothness";
        }
    }
}
