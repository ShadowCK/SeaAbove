using System;
using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;

namespace UpsideDownFishing.EditorTools
{
    /// <summary>
    /// Binds Sea Above's layered artwork into Unity's Android Legacy, Round, Adaptive, and Default
    /// PlayerSettings icon slots without touching Assets/Plugins/Android/SeaAboveIcon.androidlib
    /// (which supplies the PICO OS 6 3-layer Spatial Launcher icon and SDF maps).
    /// </summary>
    public static class UDFAppIconSetup
    {
        private const string CompositeIconPath = "Assets/UpsideDownFishing/Art/AppIcon/Layered/composite.png";
        private const string FallbackFlatIconPath = "Assets/UpsideDownFishing/Art/AppIcon/AppIcon.png";
        private const string AdaptiveBgPath = "Assets/UpsideDownFishing/Art/AppIcon/Layered/layer0_background.png";
        private const string AdaptiveFgPath = "Assets/UpsideDownFishing/Art/AppIcon/AppIcon_AdaptiveFg.png";
        private const string Layer1TitlePath = "Assets/UpsideDownFishing/Art/AppIcon/Layered/layer1_title.png";
        private const string Layer2FishRodPath = "Assets/UpsideDownFishing/Art/AppIcon/Layered/layer2_fish_rod.png";

        [MenuItem("UpsideDownFishing/Bind Android Adaptive & Legacy Icons", priority = 25)]
        public static void BindIconsMenu()
        {
            EnsureAdaptiveIcons();
        }

        /// <summary>Entry point for -batchmode -executeMethod UpsideDownFishing.EditorTools.UDFAppIconSetup.ApplyAdaptiveIconsBatch.</summary>
        public static void ApplyAdaptiveIconsBatch()
        {
            try
            {
                bool ok = EnsureAdaptiveIcons();
                EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Ensures Unity Android Default, Legacy, Round, and Adaptive icon slots are populated
        /// from the layered artwork under Assets/UpsideDownFishing/Art/AppIcon/.
        /// Preserves Assets/Plugins/Android/SeaAboveIcon.androidlib and AndroidManifest untouched.
        /// </summary>
        public static bool EnsureAdaptiveIcons()
        {
            string flatPath = File.Exists(CompositeIconPath) ? CompositeIconPath : FallbackFlatIconPath;
            if (!File.Exists(flatPath))
            {
                Debug.LogWarning($"[UDFAppIconSetup] Flat app icon not found at '{CompositeIconPath}' or '{FallbackFlatIconPath}'.");
                return false;
            }

            if (!File.Exists(AdaptiveBgPath))
            {
                Debug.LogWarning($"[UDFAppIconSetup] Adaptive background layer not found at '{AdaptiveBgPath}'.");
                return false;
            }

            if (!File.Exists(AdaptiveFgPath))
            {
                if (!TryGenerateAdaptiveForeground())
                {
                    Debug.LogWarning($"[UDFAppIconSetup] Adaptive foreground missing and could not be generated at '{AdaptiveFgPath}'.");
                    return false;
                }
            }

            ConfigureIconImporter(flatPath, isAlphaTransparent: false);
            ConfigureIconImporter(AdaptiveBgPath, isAlphaTransparent: false);
            ConfigureIconImporter(AdaptiveFgPath, isAlphaTransparent: true);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            Texture2D flatTex = AssetDatabase.LoadAssetAtPath<Texture2D>(flatPath);
            Texture2D bgTex = AssetDatabase.LoadAssetAtPath<Texture2D>(AdaptiveBgPath);
            Texture2D fgTex = AssetDatabase.LoadAssetAtPath<Texture2D>(AdaptiveFgPath);

            if (flatTex == null || bgTex == null || fgTex == null)
            {
                Debug.LogError($"[UDFAppIconSetup] Failed to load icon textures (flat={flatTex != null}, bg={bgTex != null}, fg={fgTex != null}).");
                return false;
            }

            // Default fallback icon
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { flatTex }, IconKind.Any);

            // Android Application icons (all DPI slots)
            int[] appSizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Android, IconKind.Application);
            if (appSizes != null && appSizes.Length > 0)
            {
                Texture2D[] icons = new Texture2D[appSizes.Length];
                for (int i = 0; i < icons.Length; i++) icons[i] = flatTex;
                PlayerSettings.SetIcons(NamedBuildTarget.Android, icons, IconKind.Application);
            }

            // Android Legacy icons
            PlatformIcon[] legacyIcons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Legacy);
            for (int i = 0; i < legacyIcons.Length; i++)
                legacyIcons[i].SetTexture(flatTex, 0);
            PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Legacy, legacyIcons);

