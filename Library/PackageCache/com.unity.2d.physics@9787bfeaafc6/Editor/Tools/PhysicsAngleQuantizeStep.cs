using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Preset rotation-quantize steps for the frame element's angle grip (the "Angle Quantize" tool setting).
    // Off leaves the drag at full precision; every other step rounds the dragged angle to that many degrees.
    internal enum PhysicsAngleQuantizeStep
    {
        [InspectorName("Off")]
        Off = 0,

        [InspectorName("0.1°")]
        OneTenthDegree = 1,

        [InspectorName("0.25°")]
        QuarterDegree = 2,

        [InspectorName("0.5°")]
        HalfDegree = 3,

        [InspectorName("1°")]
        OneDegree = 4,

        [InspectorName("10°")]
        TenDegrees = 5,

        [InspectorName("15°")]
        FifteenDegrees = 6,

        [InspectorName("30°")]
        ThirtyDegrees = 7,

        [InspectorName("45°")]
        FortyFiveDegrees = 8,

        [InspectorName("90°")]
        NinetyDegrees = 9
    }

    // Converts between the preset step and the plain degree value carried by the tool settings and the scene-handle context.
    internal static class PhysicsAngleQuantizeStepExtensions
    {
        public static float ToDegrees(this PhysicsAngleQuantizeStep step) => step switch
        {
            PhysicsAngleQuantizeStep.Off => 0f,
            PhysicsAngleQuantizeStep.OneTenthDegree => 0.1f,
            PhysicsAngleQuantizeStep.QuarterDegree => 0.25f,
            PhysicsAngleQuantizeStep.HalfDegree => 0.5f,
            PhysicsAngleQuantizeStep.OneDegree => 1f,
            PhysicsAngleQuantizeStep.TenDegrees => 10f,
            PhysicsAngleQuantizeStep.FifteenDegrees => 15f,
            PhysicsAngleQuantizeStep.ThirtyDegrees => 30f,
            PhysicsAngleQuantizeStep.FortyFiveDegrees => 45f,
            PhysicsAngleQuantizeStep.NinetyDegrees => 90f,
            _ => 0.1f
        };

        // Maps a persisted degree value back to its preset step, falling back to the default step for anything that
        // does not land exactly on one of the presets (e.g. a value from a future version of this setting).
        public static PhysicsAngleQuantizeStep FromDegrees(float degrees) => degrees switch
        {
            <= 0f => PhysicsAngleQuantizeStep.Off,
            0.1f => PhysicsAngleQuantizeStep.OneTenthDegree,
            0.25f => PhysicsAngleQuantizeStep.QuarterDegree,
            0.5f => PhysicsAngleQuantizeStep.HalfDegree,
            1f => PhysicsAngleQuantizeStep.OneDegree,
            10f => PhysicsAngleQuantizeStep.TenDegrees,
            15f => PhysicsAngleQuantizeStep.FifteenDegrees,
            30f => PhysicsAngleQuantizeStep.ThirtyDegrees,
            45f => PhysicsAngleQuantizeStep.FortyFiveDegrees,
            90f => PhysicsAngleQuantizeStep.NinetyDegrees,
            _ => PhysicsAngleQuantizeStep.OneTenthDegree
        };
    }
}
