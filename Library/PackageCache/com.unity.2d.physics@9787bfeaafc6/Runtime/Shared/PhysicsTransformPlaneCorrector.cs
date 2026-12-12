using System.Collections.Generic;

using Unity.Collections;
using Unity.Profiling;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Jobs;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Unity.U2D.Physics
{
    // Re-expresses Unity Transforms on the new plane when a world's transform plane changes after objects are already placed.
    // Every Transform owned by the changed world keeps its 2D pose while it is rebuilt on the new plane, carrying the out-of-plane depth across.
    // This assists the non-recommended practice of changing the plane after laying objects out; the recommended path is to choose the plane first.
    // The swap is lossless: nothing moves in 2D, each Transform is made to mirror its owner on the new plane.
    // A basis plane maps component-wise, so each Transform is permuted directly. A custom plane has no such mapping, so each body writes its own pose out through the plane instead.
    internal static partial class PhysicsTransformPlaneCorrector
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void RuntimeInitialize() => Subscribe();

#if UNITY_EDITOR
        [InitializeOnLoadMethod]
        private static void EditorInitialize() => Subscribe();
#endif

        // The cached handler delegate, created once and reused so subscribe/unsubscribe never allocates a fresh delegate per call.
        // NoAutoStaticsCleanup: the live subscription holds this exact instance, so clearing it on a play transition would leave OnCodeUnloading unable to unsubscribe it.
        [NoAutoStaticsCleanup]
        private static PhysicsEvents.WorldTransformPlaneChangeEventHandler s_OnWorldTransformPlaneChangeHandler;

        // Hook the change event exactly once.
        // Both entry points can run for a single domain (edit-mode load, then play-mode start), so drop any existing hook before adding.
        private static void Subscribe()
        {
            s_OnWorldTransformPlaneChangeHandler ??= OnWorldTransformPlaneChange;

            PhysicsEvents.WorldTransformPlaneChange -= s_OnWorldTransformPlaneChangeHandler;
            PhysicsEvents.WorldTransformPlaneChange += s_OnWorldTransformPlaneChangeHandler;
        }

        // Drop the subscription before the domain unloads so no stale delegate survives into the next domain.
        [OnCodeUnloading]
        private static void OnCodeUnloading() => PhysicsEvents.WorldTransformPlaneChange -= s_OnWorldTransformPlaneChangeHandler;

        // Rebuild every Transform owned by the changed world onto the new plane.
        private static void OnWorldTransformPlaneChange(PhysicsWorld world, PhysicsWorld.TransformPlane oldPlane, PhysicsWorld.TransformPlane newPlane)
        {
            if (!world.isValid)
                return;

            // A world that never writes transforms cannot scramble them on a plane change, so there is nothing to correct.
            // This also skips the editor's draw-only world (write mode Off), whose proxy bodies target scene Transforms and would otherwise double-correct them.
            var transformWriteMode = world.transformWriteMode;
            if (transformWriteMode == PhysicsWorld.TransformWriteMode.Off)
                return;

            using var _ = s_ProfilerMarker.Auto();

            // A custom plane has no component-wise mapping to swizzle, so each body writes its own pose out through the new plane instead.
            if (oldPlane == PhysicsWorld.TransformPlane.Custom || newPlane == PhysicsWorld.TransformPlane.Custom)
            {
                WriteCustomPlanePoses(world);
                return;
            }

            // Collect every Transform owned by the world (bodies, shapes, and joints), deduped and filled natively in one call.
            using var transforms = world.GetOwnedTransforms();
            if (transforms.length == 0)
                return;

            AddAncestors(transforms);

#if UNITY_EDITOR
            // Record a single undo step so an accidental plane change is recoverable while authoring.
            // Play mode does not record undo, so this is limited to edit mode.
            if (!Application.isPlaying)
            {
                var owners = new Object[transforms.length];
                for (var i = 0; i < transforms.length; ++i)
                    owners[i] = transforms[i];

                Undo.RecordObjects(owners, "Change Transform Plane");
            }
#endif

            // Slow mode preserves any out-of-plane rotation; every other mode collapses it, matching how the world writes a body pose.
            var slow = transformWriteMode == PhysicsWorld.TransformWriteMode.Slow3D;

            new SwizzleJob { oldPlane = oldPlane, newPlane = newPlane, slow = slow }.Schedule(transforms).Complete();
        }

        // Write every body's pose out through the world's custom plane, leaving the bodies themselves untouched.
        // A custom plane is a presentation mapping, so changing it relocates where a body appears rather than where it is in the simulation.
        // The engine's own projection is reused, so a Transform lands exactly where the simulation's own transform write would put it.
        private static void WriteCustomPlanePoses(PhysicsWorld world)
        {
            using var bodies = world.GetBodies(Allocator.Temp);
            if (bodies.Length == 0)
                return;

#if UNITY_EDITOR
            // Record a single undo step so an accidental plane change is recoverable while authoring.
            // The record is also what marks the scene modified, since a plane change usually comes from editing a shared asset, which dirties only that asset.
            // Play mode does not record undo, so this is limited to edit mode.
            if (!Application.isPlaying)
            {
                var owners = new List<Object>(bodies.Length);
                for (var i = 0; i < bodies.Length; ++i)
                {
                    var transform = bodies[i].transformObject;
                    if (transform != null)
                        owners.Add(transform);
                }

                if (owners.Count > 0)
                    Undo.RecordObjects(owners.ToArray(), "Change Transform Plane");
            }
#endif

            for (var i = 0; i < bodies.Length; ++i)
                bodies[i].WritePose();
        }

        // Expand the owned set with every ancestor of each owned Transform, deduped.
        // The local swizzle is only exact when the whole chain from an owned Transform to its root is swizzled: each node's swap composes into the world-space swap.
        // A grouping parent that owns no physics object (offsets, rotation, scale) would otherwise stay expressed on the old plane and scramble the composed result.
        private static void AddAncestors(TransformAccessArray transforms)
        {
            var seen = new HashSet<Transform>();

            for (var i = 0; i < transforms.length; ++i)
                seen.Add(transforms[i]);

            for (var i = 0; i < transforms.length; ++i)
            {
                var transform = transforms[i];
                if (transform == null)
                    continue;

                for (var parent = transform.parent; parent != null && seen.Add(parent); parent = parent.parent)
                    transforms.Add(parent);
            }
        }

        // Permute a Vector3's components from the old plane onto the new plane: keep the two in-plane axes and carry the out-of-plane axis across.
        // Used for both local position and local scale, which map through the plane identically.
        private static Vector3 Swizzle(Vector3 value, PhysicsWorld.TransformPlane oldPlane, PhysicsWorld.TransformPlane newPlane)
        {
            var inPlane = PhysicsMath.ToPosition2D(value, oldPlane);
            var outOfPlane = PhysicsMath.GetTranslationIgnoredAxis(value, oldPlane);
            var reference = PhysicsMath.GetTranslationIgnoredAxes(newPlane) * outOfPlane;

            return PhysicsMath.ToPosition3D(inPlane, reference, newPlane);
        }

        // Re-express each owned Transform's LOCAL pose on the new plane, in parallel.
        // Local space is used so the swap needs no knowledge of parents: every owned Transform is permuted independently, with no ride-along to double-correct.
        private struct SwizzleJob : IJobParallelForTransform
        {
            [ReadOnly] public PhysicsWorld.TransformPlane oldPlane;
            [ReadOnly] public PhysicsWorld.TransformPlane newPlane;
            [ReadOnly] public bool slow;

            public void Execute(int index, TransformAccess transformAccess)
            {
                if (!transformAccess.isValid)
                    return;

                var rotation = transformAccess.localRotation;

                // Position and scale map through the plane the same way, so swizzle both.
                // Scale is exact only when a parent does not skew the child, since a parent's rotation or scale is not known here.
                transformAccess.localPosition = Swizzle(transformAccess.localPosition, oldPlane, newPlane);
                transformAccess.localScale = Swizzle(transformAccess.localScale, oldPlane, newPlane);

                // Rotation: read the 2D angle under the old plane, then rebuild it on the new plane.
                var angle = PhysicsMath.ToRotation2D(rotation, oldPlane);
                transformAccess.localRotation = slow
                    ? PhysicsMath.ToRotationSlow3D(angle, rotation, newPlane)
                    : PhysicsMath.ToRotationFast3D(angle, newPlane);
            }
        }

        private static readonly ProfilerMarker s_ProfilerMarker = new("PhysicsCore2D.TransformPlaneCorrection");
    }
}
