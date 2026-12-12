using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    /// <summary>
    /// Loads a package icon by its explicit asset path, choosing the theme-appropriate variant.
    /// The icons follow Unity's "d_" filename convention: the default file is the light-theme color and a d_-prefixed sibling is the dark-theme color.
    /// </summary>
    internal static class PhysicsEditorIcons
    {
        /// <summary>
        /// Loads the icon at the given package path, preferring the d_-prefixed dark-theme sibling when the dark editor theme is active.
        /// Falls back to the base file when the dark variant is missing.
        /// This mirrors what Unity's <c>[Icon]</c> attribute gets for free; direct <c>AssetDatabase.LoadAssetAtPath</c> calls do not apply the skin swap, so this is the loader to use for those.
        /// </summary>
        public static Texture2D Load(string path)
        {
            if (EditorGUIUtility.isProSkin)
            {
                var dark = AssetDatabase.LoadAssetAtPath<Texture2D>(InsertDarkPrefix(path));
                if (dark != null)
                    return dark;
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // Inserts the "d_" filename prefix while keeping the directory, e.g. "…/Tool/ToolPin.png" -> "…/Tool/d_ToolPin.png".
        // Asset paths always use forward slashes, so we split on the last slash rather than using Path helpers.
        private static string InsertDarkPrefix(string path)
        {
            var slash = path.LastIndexOf('/');

            return slash < 0 ? "d_" + path : path.Substring(0, slash + 1) + "d_" + path.Substring(slash + 1);
        }
    }
}
