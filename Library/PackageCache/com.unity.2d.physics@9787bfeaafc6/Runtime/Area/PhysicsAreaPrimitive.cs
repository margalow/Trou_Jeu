using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Adds a single physics shape of a type you choose to the physics body of the <see cref="PhysicsPose"/> on this GameObject or a parent.
    /// Use this when the shape type needs to change; each type keeps its own geometry, so switching type and switching back does not lose what you set up.
    /// </summary>
    /// <remarks>
    /// Each supported shape type has its own local geometry and optional shared geometry asset; only the geometry for the active shape type is used.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Area Primitive", 30)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsAreaPrimitive.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsAreaPrimitive : PhysicsAreaPrimitiveBase
    {
        /// <summary>
        /// The shape type this area builds.
        /// </summary>
        /// <remarks>
        /// Only the geometry for this type is used; the geometry for every other type is kept but ignored.
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>, which converts the existing shape to the new type in place.
        /// </remarks>
        public PhysicsShape.ShapeType shapeType
        {
            get => m_ShapeType;
            set
            {
                m_ShapeType = value;

                // The shape type picks which geometry asset slot is in use, so the asset listened to can change with it.
                RefreshAssetSubscriptions();
            }
        }

        // Each shape type has three properties: its local geometry, its own asset slot, and the active geometry that resolves between them.
        // The local geometry reads and writes only itself, whether or not that type's asset is assigned; read the active property for whichever is actually in use.
        // Only the geometry for the active ShapeType drives the live shape.
        // Setting does not touch the live shape; call ApplyGeometry to push the change.

        /// <summary>
        /// The local circle geometry, used when the shape type is Circle and no circle geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public CircleGeometry circleGeometry
        {
            get => m_CircleGeometry;
            set => m_CircleGeometry = value;
        }

        /// <summary>
        /// An optional shared circle geometry asset, used when the shape type is Circle.
        /// </summary>
        /// <remarks>
        /// When assigned, this asset provides the geometry; when empty, the local <see cref="circleGeometry"/> is used.
        /// </remarks>
        public PhysicsCircleGeometry circleGeometryAsset
        {
            get => m_CircleAsset;
            set
            {
                m_CircleAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The circle geometry currently in use when the shape type is Circle.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="circleGeometryAsset"/> value when an asset is assigned, otherwise the local <see cref="circleGeometry"/>.
        /// </remarks>
        public CircleGeometry activeCircleGeometry => PhysicsCircleGeometry.Resolve(m_CircleAsset, m_CircleGeometry);

        /// <summary>
        /// The local capsule geometry, used when the shape type is Capsule and no capsule geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public CapsuleGeometry capsuleGeometry
        {
            get => m_CapsuleGeometry;
            set => m_CapsuleGeometry = value;
        }

        /// <summary>
        /// An optional shared capsule geometry asset, used when the shape type is Capsule.
        /// </summary>
        /// <remarks>
        /// When assigned, this asset provides the geometry; when empty, the local <see cref="capsuleGeometry"/> is used.
        /// </remarks>
        public PhysicsCapsuleGeometry capsuleGeometryAsset
        {
            get => m_CapsuleAsset;
            set
            {
                m_CapsuleAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The capsule geometry currently in use when the shape type is Capsule.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="capsuleGeometryAsset"/> value when an asset is assigned, otherwise the local <see cref="capsuleGeometry"/>.
        /// </remarks>
        public CapsuleGeometry activeCapsuleGeometry => PhysicsCapsuleGeometry.Resolve(m_CapsuleAsset, m_CapsuleGeometry);

        /// <summary>
        /// The local polygon geometry, used when the shape type is Polygon and no polygon geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public PolygonGeometry polygonGeometry
        {
            get => m_PolygonGeometry;
            set => m_PolygonGeometry = value;
        }

        /// <summary>
        /// An optional shared polygon geometry asset, used when the shape type is Polygon.
        /// </summary>
        /// <remarks>
        /// When assigned, this asset provides the geometry; when empty, the local <see cref="polygonGeometry"/> is used.
        /// </remarks>
        public PhysicsPolygonGeometry polygonGeometryAsset
        {
            get => m_PolygonAsset;
            set
            {
                m_PolygonAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The polygon geometry currently in use when the shape type is Polygon.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="polygonGeometryAsset"/> value when an asset is assigned, otherwise the local <see cref="polygonGeometry"/>.
        /// </remarks>
        public PolygonGeometry activePolygonGeometry => PhysicsPolygonGeometry.Resolve(m_PolygonAsset, m_PolygonGeometry);

        /// <summary>
        /// The local segment geometry, used when the shape type is Segment and no segment geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public SegmentGeometry segmentGeometry
        {
            get => m_SegmentGeometry;
            set => m_SegmentGeometry = value;
        }

        /// <summary>
        /// An optional shared segment geometry asset, used when the shape type is Segment.
        /// </summary>
        /// <remarks>
        /// When assigned, this asset provides the geometry; when empty, the local <see cref="segmentGeometry"/> is used.
        /// </remarks>
        public PhysicsSegmentGeometry segmentGeometryAsset
        {
            get => m_SegmentAsset;
            set
            {
                m_SegmentAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The segment geometry currently in use when the shape type is Segment.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="segmentGeometryAsset"/> value when an asset is assigned, otherwise the local <see cref="segmentGeometry"/>.
        /// </remarks>
        public SegmentGeometry activeSegmentGeometry => PhysicsSegmentGeometry.Resolve(m_SegmentAsset, m_SegmentGeometry);

        /// <summary>
        /// The local chain segment geometry, used when the shape type is ChainSegment and no chain segment geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public ChainSegmentGeometry chainSegmentGeometry
        {
            get => m_ChainSegmentGeometry;
            set => m_ChainSegmentGeometry = value;
        }

        /// <summary>
        /// An optional shared chain segment geometry asset, used when the shape type is ChainSegment.
        /// </summary>
        /// <remarks>
        /// When assigned, this asset provides the geometry; when empty, the local <see cref="chainSegmentGeometry"/> is used.
        /// </remarks>
        public PhysicsChainSegmentGeometry chainSegmentGeometryAsset
        {
            get => m_ChainSegmentAsset;
            set
            {
                m_ChainSegmentAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The chain segment geometry currently in use when the shape type is ChainSegment.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="chainSegmentGeometryAsset"/> value when an asset is assigned, otherwise the local <see cref="chainSegmentGeometry"/>.
        /// </remarks>
        public ChainSegmentGeometry activeChainSegmentGeometry => PhysicsChainSegmentGeometry.Resolve(m_ChainSegmentAsset, m_ChainSegmentGeometry);

        /// <summary>
        /// The optional shared geometry asset assigned to this area for the active <see cref="shapeType"/>, or null when it has none.
        /// </summary>
        /// <remarks>
        /// Only the active type's asset is watched for live changes; an asset assigned to an inactive type is never subscribed, so it cannot trigger a rebuild or apply.
        /// </remarks>
        protected internal override PhysicsAssetBase geometryAssetBase => shapeType switch
        {
            PhysicsShape.ShapeType.Circle => m_CircleAsset,
            PhysicsShape.ShapeType.Capsule => m_CapsuleAsset,
            PhysicsShape.ShapeType.Polygon => m_PolygonAsset,
            PhysicsShape.ShapeType.Segment => m_SegmentAsset,
            PhysicsShape.ShapeType.ChainSegment => m_ChainSegmentAsset,
            _ => null
        };

        /// <summary>
        /// Whether this area's geometry can be edited with the Scene view geometry tool.
        /// </summary>
        /// <remarks>
        /// Returns true: the geometry for the active <see cref="shapeType"/> is a hand-editable value the tool can write back.
        /// </remarks>
        protected internal override bool supportsGeometryEditing => true;

        /// <summary>
        /// Whether this area is eligible to be referenced by a Pose-kind <see cref="PhysicsAreaComposite.CompositeLayer"/>.
        /// </summary>
        /// <remarks>
        /// Returns true only when the active <see cref="shapeType"/> is Circle, Capsule, or Polygon, because only those three types enclose an area.
        /// </remarks>
        protected internal override bool canContributeToComposer => shapeType is PhysicsShape.ShapeType.Circle or PhysicsShape.ShapeType.Capsule or PhysicsShape.ShapeType.Polygon;

        // Resolves the active shape type's geometry: the asset value when assigned, otherwise the local value.
        // A reference that was assigned but has since been destroyed (e.g. the asset was deleted) is never a fallback
        // candidate: each resolver reports invalid directly, rather than silently reverting to the local geometry.
        private bool TryResolveCircle(Matrix4x4 relative, bool applyScaleRadius, out CircleGeometry geometry)
        {
            if (PhysicsAssetBase.IsMissing(m_CircleAsset))
            {
                geometry = default;
                return false;
            }

            geometry = activeCircleGeometry.Transform(relative, applyScaleRadius);
            return geometry.isValid;
        }

        private bool TryResolveCapsule(Matrix4x4 relative, bool applyScaleRadius, out CapsuleGeometry geometry)
        {
            if (PhysicsAssetBase.IsMissing(m_CapsuleAsset))
            {
                geometry = default;
                return false;
            }

            geometry = activeCapsuleGeometry.Transform(relative, applyScaleRadius);
            return geometry.isValid;
        }

        private bool TryResolvePolygon(Matrix4x4 relative, bool applyScaleRadius, out PolygonGeometry geometry)
        {
            if (PhysicsAssetBase.IsMissing(m_PolygonAsset))
            {
                geometry = default;
                return false;
            }

            geometry = activePolygonGeometry.Transform(relative, applyScaleRadius);
            return geometry.isValid;
        }

        // Segment geometry has no radius, so scaleRadius is not applicable.
        private bool TryResolveSegment(Matrix4x4 relative, out SegmentGeometry geometry)
        {
            if (PhysicsAssetBase.IsMissing(m_SegmentAsset))
            {
                geometry = default;
                return false;
            }

            geometry = activeSegmentGeometry.Transform(relative);
            return geometry.isValid;
        }

        // Chain segment geometry has no radius, so scaleRadius is not applicable.
        private bool TryResolveChainSegment(Matrix4x4 relative, out ChainSegmentGeometry geometry)
        {
            if (PhysicsAssetBase.IsMissing(m_ChainSegmentAsset))
            {
                geometry = default;
                return false;
            }

            geometry = activeChainSegmentGeometry.Transform(relative);
            return geometry.isValid;
        }

        /// <summary>
        /// Builds this area's shape for the active <see cref="shapeType"/>.
        /// </summary>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shape.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid or missing.</returns>
        protected override PhysicsShape BuildShape(in PhysicsAreaShapeContext context)
        {
            var relative = context.relative;
            var applyScaleRadius = context.applyScaleRadius;

            switch (shapeType)
            {
                case PhysicsShape.ShapeType.Circle:
                    return TryResolveCircle(relative, applyScaleRadius, out var circle) ? context.CreateShape(circle) : default;
                case PhysicsShape.ShapeType.Capsule:
                    return TryResolveCapsule(relative, applyScaleRadius, out var capsule) ? context.CreateShape(capsule) : default;
                case PhysicsShape.ShapeType.Polygon:
                    return TryResolvePolygon(relative, applyScaleRadius, out var polygon) ? context.CreateShape(polygon) : default;
                case PhysicsShape.ShapeType.Segment:
                    return TryResolveSegment(relative, out var segment) ? context.CreateShape(segment) : default;
                case PhysicsShape.ShapeType.ChainSegment:
                    return TryResolveChainSegment(relative, out var chainSegment) ? context.CreateShape(chainSegment) : default;
                default:
                    return default;
            }
        }

        /// <summary>
        /// Writes the geometry for the active <see cref="shapeType"/> onto the live shape's matching typed setter.
        /// </summary>
        /// <param name="physicsShape">Live shape to update.</param>
        /// <param name="relative">Matrix mapping the geometry into the body's local space.</param>
        /// <param name="applyScaleRadius">Whether the scale carried by <paramref name="relative"/> also scales the radius, for a type with one.</param>
        protected override void ApplyGeometryToShape(PhysicsShape physicsShape, Matrix4x4 relative, bool applyScaleRadius)
        {
            switch (shapeType)
            {
                case PhysicsShape.ShapeType.Circle:
                    if (TryResolveCircle(relative, applyScaleRadius, out var circle))
                        physicsShape.circleGeometry = circle;
                    break;
                case PhysicsShape.ShapeType.Capsule:
                    if (TryResolveCapsule(relative, applyScaleRadius, out var capsule))
                        physicsShape.capsuleGeometry = capsule;
                    break;
                case PhysicsShape.ShapeType.Polygon:
                    if (TryResolvePolygon(relative, applyScaleRadius, out var polygon))
                        physicsShape.polygonGeometry = polygon;
                    break;
                case PhysicsShape.ShapeType.Segment:
                    if (TryResolveSegment(relative, out var segment))
                        physicsShape.segmentGeometry = segment;
                    break;
                case PhysicsShape.ShapeType.ChainSegment:
                    if (TryResolveChainSegment(relative, out var chainSegment))
                        physicsShape.chainSegmentGeometry = chainSegment;
                    break;
            }
        }

        /// <summary>
        /// Adds this area's geometry to a composer as one layer, for a filled active <see cref="shapeType"/>.
        /// </summary>
        /// <remarks>
        /// Segment and chain segment contribute nothing, because they enclose no area (and <see cref="canContributeToComposer"/> is already false for them).
        /// </remarks>
        /// <param name="composer">Composer to add the layer to.</param>
        /// <param name="areaToComposer">Matrix mapping this area's geometry into the composite's pose space.</param>
        /// <param name="extraTransform">That layer's own placement, applied on top of <paramref name="areaToComposer"/>.</param>
        /// <param name="composite">That layer's composite arguments.</param>
        /// <param name="order">That layer's order among the composite's other layers.</param>
        protected override void AddCompositeLayers(PhysicsComposer composer, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order)
        {
            // Only the filled types contribute; segment / chain-segment enclose no area (and canContributeToComposer is false for them anyway).
            switch (shapeType)
            {
                case PhysicsShape.ShapeType.Circle:
                    if (TryResolveCircle(areaToComposer, scaleRadius, out var circle))
                        composer.AddLayer(circle, extraTransform, composite.operation, order, composite.curveStride, composite.reverseWinding);
                    break;
                case PhysicsShape.ShapeType.Capsule:
                    if (TryResolveCapsule(areaToComposer, scaleRadius, out var capsule))
                        composer.AddLayer(capsule, extraTransform, composite.operation, order, composite.curveStride, composite.reverseWinding);
                    break;
                case PhysicsShape.ShapeType.Polygon:
                    if (TryResolvePolygon(areaToComposer, scaleRadius, out var polygon))
                        composer.AddLayer(polygon, extraTransform, composite.operation, order, composite.curveStride, composite.reverseWinding);
                    break;
            }
        }

        #region Internal

        // The dynamic area can be any of the five shape types; ShapeType selects which local geometry and geometry asset are used.
        // All five are serialized at once (the geometry types share no common base, so a single polymorphic slot is impossible).
        // Only the active one is ever read.
        [SerializeField] internal PhysicsShape.ShapeType m_ShapeType = PhysicsShape.ShapeType.Circle;

        [SerializeField] internal CircleGeometry m_CircleGeometry = CircleGeometry.defaultGeometry;
        [SerializeField] internal CapsuleGeometry m_CapsuleGeometry = CapsuleGeometry.defaultGeometry;
        [SerializeField] internal PolygonGeometry m_PolygonGeometry = PolygonGeometry.defaultGeometry;
        [SerializeField] internal SegmentGeometry m_SegmentGeometry = SegmentGeometry.defaultGeometry;
        [SerializeField] internal ChainSegmentGeometry m_ChainSegmentGeometry = ChainSegmentGeometry.defaultGeometry;
        [SerializeField] internal PhysicsCircleGeometry m_CircleAsset;
        [SerializeField] internal PhysicsCapsuleGeometry m_CapsuleAsset;
        [SerializeField] internal PhysicsPolygonGeometry m_PolygonAsset;
        [SerializeField] internal PhysicsSegmentGeometry m_SegmentAsset;
        [SerializeField] internal PhysicsChainSegmentGeometry m_ChainSegmentAsset;

        #endregion
    }
}
