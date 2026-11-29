// EosatSpaceBackground.cs - menu "EOSAT > Space Background for MR Tabletop"
// Generates a star-field sky (equirectangular PNG, no sun disc), a Skybox/Panoramic material, and puts it on the
// open scene's EnvironmentSwitcher (combined scene) / PassthroughToggle (MR tabletop scene) as the MR background
// used when there is no camera feed (desktop Play, or Link with passthrough off) instead of flat grey.

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Eosat.EditorTools
{
    public static class EosatSpaceBackground
    {
        public const string TexturePath = "Assets/EOSAT/Textures/SpaceStarfield.png";
        public const string MaterialPath = "Assets/EOSAT/Materials/MR_SpaceStarfield.mat";
        const int W = 4096, H = 2048;

        [MenuItem("EOSAT/Space Background for MR Tabletop")]
        public static void Menu() => Debug.Log(Run());

        public static string Run()
        {
            var mat = EnsureMaterial(out string made);
            int n = 0;
            foreach (var sw in Object.FindObjectsByType<Eosat.Meta.EnvironmentSwitcher>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(sw); so.FindProperty("mrSkybox").objectReferenceValue = mat; so.ApplyModifiedPropertiesWithoutUndo(); n++;
            }
            foreach (var pt in Object.FindObjectsByType<Eosat.Meta.PassthroughToggle>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(pt); so.FindProperty("noPassthroughSkybox").objectReferenceValue = mat; so.ApplyModifiedPropertiesWithoutUndo(); n++;
            }
            var scene = EditorSceneManager.GetActiveScene();
            if (n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
            return made + " | assigned to " + n + " component(s) in " + scene.path;
        }

        /// <summary>Material (and texture) on disk, generated the first time.</summary>
        public static Material EnsureMaterial(out string log)
        {
            log = "";
            if (!System.IO.File.Exists(TexturePath)) { Generate(); log += "starfield generated; "; }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!mat)
            {
                mat = new Material(Shader.Find("Skybox/Panoramic")) { name = "MR_SpaceStarfield" };
                AssetDatabase.CreateAsset(mat, MaterialPath);
                log += "material created; ";
            }
            mat.SetTexture("_MainTex", tex);
            mat.SetFloat("_Mapping", 1f);          // latitude-longitude layout
            mat.SetFloat("_ImageType", 0f);        // 360 degrees
            mat.SetFloat("_Exposure", 1f);
            mat.SetColor("_Tint", new Color(0.5f, 0.5f, 0.5f, 0.5f));   // neutral
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        // ---------- star field ----------
        static void Generate()
        {
            var rnd = new System.Random(1103);
            var px = new Vector3[W * H];
            Vector3 galN = new Vector3(0.30f, 0.85f, 0.42f).normalized;        // Milky Way plane normal (tilted)
            Vector3 galC = Vector3.Cross(galN, Vector3.forward).normalized;    // brighter, warmer core direction

            // 1) Deep-space base + faint Milky Way band with dust lanes.
            for (int y = 0; y < H; y++)
            {
                float lat = (0.5f - (y + 0.5f) / H) * Mathf.PI;
                float cl = Mathf.Cos(lat), sl = Mathf.Sin(lat);
                for (int x = 0; x < W; x++)
                {
                    float lon = ((x + 0.5f) / W) * 2f * Mathf.PI;
                    var v = new Vector3(cl * Mathf.Sin(lon), sl, cl * Mathf.Cos(lon));
                    float s = Vector3.Dot(v, galN);
                    float n1 = Fbm(v * 3.0f, 5), n2 = Fbm(v * 9f + Vector3.one * 7.3f, 4);
                    float band = Mathf.Exp(-(s / 0.11f) * (s / 0.11f)) * 0.55f + Mathf.Exp(-(s / 0.32f) * (s / 0.32f)) * 0.18f;
                    band *= 0.35f + 1.1f * n1;
                    band *= 1f - 0.75f * Mathf.Exp(-(s / 0.035f) * (s / 0.035f)) * Mathf.Clamp01(n2 * 1.6f - 0.2f);   // dust lane
                    float core = Mathf.Exp(-Mathf.Pow(Vector3.Angle(v, galC) / 35f, 2f));
                    band *= 1f + 1.6f * core;
                    var c = new Vector3(0.006f, 0.008f, 0.018f);                                   // near-black blue
                    c += new Vector3(0.55f, 0.58f, 0.75f) * band * 0.13f;                         // cool band
                    c += new Vector3(0.95f, 0.75f, 0.55f) * band * core * 0.09f;                  // warm core
                    float neb = Mathf.Clamp01(Fbm(v * 1.6f + Vector3.one * 3.1f, 4) - 0.55f) * 0.10f;   // faint colour clouds
                    c += new Vector3(0.35f, 0.15f, 0.55f) * neb + new Vector3(0.10f, 0.25f, 0.45f) * neb * n2;
                    px[y * W + x] = c;
                }
            }

            // 2) Stars: uniform on the sphere plus extra density along the band.
            Color[] tints = { new Color(0.75f, 0.85f, 1f), new Color(1f, 1f, 1f), new Color(1f, 0.95f, 0.85f), new Color(1f, 0.85f, 0.65f), new Color(1f, 0.75f, 0.6f) };
            int placed = 0;
            for (int i = 0; i < 60000 && placed < 16000; i++)
            {
                float z = (float)(rnd.NextDouble() * 2 - 1), a = (float)(rnd.NextDouble() * 2 * Mathf.PI);
                float r = Mathf.Sqrt(1 - z * z);
                var v = new Vector3(r * Mathf.Cos(a), z, r * Mathf.Sin(a));
                float s = Vector3.Dot(v, galN);
                if (rnd.NextDouble() > 0.35 + 0.65 * Mathf.Exp(-(s / 0.2f) * (s / 0.2f))) continue;
                placed++;
                float u = (float)rnd.NextDouble();
                float bright = 0.10f + 1.6f * Mathf.Pow(u, 9f) + 0.25f * Mathf.Pow(u, 3f);
                float sigma = 0.55f + 1.1f * Mathf.Pow(u, 8f);
                Color t = tints[rnd.Next(tints.Length)];
                Splat(px, v, sigma, new Vector3(t.r, t.g, t.b) * bright);
            }

            // 3) To 8-bit sRGB PNG.
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var cols = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var c = px[y * W + x];
                    cols[(H - 1 - y) * W + x] = new Color32(B(c.x), B(c.y), B(c.z), 255);       // texture row 0 = bottom
                }
            tex.SetPixels32(cols); tex.Apply();
            System.IO.File.WriteAllBytes(TexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(TexturePath);
            var imp = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
            imp.sRGBTexture = true; imp.mipmapEnabled = true; imp.wrapModeU = TextureWrapMode.Repeat; imp.wrapModeV = TextureWrapMode.Clamp;
            imp.maxTextureSize = 4096; imp.textureCompression = TextureImporterCompression.CompressedHQ; imp.filterMode = FilterMode.Trilinear;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.SaveAndReimport();
        }

        static byte B(float f) => (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(f) * 255f), 0, 255);

        // Gaussian star, stretched sideways near the poles so it stays round on the sphere.
        static void Splat(Vector3[] px, Vector3 v, float sigma, Vector3 col)
        {
            float lat = Mathf.Asin(Mathf.Clamp(v.y, -1f, 1f));
            float lon = Mathf.Atan2(v.x, v.z); if (lon < 0f) lon += 2f * Mathf.PI;
            float cx = lon / (2f * Mathf.PI) * W - 0.5f, cy = (0.5f - lat / Mathf.PI) * H - 0.5f;
            float sx = sigma / Mathf.Max(0.05f, Mathf.Cos(lat));
            int rx = Mathf.CeilToInt(3f * sx), ry = Mathf.CeilToInt(3f * sigma);
            for (int dy = -ry; dy <= ry; dy++)
            {
                int y = Mathf.RoundToInt(cy) + dy; if (y < 0 || y >= H) continue;
                float fy = (y - cy) / sigma;
                for (int dx = -rx; dx <= rx; dx++)
                {
                    int xr = Mathf.RoundToInt(cx) + dx; int x = ((xr % W) + W) % W;
                    float fx = (xr - cx) / sx;
                    float w = Mathf.Exp(-0.5f * (fx * fx + fy * fy));
                    if (w < 0.004f) continue;
                    px[y * W + x] += col * w;
                }
            }
        }

        static float Hash(int x, int y, int z)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + z * 1274126177;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffffff) / 16777215f;
            }
        }

        static float Noise(Vector3 p)
        {
            int xi = Mathf.FloorToInt(p.x), yi = Mathf.FloorToInt(p.y), zi = Mathf.FloorToInt(p.z);
            float xf = p.x - xi, yf = p.y - yi, zf = p.z - zi;
            float u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf), w = zf * zf * (3 - 2 * zf);
            float x00 = Mathf.Lerp(Hash(xi, yi, zi), Hash(xi + 1, yi, zi), u);
            float x10 = Mathf.Lerp(Hash(xi, yi + 1, zi), Hash(xi + 1, yi + 1, zi), u);
            float x01 = Mathf.Lerp(Hash(xi, yi, zi + 1), Hash(xi + 1, yi, zi + 1), u);
            float x11 = Mathf.Lerp(Hash(xi, yi + 1, zi + 1), Hash(xi + 1, yi + 1, zi + 1), u);
            return Mathf.Lerp(Mathf.Lerp(x00, x10, v), Mathf.Lerp(x01, x11, v), w);
        }

        static float Fbm(Vector3 p, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int i = 0; i < octaves; i++) { sum += Noise(p) * amp; norm += amp; p *= 2.03f; amp *= 0.5f; }
            return sum / norm;
        }
    }
}
