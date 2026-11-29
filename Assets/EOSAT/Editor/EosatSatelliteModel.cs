// EosatSatelliteModel.cs - payload / zenith markers on the EOSAT-1 model, and "update the open scene" for the v3 CAD model.
//
// The model itself is the SolidWorks v3 assembly (EosatV3CadImporter): 6U bus 100 x 370 x 231.5 mm (Unity x, y, z),
// two solar panels on the +/-x big faces (Panel A = +x = wing_py, Panel B = -x = wing_my), antenna on the -z face.
// Unity model axes (body -> Unity): x = body +X, y = body +Z (nadir, down), z = body +Y.
// Menu "EOSAT > Rebuild Satellite Model (v3 CAD)" updates every model in the open scene in place.

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Eosat.EditorTools
{
    public static class EosatSatelliteModel
    {
        public static Vector3 BusMeters => EosatV3CadImporter.BusSize;   // Unity x, y, z

        // ---------- payload (+Z) and zenith (-Z) markers ----------
        /// <summary>Teal aperture ring + boresight arrow on the nadir deck, gold plate + arrow on the zenith deck, with labels.</summary>
        public static void BuildMarkers(Transform container, DeployablesAnimator deploy)
        {
            var old = container.Find("Orientation Markers");
            if (old) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject("Orientation Markers").transform;
            root.SetParent(container, false);
            var teal = Unlit("EOSAT_PayloadMarker", new Color(0.1f, 0.9f, 0.85f));
            var gold = Unlit("EOSAT_ZenithMarker", new Color(1f, 0.8f, 0.2f));
            float half = BusMeters.y * 0.5f;

            // Payload (+Z body = Unity +y, the nadir deck): ring around the imager lens + boresight arrow.
            Prim(PrimitiveType.Cylinder, "Payload aperture ring (+Z)", root, new Vector3(0f, half + 0.0015f, 0f), new Vector3(0.075f, 0.0015f, 0.075f), teal);
            var pArrow = new GameObject("Payload boresight (+Z)").transform; pArrow.SetParent(root, false);
            pArrow.localPosition = new Vector3(0f, half, 0f);
            Prim(PrimitiveType.Cylinder, "Shaft", pArrow, new Vector3(0f, 0.12f, 0f), new Vector3(0.008f, 0.12f, 0.008f), teal);
            Prim(PrimitiveType.Sphere, "Tip", pArrow, new Vector3(0f, 0.25f, 0f), Vector3.one * 0.022f, teal);
            var pLabel = Label(root, "Payload label", "PAYLOAD (+Z)", new Vector3(0f, half + 0.30f, 0f), new Color(0.45f, 1f, 0.95f));

            // Zenith (-Z body = Unity -y, the top deck): plate + arrow, clear of the panel hinge (+x edge) and the antenna (+z).
            var zp = new Vector3(-0.02f, -half, -0.06f);
            Prim(PrimitiveType.Cube, "Zenith plate (-Z)", root, zp + Vector3.down * 0.002f, new Vector3(0.05f, 0.004f, 0.05f), gold);
            var zArrow = new GameObject("Zenith arrow (-Z)").transform; zArrow.SetParent(root, false);
            zArrow.localPosition = zp;
            var shaft = Prim(PrimitiveType.Cylinder, "Shaft", zArrow, new Vector3(0f, -0.09f, 0f), new Vector3(0.008f, 0.09f, 0.008f), gold);
            Prim(PrimitiveType.Sphere, "Tip", zArrow, new Vector3(0f, -0.19f, 0f), Vector3.one * 0.022f, gold);
            var zLabel = Label(root, "Zenith label", "ZENITH (-Z)", zp + new Vector3(0f, -0.26f, 0f), new Color(1f, 0.88f, 0.45f));

            var om = root.gameObject.AddComponent<OrientationMarkers>();
            om.deployables = deploy; om.payloadArrow = pArrow; om.zenithArrow = zArrow;
            om.payloadLabel = pLabel; om.zenithLabel = zLabel; om.zenithArrowRenderer = shaft.GetComponent<Renderer>();
        }

        static Transform Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        static TextMesh Label(Transform parent, string name, string text, Vector3 pos, Color c)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var tm = go.AddComponent<TextMesh>();
            tm.font = font; tm.text = text; tm.fontSize = 100; tm.characterSize = 0.0045f;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = c; tm.richText = true;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            go.AddComponent<Billboard>();
            return tm;
        }

        static Material Unlit(string name, Color c)
        {
            string path = "Assets/EOSAT/Materials/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m)
            {
                var sh = Shader.Find("Universal Render Pipeline/Unlit");
                if (!sh) sh = Shader.Find("Unlit/Color");
                m = new Material(sh) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            EditorUtility.SetDirty(m);
            return m;
        }

        // ---------- update models already in a scene ----------
        [MenuItem("EOSAT/Rebuild Satellite Model (v3 CAD)")]
        public static void Menu() => Debug.Log(UpdateOpenScene());

        public static string UpdateOpenScene()
        {
            int n = 0;
            foreach (var d in Object.FindObjectsByType<DeployablesAnimator>(FindObjectsInactive.Include))
            {
                var container = EosatV3CadImporter.ContainerOf(d);
                if (!container) continue;
                EosatV3CadImporter.Apply(container, d);
                n++;
            }
            var scene = EditorSceneManager.GetActiveScene();
            if (n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
            return "Satellite model: v3 CAD (bus, Panel A +x, Panel B -x, antenna) on " + n + " model(s) in " + scene.path;
        }
    }
}
