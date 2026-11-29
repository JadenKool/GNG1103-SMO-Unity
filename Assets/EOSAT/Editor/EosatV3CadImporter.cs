// EosatV3CadImporter.cs - EOSAT > Import v3 CAD STL Model
//
// Reads the SolidWorks v3 assembly STLs (binary, millimetres, one shared assembly frame) from <project>/Tools/CAD/v3
// and saves Unity meshes (Assets/EOSAT/Meshes/V3) plus the EOSAT_V3_Model prefab. Apply() swaps that model in under
// an existing spacecraft model container and wires its DeployablesAnimator (two panels + antenna).
//
// SolidWorks (mm) -> Unity spacecraft model space (m): x = body +X (SW +Z), y = body +Z nadir (SW -Y), z = body +Y (SW +X).
// Bus 231.5 x 370 x 100 mm; SW +Y = zenith top deck. The two 230 x 370 mm big faces are SW +/-Z = Unity +/-x.
// Panel A (+x wing) = SpacecraftPanelV3-1 = telemetry wing_py; Panel B (-x wing) = SpacecraftPanelV3-3 = wing_my.
// (The ICD calls them +/-Y wings: A / B mapping to confirm with the client.)

using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Eosat.EditorTools
{
    public static class EosatV3CadImporter
    {
        const string Prefix = "v3_6U-EOSAT-1_Aseembly - ";
        const string MeshDir = "Assets/EOSAT/Meshes/V3";
        public const string PrefabPath = "Assets/EOSAT/Prefabs/EOSAT_V3_Model.prefab";
        public const string ModelName = "EOSAT_V3_Model";
        public const string HingeAName = "Panel A hinge (+x, wing_py)", HingeBName = "Panel B hinge (-x, wing_my)", AntennaHingeName = "Antenna hinge";
        public static string CadDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "CAD", "v3"));

        // Pivots in the SolidWorks assembly frame (mm), measured from the STL bounds.
        static readonly Vector3 BusCentre = new Vector3(297.20f, 185.00f, 419.60f);
        static readonly Vector3 PinA = new Vector3(297.20f, 369.50f, 468.85f), PinB = new Vector3(297.20f, 369.50f, 370.35f);
        static readonly Vector3 AntennaMount = new Vector3(182.95f, 360.00f, 459.60f);

        public static readonly Vector3 BusSize = new Vector3(0.100f, 0.370f, 0.2315f);
        // The CAD pins sit 0.75 mm inside the +/-50 mm big faces: hinges nudged 1.5 mm out so stowed panels fold flush.
        public static readonly Vector3 HingeA = new Vector3(0.05075f, -0.1845f, 0f), HingeB = new Vector3(-0.05075f, -0.1845f, 0f);
        // The CAD rod passes into the bus through its mount; the 5 mm rod is moved 4.5 mm out from the -z face and trimmed to
        // start at the hinge (200 mm long) so it folds flat on the face without cutting into it.
        const float AntennaOut = 0.0045f, AntennaLength = 0.200f;
        public const float PanelStowedDeg = 90f, AntennaStowedDeg = 90f;

        public static Vector3 HingeAntenna => ToUnity(AntennaMount, BusCentre) + new Vector3(0f, 0f, -AntennaOut);

        public static Vector3 ToUnity(Vector3 s, Vector3 pivot) => new Vector3(s.z - pivot.z, -(s.y - pivot.y), s.x - pivot.x) * 0.001f;
        static Vector3 NormalToUnity(Vector3 n) => new Vector3(n.z, -n.y, n.x);

        public class Report { public int triangles, flipped; public float panelADeg, panelBDeg; public string text; }

        [MenuItem("EOSAT/Import v3 CAD STL Model")]
        public static void Menu() => Debug.Log("[EOSAT v3 CAD]\n" + Import().text);

        // ---------------- binary STL ----------------
        struct Tri { public Vector3 n, a, b, c; }

        static List<Tri> ReadStl(string file)
        {
            string path = Path.Combine(CadDir, Prefix + file + ".STL");
            if (!File.Exists(path)) throw new FileNotFoundException("v3 CAD part missing (copy the STLs into Tools/CAD/v3)", path);
            using var br = new BinaryReader(File.OpenRead(path));
            br.ReadBytes(80);
            uint count = br.ReadUInt32();
            if (br.BaseStream.Length != 84 + count * 50L) throw new InvalidDataException(path + " is not a binary STL (size does not match " + count + " triangles)");
            var list = new List<Tri>((int)count);
            Vector3 V() => new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
            for (uint i = 0; i < count; i++) { var t = new Tri { n = V(), a = V(), b = V(), c = V() }; br.ReadUInt16(); list.Add(t); }
            return list;
        }

        class MeshBuilder
        {
            public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<int>[] sub = { new List<int>(), new List<int>() };
            public int flipped, tris;

            /// <summary>Adds an STL part, mapped to Unity around the pivot, then turned by bake and moved by offset. Flat shaded.</summary>
            public void Add(List<Tri> part, int submesh, Vector3 pivot, Quaternion bake, Vector3 offset)
            {
                foreach (var t in part)
                {
                    Vector3 a = bake * ToUnity(t.a, pivot) + offset, b = bake * ToUnity(t.b, pivot) + offset, c = bake * ToUnity(t.c, pivot) + offset;
                    Vector3 want = bake * NormalToUnity(t.n);
                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    if (cross.sqrMagnitude < 1e-16f) continue;                           // degenerate
                    // Unity front face = Cross(b - a, c - a): keep it pointing along the CAD outward normal.
                    if (want.sqrMagnitude > 1e-8f && Vector3.Dot(cross, want) < 0f) { (b, c) = (c, b); cross = -cross; flipped++; }
                    Vector3 fn = cross.normalized;
                    int i = v.Count;
                    v.Add(a); v.Add(b); v.Add(c);
                    n.Add(fn); n.Add(fn); n.Add(fn);
                    sub[submesh].Add(i); sub[submesh].Add(i + 1); sub[submesh].Add(i + 2);
                    tris++;
                }
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(v); m.SetNormals(n);
                int subs = sub[1].Count > 0 ? 2 : 1;
                m.subMeshCount = subs;
                for (int s = 0; s < subs; s++) m.SetTriangles(sub[s], s);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>Export tilt of a panel (deg): pin -> centre of the tip edge, in pin-local Unity space.</summary>
        public static float ExportTiltDeg(List<Vector3> pinLocal, out float tipXSign)
        {
            float maxX = pinLocal.Max(p => Mathf.Abs(p.x));
            var tip = pinLocal.Where(p => Mathf.Abs(p.x) > maxX - 0.005f).ToList();
            float tx = tip.Average(p => p.x), ty = tip.Average(p => p.y);
            tipXSign = Mathf.Sign(tx);
            return Mathf.Atan2(ty, Mathf.Abs(tx)) * Mathf.Rad2Deg;
        }

        static Quaternion FlatBake(List<Tri> panel, Vector3 pin, out float deg)
        {
            var pts = panel.SelectMany(t => new[] { ToUnity(t.a, pin), ToUnity(t.b, pin), ToUnity(t.c, pin) }).ToList();
            deg = ExportTiltDeg(pts, out float side);
            return Quaternion.AngleAxis(-side * deg, Vector3.forward);      // about the hinge line (+z): tip back to y = 0
        }

        // ---------------- import ----------------
        public static Report Import()
        {
            var rep = new Report();
            var log = new List<string> { "Source: " + CadDir };
            EnsureFolder(MeshDir); EnsureFolder("Assets/EOSAT/Prefabs");

            // Bus: body + the bus-side hinge halves and pins (static).
            var bus = new MeshBuilder();
            bus.Add(ReadStl("SpacecraftV3-2"), 0, BusCentre, Quaternion.identity, Vector3.zero);
            foreach (var f in new[] { "v3PanelHinge-2", "v3PanelHinge-3", "v3PanelHinge-10", "v3PanelHinge-12",
                                      "v3PanelHingePin-1", "v3PanelHingePin-2", "v3PanelHingePin-5", "v3PanelHingePin-6" })
                bus.Add(ReadStl(f), 1, BusCentre, Quaternion.identity, Vector3.zero);

            // Panels: pin-local, baked flat (exported a few degrees off level), with their own hinge halves.
            var panelA = ReadStl("SpacecraftPanelV3-1");
            var bakeA = FlatBake(panelA, PinA, out rep.panelADeg);
            var pa = new MeshBuilder();
            pa.Add(panelA, 0, PinA, bakeA, Vector3.zero);
            foreach (var f in new[] { "v3PanelHinge-4", "v3PanelHinge-5" }) pa.Add(ReadStl(f), 1, PinA, bakeA, Vector3.zero);

            var panelB = ReadStl("SpacecraftPanelV3-3");
            var bakeB = FlatBake(panelB, PinB, out rep.panelBDeg);
            var pb = new MeshBuilder();
            pb.Add(panelB, 0, PinB, bakeB, Vector3.zero);
            foreach (var f in new[] { "v3PanelHinge-11", "v3PanelHinge-13" }) pb.Add(ReadStl(f), 1, PinB, bakeB, Vector3.zero);

            // Antenna: exported deployed along -z. Hinge-local, trimmed to start at the hinge and run 200 mm out.
            var ant = ReadStl("v3Antena-1");
            float maxZ = ant.SelectMany(t => new[] { t.a, t.b, t.c }).Max(p => ToUnity(p, AntennaMount).z);
            float minZ = ant.SelectMany(t => new[] { t.a, t.b, t.c }).Min(p => ToUnity(p, AntennaMount).z);
            float stretch = AntennaLength / Mathf.Max(0.001f, maxZ - minZ);
            var am = new MeshBuilder();
            am.Add(ant, 0, AntennaMount, Quaternion.identity, Vector3.zero);
            for (int i = 0; i < am.v.Count; i++) { var p = am.v[i]; am.v[i] = new Vector3(p.x, p.y, (p.z - maxZ) * stretch); }

            var meshes = new[] { (bus, "EOSAT_V3_Bus"), (pa, "EOSAT_V3_PanelA"), (pb, "EOSAT_V3_PanelB"), (am, "EOSAT_V3_Antenna") }
                .Select(x => { rep.triangles += x.Item1.tris; rep.flipped += x.Item1.flipped; return SaveMesh(x.Item1.Build(x.Item2)); }).ToArray();

            var busMat = Lit("EOSAT_V3_Bus", new Color(0.22f, 0.23f, 0.25f), 0.7f, 0.45f);
            var cellMat = Lit("EOSAT_V3_SolarCells", new Color(0.04f, 0.08f, 0.24f), 0.35f, 0.75f);
            var metalMat = Lit("EOSAT_V3_Metal", new Color(0.78f, 0.80f, 0.83f), 0.85f, 0.6f);

            var root = new GameObject(ModelName);
            Part(root.transform, "Bus (v3 CAD, 231.5 x 370 x 100 mm)", Vector3.zero, meshes[0], busMat, metalMat);
            var hA = Hinge(root.transform, HingeAName, HingeA);
            Part(hA, "Panel A (v3 CAD)", Vector3.zero, meshes[1], cellMat, metalMat);
            var hB = Hinge(root.transform, HingeBName, HingeB);
            Part(hB, "Panel B (v3 CAD)", Vector3.zero, meshes[2], cellMat, metalMat);
            var hAnt = Hinge(root.transform, AntennaHingeName, HingeAntenna);
            Part(hAnt, "Antenna (v3 CAD)", Vector3.zero, meshes[3], metalMat);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();

            log.Add($"Meshes: {string.Join(", ", meshes.Select(m => m.name + " " + m.triangles.Length / 3 + " tris"))} -> {MeshDir}");
            log.Add($"Normals: {rep.flipped} triangle(s) re-wound to face outward, 0 inside-out left");
            log.Add($"Measured export tilt: Panel A {rep.panelADeg:0.00} deg, Panel B {rep.panelBDeg:0.00} deg -> baked level (0 deg = deployed, cells to zenith)");
            log.Add($"Antenna: {(maxZ - minZ) * 1000f:0} mm CAD rod -> {AntennaLength * 1000f:0} mm from the hinge, hinge {AntennaOut * 1000f:0.0} mm off the -z face");
            log.Add("Prefab: " + PrefabPath);
            rep.text = string.Join("\n", log);
            return rep;
        }

        // ---------------- scene use ----------------
        /// <summary>The model container (the transform the hinges hang under), for old and v3 models alike.</summary>
        public static Transform ContainerOf(DeployablesAnimator d)
        {
            var h = d.panelHingeRight ? d.panelHingeRight : d.antennaHinge;
            if (!h) return null;
            var p = h.parent;
            return p && p.name.StartsWith(ModelName) ? p.parent : p;
        }

        /// <summary>Replaces the model under container with the v3 CAD prefab and wires the animator (two panels + antenna).</summary>
        public static Transform Apply(Transform container, DeployablesAnimator d)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (!prefab) { Debug.Log("[EOSAT v3 CAD]\n" + Import().text); prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath); }
            for (int i = container.childCount - 1; i >= 0; i--)
            {
                var c = container.GetChild(i); string n = c.name;
                if (n.StartsWith("Body") || n.StartsWith("Payload lens") || n.StartsWith("Antenna") || n.StartsWith("Solar Panel") || n.StartsWith("Panel Hinge")
                    || n.StartsWith("Wing ") || n.StartsWith(ModelName) || n == "Orientation Markers")
                    Object.DestroyImmediate(c.gameObject);
            }
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, container);
            inst.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;
            if (d)
            {
                d.panelHingeRight = inst.transform.Find(HingeAName);
                d.panelHingeLeft = inst.transform.Find(HingeBName);
                d.antennaHinge = inst.transform.Find(AntennaHingeName);
                d.antennaRenderer = d.antennaHinge.GetComponentInChildren<Renderer>(true);
                d.singlePanel = false;
                d.hingeAxis = Vector3.forward; d.panelStowedAngle = PanelStowedDeg; d.antennaStowedAngle = AntennaStowedDeg;
                // Start stowed (what the animator shows before telemetry arrives).
                d.panelHingeRight.localRotation = Quaternion.AngleAxis(PanelStowedDeg, Vector3.forward);
                d.panelHingeLeft.localRotation = Quaternion.AngleAxis(-PanelStowedDeg, Vector3.forward);
                d.antennaHinge.localRotation = Quaternion.Euler(AntennaStowedDeg, 0f, 0f);
                EditorUtility.SetDirty(d);
            }
            EosatSatelliteModel.BuildMarkers(container, d);
            return inst.transform;
        }

        // ---------------- geometry self-check (prefab only, no scene needed) ----------------
        /// <summary>Checks the saved prefab: panels level when deployed, flush (2 mm tolerance) when stowed, antenna folds along the bus.</summary>
        public static List<string> CheckGeometry()
        {
            var fails = new List<string>();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (!prefab) { fails.Add("v3 prefab missing: run EOSAT > Import v3 CAD STL Model"); return fails; }
            Mesh MeshOf(string hinge) => prefab.transform.Find(hinge).GetComponentInChildren<MeshFilter>().sharedMesh;
            const float tol = 0.002f, half = 0.05f;
            foreach (var (name, hingePos, side) in new[] { (HingeAName, HingeA, 1f), (HingeBName, HingeB, -1f) })
            {
                var mesh = MeshOf(name);
                var verts = mesh.vertices;
                var slabLocal = mesh.GetTriangles(0).Select(i => verts[i]).ToList();      // panel slab only (submesh 0)
                float flat = slabLocal.Max(p => Mathf.Abs(p.y));
                if (flat > 0.0035f) fails.Add($"{name}: not level when deployed (max |y| {flat * 1000f:0.0} mm)");
                if (slabLocal.Max(p => p.x * side) < 0.3f) fails.Add($"{name}: does not extend outward along {(side > 0 ? "+x" : "-x")}");
                var stow = Quaternion.AngleAxis(side * PanelStowedDeg, Vector3.forward);
                var slab = slabLocal.Select(p => hingePos + stow * p).ToList();
                float inside = slab.Max(p => half - p.x * side);
                if (inside > tol) fails.Add($"{name}: stowed panel cuts {inside * 1000f:0.0} mm into the bus");
                if (slab.Max(p => p.y) > BusSize.y * 0.5f + tol) fails.Add($"{name}: stowed panel hangs below the nadir deck");
            }
            var ant = MeshOf(AntennaHingeName).vertices;
            var fold = Quaternion.Euler(AntennaStowedDeg, 0f, 0f);
            Vector3 tip = ant.OrderBy(p => p.z).First();
            Vector3 stowedTip = fold * tip;
            if (Mathf.Abs(tip.z + AntennaLength) > 0.002f) fails.Add($"antenna deployed tip at z {tip.z:0.000} (want -{AntennaLength})");
            if (Mathf.Abs(stowedTip.y - AntennaLength) > 0.004f || Mathf.Abs(stowedTip.z) > 0.004f) fails.Add($"antenna stowed tip {stowedTip:F3} (want (0, +0.2, 0): folded toward nadir)");
            float antInside = ant.Max(p => (fold * p + HingeAntenna).z) - (-BusSize.z * 0.5f);
            if (antInside > 0f) fails.Add($"stowed antenna cuts {antInside * 1000f:0.0} mm into the bus");
            return fails;
        }

        // ---------------- helpers ----------------
        static Transform Hinge(Transform parent, string name, Vector3 pos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false); t.localPosition = pos;
            return t;
        }

        static void Part(Transform parent, string name, Vector3 pos, Mesh mesh, params Material[] mats)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false); go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats.Take(mesh.subMeshCount).ToArray();
        }

        static Mesh SaveMesh(Mesh m)
        {
            string path = MeshDir + "/" + m.name + ".asset";
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (!old) { AssetDatabase.CreateAsset(m, path); return m; }
            EditorUtility.CopySerialized(m, old);                      // keep the GUID: scenes and the prefab keep their references
            old.name = m.name;
            EditorUtility.SetDirty(old);
            return old;
        }

        static Material Lit(string name, Color c, float metal, float smooth)
        {
            string path = "Assets/EOSAT/Materials/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c); m.SetFloat("_Metallic", metal); m.SetFloat("_Smoothness", smooth);
            EditorUtility.SetDirty(m);
            return m;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
