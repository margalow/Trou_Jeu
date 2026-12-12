using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// What a <see cref="PhysicsArea"/> is given when it creates or changes its shapes: the body the shapes go on, the matrix that places them, the definition to create them with, and the calls that create and destroy them.
    /// A shape created through it is owned by the area from the moment it exists, carries the area's user data and callback target, and is destroyed again by the area when it rebuilds or is disabled.
    /// </summary>
    /// <remarks>
    /// It is only valid during the call it is passed to, so do not keep a copy of it.
    /// Create shapes only through it rather than on <see cref="body"/> directly, because a shape created any other way does not belong to the area and is never destroyed by it.
    /// See <see cref="PhysicsArea.GenerateShapes(in PhysicsAreaShapeContext)"/> and <see cref="PhysicsArea.UpdateShapes"/>.
    /// </remarks>
    public readonly struct PhysicsAreaShapeContext
    {
        // Create a context.
        // With an owner the shapes are created owned and registered with it, and 'shapes' is unused.
        // Without one they are created unowned and appended to 'shapes', which is how the Editor builds shapes it only draws.
        internal PhysicsAreaShapeContext(PhysicsArea owner, int ownerKey, PhysicsBody body, Matrix4x4 relative, bool applyScaleRadius, PhysicsShapeDefinition definition, NativeList<PhysicsShape> shapes,
            PhysicsArea.UpdateReasons reasons = PhysicsArea.UpdateReasons.Build)
        {
            m_Owner = owner;
            m_OwnerKey = ownerKey;
            m_Body = body;
            m_Relative = relative;
            m_ApplyScaleRadius = applyScaleRadius;
            m_Definition = definition;
            m_Shapes = shapes;
            m_Reasons = reasons;
        }

        /// <summary>
        /// Creates a circle shape for each geometry in one batch, on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// Pass only valid geometry: an invalid one creates no shape.
        /// The returned array holds the created shapes in the same order as <paramref name="geometry"/> and must be disposed, but the shapes in it belong to the area and must not be destroyed directly.
        /// Empty geometry creates nothing and returns an empty array, which must still be disposed.
        /// </remarks>
        /// <param name="geometry">The geometry to create shapes from, in the body's local space.</param>
        /// <param name="allocator">The allocator for the returned array.</param>
        /// <returns>The created shapes.</returns>
        public NativeArray<PhysicsShape> CreateShapeBatch(ReadOnlySpan<CircleGeometry> geometry, Allocator allocator = Allocator.Temp) =>
            geometry.IsEmpty ? new NativeArray<PhysicsShape>(0, allocator) :
            Register(isOwned ? m_Body.CreateShapeBatch(geometry, m_Definition, m_Owner, m_OwnerKey, allocator) : m_Body.CreateShapeBatch(geometry, m_Definition, allocator));

        /// <summary>
        /// Creates a capsule shape for each geometry in one batch, on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// Pass only valid geometry: an invalid one creates no shape.
        /// The returned array holds the created shapes in the same order as <paramref name="geometry"/> and must be disposed, but the shapes in it belong to the area and must not be destroyed directly.
        /// Empty geometry creates nothing and returns an empty array, which must still be disposed.
        /// </remarks>
        /// <param name="geometry">The geometry to create shapes from, in the body's local space.</param>
        /// <param name="allocator">The allocator for the returned array.</param>
        /// <returns>The created shapes.</returns>
        public NativeArray<PhysicsShape> CreateShapeBatch(ReadOnlySpan<CapsuleGeometry> geometry, Allocator allocator = Allocator.Temp) =>
            geometry.IsEmpty ? new NativeArray<PhysicsShape>(0, allocator) :
            Register(isOwned ? m_Body.CreateShapeBatch(geometry, m_Definition, m_Owner, m_OwnerKey, allocator) : m_Body.CreateShapeBatch(geometry, m_Definition, allocator));

        /// <summary>
        /// Creates a polygon shape for each geometry in one batch, on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// Pass only valid geometry: an invalid one, such as a polygon with fewer than three vertices, creates no shape.
        /// The returned array holds the created shapes in the same order as <paramref name="geometry"/> and must be disposed, but the shapes in it belong to the area and must not be destroyed directly.
        /// Empty geometry creates nothing and returns an empty array, which must still be disposed.
        /// </remarks>
        /// <param name="geometry">The geometry to create shapes from, in the body's local space.</param>
        /// <param name="allocator">The allocator for the returned array.</param>
        /// <returns>The created shapes.</returns>
        public NativeArray<PhysicsShape> CreateShapeBatch(ReadOnlySpan<PolygonGeometry> geometry, Allocator allocator = Allocator.Temp) =>
            geometry.IsEmpty ? new NativeArray<PhysicsShape>(0, allocator) :
            Register(isOwned ? m_Body.CreateShapeBatch(geometry, m_Definition, m_Owner, m_OwnerKey, allocator) : m_Body.CreateShapeBatch(geometry, m_Definition, allocator));

        /// <summary>
        /// Creates a segment shape for each geometry in one batch, on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// Pass only valid geometry: an invalid one creates no shape.
        /// The returned array holds the created shapes in the same order as <paramref name="geometry"/> and must be disposed, but the shapes in it belong to the area and must not be destroyed directly.
        /// Empty geometry creates nothing and returns an empty array, which must still be disposed.
        /// </remarks>
        /// <param name="geometry">The geometry to create shapes from, in the body's local space.</param>
        /// <param name="allocator">The allocator for the returned array.</param>
        /// <returns>The created shapes.</returns>
        public NativeArray<PhysicsShape> CreateShapeBatch(ReadOnlySpan<SegmentGeometry> geometry, Allocator allocator = Allocator.Temp) =>
            geometry.IsEmpty ? new NativeArray<PhysicsShape>(0, allocator) :
            Register(isOwned ? m_Body.CreateShapeBatch(geometry, m_Definition, m_Owner, m_OwnerKey, allocator) : m_Body.CreateShapeBatch(geometry, m_Definition, allocator));

        /// <summary>
        /// Creates a chain segment shape for each geometry in one batch, on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// Pass only valid geometry: an invalid one creates no shape.
        /// The returned array holds the created shapes in the same order as <paramref name="geometry"/> and must be disposed, but the shapes in it belong to the area and must not be destroyed directly.
        /// Empty geometry creates nothing and returns an empty array, which must still be disposed.
        /// </remarks>
        /// <param name="geometry">The geometry to create shapes from, in the body's local space.</param>
        /// <param name="allocator">The allocator for the returned array.</param>
        /// <returns>The created shapes.</returns>
        public NativeArray<PhysicsShape> CreateShapeBatch(ReadOnlySpan<ChainSegmentGeometry> geometry, Allocator allocator = Allocator.Temp) =>
            geometry.IsEmpty ? new NativeArray<PhysicsShape>(0, allocator) :
            Register(isOwned ? m_Body.CreateShapeBatch(geometry, m_Definition, m_Owner, m_OwnerKey, allocator) : m_Body.CreateShapeBatch(geometry, m_Definition, allocator));

        /// <summary>
        /// Creates one circle shape on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// The shape belongs to the area, so do not destroy it directly.
        /// </remarks>
        /// <param name="circleGeometry">The geometry to create the shape from, in the body's local space.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid.</returns>
        public PhysicsShape CreateShape(CircleGeometry circleGeometry) => circleGeometry.isValid ? First(CreateShapeBatch(MemoryMarshal.CreateReadOnlySpan(ref circleGeometry, 1))) : default;

        /// <summary>
        /// Creates one capsule shape on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// The shape belongs to the area, so do not destroy it directly.
        /// </remarks>
        /// <param name="capsuleGeometry">The geometry to create the shape from, in the body's local space.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid.</returns>
        public PhysicsShape CreateShape(CapsuleGeometry capsuleGeometry) => capsuleGeometry.isValid ? First(CreateShapeBatch(MemoryMarshal.CreateReadOnlySpan(ref capsuleGeometry, 1))) : default;

        /// <summary>
        /// Creates one polygon shape on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// The shape belongs to the area, so do not destroy it directly.
        /// </remarks>
        /// <param name="polygonGeometry">The geometry to create the shape from, in the body's local space.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid.</returns>
        public PhysicsShape CreateShape(PolygonGeometry polygonGeometry) => polygonGeometry.isValid ? First(CreateShapeBatch(MemoryMarshal.CreateReadOnlySpan(ref polygonGeometry, 1))) : default;

        /// <summary>
        /// Creates one segment shape on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// The shape belongs to the area, so do not destroy it directly.
        /// </remarks>
        /// <param name="segmentGeometry">The geometry to create the shape from, in the body's local space.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid.</returns>
        public PhysicsShape CreateShape(SegmentGeometry segmentGeometry) => segmentGeometry.isValid ? First(CreateShapeBatch(MemoryMarshal.CreateReadOnlySpan(ref segmentGeometry, 1))) : default;

        /// <summary>
        /// Creates one chain segment shape on <see cref="body"/> with <see cref="definition"/>.
        /// </summary>
        /// <remarks>
        /// The geometry must already be placed in the body's local space, usually by transforming it with <see cref="relative"/>.
        /// The shape belongs to the area, so do not destroy it directly.
        /// </remarks>
        /// <param name="chainSegmentGeometry">The geometry to create the shape from, in the body's local space.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid.</returns>
        public PhysicsShape CreateShape(ChainSegmentGeometry chainSegmentGeometry) =>
            chainSegmentGeometry.isValid ? First(CreateShapeBatch(MemoryMarshal.CreateReadOnlySpan(ref chainSegmentGeometry, 1))) : default;

        /// <summary>
        /// Destroys some of the shapes the area owns.
        /// </summary>
        /// <remarks>
        /// Use it during <see cref="PhysicsArea.UpdateShapes"/> for shapes that are no longer needed.
        /// A shape the area does not own is left alone.
        /// The time it takes grows with the number of shapes the area owns, unless the area sets <see cref="PhysicsArea.AreaOptions.FastShapeSearches"/>, when it grows only with the number destroyed.
        /// </remarks>
        /// <param name="shapes">The shapes to destroy.</param>
        public void DestroyShapes(ReadOnlySpan<PhysicsShape> shapes)
        {
            if (shapes.IsEmpty)
                return;

            if (isOwned)
            {
                m_Owner.DestroyOwnedShapes(shapes);
                return;
            }

            if (!m_Shapes.IsCreated)
                return;

            RemoveFrom(m_Shapes, shapes);
            PhysicsShape.DestroyBatch(shapes, updateBodyMass: false);
        }

        /// <summary>
        /// Writes owner user data to shapes the area owns.
        /// </summary>
        /// <remarks>
        /// Owner user data belongs to whatever owns a shape, and the area owns every shape created through this context, so this is the way to write it.
        /// Use it to record what each shape was built from, such as the item a shape stands for, so a contact callback can find it again.
        /// </remarks>
        /// <param name="shapes">Shapes the area owns.</param>
        /// <param name="ownerUserData">The value for each shape, in the same order as <paramref name="shapes"/>.</param>
        public void SetOwnerUserData(ReadOnlySpan<PhysicsShape> shapes, ReadOnlySpan<PhysicsUserData> ownerUserData)
        {
            if (shapes.IsEmpty)
                return;

            PhysicsShape.SetOwnerUserData(shapes, ownerUserData, m_OwnerKey);
        }

        /// <summary>
        /// Writes owner user data to one shape the area owns.
        /// </summary>
        /// <remarks>
        /// To write to many shapes at once, use the overload that takes a span of shapes and a span of values.
        /// </remarks>
        /// <param name="physicsShape">A shape the area owns.</param>
        /// <param name="ownerUserData">The value to write.</param>
        public void SetOwnerUserData(PhysicsShape physicsShape, PhysicsUserData ownerUserData)
        {
            if (physicsShape.isValid)
                physicsShape.SetOwnerUserData(ownerUserData, m_OwnerKey);
        }

        // A context for the same owner, body and definition that places geometry with a different matrix.
        // Used when one area builds another area's shapes as part of its own, where the other area is placed relative to the first.
        internal PhysicsAreaShapeContext WithPlacement(Matrix4x4 relative, bool applyScaleRadius) =>
            new(m_Owner, m_OwnerKey, m_Body, relative, applyScaleRadius, m_Definition, m_Shapes, m_Reasons);

        // Take shapes that were created without an owner and treat them as if they had been created through this context.
        // Used for shapes produced by the obsolete GenerateShapes overload and by single-shape primitives, which create shapes on the body directly.
        internal void AdoptShapes(ReadOnlySpan<PhysicsShape> shapes)
        {
            if (shapes.IsEmpty)
                return;

            if (isOwned)
            {
                PhysicsShape.SetOwner(shapes, m_Owner, m_OwnerKey);
                m_Owner.RegisterShapes(shapes);
                return;
            }

            AppendTo(m_Shapes, shapes);
        }

        // Hand freshly created shapes to whoever keeps them, and return them to the caller.
        private NativeArray<PhysicsShape> Register(NativeArray<PhysicsShape> created)
        {
            if (!created.IsCreated || created.Length == 0)
                return created;

            if (isOwned)
                m_Owner.RegisterShapes(created.AsReadOnlySpan());
            else
                AppendTo(m_Shapes, created.AsReadOnlySpan());

            return created;
        }

        // The single shape from a one-geometry batch, disposing the batch.
        private static PhysicsShape First(NativeArray<PhysicsShape> created)
        {
            if (!created.IsCreated)
                return default;

            var physicsShape = created.Length > 0 ? created[0] : default;
            created.Dispose();
            return physicsShape;
        }

        // Append the valid shapes to a collecting list, skipping anything the batch could not create.
        private static void AppendTo(NativeList<PhysicsShape> list, ReadOnlySpan<PhysicsShape> shapes)
        {
            if (!list.IsCreated)
                return;

            for (var i = 0; i < shapes.Length; i++)
            {
                if (shapes[i].isValid)
                    list.Add(shapes[i]);
            }
        }

        // Remove the given shapes from a list in one pass, keeping the rest in their order.
        private static void RemoveFrom(NativeList<PhysicsShape> list, ReadOnlySpan<PhysicsShape> shapes)
        {
            var removing = new NativeHashSet<PhysicsShape>(shapes.Length, Allocator.Temp);
            for (var i = 0; i < shapes.Length; i++)
                removing.Add(shapes[i]);

            var kept = 0;
            for (var i = 0; i < list.Length; i++)
            {
                var physicsShape = list[i];
                if (!removing.Contains(physicsShape))
                    list[kept++] = physicsShape;
            }

            list.Resize(kept, NativeArrayOptions.UninitializedMemory);
            removing.Dispose();
        }

        /// <summary>
        /// The body every shape is created on.
        /// </summary>
        /// <remarks>
        /// It belongs to the <see cref="PhysicsPose"/> the area resolved, so the shapes are in that body's local space, not the area's.
        /// </remarks>
        public PhysicsBody body => m_Body;

        /// <summary>
        /// The matrix that maps geometry authored in the area's own local space into the local space of <see cref="body"/>.
        /// </summary>
        /// <remarks>
        /// Transform every geometry with it before creating a shape from it, so the shape sits where the area is.
        /// It already includes the area's <see cref="PhysicsArea.transformation"/>.
        /// </remarks>
        public Matrix4x4 relative => m_Relative;

        /// <summary>
        /// Whether the scale carried by <see cref="relative"/> also scales the radius of geometry that has one, such as a circle or a rounded polygon.
        /// </summary>
        public bool applyScaleRadius => m_ApplyScaleRadius;

        /// <summary>
        /// The shape definition every shape is created with.
        /// </summary>
        /// <remarks>
        /// The body's mass is updated once after all the shapes are created or destroyed, so the per-shape mass update is already turned off here.
        /// </remarks>
        public PhysicsShapeDefinition definition => m_Definition;

        /// <summary>
        /// The area that owns every shape created through this context, or null when the shapes belong to nobody.
        /// </summary>
        /// <remarks>
        /// It is null when the Editor builds shapes only to draw them, and it can be a different area when another area builds this area's shapes as part of its own, such as a <see cref="PhysicsAreaComposite"/> using compound output.
        /// An area that remembers which shape stands for which part of its geometry, to change them one at a time later, should only record that when the owner is the area itself.
        /// </remarks>
        public PhysicsArea owner => m_Owner;

        /// <summary>
        /// Why the shapes are being built or changed.
        /// </summary>
        /// <remarks>
        /// <see cref="PhysicsArea.GenerateShapes(in PhysicsAreaShapeContext)"/> is always given <see cref="PhysicsArea.UpdateReasons.Build"/>.
        /// <see cref="PhysicsArea.UpdateShapes"/> is given <see cref="PhysicsArea.UpdateReasons.Requested"/> when the area called <see cref="PhysicsArea.RequestUpdate"/>, and otherwise the reasons for an edit to the area.
        /// See <see cref="PhysicsArea.UpdateReasons"/>.
        /// </remarks>
        public PhysicsArea.UpdateReasons reasons => m_Reasons;

        // The number of shapes the owner holds, or that have been collected when there is no owner.
        // Lets a caller tell whether a step of its build produced anything.
        internal int shapeCount => isOwned ? m_Owner.shapeCount : m_Shapes.IsCreated ? m_Shapes.Length : 0;

        // Whether shapes are created owned and registered with an area, rather than collected unowned.
        private bool isOwned => m_Owner != null;

        #region Internal

        private readonly PhysicsArea m_Owner;
        private readonly int m_OwnerKey;
        private readonly PhysicsBody m_Body;
        private readonly Matrix4x4 m_Relative;
        private readonly bool m_ApplyScaleRadius;
        private readonly PhysicsShapeDefinition m_Definition;
        private readonly PhysicsArea.UpdateReasons m_Reasons;

        // Where shapes are collected when there is no owner; unused otherwise.
        private readonly NativeList<PhysicsShape> m_Shapes;

        #endregion
    }
}
