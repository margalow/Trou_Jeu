using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Seeds the project's component defaults onto a freshly-added component.
    // It fills the runtime PhysicsComponentDefaultsHook, which each component family calls from its Reset.
    // Reset runs for every edit-mode add (the Inspector, an editor script's AddComponent, and ObjectFactory), so all of them seed the same way; it never runs at runtime or on scene load, so existing components keep their serialized values.
    // It seeds each family's starting Callback Source from PhysicsPackageEditorSettings2D.
    internal static class PhysicsComponentDefaults
    {
        [InitializeOnLoadMethod]
        private static void Register() => PhysicsComponentDefaultsHook.apply = Apply;

        private static void Apply(Component component)
        {
            var settings = PhysicsPackageEditorSettings2D.instance;

            // Reset already ran on the live instance, so write the fields directly; they persist with the rest of the reset state.
            switch (component)
            {
                case PhysicsPose pose:
                    pose.m_CallbackSource = settings.defaultPoseCallbackSource;
                    break;

                case PhysicsArea area:
                    area.m_CallbackSource = settings.defaultAreaCallbackSource;
                    break;

                case PhysicsConstraint constraint:
                    constraint.m_CallbackSource = settings.defaultConstraintCallbackSource;
                    break;
            }
        }
    }
}
