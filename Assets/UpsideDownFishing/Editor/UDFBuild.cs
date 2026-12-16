using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace UpsideDownFishing.EditorTools
{
    /// <summary>Android APK build entry points (menu + -executeMethod).</summary>
    public static class UDFBuild
    {
        public const string ApkPath = "Builds/Android/SeaAbove.apk";
        public const string BundleVersion = "0.4.1";
        public const int BundleVersionCode = 5;

        [MenuItem("UpsideDownFishing/Build Android APK (Development)", priority = 20)]
        public static void BuildDevelopmentMenu() => Build(true);

        [MenuItem("UpsideDownFishing/Build Android APK (Release)", priority = 21)]
        public static void BuildReleaseMenu() => Build(false);

        public static void BuildBatch()
        {
            var r = Build(true);
            EditorApplication.Exit(r == BuildResult.Succeeded ? 0 : 1);
        }

        public static void BuildBatchRelease()
        {
            var r = Build(false);
            EditorApplication.Exit(r == BuildResult.Succeeded ? 0 : 1);
        }

        public static BuildResult Build(bool development)
        {
            EnforceBuildSettings();

            string apkDir = Path.GetDirectoryName(ApkPath);
            if (!string.IsNullOrEmpty(apkDir))
                Directory.CreateDirectory(apkDir);

            string prevKeystoreName = PlayerSettings.Android.keystoreName;
            string prevKeyaliasName = PlayerSettings.Android.keyaliasName;

            if (development)
            {
                PlayerSettings.Android.useCustomKeystore = false; // debug key: no passwords needed
            }
            else if (!ApplyReleaseSigning())
            {
                return BuildResult.Failed;
            }

            BuildReport report;
            try
            {
                var opts = new BuildPlayerOptions
                {
                    scenes = new[] { UDFProjectSetup.MainScene },
                    locationPathName = ApkPath,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = development ? BuildOptions.Development : BuildOptions.None,
                };
                report = BuildPipeline.BuildPlayer(opts);
            }
            finally
            {
                // Always clear signing credentials and reset custom keystore flag so secrets never leak into ProjectSettings.asset.
                PlayerSettings.Android.keystorePass = string.Empty;
                PlayerSettings.Android.keyaliasPass = string.Empty;
                PlayerSettings.Android.useCustomKeystore = false;
                PlayerSettings.Android.keystoreName = prevKeystoreName;
                PlayerSettings.Android.keyaliasName = prevKeyaliasName;
                AssetDatabase.SaveAssets();
            }

            var s = report.summary;
            string msg = $"{s.result} errors={s.totalErrors} warnings={s.totalWarnings} time={s.totalTime} size={s.totalSize / (1024 * 1024)}MB path={Path.GetFullPath(ApkPath)}";
            Debug.Log("[UDFBuild] " + msg);
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/udf_build.txt", msg);
            return s.result;
        }

        /// <summary>Hard-enforces release splash policy, versioning, ARM64 IL2CPP, and Android adaptive/legacy icon bindings.</summary>
        public static void EnforceBuildSettings()
        {
            // Keep Unity splash disabled even if PICO Portal or template settings attempt to re-enable it.
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SplashScreen.showUnityLogo = false;

            PlayerSettings.bundleVersion = BundleVersion;
            PlayerSettings.Android.bundleVersionCode = BundleVersionCode;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);

            UDFAppIconSetup.EnsureAdaptiveIcons();
            RefreshPicoSystemSplash();
        }

        /// <summary>
        /// PXR_Settings only caches the splash PNG path in OnValidate (non-serialized), and the build reads that cache
        /// to emit pvr.app.splash. Re-run OnValidate so the system splash (SeaAboveSplash.png) is always packaged.
        /// </summary>
        static void RefreshPicoSystemSplash()
        {
            var pxr = AssetDatabase.LoadMainAssetAtPath("Assets/XR/Settings/PXR_Settings.asset");
            if (pxr == null) return;
            var onValidate = pxr.GetType().GetMethod("OnValidate",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            onValidate?.Invoke(pxr, null);
        }

        /// <summary>Loads the release key from Keystore/signing.properties (git-ignored; passwords are never logged or stored in ProjectSettings).</summary>
        static bool ApplyReleaseSigning()
        {
            const string propsPath = "Keystore/signing.properties";
            if (!File.Exists(propsPath))
            {
                Debug.LogError($"[UDFBuild] Release signing file not found: {propsPath}");
                return false;
            }

            var p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawLine in File.ReadAllLines(propsPath))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#"))
                    continue;
                int i = line.IndexOf('=');
                if (i > 0)
                    p[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }

            if (!p.TryGetValue("keystore", out string keystore) ||
                !p.TryGetValue("storepass", out string storepass) ||
                !p.TryGetValue("alias", out string alias) ||
                !p.TryGetValue("keypass", out string keypass) ||
                string.IsNullOrWhiteSpace(keystore) ||
                string.IsNullOrWhiteSpace(storepass) ||
                string.IsNullOrWhiteSpace(alias) ||
                string.IsNullOrWhiteSpace(keypass))
            {
                Debug.LogError("[UDFBuild] Keystore/signing.properties is missing one or more required keys (keystore, storepass, alias, keypass).");
                return false;
            }

            if (!File.Exists(keystore))
            {
                Debug.LogError($"[UDFBuild] Release keystore file not found at '{keystore}'.");
                return false;
            }

            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = keystore;
            PlayerSettings.Android.keystorePass = storepass;
            PlayerSettings.Android.keyaliasName = alias;
            PlayerSettings.Android.keyaliasPass = keypass;
            return true;
        }
    }
}