            // Android Round icons
            PlatformIcon[] roundIcons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Round);
            for (int i = 0; i < roundIcons.Length; i++)
                roundIcons[i].SetTexture(flatTex, 0);
            PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Round, roundIcons);

            // Android Adaptive icons (Layer 0 = Background, Layer 1 = Foreground)
            PlatformIcon[] adaptiveIcons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive);
            for (int i = 0; i < adaptiveIcons.Length; i++)
                adaptiveIcons[i].SetTextures(bgTex, fgTex);
            PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive, adaptiveIcons);

            AssetDatabase.SaveAssets();
            Debug.Log($"[UDFAppIconSetup] Bound Android Legacy ({legacyIcons.Length}), Round ({roundIcons.Length}), and Adaptive ({adaptiveIcons.Length}) icons using '{flatPath}', '{AdaptiveBgPath}', '{AdaptiveFgPath}'.");
            return true;
        }

        private static bool TryGenerateAdaptiveForeground()
        {
            if (!File.Exists(Layer1TitlePath) || !File.Exists(Layer2FishRodPath))
                return false;

            ConfigureIconImporter(Layer1TitlePath, isAlphaTransparent: true);
            ConfigureIconImporter(Layer2FishRodPath, isAlphaTransparent: true);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            Texture2D layer1 = AssetDatabase.LoadAssetAtPath<Texture2D>(Layer1TitlePath);
            Texture2D layer2 = AssetDatabase.LoadAssetAtPath<Texture2D>(Layer2FishRodPath);
            if (layer1 == null || layer2 == null || layer1.width != layer2.width || layer1.height != layer2.height)
                return false;

            Color[] p1 = layer1.GetPixels();
            Color[] p2 = layer2.GetPixels();
            Color[] dst = new Color[p1.Length];

            for (int i = 0; i < dst.Length; i++)
            {
                Color b = p1[i];
                Color t = p2[i];
                float a = t.a + b.a * (1f - t.a);
                if (a <= 1e-6f)
                {
                    dst[i] = Color.clear;
                }
                else
                {
                    float r = (t.r * t.a + b.r * b.a * (1f - t.a)) / a;
                    float g = (t.g * t.a + b.g * b.a * (1f - t.a)) / a;
                    float bl = (t.b * t.a + b.b * b.a * (1f - t.a)) / a;
                    dst[i] = new Color(r, g, bl, a);
                }
            }

            Texture2D composed = new Texture2D(layer1.width, layer1.height, TextureFormat.RGBA32, false);
            try
            {
                composed.SetPixels(dst);
                composed.Apply();
                File.WriteAllBytes(AdaptiveFgPath, composed.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(composed);
            }

            AssetDatabase.ImportAsset(AdaptiveFgPath, ImportAssetOptions.ForceSynchronousImport);
            return File.Exists(AdaptiveFgPath);
        }

        private static void ConfigureIconImporter(string assetPath, bool isAlphaTransparent)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[UDFAppIconSetup] TextureImporter not found for '{assetPath}'.");
                return;
            }

            bool changed = false;
            if (importer.textureType != TextureImporterType.Default) { importer.textureType = TextureImporterType.Default; changed = true; }
            if (!importer.sRGBTexture) { importer.sRGBTexture = true; changed = true; }
            if (importer.npotScale != TextureImporterNPOTScale.None) { importer.npotScale = TextureImporterNPOTScale.None; changed = true; }
            if (importer.maxTextureSize != 1024) { importer.maxTextureSize = 1024; changed = true; }
            if (!importer.isReadable) { importer.isReadable = true; changed = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; changed = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; changed = true; }
            if (importer.alphaIsTransparency != isAlphaTransparent) { importer.alphaIsTransparency = isAlphaTransparent; changed = true; }

            if (changed)
                importer.SaveAndReimport();
        }
    }
}
