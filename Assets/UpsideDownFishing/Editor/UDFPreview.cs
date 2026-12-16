using System.IO;
using UnityEditor;
using UnityEngine;

namespace UpsideDownFishing.EditorTools
{
    /// <summary>-batchmode previews of runtime-built UI, rendered off-screen to Logs/ (no headset needed).</summary>
    public static class UDFPreview
    {
        /// <summary>The fish log with sample progress, in English and Chinese: Logs/fishlog_en.png, Logs/fishlog_zh.png.</summary>
        public static void FishLogBatch()
        {
            var saved = Loc.Current;
            try
            {
                Render(Language.English, 5, "Logs/fishlog_en.png");    // details of a caught fish
                Render(Language.Chinese, 6, "Logs/fishlog_zh.png");    // details of a missing one
                EditorApplication.Exit(0);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
            finally { Loc.Set(saved); }
        }

        /// <summary>The left-controller "Y Fish Log" tag and a NEW catch card: Logs/hudtag_en.png, Logs/hudtag_zh.png.</summary>
        public static void HudTagBatch()
        {
            var saved = Loc.Current;
            try
            {
                foreach (var lang in new[] { Language.English, Language.Chinese })
                {
                    Loc.Set(lang);
                    var root = new GameObject("Root").transform;
                    var hudGo = new GameObject("HUD"); hudGo.transform.SetParent(root, false);
                    var hud = hudGo.AddComponent<GameHUD>();
                    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    typeof(GameHUD).GetField("m_Font", flags).SetValue(hud, Loc.Font);
                    typeof(GameHUD).GetMethod("BuildBookTag", flags).Invoke(hud, null);
                    var tag = (Transform)typeof(GameHUD).GetField("m_TagRoot", flags).GetValue(hud);
                    tag.gameObject.SetActive(true);
                    tag.localScale = Vector3.one * 2f;   // 2x so it reads at the card's scale
                    tag.position = new Vector3(0f, 0.2f, 0f);

                    typeof(GameHUD).GetMethod("BuildCatchCard", flags).Invoke(hud, null);
                    var card = (Transform)typeof(GameHUD).GetField("m_CardRoot", flags).GetValue(hud);
                    card.gameObject.SetActive(true);
                    typeof(GameHUD).GetMethod("SetCatchCardContent", flags).Invoke(hud, new object[] { FishSpecies.Get("moon_koi"), true });
                    card.position = new Vector3(0f, -0.07f, 0f);
                    Shoot(0.3f, new Vector3(0f, 0.03f, -1f), 1000, 1000, lang == Language.English ? "Logs/hudtag_en.png" : "Logs/hudtag_zh.png");
                    Object.DestroyImmediate(root.gameObject);
                }
                EditorApplication.Exit(0);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
            finally { Loc.Set(saved); }
        }

        static void Shoot(float orthoSize, Vector3 camPos, int wd, int ht, string path)
        {
            var cg = new GameObject("Cam"); var cam = cg.AddComponent<Camera>();
            cam.orthographic = true; cam.orthographicSize = orthoSize;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.6f, 0.66f, 1f);
            cam.nearClipPlane = 0.01f; cam.farClipPlane = 5f;
            cg.transform.position = camPos;
            var rt = new RenderTexture(wd, ht, 24) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.aspect = (float)wd / ht;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(wd, ht, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, wd, ht), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex); rt.Release(); Object.DestroyImmediate(cg);
        }

        static void Render(Language lang, int entry, string path)
        {
            Loc.Set(lang);
            var cmGo = new GameObject("Collection");
            var cm = cmGo.AddComponent<CollectionManager>();
            cm.Load();   // (Awake does not run in edit mode)
            var d = cm.Data;
            d.caught.Clear(); d.unlockedDecor.Clear();
            void Add(string id, int n, float big) => d.caught.Add(new CollectionManager.Entry { id = id, count = n, biggest = big });
            Add("mochi_fish", 5, 0.23f); Add("bubble_guppy", 3, 0.25f); Add("cloud_minnow", 2, 0.2f);
            Add("lantern_puff", 1, 0.29f); Add("moon_koi", 1, 0.46f);
            d.coins = 236; d.totalCatches = 12; d.rodTier = 1;
            d.unlockedDecor.Add("jelly_lantern"); d.unlockedDecor.Add("bubble_ring");

            var root = new GameObject("BookRoot").transform;
            var book = CollectionBook.Create(root, cm, Loc.Font);
            book.PreviewFrame(entry);

            var lg = new GameObject("Light"); var l = lg.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.1f;
            lg.transform.rotation = Quaternion.LookRotation(new Vector3(0.3f, -0.5f, 1f));
            var cg = new GameObject("Cam"); var cam = cg.AddComponent<Camera>();
            cam.orthographic = true; cam.orthographicSize = 0.165f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.6f, 0.66f, 1f);
            cam.nearClipPlane = 0.01f; cam.farClipPlane = 5f;
            cg.transform.position = new Vector3(0.11f, -0.005f, -1f);
            cg.transform.rotation = Quaternion.identity;
            const int Wd = 1600, Ht = 800;
            var rt = new RenderTexture(Wd, Ht, 24) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.aspect = (float)Wd / Ht;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(Wd, Ht, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Wd, Ht), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex); rt.Release();
            Object.DestroyImmediate(cg); Object.DestroyImmediate(lg); Object.DestroyImmediate(root.gameObject); Object.DestroyImmediate(cmGo);
        }
    }
}
