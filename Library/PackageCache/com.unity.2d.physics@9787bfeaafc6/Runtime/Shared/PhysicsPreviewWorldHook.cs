using Unity.Scripting.LifecycleManagement;
using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Editor-supplied hooks that keep a component authored inside a preview scene, such as a Prefab open in Prefab Mode, out of the user's worlds.
    // Without them a prefab's components build their bodies in the world their pose names, which is the user's default world or one of their simulation worlds, so the prefab collides with scene content and is stepped alongside it.
    // The editor assembly assigns them on load (see PhysicsPreviewWorlds).
    // They stay null in a player, where no preview scene exists, so a build resolves worlds exactly as it would without them.
    internal static class PhysicsPreviewWorldHook
    {
        // Reports whether `provider` is in a preview scene, and if so, the isolated world it must build in.
        // Returning true with an invalid world means the provider belongs to a preview scene whose world could not be created, in which case nothing is built.
        // That is deliberate: falling back to the named world would put the prefab's bodies straight back into the world this exists to keep them out of.
        internal delegate bool TryGetPreviewWorldDelegate(PhysicsWorldProvider provider, PhysicsSimulationWorld asset, out PhysicsWorld world);

        // Reports whether `component` is in a preview scene, without asking for a world.
        // Used by a component that names a world but builds nothing in it, so has nothing to resolve.
        internal delegate bool IsPreviewSceneObjectDelegate(Component component);

        // Whether this component is authored inside a preview scene.
        // False in a player, where the hook is null because no preview scene exists.
        internal static bool IsPreviewSceneObject(Component component) => isPreviewSceneObject != null && isPreviewSceneObject(component);

        // NoAutoStaticsCleanup: the editor assigns these once from its code-loaded hook, which does not re-run on play-mode transitions.
        // Auto-clearing them on a transition would silently send every preview scene's components back into the user's worlds until the next recompile.
        [NoAutoStaticsCleanup]
        internal static TryGetPreviewWorldDelegate tryGetPreviewWorld;
        [NoAutoStaticsCleanup]
        internal static IsPreviewSceneObjectDelegate isPreviewSceneObject;
    }
}
