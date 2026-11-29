// LocalizedText.cs - put on a static UI Text OR a 3D TextMesh label. Remembers its English text and re-applies it in
// the current language whenever LocalizationManager.LanguageChanged fires (and on enable).

using UnityEngine;
using UnityEngine.UI;

namespace Eosat
{
    public class LocalizedText : MonoBehaviour
    {
        [Tooltip("English source text. Empty = take the Text's / TextMesh's own text at start.")]
        [TextArea] public string english;
        Text text;
        TextMesh mesh;

        void Awake()
        {
            text = GetComponent<Text>();
            mesh = GetComponent<TextMesh>();
            if (string.IsNullOrEmpty(english)) english = text ? text.text : mesh ? mesh.text : "";
        }

        void OnEnable() { LocalizationManager.LanguageChanged += Apply; Apply(); }
        void OnDisable() => LocalizationManager.LanguageChanged -= Apply;

        void Apply()
        {
            string t = LocalizationManager.Tr(english);
            if (text) text.text = t;
            if (mesh) mesh.text = t;
        }
    }
}
