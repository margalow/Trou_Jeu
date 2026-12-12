using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Works out why a component built no shape or no joint, and returns the sentence its inspector shows.
    // Lives here rather than on the components because the sentences are editor text: a player build shows none of them, and every piece of state they read is reachable from this assembly.
    // Each reason is translated at the point it is built, so the English text is the lookup key with nothing substituted into it yet.
    internal static class PhysicsComponentDiagnostics
    {
        // Why this area has no shapes, or null when the cause is one the inspector reports another way.
        // The pose causes are universal; the geometry causes are per area type.
        internal static string DescribeNoShapeReason(PhysicsArea area)
        {
            var pose = area.resolvedPose;

            // A pose in Composite Mode never has a body, so an area that CAN contribute to a composite has no shapes of its own by design.
            // That is correct, not a problem, and the inspector shows its own Info note for it instead.
            // An area that CANNOT contribute (a segment, a chain segment, or a nested composite) is a real misconfiguration: its pose is committed to a composite it will never feed, and it builds nothing of its own either.
            if (pose != null && pose.compositeMode)
            {
                return area.canContributeToComposer
                    ? null
                    : string.Format(L10n.Tr("This {0}'s {1} is in Composite Mode, but this area cannot contribute to a {2}, so it will never be used."),
                        area.GetType().Name, nameof(PhysicsPose), nameof(PhysicsAreaComposite));
            }

            // Neither unassigned-pose case is described here, so only one box ever shows for it.
            // An Auto search that found nothing is reported by needsPoseOnThisGameObject, so the inspector can offer to add the pose rather than only describe the problem.
            // An unassigned Custom reference is reported under the Pose Target property it is about.
            if (pose == null)
                return null;

            if (!pose.body.isValid)
                return string.Format(L10n.Tr("The {0} '{1}' has no valid body yet."), nameof(PhysicsPose), pose.name);

            return DescribeNoGeometryReason(area) ?? L10n.Tr("No shape was created.");
        }

        // Why this constraint has no joint, or null when the cause is one the inspector reports another way.
        internal static string DescribeNoJointReason(PhysicsConstraint constraint)
        {
            var poseA = constraint.resolvedPoseA;
            var poseB = constraint.resolvedPoseB;

            // No unassigned-pose case is described here, so only one box ever shows for it.
            // An Auto search that found nothing for Pose A is reported by needsPoseOnThisGameObject; an unassigned explicit reference is reported under the property it is about.
            if (poseA == null || poseB == null)
                return null;

            if (poseA == poseB)
                return string.Format(L10n.Tr("Pose A and Pose B are the same {0} ('{1}')."), nameof(PhysicsPose), poseA.name);

            if (!poseA.body.isValid)
                return string.Format(L10n.Tr("Pose A ('{0}') has no valid body yet."), poseA.name);

            if (!poseB.body.isValid)
                return string.Format(L10n.Tr("Pose B ('{0}') has no valid body yet."), poseB.name);

            if (poseA.body == poseB.body)
                return L10n.Tr("Pose A and Pose B refer to the same body.");

            if (poseA.body.world != poseB.body.world)
                return L10n.Tr("Pose A and Pose B are in different simulations.");

            return L10n.Tr("No joint was created.");
        }

        // Warns that this constraint is anchored to a pose that will never have a body.
        // Unlike an area on such a pose, which is a valid shape source, a constraint depending on that pose's body is a misconfiguration.
        // Null when neither resolved pose is in Composite Mode.
        internal static string DescribeCompositeModeWarning(PhysicsConstraint constraint)
        {
            var inCompositeMode = (constraint.resolvedPoseA != null && constraint.resolvedPoseA.compositeMode)
                                  || (constraint.resolvedPoseB != null && constraint.resolvedPoseB.compositeMode);

            return inCompositeMode
                ? string.Format(L10n.Tr("This {0} is incorrectly attached to a PhysicsPose in Composite mode."), constraint.GetType().Name)
                : null;
        }

        #region Internal

        // The geometry cause for the area types that have one of their own, or null for a generic failure.
        // Only reached once the owning pose and its body have resolved, so neither needs describing here.
        private static string DescribeNoGeometryReason(PhysicsArea area) => area switch
        {
            PhysicsAreaSprite sprite => DescribeSprite(sprite),
            PhysicsAreaPath path => DescribePath(path),
            PhysicsAreaComposite composite => DescribeComposite(composite),
            _ => null
        };

        private static string DescribeSprite(PhysicsAreaSprite sprite)
        {
            if (sprite.spriteSource == PhysicsAreaSprite.SpriteSourceType.SpriteRenderer && !sprite.TryGetComponent<SpriteRenderer>(out _))
                return string.Format(L10n.Tr("No {0} on this GameObject."), nameof(SpriteRenderer));

            var resolved = sprite.ResolveSprite();
            if (resolved == null)
            {
                return sprite.spriteSource == PhysicsAreaSprite.SpriteSourceType.Custom
                    ? L10n.Tr("No sprite assigned.")
                    : L10n.Tr("The SpriteRenderer has no sprite assigned.");
            }

            // A sprite is present but its physics outline is missing or degenerate.
            var group = PhysicsSpriteCache.GetContourGroup(resolved);
            return group == null || !group.isValid
                ? string.Format(L10n.Tr("The sprite '{0}' has no physics outline."), resolved.name)
                : null;
        }

        private static string DescribePath(PhysicsAreaPath path)
        {
            var geometry = path.activeGeometry;

            if (geometry.vertexCount < 2)
                return L10n.Tr("The path needs at least two vertices to build a segment.");

            if (!geometry.areEdgesValid)
                return L10n.Tr("The path's vertices are all closer together than the minimum edge length, so nothing remains to build once they merge.");

            return null;
        }

        private static string DescribeComposite(PhysicsAreaComposite composite)
        {
            var geometry = composite.activeGeometry;
            return geometry == null || !geometry.isValid ? L10n.Tr("No valid layers are present.") : null;
        }

        #endregion
    }
}
