using System;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // The user preference for which kinds of component stay editable while the Editor is playing.
    // The preference and its storage live here; the components only ever see the answer, pushed down to PhysicsAuthoringAllowance.
    internal static class PhysicsPlayModeEditPrefs
    {
        // Which kinds of component may be authored while the Editor is playing.
        // Each kind is opted into separately: a pose or constraint write rewrites the whole body or joint, which a user has to accept deliberately.
        [Flags]
        internal enum PlayModeEditTargets
        {
            None = 0,
            Area = 1,
            Pose = 2,
            Constraint = 4
        }

        // Push the stored preference into the runtime allowance on load, before any component can consult it.
        [InitializeOnLoadMethod]
        private static void Initialize() => PushToRuntime();

        // Drops any stale subscribers left over from a domain reload, so a destroyed editor/tool instance is never invoked afterward.
        internal static void ClearSubscribers() => Changed = null;

        // Whether the given kind of component may be authored right now.
        // True outside play mode, where everything is editable.
        internal static bool AllowsEdit(PlayModeEditTargets target) => !Application.isPlaying || (playModeEditTargets & target) != 0;

        // Which components inspector fields, OnValidate's auto-apply, and the scene tools may edit while the Editor is playing.
        internal static PlayModeEditTargets playModeEditTargets
        {
            get => (PlayModeEditTargets)EditorPrefs.GetInt(PrefsKey, (int)PlayModeEditTargets.None);
            set
            {
                EditorPrefs.SetInt(PrefsKey, (int)value);
                PushToRuntime();
                Changed?.Invoke();
            }
        }

        #region Internal

        private const string PrefsKey = "Unity.U2D.Physics.PlayModeEditTargets";

        // Hand the current preference to the components' side of the fence.
        // The two enums carry the same three kinds with the same values, so the cast is the whole mapping.
        private static void PushToRuntime() => PhysicsAuthoringAllowance.SetAllowed((PhysicsAuthoringAllowance.Targets)playModeEditTargets);

        // Raised whenever playModeEditTargets changes, so open inspectors and active scene tools can react immediately.
        // NoAutoStaticsCleanup: some subscribers attach from a static constructor (the scene tools), so auto-nulling on a play-mode transition would drop them with no re-subscribe.
        // PhysicsComponentEditor.OnCodeUnloading clears it via ClearSubscribers on a genuine unload instead.
        [NoAutoStaticsCleanup]
        internal static event Action Changed;

        #endregion
    }
}
