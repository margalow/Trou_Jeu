using System;

using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Editor-supplied hook that seeds a freshly added component with the project's component defaults.
    // The editor assembly assigns this on load (see PhysicsComponentDefaults).
    // It stays null in a player, where Reset never runs and the editor project settings cannot be read anyway.
    // Each component family calls this at the end of its Reset, so adding through the Inspector and adding from an editor script seed identically.
    internal static class PhysicsComponentDefaultsHook
    {
        // NoAutoStaticsCleanup: the editor assigns this once from [InitializeOnLoadMethod], which does not re-run on play-mode transitions.
        // Auto-clearing it on a transition would silently stop seeding until the next recompile.
        [NoAutoStaticsCleanup]
        internal static Action<Component> apply;
    }
}
