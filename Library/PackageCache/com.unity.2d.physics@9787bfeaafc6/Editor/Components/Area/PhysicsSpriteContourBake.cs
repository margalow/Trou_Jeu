using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Authoring action on the PhysicsAreaSprite component context menu.
    // Bakes the area's currently resolved sprite's physics outline into a new PhysicsContourGroupGeometry asset.
    // The baked contour can be hand-edited with the contour tool, decoupled from the sprite, or shared between objects.
    // The outline is authored as a sprite physics outline in the Sprite Editor and is not otherwise editable here.
    // The asset is created in the active Project window folder, named after the sprite, with the name ready to edit inline.
    // Built on public API (PhysicsSpriteCache.GetContourGroup is public) plus the area's internal ResolveSprite (same assembly).
    internal static class PhysicsSpriteContourBake
    {
        private const string MenuPath = "CONTEXT/" + nameof(PhysicsAreaSprite) + "/Bake Physics Contour Group";

        // Only offer the item when the area currently resolves a sprite (SpriteRenderer or Custom source).
        [MenuItem(MenuPath, true)]
        private static bool ValidateBake(MenuCommand command)
            => command.context is PhysicsAreaSprite area && area.ResolveSprite() != null;

        [MenuItem(MenuPath)]
        private static void Bake(MenuCommand command)
        {
            var area = (PhysicsAreaSprite)command.context;
            var sprite = area.ResolveSprite();

            // The cache hands back the sprite's identity-space physics outline as a contour group.
            var cached = PhysicsSpriteCache.GetContourGroup(sprite);
            if (cached == null || cached.contourCount == 0)
            {
                EditorUtility.DisplayDialog(
                    L10n.Tr("Bake Physics Contour Group"),
                    string.Format(L10n.Tr("'{0}' has no physics outline to bake. Author one in the Sprite Editor first."), sprite.name),
                    L10n.Tr("OK"));
                return;
            }

            // Deep-copy out of the shared cache rather than assigning its instances directly.
            // The cache returns its own ContourGroupGeometry / ContourGeometry instances.
            // Assigning them directly onto the asset would let a later edit of the asset mutate the cache and corrupt every sprite instance using it.
            var contour = new ContourGroupGeometry();
            foreach (var c in cached)
                contour.Add(new ContourGeometry(c));

            var asset = ScriptableObject.CreateInstance<PhysicsContourGroupGeometry>();
            asset.value = contour;

            // Ask where to save it, offering a name taken from the source sprite.
            PhysicsAssetCreation.SaveNewAsset(asset, $"{sprite.name} Contour");
        }
    }
}
