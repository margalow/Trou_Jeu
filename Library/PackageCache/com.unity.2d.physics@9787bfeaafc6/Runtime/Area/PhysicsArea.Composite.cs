using System;
using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Composite layers: contributing this area's geometry to a PhysicsAreaComposite, and the shared area-gathering scratch buffer that uses.
    public abstract partial class PhysicsArea
    {
        /// <summary>
        /// The composite arguments placing and combining one layer within a composite.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsAreaComposite.CompositeLayer"/>.
        /// </remarks>
        [Serializable]
        public struct LayerSettings
        {
            /// <summary>
            /// The default composite settings: an OR merge at order zero, the default curve stride, and normal winding.
            /// </summary>
            public static LayerSettings defaultSettings => new()
            {
                m_Operation = PhysicsComposer.Operation.OR,
                m_Order = 0,
                m_CurveStride = PhysicsComposer.DefaultCurveStride,
                m_ReverseWinding = false
            };

            /// <summary>
            /// The boolean operation this layer performs against the composite (OR merge, AND intersect, NOT subtract, XOR flip).
            /// Changing this needs a call to ApplyGeometry on the owning composite to take effect.
            /// </summary>
            /// <remarks>
            /// See <see cref="ApplyGeometry"/>.
            /// </remarks>
            public PhysicsComposer.Operation operation { get => m_Operation; set => m_Operation = value; }

            /// <summary>
            /// The order in which this layer's operation is applied; lower orders compose first.
            /// Changing this needs a call to ApplyGeometry on the owning composite to take effect.
            /// </summary>
            /// <remarks>
            /// See <see cref="ApplyGeometry"/>.
            /// </remarks>
            public int order { get => m_Order; set => m_Order = value; }

            /// <summary>
            /// The curve stride approximating any curved geometry (circle / capsule / rounded polygon); lower values use more vertices.
            /// Changing this needs a call to ApplyGeometry on the owning composite to take effect.
            /// </summary>
            /// <remarks>
            /// Accepted values range from 0.02 to 1.
            /// A value outside that range is clamped to the nearest end of it.
            /// See <see cref="ApplyGeometry"/>.
            /// </remarks>
            public float curveStride { get => Mathf.Clamp(m_CurveStride, MinCurveStride, MaxCurveStride); set => m_CurveStride = Mathf.Clamp(value, MinCurveStride, MaxCurveStride); }

            /// <summary>
            /// Whether this layer's winding is reversed; reversing turns a solid contribution into a hole under the tessellation winding rule.
            /// Changing this needs a call to ApplyGeometry on the owning composite to take effect.
            /// </summary>
            /// <remarks>
            /// See <see cref="ApplyGeometry"/>.
            /// </remarks>
            public bool reverseWinding { get => m_ReverseWinding; set => m_ReverseWinding = value; }

            #region Internal

            // The package's own practical lower bound for the curve stride slider.
            // The engine's PhysicsComposer.MinCurveStride is more permissive; this is a tighter, package-chosen floor.
            internal const float MinCurveStride = 0.02f;

            // The package's upper bound for the curve stride; the composer drops a layer with a larger stride.
            internal const float MaxCurveStride = 1f;

            // The serialized layer settings.
            // The curve stride is clamped when read as well as when set, because settings created with new, or loaded from data, never pass through the setter.
            [SerializeField] internal PhysicsComposer.Operation m_Operation;
            [SerializeField] internal int m_Order;
            [SerializeField] [Range(MinCurveStride, MaxCurveStride)] internal float m_CurveStride;
            [SerializeField] internal bool m_ReverseWinding;

            #endregion
        }

        /// <summary>
        /// Whether this area is eligible to be referenced by a Pose-kind <see cref="PhysicsAreaComposite.CompositeLayer"/>.
        /// </summary>
        /// <remarks>
        /// Returns true by default, which suits a filled area. Override it to return false for an area with no fill to contribute, such as a segment or chain segment primitive, or an area that cannot nest, such as <see cref="PhysicsAreaComposite"/> itself.
        /// The editor marks a layer referencing an ineligible area as invalid.
        /// </remarks>
        protected internal virtual bool canContributeToComposer => true;

        /// <summary>
        /// Called to add this area's authored geometry to a composer as one or more layers.
        /// </summary>
        /// <remarks>
        /// The default contributes nothing. The filled built-in areas (the primitives, contour, and sprite areas) override this, and a custom area can override it to contribute too.
        /// </remarks>
        /// <param name="composer">Composer to add the layer(s) to.</param>
        /// <param name="areaToComposer">Matrix mapping this area's geometry into the composite's pose space (the referencing Pose layer's stored offset).</param>
        /// <param name="extraTransform">That layer's own placement, applied on top of <paramref name="areaToComposer"/>.</param>
        /// <param name="composite">That layer's composite arguments (operation, order, curve stride, winding).</param>
        /// <param name="order">That layer's order among the composite's other layers.</param>
        protected virtual void AddCompositeLayers(PhysicsComposer composer, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order)
        {
        }

        // Internal entry point a referencing Pose CompositeLayer calls to pull this area's geometry; forwards to the overridable AddCompositeLayers.
        // The area's own compound transformation is folded into the area-to-composer mapping, so an offset or scaled area contributes its placed geometry.
        // composerToBody is the rest of the chain, from composer space to the composite's body, so the transformation's rotation turns after the scale of the whole chain.
        internal void AddToComposer(PhysicsComposer composer, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order, Matrix4x4 composerToBody)
            => AddCompositeLayers(composer, m_Transformation.ComposeWith(areaToComposer, composerToBody * areaToComposer), extraTransform, composite, order, composerToBody);

        // The step between AddToComposer and the overridable AddCompositeLayers, which also receives the rest of the chain from composer space to the composite's body.
        // The default forwards to AddCompositeLayers; an area whose geometry carries placements of its own overrides this so they turn after the whole chain's scale.
        private protected virtual void AddCompositeLayers(PhysicsComposer composer, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order, Matrix4x4 composerToBody)
            => AddCompositeLayers(composer, areaToComposer, extraTransform, composite, order);

        // Build this area's own native shape(s) through another area's context at the given relative transform, bypassing this area's own pose/claim state.
        // Used when composing Compound output (a Pose layer passing the referenced area's native shapes through untouched, no decomposition), so the shapes belong to the context's owner.
        // The area's own compound transformation is folded into the relative transform, matching the live build.
        internal void BuildNativeShapes(in PhysicsAreaShapeContext context, Matrix4x4 relative)
            => GenerateShapes(context.WithPlacement(m_Transformation.ComposeWith(relative), m_Transformation.scaleRadius));

        // Editor-facing: whether this area's geometry is consumed by a composite through its pose being in Composite Mode, a valid, intended state.
        // False when the pose is not in Composite Mode, or this area cannot contribute to a composer anyway.
        // That second case gets the inspector's no-shape warning instead, since its Info note would misleadingly imply the area participates.
        internal bool contributesToOwningComposite =>
            resolvedPose != null && resolvedPose.compositeMode && canContributeToComposer;

    }
}
