using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Editor/inspector-facing surface: hint properties the inspector reads via InternalsVisibleTo, footer explanation text, and scene-tool proxy building.
    public abstract partial class PhysicsArea
    {
        // Serialized field names every concrete primitive declares (the local geometry and its asset slot).
        // The shared editor binds them generically; nameof can't reach a per-concrete field, so these are the single source of truth for those two names.
        internal const string GeometryFieldName = "m_Geometry";
        internal const string GeometryAssetFieldName = "m_GeometryAsset";

        /// <summary>
        /// Whether this area's geometry has a radius that the Transform scale can affect.
        /// </summary>
        /// <remarks>
        /// Returns true by default. Override it to return false for geometry with no radius, such as a segment, so the inspector stops offering a Scale Radius option that would do nothing.
        /// See <see cref="scaleRadius"/>.
        /// </remarks>
        protected internal virtual bool usesScaleRadius => true;

        /// <summary>
        /// Whether this area's geometry can be edited with the Scene view geometry tool.
        /// </summary>
        /// <remarks>
        /// Returns false by default, so an area is never offered an Edit button it cannot honor. Override it to return true only when the geometry is stored as hand-editable values the tool can write back, which rules out geometry computed from something else.
        /// </remarks>
        protected internal virtual bool supportsGeometryEditing => false;

        /// <summary>
        /// Whether this area always produces exactly one shape.
        /// </summary>
        /// <remarks>
        /// Returns true by default, which suits an area built from a single primitive. Override it to return false for an area that can produce any number of shapes, such as one built from a contour, so the inspector reports the shapes as a set instead of showing a single shape.
        /// </remarks>
        protected internal virtual bool producesSingleShape => true;

        /// <summary>
        /// The title of the inspector section holding this area's geometry.
        /// </summary>
        /// <remarks>
        /// Defaults to "Geometry". Override it when a more specific word fits what the area authors, such as a grid area returning "Grid".
        /// Return raw English, because the inspector localizes it where it is shown.
        /// </remarks>
        protected internal virtual string areaSectionTitle => "Geometry";

        // Whether this area is set to find its own pose but found none, which adding a PhysicsPose to this GameObject would fix.
        // The inspector shows a help box offering that fix rather than the plain warning it shows for every other cause.
        internal bool needsPoseOnThisGameObject => resolvedPose == null && source == PoseSource.Auto;

#if UNITY_EDITOR
        // Editor tooling.
        // The definition choke point for every shape created in the package edit world: proxy mirrors, pick shapes, and vertex shapes all take their definition through here.
        // The definition arrives from a user-authored component, so any flag the user set rides in with it unless stripped here.
        internal static PhysicsShapeDefinition PrepareEditWorldDefinition(PhysicsShapeDefinition definition)
        {
            // The edit-world bodies are never simulated, so their mass is never read; skip the per-shape mass walk entirely.
            definition.startMassUpdate = false;

            // Static shapes normally skip contact creation when added; a user definition can switch that on, and at edit-world scale (a shape per vertex) each arriving shape would scan for contacts in a world that never steps.
            definition.startStaticContacts = false;

            return definition;
        }

        // Build this area's shapes onto the supplied proxy body (in the package edit world) for drawing.
        // Uses the same geometry and relative transform as the live build, so proxies sit coincident with the real shapes.
        // The created shapes are appended to 'shapes' for the caller to color and later destroy.
        // The area's own live shape state is untouched (GenerateShapes creates but does not own them here).
        // The caller must have synced the edit world's plane to this area's world first.
        // Does nothing when the body or transform cannot be resolved.
        internal void BuildProxyShapes(PhysicsBody proxyBody, NativeList<PhysicsShape> shapes) =>
            BuildProxyShapes(proxyBody, shapes, PrepareEditWorldDefinition(activeDefinition));

        // The explicit-definition form: the caller supplies an already-prepared definition, so per-shape flags (a category filter, hidden drawing) ride the batched creation instead of being written shape by shape afterwards.
        internal void BuildProxyShapes(PhysicsBody proxyBody, NativeList<PhysicsShape> shapes, in PhysicsShapeDefinition definition)
        {
            if (!TryGetGeometryRelativeMatrix(out var relative))
                return;

            // Fold in the compound transformation, exactly as the live build does, so the proxies sit coincident with the real shapes.
            GenerateShapes(new PhysicsAreaShapeContext(null, 0, proxyBody, m_Transformation.ComposeWith(relative), m_Transformation.scaleRadius, definition, shapes));
        }

        // Build proxy shapes with an explicit pose-relative matrix instead of this area's own resolved one.
        // Used when this area contributes to a composite: the tool supplies the full composed chain (the composite's placement plus its Pose layer's offset), so the proxy sits on the composited output rather than this area's own frame.
        // The area's own compound transformation is folded in as the innermost factor, matching the resolved-matrix build above.
        internal void BuildProxyShapes(PhysicsBody proxyBody, NativeList<PhysicsShape> shapes, Matrix4x4 relative) =>
            BuildProxyShapes(proxyBody, shapes, relative, PrepareEditWorldDefinition(activeDefinition));

        // The explicit-matrix, explicit-definition form; see the definition overload above for why a caller supplies its own.
        internal void BuildProxyShapes(PhysicsBody proxyBody, NativeList<PhysicsShape> shapes, Matrix4x4 relative, in PhysicsShapeDefinition definition)
        {
            GenerateShapes(new PhysicsAreaShapeContext(null, 0, proxyBody, m_Transformation.ComposeWith(relative), m_Transformation.scaleRadius, definition, shapes));
        }
#endif
    }
}
