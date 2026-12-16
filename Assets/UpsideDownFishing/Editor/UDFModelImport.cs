using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace UpsideDownFishing.EditorTools
{
    /// <summary>
    /// Prepares Tripo-generated FBX models dropped into Resources/UDF/Models/Seabed:
    /// extracts the embedded textures (1024 max for mobile), and gives each model a
    /// UDF/Underwater material (albedo + normal map) so it gets sea fog and caustics.
    /// </summary>
    public static class UDFModelImport
    {
        public const string SeabedDir = "Assets/UpsideDownFishing/Resources/UDF/Models/Seabed";

        public const string FishDir = "Assets/UpsideDownFishing/Resources/UDF/Models/Fish";

        [MenuItem("UpsideDownFishing/Import Seabed Models", priority = 40)]
        public static void ImportSeabedMenu() => Debug.Log(ImportSeabed());

        [MenuItem("UpsideDownFishing/Import Fish Models", priority = 41)]
        public static void ImportFishMenu() => Debug.Log(ImportFish());

        public static string ImportSeabed() => ImportFolder(SeabedDir, false);

        public const string RodFbx = "Assets/UpsideDownFishing/Resources/UDF/Models/FishingRod.fbx";

        [MenuItem("UpsideDownFishing/Recolor Rod (navy + gold)", priority = 43)]
        public static void RecolorRodMenu() => Debug.Log(RecolorRod());

        /// <summary>
        /// Art direction: glossy navy rod/reel with gold trim. Recolours the scanned rod's
        /// albedo: dark, unsaturated parts (black anodised metal, rubber) become navy; cork,
        /// silver and existing gold details are kept. Writes FishingRod_BaseColor_Navy.png.
        /// </summary>
        public static string RecolorRod()
        {
            string dir = Path.GetDirectoryName(RodFbx).Replace('\\', '/');
            string texDir = dir + "/FishingRodTextures";
            string src = texDir + "/tripo_model_basecolor.jpg";
            string dst = texDir + "/FishingRod_BaseColor_Navy.png";
            if (!File.Exists(src)) return "missing " + src;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(File.ReadAllBytes(src));
            var px = tex.GetPixels();
            var navy = new Color(0.07f, 0.13f, 0.45f);
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b)), mn = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                float sat = mx > 1e-3f ? (mx - mn) / mx : 0f;
                float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                // weight: dark & grey -> navy; saturated (cork, gold) and bright (silver) stay
                float w = Mathf.Clamp01((0.5f - lum) / 0.25f) * Mathf.Clamp01((0.4f - sat) / 0.2f);
                var target = navy * (0.55f + lum * 2.4f);
                target.a = c.a;
                px[i] = Color.Lerp(c, target, w * 0.9f);
            }
            tex.SetPixels(px); tex.Apply();
            File.WriteAllBytes(dst, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(dst);
            var ti = (TextureImporter)AssetImporter.GetAtPath(dst);
            ti.sRGBTexture = true; ti.maxTextureSize = 1024; ti.mipmapEnabled = true; ti.SaveAndReimport();

            var mat = AssetDatabase.LoadAssetAtPath<Material>(dir + "/FishingRod.mat");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dst));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texDir + "/tripo_model_normal.jpg"));
            mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texDir + "/FishingRod_MetallicSmoothness.png"));
            EditorUtility.SetDirty(mat);
            // make sure the FBX's embedded material still maps to FishingRod.mat
            var imp = (ModelImporter)AssetImporter.GetAtPath(RodFbx);
            foreach (var m in AssetDatabase.LoadAllAssetsAtPath(RodFbx).OfType<Material>().Where(m => m != mat).ToList())
                imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.name), mat);
            imp.SaveAndReimport();
            AssetDatabase.SaveAssets();
            return "recoloured -> " + dst;
        }

        [MenuItem("UpsideDownFishing/Import Rod Model", priority = 42)]
        public static void ImportRodMenu() => Debug.Log(ImportRod());

        /// <summary>
        /// The Tripo rod (grip + reel seat + reel; the blank is procedural): extract textures,
        /// pack metallic (R) + smoothness (A) for URP Lit, point FishingRod.mat at them.
        /// </summary>
        public static string ImportRod()
        {
            string dir = Path.GetDirectoryName(RodFbx).Replace('\\', '/');
            string texDir = dir + "/FishingRodTextures";
            if (!AssetDatabase.IsValidFolder(texDir)) AssetDatabase.CreateFolder(dir, "FishingRodTextures");
            var imp = (ModelImporter)AssetImporter.GetAtPath(RodFbx);
            imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            imp.materialLocation = ModelImporterMaterialLocation.InPrefab;
            imp.isReadable = true; imp.importAnimation = false; imp.animationType = ModelImporterAnimationType.None;
            imp.ExtractTextures(texDir);
            imp.SaveAndReimport();
            AssetDatabase.Refresh();

            string basePath = null, normPath = null, metPath = null, roughPath = null;
            foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { texDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g); string l = Path.GetFileName(p).ToLowerInvariant();
                if (l.Contains("basecolor")) basePath = p; else if (l.Contains("normal")) normPath = p;
                else if (l.Contains("metallic")) metPath = p; else if (l.Contains("roughness")) roughPath = p;
            }
            string packedPath = texDir + "/FishingRod_MetallicSmoothness.png";
            if (metPath != null && roughPath != null)
            {
                var met = new Texture2D(2, 2, TextureFormat.RGBA32, false, true); met.LoadImage(File.ReadAllBytes(metPath));
                var rough = new Texture2D(2, 2, TextureFormat.RGBA32, false, true); rough.LoadImage(File.ReadAllBytes(roughPath));
                const int w = 1024, h = 1024;
                var packed = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                var px = new Color[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                        float m = met.GetPixelBilinear(u, v).r, r = rough.GetPixelBilinear(u, v).g;
                        px[y * w + x] = new Color(m, m, m, 1f - r);
                    }
                packed.SetPixels(px); packed.Apply();
                File.WriteAllBytes(packedPath, packed.EncodeToPNG());
                Object.DestroyImmediate(met); Object.DestroyImmediate(rough); Object.DestroyImmediate(packed);
                AssetDatabase.ImportAsset(packedPath);
                AssetDatabase.DeleteAsset(metPath); AssetDatabase.DeleteAsset(roughPath);
            }
            void SetTex(string p, bool normal, bool srgb)
            {
                if (p == null || AssetImporter.GetAtPath(p) == null) return;
                var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = srgb; ti.maxTextureSize = 1024; ti.mipmapEnabled = true; ti.SaveAndReimport();
            }
            SetTex(packedPath, false, false); SetTex(basePath, false, true); SetTex(normPath, true, false);

            string matPath = dir + "/FishingRod.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, matPath); }
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", basePath != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(basePath) : null);
            mat.SetTexture("_BumpMap", normPath != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(normPath) : null);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(packedPath));
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetFloat("_Metallic", 1f); mat.SetFloat("_Smoothness", 1f);
            EditorUtility.SetDirty(mat);
            foreach (var src in AssetDatabase.LoadAllAssetsAtPath(RodFbx).OfType<Material>().Where(m => m != mat).ToList())
                imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), src.name), mat);
            imp.SaveAndReimport();
            AssetDatabase.SaveAssets();

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(RodFbx);
            var mf = go.GetComponentInChildren<MeshFilter>();
            return $"rod: verts={mf.sharedMesh.vertexCount} readable={mf.sharedMesh.isReadable} mat={go.GetComponentInChildren<Renderer>().sharedMaterial.name} base={basePath} normal={normPath}";
        }

        /// <summary>Fish meshes stay readable: FishModels re-orients and rescales them at runtime.</summary>
        public static string ImportFish() => ImportFolder(FishDir, true);

        public const string TackleDir = "Assets/UpsideDownFishing/Resources/UDF/Models/Tackle";

        [MenuItem("UpsideDownFishing/Import Tackle Models (bobber, lure)", priority = 44)]
        public static void ImportTackleMenu() => Debug.Log(ImportTackle());

        /// <summary>Bobber + lure: same treatment as the fish (readable, double-sided, glossy).</summary>
        public static string ImportTackle() => ImportFolder(TackleDir, true);

        public const string AquariumDir = "Assets/UpsideDownFishing/Resources/UDF/Models/Aquarium";

        [MenuItem("UpsideDownFishing/Import Aquarium Models", priority = 45)]
        public static void ImportAquariumMenu() => Debug.Log(ImportAquarium());

        /// <summary>
        /// Upside-down aquarium: wooden leg + lid-corner plant (live in the room: URP Lit like the rod)
        /// and the decor bed (hangs in the tank water: Underwater shader with caustics). All readable:
        /// Aquarium re-centres / scales / flips them.
        /// </summary>
        public static string ImportAquarium()
        {
            // re-generated models: drop the previously extracted textures so stale ones don't linger
            foreach (var fbx in Directory.GetFiles(AquariumDir, "*.fbx"))
            {
                string texDir = $"{AquariumDir}/{Path.GetFileNameWithoutExtension(fbx)}_Tex";
                if (AssetDatabase.IsValidFolder(texDir)) AssetDatabase.DeleteAsset(texDir);
            }
            // detailed Tripo textures: keep 2048 here (the aquarium is seen up close)
            string log = ImportFolder(AquariumDir, true, 2048);
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            // stand (wood) and vines (leaves) live in the room: URP Lit like the rod
            void ToLit(string name, Color tint, float smoothness, bool twoSided)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"{AquariumDir}/{name}.mat");
                if (mat == null || lit == null) return;
                var albedo = mat.GetTexture("_BaseMap");
                var normal = mat.GetTexture("_BumpMap");
                mat.shader = lit;
                mat.SetColor("_BaseColor", tint);
                mat.SetTexture("_BaseMap", albedo);
                if (normal) { mat.SetTexture("_BumpMap", normal); mat.EnableKeyword("_NORMALMAP"); }
                mat.SetFloat("_Smoothness", smoothness);
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Cull", twoSided ? 0f : 2f);
                mat.doubleSidedGI = twoSided;
                EditorUtility.SetDirty(mat);
            }
            ToLit("AquariumLeg", new Color(0.58f, 0.53f, 0.49f), 0.3f, false);
            ToLit("AquariumPlant", new Color(0.48f, 0.58f, 0.65f), 0.25f, true);
            AssetDatabase.SaveAssets();
            var decor = AssetDatabase.LoadAssetAtPath<Material>(AquariumDir + "/AquariumDecor.mat");
            if (decor != null) { decor.SetFloat("_Caustics", 1.2f); decor.SetFloat("_Smoothness", 0.3f); EditorUtility.SetDirty(decor); AssetDatabase.SaveAssets(); }
            return log;
        }

        public const string GloveDir = "Assets/UpsideDownFishing/Resources/UDF/Models/Glove";
        static readonly string[] GlovePoses = { "GloveOpen", "GloveFist", "GloveCrank", "GloveHold" };

        [MenuItem("UpsideDownFishing/Import Glove Models", priority = 46)]
        public static void ImportGloveMenu() => Debug.Log(ImportGlove());

        /// <summary>Left-hand fishing glove (open + fist poses): readable (GloveModel re-orients them), URP Lit.</summary>
        public static string ImportGlove()
        {
            string log = ImportFolder(GloveDir, true);
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            foreach (var name in GlovePoses)
            {
                if (!File.Exists($"{GloveDir}/{name}.fbx")) continue;
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"{GloveDir}/{name}.mat");
                if (mat == null || lit == null) continue;
                var albedo = mat.GetTexture("_BaseMap");
                var normal = mat.GetTexture("_BumpMap");
                mat.shader = lit;
                mat.SetColor("_BaseColor", Color.white);
                mat.SetTexture("_BaseMap", albedo);
                if (normal) { mat.SetTexture("_BumpMap", normal); mat.EnableKeyword("_NORMALMAP"); }
                mat.SetFloat("_Smoothness", 0.3f);
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_Cull", 2f);
                EditorUtility.SetDirty(mat);
            }
            AssetDatabase.SaveAssets();
            return log;
        }

        /// <summary>-batchmode: import the gloves and render 6 axis views of each to Logs/glove_*.png.</summary>
        public static void GloveBatch()
        {
            try
            {
                Debug.Log(ImportGlove());
                foreach (var name in GlovePoses) if (File.Exists($"{GloveDir}/{name}.fbx")) Debug.Log("[GLOVE] " + BakeGlove(name));
                AssetDatabase.SaveAssets();
                foreach (var name in GlovePoses.Where(n => File.Exists($"{GloveDir}/{n}.fbx")))
                {
                    var baked = AssetDatabase.LoadAssetAtPath<Mesh>($"{GloveDir}/{name}Mesh.asset");
                    RenderViews(baked, AssetDatabase.LoadAssetAtPath<Material>($"{GloveDir}/{name}.mat"), $"Logs/glove_{name}_baked_{System.DateTime.Now:HHmmss}.png", false);
                }
                foreach (var name in new string[0])
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>($"{GloveDir}/{name}.fbx");
                    var mesh = go.GetComponentInChildren<MeshFilter>().sharedMesh;
                    var mat = AssetDatabase.LoadAssetAtPath<Material>($"{GloveDir}/{name}.mat");
                    Debug.Log($"[GLOVE] {name} bounds center={mesh.bounds.center.ToString("F3")} size={mesh.bounds.size.ToString("F3")} childRot={go.GetComponentInChildren<MeshFilter>().transform.localRotation.eulerAngles} childScale={go.GetComponentInChildren<MeshFilter>().transform.localScale}");
                    RenderViews(mesh, mat, $"Logs/glove_{name}.png");
                }
                EditorApplication.Exit(0);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        /// <summary>
        /// Re-orients a Tripo glove into the hand's frame: fingers +Z, back of the hand +Y, thumb +X
        /// (a left hand, palm down), origin in the middle of the palm, ~19 cm long. Uses the albedo
        /// to find the gold cuff (its ring axis = the forearm) and the skin (fingers curl to the palm).
        /// </summary>
        static string BakeGlove(string name)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>($"{GloveDir}/{name}.fbx");
            var src = go.GetComponentInChildren<MeshFilter>().sharedMesh;
            string texPath = Directory.GetFiles($"{GloveDir}/{name}_Tex").First(f => f.ToLowerInvariant().Contains("basecolor") && !f.EndsWith(".meta"));
            var tex = new Texture2D(2, 2);
            tex.LoadImage(File.ReadAllBytes(texPath));
            var v = src.vertices; var uv = src.uv;
            var cuff = new List<Vector3>(); var skin = new List<Vector3>();
            var cuffIdx = new List<int>(); var skinIdx = new List<int>();
            Vector3 all = Vector3.zero;
            for (int i = 0; i < v.Length; i++)
            {
                all += v[i];
                var c = tex.GetPixelBilinear(uv[i].x, uv[i].y);
                Color.RGBToHSV(c, out float h, out float sat, out float val);
                if (h > 0.09f && h < 0.2f && sat > 0.2f && val > 0.5f) { cuff.Add(v[i]); cuffIdx.Add(i); }                       // gold / yellow
                else if ((h < 0.07f || h > 0.95f) && sat > 0.15f && sat < 0.6f && val > 0.55f) { skin.Add(v[i]); skinIdx.Add(i); }   // warm skin
            }
            all /= v.Length;
            Object.DestroyImmediate(tex);
            if (cuff.Count < 50 || skin.Count < 50) return $"{name}: colour split failed cuff={cuff.Count} skin={skin.Count}";
            Vector3 sc = Mean(skin);
            // gold stitching runs along the back of the hand too: the cuff is the yellow farthest from the fingers
            {
                var order = Enumerable.Range(0, cuff.Count).OrderByDescending(k => (cuff[k] - sc).sqrMagnitude).Take(cuff.Count * 2 / 5).ToList();
                cuff = order.Select(k => cuff[k]).ToList();
                cuffIdx = order.Select(k => cuffIdx[k]).ToList();
            }
            Vector3 cc = Mean(cuff);

            // forward: cuff → middle of the hand
            Vector3 F = (all - cc).normalized;
            // width: the back of the hand (glove fabric between the cuff and the knuckles) is broad and flat
            float f0 = v.Min(p => Vector3.Dot(p, F)), f1 = v.Max(p => Vector3.Dot(p, F));
            var mid = new List<Vector3>();
            var cuffSet = new HashSet<int>(cuffIdx); var skinSet = new HashSet<int>(skinIdx);
            for (int i = 0; i < v.Length; i++)
            {
                float t = (Vector3.Dot(v[i], F) - f0) / (f1 - f0);
                if (t > 0.28f && t < 0.55f && !cuffSet.Contains(i) && !skinSet.Contains(i)) mid.Add(v[i]);
            }
            Vector3 mc = Mean(mid);
            Vector3 W = LargestAxisInPlane(mid, mc, F);
            Vector3 U = Vector3.Cross(W, F).normalized;
            // the fingers curl toward the palm: the skin sits on the palm side of the hand's body
            if (Vector3.Dot(sc - mc, U) > 0f) U = -U;
            Vector3 R = Vector3.Cross(U, F).normalized;
            // thumb: the skin nearest the cuff; a left hand (palm down, fingers forward) has it on +X
            var rear = skin.OrderBy(p => Vector3.Dot(p - cc, F)).Take(Mathf.Max(20, skin.Count / 6)).ToList();
            // open hand: the thumb is the skin nearest the cuff; fist: the thumb lies on top of the curled
            // fingers (the highest skin). Both Tripo gloves arrive mirrored in Unity.
            bool thumbLeft = name == "GloveFist"
                ? Vector3.Dot(Mean(skin.OrderByDescending(p => Vector3.Dot(p, U)).Take(skin.Count / 5).ToList()) - all, R) < 0f
                : Vector3.Dot(Mean(rear) - all, R) < 0f;
            // every Tripo glove so far arrives mirrored in Unity (checked on the open + fist poses);
            // the thumb heuristic is only logged as a cross-check
            bool mirror = true;
            // the open hand is nearly flat, so the "skin is on the palm side" test can't tell its sides
            // apart. The current model (Staging/Glove/open6, from the relaxed view of the reference sheet)
            // comes out palm up: turn it over, rotating 180° about the fingers (thumb side and mirroring kept).
            // Checked on the renders: nails + the two straight back stitches on +Y, the palm pad on -Y.
            if (name == "GloveOpen") { U = -U; R = -R; }
            if (thumbLeft != mirror) Debug.LogWarning($"[GLOVE] {name}: thumb heuristic disagrees (thumbLeft={thumbLeft})");
            var rot = Quaternion.Inverse(Quaternion.LookRotation(F, U));

            float minF = float.MaxValue, maxF = float.MinValue;
            foreach (var p in v) { float d = Vector3.Dot(p, F); minF = Mathf.Min(minF, d); maxF = Mathf.Max(maxF, d); }
            float scale = 0.19f / (maxF - minF);

            var nv = new Vector3[v.Length]; var nn = src.normals; var nt = src.tangents;
            var outN = new Vector3[v.Length]; var outT = new Vector4[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 p = rot * (v[i] - all) * scale;
                Vector3 n = rot * nn[i];
                Vector4 t = nt.Length == v.Length ? nt[i] : new Vector4(1, 0, 0, 1);
                Vector3 t3 = rot * new Vector3(t.x, t.y, t.z);
                if (mirror) { p.x = -p.x; n.x = -n.x; t3.x = -t3.x; }
                nv[i] = p; outN[i] = n; outT[i] = new Vector4(t3.x, t3.y, t3.z, mirror ? -t.w : t.w);
            }
            var bb = GeometryUtility.CalculateBounds(nv, Matrix4x4.identity);
            for (int i = 0; i < nv.Length; i++) nv[i] -= bb.center;
            {
                Vector3 c2 = Vector3.zero; foreach (int i in cuffIdx) c2 += nv[i]; c2 /= cuffIdx.Count;
                Vector3 s2 = Vector3.zero; foreach (int i in skinIdx) s2 += nv[i]; s2 /= skinIdx.Count;
                Debug.Log($"[GLOVE] {name} final cuff={c2.ToString("F3")} skin={s2.ToString("F3")} mirror={mirror}");
                var sk = skinIdx.Select(i => nv[i]).ToList();
                var high = sk.OrderByDescending(q => q.y).Take(sk.Count / 5).ToList();
                var rearS = sk.OrderBy(q => q.z).Take(sk.Count / 6).ToList();
                var side = sk.OrderByDescending(q => Mathf.Abs(q.x)).Take(sk.Count / 8).ToList();
                Debug.Log($"[GLOVE] {name} skinX: highY={Mean(high).ToString("F3")} rear={Mean(rearS).ToString("F3")} mostSideways={Mean(side).ToString("F3")} xRange=({sk.Min(q => q.x):F3},{sk.Max(q => q.x):F3})");
            }
            var tris = src.triangles;
            if (mirror) for (int i = 0; i < tris.Length; i += 3) { int k = tris[i + 1]; tris[i + 1] = tris[i + 2]; tris[i + 2] = k; }
            string removed = "";
            var padSpots = new List<Vector3>();   // where the square "nails" were: their texture outline is repainted too
            if (name == "GloveOpen")
            {
                // Tripo stuck small square "nails" onto the palm side of the open glove's fingers as separate
                // pieces: drop the small loose pieces that face the palm (the real nails face the back, +Y)
                tris = DropPalmSidePieces(nv, outN, tris, out int dropped, padSpots);
                // ...except the little finger's, which is fused to the finger: flatten it there
                // (palm-side vertices within 1.3 cm of it; position read off Logs/glove_palm_GloveOpen.png)
                var bump = new Vector3(-0.057f, 0.005f, 0.020f);
                padSpots.Add(bump);
                var mask = new bool[nv.Length];
                int flat = 0;
                for (int i = 0; i < nv.Length; i++)
                {
                    Vector3 d = nv[i] - bump; d.y = 0f;   // (in X/Z)
                    if (d.magnitude < 0.013f && nv[i].y < 0.01f) { mask[i] = true; flat++; }   // (its walls face sideways too)
                }
                SmoothRegion(nv, outN, tris, mask, 150);
                removed = $" droppedPieces={dropped} flattened={flat}";
            }
            var m = new Mesh { name = name + "Mesh" };
            m.indexFormat = v.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.vertices = nv; m.normals = outN; m.tangents = outT; m.uv = uv; m.triangles = tris;
            m.RecalculateBounds();
            string clean = CleanFingerTexture(name, texPath, nv, outN, uv, tris, padSpots);
            string path = $"{GloveDir}/{name}Mesh.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return $"{name}:{removed} cuff={cuff.Count} skin={skin.Count} mirror={mirror} scale={scale:F3} bounds={m.bounds.center.ToString("F3")} {m.bounds.size.ToString("F3")} {clean}";
        }

        /// <summary>
        /// Tripo paints the bare fingertips from a single view, so the palm side gets nails too, and
        /// the nail outlines come out as dark smudges. Repaint the albedo per triangle (in the baked
        /// frame, +Y = back of the hand): finger triangles facing the palm become plain skin, and dark
        /// texels on the back-facing finger triangles are lifted to skin. Writes {name}_Tex/glove_clean.png
        /// and points the pose's material at it.
        /// </summary>
        static string CleanFingerTexture(string name, string texPath, Vector3[] pos, Vector3[] nrms, Vector2[] uv, int[] tris, List<Vector3> padSpots = null)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(File.ReadAllBytes(texPath));
            int W = tex.width, H = tex.height;
            var px = tex.GetPixels();
            Color At(Vector2 u) => px[Mathf.Clamp((int)(u.y * H), 0, H - 1) * W + Mathf.Clamp((int)(u.x * W), 0, W - 1)];
            int Kind(Color c)   // 0 skin-ish, 1 fabric (navy), 2 gold, 3 other (nail, dark rim, grey)
            {
                Color.RGBToHSV(c, out float h, out float s, out float v);
                if (h > 0.09f && h < 0.2f && s > 0.2f && v > 0.45f) return 2;
                if (h > 0.55f && h < 0.78f && s > 0.35f && v > 0.22f) return 1;   // clearly navy, not a black rim
                if ((h < 0.08f || h > 0.93f) && s > 0.1f && v > 0.45f) return 0;
                return 3;
            }
            // reference skin colour: median-ish (mean of the middle values) of skin vertex texels
            var skinCols = new List<Color>();
            for (int i = 0; i < uv.Length; i++) { var c = At(uv[i]); if (Kind(c) == 0) skinCols.Add(c); }
            if (skinCols.Count < 50) { Object.DestroyImmediate(tex); return "clean: no skin"; }
            skinCols.Sort((a, b) => (a.r + a.g + a.b).CompareTo(b.r + b.g + b.b));
            Color skinRef = Color.black; int n0 = skinCols.Count / 3, n1 = skinCols.Count * 2 / 3;
            for (int i = n0; i < n1; i++) skinRef += skinCols[i];
            skinRef /= (n1 - n0); skinRef.a = 1f;
            Color.RGBToHSV(skinRef, out float sh, out float ss, out float sv);

            float zMin = pos.Min(p => p.z), zMax = pos.Max(p => p.z);
            // finger skin: grow from the skin-coloured vertices across triangles whose centre isn't
            // glove fabric or gold (nails, their dark rims and grey smudges get swallowed this way)
            var isSkin = new bool[pos.Length];
            for (int i = 0; i < pos.Length; i++) isSkin[i] = Kind(At(uv[i])) == 0 && pos[i].z > Mathf.Lerp(zMin, zMax, 0.25f);
            for (int ring = 0; ring < 6; ring++)
            {
                var grow = (bool[])isSkin.Clone();
                for (int t = 0; t < tris.Length; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    if (!(isSkin[a] || isSkin[b] || isSkin[c])) continue;
                    int kc = Kind(At((uv[a] + uv[b] + uv[c]) / 3f));
                    if (kc == 1 || kc == 2) continue;
                    grow[a] = grow[b] = grow[c] = true;
                }
                isSkin = grow;
            }
            int palmTris = 0, backTris = 0, painted = 0;
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                if (!(isSkin[a] && isSkin[b] && isSkin[c])) continue;
                float zc = (pos[a].z + pos[b].z + pos[c].z) / 3f;
                if (zc < Mathf.Lerp(zMin, zMax, 0.25f)) continue;
                Vector3 nrm = (nrms[a] + nrms[b] + nrms[c]).normalized;
                bool palm = nrm.y < -0.15f;
                if (palm) palmTris++; else backTris++;
                // rasterise the UV triangle
                Vector2 A = new Vector2(uv[a].x * W, uv[a].y * H), B = new Vector2(uv[b].x * W, uv[b].y * H), C = new Vector2(uv[c].x * W, uv[c].y * H);
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.x, Mathf.Min(B.x, C.x))) - 1), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(A.x, Mathf.Max(B.x, C.x))) + 1);
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.y, Mathf.Min(B.y, C.y))) - 1), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(A.y, Mathf.Max(B.y, C.y))) + 1);
                float area = (B.x - A.x) * (C.y - A.y) - (B.y - A.y) * (C.x - A.x);
                if (Mathf.Abs(area) < 1e-6f || (x1 - x0) * (y1 - y0) > 40000) continue;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        Vector2 P = new Vector2(x + 0.5f, y + 0.5f);
                        float w0 = ((B.x - P.x) * (C.y - P.y) - (B.y - P.y) * (C.x - P.x)) / area;
                        float w1 = ((C.x - P.x) * (A.y - P.y) - (C.y - P.y) * (A.x - P.x)) / area;
                        float w2 = 1f - w0 - w1;
                        const float e = -0.04f;   // a texel of slack so island edges are covered too
                        if (w0 < e || w1 < e || w2 < e) continue;
                        int i = y * W + x;
                        int kd = Kind(px[i]);
                        if (kd == 1 || kd == 2) continue;   // never paint over the glove's edge
                        Color.RGBToHSV(px[i], out float h, out float s, out float v);
                        // only the dark brown/black rims around the nails (warm, or near-black); navy shadows,
                        // cream stitching and the nails themselves stay as modelled
                        bool warm = h < 0.1f || h > 0.9f;
                        bool rim = (warm && v < sv * 0.62f) || (s < 0.25f && v < 0.3f);
                        if (rim)
                        {
                            // dark rim / grey smudge around a nail → skin, slightly shaded
                            px[i] = Color.HSVToRGB(sh, ss, sv * 0.9f); painted++;
                        }
                    }
            }
            painted += PaintPadSpots(px, W, H, pos, nrms, uv, tris, padSpots, Kind);
            tex.SetPixels(px);
            string outPath = Path.GetDirectoryName(texPath).Replace('\\', '/') + "/glove_clean.png";
            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(outPath);
            var ti = (TextureImporter)AssetImporter.GetAtPath(outPath);
            ti.sRGBTexture = true; ti.maxTextureSize = 2048; ti.mipmapEnabled = true; ti.SaveAndReimport();
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{GloveDir}/{name}.mat");
            if (mat != null) { mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(outPath)); EditorUtility.SetDirty(mat); }
            return $"clean: palmTris={palmTris} backTris={backTris} texels={painted} skin={skinRef}";
        }

        /// <summary>Direction of greatest spread of <paramref name="pts"/> within the plane perpendicular to <paramref name="n"/>.</summary>
        static Vector3 LargestAxisInPlane(List<Vector3> pts, Vector3 c, Vector3 n)
        {
            Vector3 a = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized, b = Vector3.Cross(n, a);
            float aa = 0, ab = 0, bb = 0;
            foreach (var p in pts) { var d = p - c; float x = Vector3.Dot(d, a), y = Vector3.Dot(d, b); aa += x * x; ab += x * y; bb += y * y; }
            float ang = 0.5f * Mathf.Atan2(2f * ab, aa - bb);
            return (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)).normalized;
        }

        /// <summary>
        /// Removes small loose pieces (welded by position; under 3 % of the vertices) out on the fingers whose
        /// surface faces the palm (-Y on average). Returns the remaining triangles.
        /// </summary>
        /// <summary>
        /// Hides the outlines Tripo painted under its square "nails": the palm-side skin within 1.3 cm
        /// (in X/Z) of each spot is blended toward the mean skin colour of the ring just around it (fully at
        /// the centre, fading out toward the rim). Returns texels painted.
        /// </summary>
        static int PaintPadSpots(Color[] px, int W, int H, Vector3[] pos, Vector3[] nrms, Vector2[] uv, int[] tris,
                                 List<Vector3> spots, System.Func<Color, int> kind)
        {
            if (spots == null) return 0;
            const float R = 0.013f;
            int painted = 0;
            foreach (var spot in spots)
            {
                var inner = new List<int>(); var ring = new List<int>();
                for (int t = 0; t < tris.Length; t += 3)
                {
                    Vector3 c = (pos[tris[t]] + pos[tris[t + 1]] + pos[tris[t + 2]]) / 3f;
                    Vector3 n = nrms[tris[t]] + nrms[tris[t + 1]] + nrms[tris[t + 2]];
                    if (n.y > 0.2f * n.magnitude || c.y > spot.y + 0.005f) continue;   // palm side only (spot.y: on the palm surface)
                    float d = new Vector2(c.x - spot.x, c.z - spot.z).magnitude;
                    if (d < R) inner.Add(t); else if (d < R * 1.7f) ring.Add(t);
                }
                Color sum = Color.black; int cnt = 0;
                foreach (int t in ring)
                    ForTexels(uv[tris[t]], uv[tris[t + 1]], uv[tris[t + 2]], W, H, (i, wa, wb, wc) => { if (kind(px[i]) == 0) { sum += px[i]; cnt++; } });
                if (cnt < 20) continue;
                Color fill = sum / cnt; fill.a = 1f;
                foreach (int t in inner)
                {
                    Vector3 pa = pos[tris[t]], pb = pos[tris[t + 1]], pc = pos[tris[t + 2]];
                    ForTexels(uv[tris[t]], uv[tris[t + 1]], uv[tris[t + 2]], W, H, (i, wa, wb, wc) =>
                    {
                        if (kind(px[i]) == 2) return;
                        // blend toward the surrounding skin: fully inside, fading out toward the rim
                        Vector3 p = pa * wa + pb * wb + pc * wc;
                        float d = new Vector2(p.x - spot.x, p.z - spot.z).magnitude;
                        float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(R * 0.65f, R, d));
                        if (w <= 0f) return;
                        px[i] = Color.Lerp(px[i], fill, w); painted++;
                    });
                }
            }
            return painted;
        }

        /// <summary>Calls <paramref name="visit"/> with the index and barycentric weights of every texel covered by a UV triangle (plus a little slack).</summary>
        static void ForTexels(Vector2 ua, Vector2 ub, Vector2 uc, int W, int H, System.Action<int, float, float, float> visit)
        {
            Vector2 A = new Vector2(ua.x * W, ua.y * H), B = new Vector2(ub.x * W, ub.y * H), C = new Vector2(uc.x * W, uc.y * H);
            float area = (B.x - A.x) * (C.y - A.y) - (B.y - A.y) * (C.x - A.x);
            if (Mathf.Abs(area) < 1e-6f) return;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.x, Mathf.Min(B.x, C.x))) - 1), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(A.x, Mathf.Max(B.x, C.x))) + 1);
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.y, Mathf.Min(B.y, C.y))) - 1), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(A.y, Mathf.Max(B.y, C.y))) + 1);
            if ((x1 - x0) * (y1 - y0) > 40000) return;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 P = new Vector2(x + 0.5f, y + 0.5f);
                    float w0 = ((B.x - P.x) * (C.y - P.y) - (B.y - P.y) * (C.x - P.x)) / area;
                    float w1 = ((C.x - P.x) * (A.y - P.y) - (C.y - P.y) * (A.x - P.x)) / area;
                    const float e = -0.04f;
                    if (w0 < e || w1 < e || 1f - w0 - w1 < e) continue;
                    visit(y * W + x, w0, w1, 1f - w0 - w1);
                }
        }

        static int[] DropPalmSidePieces(Vector3[] pos, Vector3[] nrm, int[] tris, out int dropped, List<Vector3> centres)
        {
            var groupOf = new int[pos.Length]; var keyToGroup = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < pos.Length; i++)
            {
                var key = Vector3Int.RoundToInt(pos[i] * 1e5f);
                if (!keyToGroup.TryGetValue(key, out int g)) { g = keyToGroup.Count; keyToGroup[key] = g; }
                groupOf[i] = g;
            }
            var parent = Enumerable.Range(0, keyToGroup.Count).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = Find(groupOf[tris[t]]);
                parent[Find(groupOf[tris[t + 1]])] = a;
                parent[Find(groupOf[tris[t + 2]])] = a;
            }
            var count = new Dictionary<int, int>(); var normal = new Dictionary<int, Vector3>();
            for (int i = 0; i < pos.Length; i++)
            {
                int r = Find(groupOf[i]);
                count[r] = count.TryGetValue(r, out int c) ? c + 1 : 1;
                normal[r] = (normal.TryGetValue(r, out var n) ? n : Vector3.zero) + nrm[i];
            }
            // only pieces out on the fingers (the front ~40 % of the hand); a patch at the thumb's base stays
            float zFingers = Mathf.Lerp(pos.Min(p => p.z), pos.Max(p => p.z), 0.6f);
            var centreZ = new Dictionary<int, float>();
            for (int i = 0; i < pos.Length; i++) { int r = Find(groupOf[i]); centreZ[r] = (centreZ.TryGetValue(r, out float z) ? z : 0f) + pos[i].z; }
            var drop = new HashSet<int>(count.Keys.Where(r => count[r] < pos.Length * 0.03f && normal[r].y / count[r] < -0.15f
                                                              && centreZ[r] / count[r] > zFingers));
            dropped = drop.Count;
            foreach (int r in drop)
            {
                Vector3 c = Vector3.zero; int n = 0;
                for (int i = 0; i < pos.Length; i++) if (Find(groupOf[i]) == r) { c += pos[i]; n++; }
                centres.Add(c / n);
            }
            var kept = new List<int>(tris.Length);
            for (int t = 0; t < tris.Length; t += 3)
                if (!drop.Contains(Find(groupOf[tris[t]]))) { kept.Add(tris[t]); kept.Add(tris[t + 1]); kept.Add(tris[t + 2]); }
            return kept.ToArray();
        }

        /// <summary>
        /// Laplacian relaxation of the masked vertices with the rest held fixed (converges to a smooth
        /// membrane spanning the region's rim, so a knob inside it is flattened away), on the mesh welded
        /// by position (UV seams split vertices), then area-weighted normals for the region and its rim.
        /// </summary>
        static void SmoothRegion(Vector3[] pos, Vector3[] nrm, int[] tris, bool[] mask, int iterations)
        {
            var groupOf = new int[pos.Length]; var keyToGroup = new Dictionary<Vector3Int, int>(); var groupVerts = new List<List<int>>();
            for (int i = 0; i < pos.Length; i++)
            {
                var key = Vector3Int.RoundToInt(pos[i] * 1e5f);
                if (!keyToGroup.TryGetValue(key, out int g)) { g = groupVerts.Count; keyToGroup[key] = g; groupVerts.Add(new List<int>()); }
                groupOf[i] = g; groupVerts[g].Add(i);
            }
            int G = groupVerts.Count;
            var gp = new Vector3[G]; var gMask = new bool[G];
            for (int g = 0; g < G; g++) { gp[g] = pos[groupVerts[g][0]]; foreach (int i in groupVerts[g]) gMask[g] |= mask[i]; }
            var nbr = new HashSet<int>[G];
            for (int g = 0; g < G; g++) nbr[g] = new HashSet<int>();
            for (int t = 0; t < tris.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = groupOf[tris[t + e]], b = groupOf[tris[t + (e + 1) % 3]];
                    if (a != b) { nbr[a].Add(b); nbr[b].Add(a); }
                }
            var tmp = new Vector3[G];
            for (int it = 0; it < iterations * 2; it++)
            {
                const float k = 0.6f;
                for (int g = 0; g < G; g++)
                {
                    tmp[g] = gp[g];
                    if (!gMask[g] || nbr[g].Count == 0) continue;
                    Vector3 avg = Vector3.zero; foreach (int n in nbr[g]) avg += gp[n];
                    tmp[g] = gp[g] + (avg / nbr[g].Count - gp[g]) * k;
                }
                System.Array.Copy(tmp, gp, G);
            }
            var touch = new bool[G];
            for (int g = 0; g < G; g++) if (gMask[g]) { touch[g] = true; foreach (int n in nbr[g]) touch[n] = true; }
            var gn = new Vector3[G];
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = groupOf[tris[t]], b = groupOf[tris[t + 1]], c = groupOf[tris[t + 2]];
                if (!(touch[a] || touch[b] || touch[c])) continue;
                Vector3 fn = Vector3.Cross(gp[b] - gp[a], gp[c] - gp[a]);
                gn[a] += fn; gn[b] += fn; gn[c] += fn;
            }
            for (int g = 0; g < G; g++)
            {
                if (gMask[g]) foreach (int i in groupVerts[g]) pos[i] = gp[g];
                if (touch[g] && gn[g].sqrMagnitude > 1e-20f) foreach (int i in groupVerts[g]) nrm[i] = gn[g].normalized;
            }
        }

        static Vector3 Mean(List<Vector3> pts) { Vector3 s = Vector3.zero; foreach (var p in pts) s += p; return s / pts.Count; }

        /// <summary>Direction of least spread (power iteration on the inverted covariance's complement).</summary>
        static Vector3 SmallestAxis(List<Vector3> pts, Vector3 c)
        {
            float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (var p in pts) { var d = p - c; xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z; }
            // largest eigenvector of (trace*I - C) = smallest of C
            float tr = xx + yy + zz;
            Vector3 x = new Vector3(0.577f, 0.577f, 0.577f);
            for (int it = 0; it < 64; it++)
            {
                Vector3 y = new Vector3((tr - xx) * x.x - xy * x.y - xz * x.z,
                                        -xy * x.x + (tr - yy) * x.y - yz * x.z,
                                        -xz * x.x - yz * x.y + (tr - zz) * x.z);
                x = y.normalized;
            }
            return x;
        }

        static void RenderViews(Mesh mesh, Material mat, string outPath, bool raw = true)
        {
            const int S = 256;
            var obj = new GameObject("preview");
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterial = mat;
            obj.transform.position = -mesh.bounds.center;
            var lightGo = new GameObject("l"); var light = lightGo.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.2f;
            var camGo = new GameObject("c"); var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true; cam.orthographicSize = mesh.bounds.extents.magnitude * 1.05f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.85f, 0.85f, 0.85f, 1);
            cam.nearClipPlane = 0.001f; cam.farClipPlane = 100f;
            var rt = new RenderTexture(S, S, 24);
            cam.targetTexture = rt;
            // views: +X -X +Y | -Y +Z -Z  (camera placed on that side, looking at the origin)
            Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            var sheet = new Texture2D(S * 3, S * 2, TextureFormat.RGB24, false);
            float dist = mesh.bounds.extents.magnitude * 4f;
            for (int i = 0; i < 6; i++)
            {
                Vector3 d = dirs[i];
                Vector3 up = Mathf.Abs(d.y) > 0.5f ? Vector3.forward : Vector3.up;
                if (i == 5) { d = new Vector3(-0.25f, 0.6f, -1f).normalized; up = Vector3.up; }   // the player's view of their left hand
                camGo.transform.position = d * dist;
                camGo.transform.rotation = Quaternion.LookRotation(-d, up);
                lightGo.transform.rotation = Quaternion.LookRotation(-d + Vector3.down * 0.3f, up);
                cam.Render();
                RenderTexture.active = rt;
                var tile = new Texture2D(S, S, TextureFormat.RGB24, false);
                tile.ReadPixels(new Rect(0, 0, S, S), 0, 0); tile.Apply();
                int col = i % 3, row = 1 - i / 3;
                sheet.SetPixels(col * S, row * S, S, S, tile.GetPixels());
                Object.DestroyImmediate(tile);
            }
            RenderTexture.active = null;
            sheet.Apply();
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet); Object.DestroyImmediate(obj); Object.DestroyImmediate(camGo); Object.DestroyImmediate(lightGo);
            rt.Release();
        }

        /// <summary>-batchmode: the whole palm side of the baked open glove, large, Logs/glove_palm_GloveOpen.png.</summary>
        public static void GlovePalmBatch()
        {
            try
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"{GloveDir}/GloveOpenMesh.asset");
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"{GloveDir}/GloveOpen.mat");
                const int S = 1024;
                var obj = new GameObject("p"); obj.AddComponent<MeshFilter>().sharedMesh = mesh; obj.AddComponent<MeshRenderer>().sharedMaterial = mat;
                var lg = new GameObject("l"); var l = lg.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.2f;
                var cg = new GameObject("c"); var cam = cg.AddComponent<Camera>();
                cam.orthographic = true; cam.orthographicSize = 0.1f;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.85f, 0.85f, 0.85f, 1);
                cam.nearClipPlane = 0.001f; cam.farClipPlane = 10f;
                var rt = new RenderTexture(S, S, 24); cam.targetTexture = rt;
                cg.transform.position = mesh.bounds.center + Vector3.down;
                cg.transform.rotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                lg.transform.rotation = Quaternion.LookRotation(Vector3.up + Vector3.forward * 0.3f, Vector3.forward);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(S, S, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, S, S), 0, 0); tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes("Logs/glove_palm_GloveOpen.png", tex.EncodeToPNG());
                // the same with a plain grey material: the shape alone
                var grey = new Material(Shader.Find("Universal Render Pipeline/Lit")); grey.SetColor("_BaseColor", new Color(0.7f, 0.7f, 0.7f));
                obj.GetComponent<MeshRenderer>().sharedMaterial = grey;
                lg.transform.rotation = Quaternion.LookRotation(Vector3.up + Vector3.forward * 0.6f + Vector3.right * 0.4f, Vector3.forward);
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, S, S), 0, 0); tex.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes("Logs/glove_palm_GloveOpen_shape.png", tex.EncodeToPNG());
                EditorApplication.Exit(0);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        /// <summary>-batchmode: close-ups of the baked gloves' fingers from the back (+Y) and the palm (-Y), Logs/glove_close_*.png.</summary>
        public static void GloveCloseupBatch()
        {
            try
            {
                foreach (var name in GlovePoses.Where(n => File.Exists($"{GloveDir}/{n}.fbx")))
                {
                    var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"{GloveDir}/{name}Mesh.asset");
                    {
                        var vv = mesh.vertices; var nn = mesh.normals; var tt = mesh.triangles; var cc = mesh.bounds.center;
                        int outV = 0; for (int i = 0; i < vv.Length; i++) if (Vector3.Dot(nn[i], vv[i] - cc) > 0) outV++;
                        int outT = 0, agree = 0;
                        for (int t = 0; t < tt.Length; t += 3)
                        {
                            Vector3 a = vv[tt[t]], b = vv[tt[t + 1]], c = vv[tt[t + 2]];
                            Vector3 g = Vector3.Cross(b - a, c - a);
                            if (Vector3.Dot(g, (a + b + c) / 3f - cc) > 0) outT++;
                            if (Vector3.Dot(g, nn[tt[t]] + nn[tt[t + 1]] + nn[tt[t + 2]]) > 0) agree++;
                        }
                        Debug.Log($"[GLOVE] {name} normalsOut={outV}/{vv.Length} geomOut={outT}/{tt.Length / 3} geomAgreesNormal={agree}");
                    }
                    var mat = AssetDatabase.LoadAssetAtPath<Material>($"{GloveDir}/{name}.mat");
                    const int S = 512;
                    var obj = new GameObject("p"); obj.AddComponent<MeshFilter>().sharedMesh = mesh; obj.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    var lg = new GameObject("l"); var l = lg.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.2f;
                    var cg = new GameObject("c"); var cam = cg.AddComponent<Camera>();
                    cam.orthographic = true; cam.orthographicSize = 0.06f;
                    cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.85f, 0.85f, 0.85f, 1);
                    cam.nearClipPlane = 0.001f; cam.farClipPlane = 10f;
                    var rt = new RenderTexture(S, S, 24); cam.targetTexture = rt;
                    var sheet = new Texture2D(S * 2, S, TextureFormat.RGB24, false);
                    Vector3 focus = new Vector3(0, 0, mesh.bounds.max.z - 0.055f);
                    for (int i = 0; i < 2; i++)
                    {
                        Vector3 d = i == 0 ? Vector3.up : Vector3.down;
                        cg.transform.position = focus + d * 1f;
                        cg.transform.rotation = Quaternion.LookRotation(-d, Vector3.forward);
                        lg.transform.rotation = Quaternion.LookRotation(-d + Vector3.forward * 0.3f, Vector3.forward);
                        cam.Render();
                        RenderTexture.active = rt;
                        var tile = new Texture2D(S, S, TextureFormat.RGB24, false);
                        tile.ReadPixels(new Rect(0, 0, S, S), 0, 0); tile.Apply();
                        sheet.SetPixels(i * S, 0, S, S, tile.GetPixels());
                        Object.DestroyImmediate(tile);
                    }
                    RenderTexture.active = null; sheet.Apply();
                    File.WriteAllBytes($"Logs/glove_close_{name}.png", sheet.EncodeToPNG());
                    Object.DestroyImmediate(sheet); Object.DestroyImmediate(obj); Object.DestroyImmediate(cg); Object.DestroyImmediate(lg); rt.Release();
                }
                EditorApplication.Exit(0);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        static string ImportFolder(string dir, bool fish, int maxTexture = 1024)
        {
            var log = new StringBuilder();
            if (!Directory.Exists(dir)) return "no folder " + dir;
            var shader = Shader.Find("UDF/Underwater");
            if (shader == null) return "UDF/Underwater shader missing";

            foreach (var fbx in Directory.GetFiles(dir, "*.fbx").Select(p => p.Replace('\\', '/')))
            {
                string name = Path.GetFileNameWithoutExtension(fbx);
                var imp = (ModelImporter)AssetImporter.GetAtPath(fbx);
                imp.importAnimation = false;
                imp.animationType = ModelImporterAnimationType.None;
                imp.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                imp.importTangents = ModelImporterTangents.CalculateMikk;
                imp.meshCompression = fish ? ModelImporterMeshCompression.Off : ModelImporterMeshCompression.Medium;
                imp.isReadable = fish;

                string texDir = $"{dir}/{name}_Tex";
                if (!AssetDatabase.IsValidFolder(texDir)) AssetDatabase.CreateFolder(dir, name + "_Tex");
                imp.ExtractTextures(texDir);
                imp.SaveAndReimport();
                AssetDatabase.Refresh();

                Texture2D albedo = null, normal = null;
                foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { texDir }))
                {
                    string p = AssetDatabase.GUIDToAssetPath(g);
                    string lower = Path.GetFileName(p).ToLowerInvariant();
                    var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                    ti.maxTextureSize = maxTexture;
                    ti.mipmapEnabled = true;
                    if (lower.Contains("normal")) { ti.textureType = TextureImporterType.NormalMap; ti.sRGBTexture = false; }
                    else if (lower.Contains("basecolor") || lower.Contains("albedo") || lower.Contains("diffuse")) { ti.textureType = TextureImporterType.Default; ti.sRGBTexture = true; }
                    else
                    {
                        // metallic / roughness are not used underwater: delete so they don't ship
                        AssetDatabase.DeleteAsset(p);
                        continue;
                    }
                    ti.SaveAndReimport();
                    if (lower.Contains("normal")) normal = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                    else albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                }

                string matPath = $"{dir}/{name}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, matPath); }
                mat.shader = shader;
                mat.enableInstancing = true;
                if (albedo) mat.SetTexture("_BaseMap", albedo);
                if (normal) mat.SetTexture("_BumpMap", normal);
                bool coral = name.StartsWith("Coral");
                mat.SetFloat("_Smoothness", fish ? 0.6f : coral ? 0.3f : 0.2f);
                mat.SetFloat("_Caustics", fish ? 0.6f : 1f);
                mat.SetFloat("_RimLight", fish ? 0.25f : 0f);
                mat.SetFloat("_Cull", fish || coral ? 0f : 2f);   // fins / fans / thin branches are double-sided
                EditorUtility.SetDirty(mat);

                foreach (var src in AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Material>())
                    imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), src.name), mat);
                imp.SaveAndReimport();

                var mesh = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().FirstOrDefault();
                log.AppendLine($"{name}: verts={(mesh ? mesh.vertexCount : 0)} bounds={(mesh ? mesh.bounds.size.ToString("F2") : "-")} albedo={(albedo ? albedo.name : "none")} normal={(normal ? normal.name : "none")}");
            }
            AssetDatabase.SaveAssets();
            return log.ToString();
        }
    }
}
