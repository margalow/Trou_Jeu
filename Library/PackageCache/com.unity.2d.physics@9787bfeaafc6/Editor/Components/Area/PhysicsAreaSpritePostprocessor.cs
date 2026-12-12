using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Editor-only convenience: invalidates the shared sprite-geometry cache for every reimported sprite.
    // Triggered by, for example, editing the physics outline in the Sprite Editor and applying it, or changing the pixels-per-unit.
    // Invalidation raises PhysicsSpriteExtensions.physicsGeometryChanged, so every consumer rebuilds itself: a sprite area, a tilemap, a user's own component.
    // This postprocessor knows about none of them; it only clears the cache and lets the event do the rest.
    // Reimport is a rare authoring event and invalidation is cheap, so every reimported sprite is invalidated without trying to detect whether its physics data actually changed.
    internal sealed class PhysicsAreaSpritePostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            // Nothing imported, or entering/in play mode: do nothing.
            // Asset imports must not rebuild the live simulation.
            if (importedAssets.Length == 0 || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            foreach (var path in importedAssets)
            {
                // Sprites are sub-assets of their texture, so only texture-backed paths can carry any.
                // Skipping other paths avoids loading unrelated assets (scripts, scenes, prefabs) just to find no sprites.
                var mainType = AssetDatabase.GetMainAssetTypeAtPath(path);
                if (mainType == null || !typeof(Texture2D).IsAssignableFrom(mainType))
                    continue;

                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (asset is Sprite sprite)
                        sprite.InvalidatePhysicsGeometry();
                }
            }
        }
    }
}
