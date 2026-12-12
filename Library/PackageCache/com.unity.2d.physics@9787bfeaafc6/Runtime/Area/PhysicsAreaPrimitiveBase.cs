using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// The base for the areas that add exactly one shape: <see cref="PhysicsAreaCircle"/>, <see cref="PhysicsAreaCapsule"/>, <see cref="PhysicsAreaPolygon"/>, <see cref="PhysicsAreaSegment"/>, and <see cref="PhysicsAreaPrimitive"/>.
    /// Because there is only one shape, changing its geometry updates that shape where it is rather than destroying and recreating it, which is what makes dragging a handle in the Scene view smooth.
    /// </summary>
    /// <remarks>
    /// You cannot derive this yourself, and there is nothing to add: the shapes a single primitive can be are a fixed set and all of them are here. For an area of your own, derive <see cref="PhysicsArea"/> and implement <see cref="PhysicsArea.GenerateShapes(in PhysicsAreaShapeContext)"/>.
    /// </remarks>
    public abstract class PhysicsAreaPrimitiveBase : PhysicsArea
    {
        // Only this assembly can construct (and therefore derive) a primitive base.
        // External assemblies have no accessible constructor, so they cannot subclass it.
        private protected PhysicsAreaPrimitiveBase() { }

        /// <summary>
        /// Called to build this primitive's one shape on the body of the owning pose.
        /// </summary>
        /// <remarks>
        /// Transform the authored geometry by <see cref="PhysicsAreaShapeContext.relative"/> to place it, because the shape is built in the body's local space rather than the area's, then create it through <paramref name="context"/> so the area owns it from creation.
        /// </remarks>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shape.</param>
        /// <returns>The created shape, or an invalid shape when the geometry could not be built.</returns>
        protected abstract PhysicsShape BuildShape(in PhysicsAreaShapeContext context);

        /// <summary>
        /// Called to write this primitive's geometry onto its existing live shape in place, without recreating it.
        /// </summary>
        /// <remarks>
        /// Write through the shape's own typed geometry setter (for instance <c>circleGeometry</c> for a circle). Invalid geometry is ignored rather than applied.
        /// </remarks>
        /// <param name="physicsShape">Live shape to update.</param>
        /// <param name="relative">Matrix mapping geometry authored in this area's space into the body's local space.</param>
        /// <param name="applyScaleRadius">Whether the scale carried by <paramref name="relative"/> also scales the geometry's radius.</param>
        protected abstract void ApplyGeometryToShape(PhysicsShape physicsShape, Matrix4x4 relative, bool applyScaleRadius);

        // The filled primitives (circle, capsule, polygon, and the dynamic area's filled types) override AddCompositeLayers to add their geometry.
        // Each goes through the matching TYPED composer AddLayer overload with the transformed geometry, the same geometry the live shape uses.
        // A ShapeProxy round-trip is deliberately avoided here.
        // The proxy's polygon getter re-creates the polygon via PolygonGeometry.Create, which strict-validates the hull.
        // That rejects transformed geometry the typed overload accepts.

        /// <summary>
        /// Builds this primitive's one shape via <see cref="BuildShape"/>.
        /// </summary>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shapes.</param>
        protected sealed override void GenerateShapes(in PhysicsAreaShapeContext context) => BuildShape(context);

        /// <summary>
        /// Re-applies this primitive's geometry to its one live shape in place, without recreating it (the body is woken).
        /// Builds the shape when none exists, such as after a new geometry asset replaces one that was deleted.
        /// Has no effect when the resolved geometry is invalid.
        /// When the owning pose is in Composite Mode this primitive has no shape of its own, so a composite watching it recomposes instead.
        /// </summary>
        public override void ApplyGeometry()
        {
            RaiseContributionChanged();

            // With no shape to update in place, build one, the same as an area that rebuilds on every geometry change.
            if (!hasShapes)
            {
                Rebuild();
                return;
            }

            if (!TryGetRelativeMatrix(out var relative))
                return;

            // Fold in the compound transformation, matching the full rebuild path (see PhysicsArea.OnCreatePhysics), so an in-place edit stays coincident.
            ApplyGeometryToShape(this[0], transformation.ComposeWith(relative), transformation.scaleRadius);
        }

        /// <summary>
        /// Brings this primitive's one shape in step with an edit in place, without recreating it.
        /// </summary>
        /// <remarks>
        /// Writes whatever changed in the definition, user data or callbacks to the shape, then re-applies its geometry, which also places it again after a change to the <see cref="PhysicsArea.transformation"/>.
        /// See <see cref="PhysicsArea.ApplyDefinitionChanges"/> and <see cref="ApplyGeometry"/>.
        /// </remarks>
        /// <param name="context">The body, placement and definition the shape was built with, and why it is being changed.</param>
        protected override void UpdateShapes(in PhysicsAreaShapeContext context)
        {
            ApplyDefinitionChanges(context.reasons);
            ApplyGeometry();
        }
    }
}
