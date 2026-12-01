// EosatPassthroughManifest.cs - Android build hook.
// Horizon OS only starts Insight Passthrough for apps whose manifest declares com.oculus.feature.PASSTHROUGH.
// Meta's own manifest patch did not run for the Pass 4 APK (passthrough never initialised on the Quest Pro), so add it here.

using System.IO;
using UnityEditor.Android;

namespace Eosat.EditorTools
{
    public class EosatPassthroughManifest : IPostGenerateGradleAndroidProject
    {
        public const string Feature = "<uses-feature android:name=\"com.oculus.feature.PASSTHROUGH\" android:required=\"true\" />";

        public int callbackOrder => 10000;   // after Meta / OpenXR manifest steps

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (File.Exists(manifest)) File.WriteAllText(manifest, AddFeature(File.ReadAllText(manifest)));
        }

        /// <summary>Insert the passthrough feature before &lt;application&gt; once.</summary>
        public static string AddFeature(string xml)
        {
            if (xml.Contains("com.oculus.feature.PASSTHROUGH")) return xml;
            int i = xml.IndexOf("<application", System.StringComparison.Ordinal);
            return i < 0 ? xml : xml.Insert(i, Feature + "\n  ");
        }
    }
}
