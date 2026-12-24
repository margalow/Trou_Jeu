using System;
using TMPro;
using UnityEditor;

/// <summary>
/// Keeps generated dynamic font caches out of saved project assets.
/// Unity invokes this automatically; no contributor setup is required.
/// </summary>
public sealed class DynamicFontSaveProcessor : AssetModificationProcessor
{
    private static bool isClearing;

    private static string[] OnWillSaveAssets(string[] paths)
    {
        if (isClearing)
            return paths;

        isClearing = true;
        try
        {
            foreach (string path in paths)
            {
                // Never modify package assets or unrelated asset types.
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) ||
                    !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                    continue;

                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                if (font == null || font.atlasPopulationMode == AtlasPopulationMode.Static)
                    continue;

                // Avoid dirtying an already empty asset again on the next save.
                var textures = font.atlasTextures;
                if (font.characterTable.Count == 0 && font.glyphTable.Count == 0 &&
                    textures.Length == 1 && textures[0] != null &&
                    textures[0].width == 1 && textures[0].height == 1)
                    continue;

                // This is TMP's Clear Dynamic Data operation. Font settings,
                // source font references and the asset GUID remain intact.
                font.ClearFontAssetData(setAtlasSizeToZero: true);
                EditorUtility.SetDirty(font);
                foreach (var texture in font.atlasTextures)
                {
                    if (texture != null)
                        EditorUtility.SetDirty(texture);
                }
            }
        }
        finally
        {
            isClearing = false;
        }

        // Do not call SaveAssets here: Unity is already saving these paths.
        return paths;
    }
}
