using System;

using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Which kinds of component may be authored while the simulation is running.
    // The components consult this before acting on a serialized-field change, which is the only thing they need to know.
    // Nothing here knows why the answer is what it is: in the Editor the answer is a user preference, pushed in from the editor assembly, and in a player nothing writes it so everything stays allowed.
    internal static class PhysicsAuthoringAllowance
    {
        // A kind of component whose authoring can be allowed or refused independently.
        // Separate kinds because a pose or constraint write rewrites the whole body or joint, which a user has to accept deliberately, where an area only rebuilds its shapes.
        [Flags]
        internal enum Targets
        {
            None = 0,
            Area = 1,
            Pose = 2,
            Constraint = 4
        }

        // Whether the given kind of component may be authored right now.
        // True while not playing, where authoring is always allowed.
        internal static bool Allows(Targets target) => !Application.isPlaying || (s_Allowed & target) != 0;

        // Set which kinds may be authored while playing.
        // Written from the editor assembly, which owns the user preference behind it; nothing in a player build calls this.
        internal static void SetAllowed(Targets targets) => s_Allowed = targets;

        #region Internal

        // What is currently allowed while playing.
        // Everything is allowed by default so a player build, where nothing writes this, never silently refuses a change.
        // NoAutoStaticsCleanup: cleared to the default on a play transition would refuse the very authoring the user opted into, and the editor writes this on load rather than per transition.
        [NoAutoStaticsCleanup]
        private static Targets s_Allowed = Targets.Area | Targets.Pose | Targets.Constraint;

        #endregion
    }
}
