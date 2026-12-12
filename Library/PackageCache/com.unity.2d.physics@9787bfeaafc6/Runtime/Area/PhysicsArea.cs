using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// The base for every area component. An area gives a GameObject its physics shapes: the shapes are the part the simulation actually interacts with, whether that means colliding or acting as a trigger, and the area attaches them to the physics body belonging to a <see cref="PhysicsPose"/>.
    /// It needs that pose on the same GameObject or on a parent. Without one there is no body to attach to, so the area produces nothing.
    /// </summary>
    /// <remarks>
    /// This is also the type to check or cast against in a contact or trigger callback, rather than a specific area such as <see cref="PhysicsAreaCircle"/>, so one piece of code handles shapes from any kind of area.
    /// The built-in areas all derive from this: <see cref="PhysicsAreaPrimitive"/>, <see cref="PhysicsAreaCircle"/>, <see cref="PhysicsAreaCapsule"/>, <see cref="PhysicsAreaPolygon"/>, <see cref="PhysicsAreaSegment"/>, <see cref="PhysicsAreaPath"/>, <see cref="PhysicsAreaContour"/>, <see cref="PhysicsAreaSprite"/>, and <see cref="PhysicsAreaComposite"/>.
    /// You can derive it yourself for an area producing several shapes, by overriding <see cref="GenerateShapes(in PhysicsAreaShapeContext)"/>. The base already handles finding the pose, reading a definition from an asset or the component, callbacks, rebuilding when the Transform changes, undo, and drawing.
    /// </remarks>
    [ExecuteAlways]
    [DefaultExecutionOrder(PhysicsExecutionOrder.Area)]
    public abstract partial class PhysicsArea : PhysicsPoseProvider, PhysicsCallbacks.ITransformChangedCallback, PhysicsCallbacks.IContactCallback, PhysicsCallbacks.ITriggerCallback, PhysicsCallbacks.IPreContactCallback, PhysicsCallbacks.IPreContinuousCallback, PhysicsCallbacks.IContactFilterCallback, IPhysicsSelectable, IEnumerable<PhysicsShape>
    {
        /// <summary>
        /// The compound placement layered on top of the GameObject hierarchy: a position and rotation offset, a uniform scale, and whether that scale also scales the geometry's radius.
        /// </summary>
        /// <remarks>
        /// The default is a no-op, so an area with no offset or scale builds exactly as authored.
        /// Changing this needs a call to <see cref="ApplyGeometry"/> to take effect.
        /// </remarks>
        public PhysicsCompoundTransform transformation
        {
            get => m_Transformation;
            set => m_Transformation = value;
        }

        /// <summary>
        /// When true, the geometry's radius is scaled by the applied scale; when false, the radius keeps its authored size.
        /// </summary>
        /// <remarks>
        /// A convenience accessor for <see cref="PhysicsCompoundTransform.scaleRadius"/> on <see cref="transformation"/>.
        /// Changing this needs a call to <see cref="ApplyGeometry"/> to take effect.
        /// </remarks>
        public bool scaleRadius
        {
            get => m_Transformation.scaleRadius;
            set => m_Transformation.scaleRadius = value;
        }

        // Changing this needs a call to ApplyDefinition() to take effect.
        internal PhysicsUserData userData
        {
            get => m_UserData;
            set => m_UserData = value;
        }

        // The Transform changes that trigger an edit-mode geometry rebuild.
        // Area geometry depends on scale and hierarchy as well as position and rotation, so all of those reasons are watched.
        // This is a fixed set, not user-configurable; in play the shape rides the body, so no rebuild happens (see OnTransformChanged).
        private const PhysicsWorld.TransformChangeReason RebuildTransformReasons =
            PhysicsWorld.TransformChangeReason.WorldPosition | PhysicsWorld.TransformChangeReason.WorldRotation |
            PhysicsWorld.TransformChangeReason.LocalPosition | PhysicsWorld.TransformChangeReason.LocalRotation |
            PhysicsWorld.TransformChangeReason.WorldScale | PhysicsWorld.TransformChangeReason.LocalScale |
            PhysicsWorld.TransformChangeReason.ParentHierarchy;

        /// <summary>
        /// The first live shape this area owns, or the default (invalid) shape when it owns none.
        /// </summary>
        public PhysicsShape shape => shapeCount > 0 ? this[0] : default;

        /// <summary>
        /// Get the live shape at the given index.
        /// Valid indices are [0, shapeCount).
        /// </summary>
        /// <remarks>
        /// See <see cref="shapeCount"/>.
        /// </remarks>
        /// <param name="index">The zero-based shape index.</param>
        public PhysicsShape this[int index] => m_Shapes[index];

        /// <summary>
        /// Whether this area currently has at least one valid live shape.
        /// </summary>
        public bool hasShapes => m_Shapes.IsCreated && m_Shapes.Length > 0;

        /// <summary>
        /// The number of live shapes this area currently owns.
        /// </summary>
        public int shapeCount => m_Shapes.IsCreated ? m_Shapes.Length : 0;

        /// <summary>
        /// Enumerate the live shapes this area owns, without allocating.
        /// </summary>
        /// <remarks>
        /// Enumerating an area that owns no shapes yields nothing.
        /// The shapes are only valid until the next rebuild, so do not keep the enumerator across one.
        /// See <see cref="shapeCount"/>.
        /// </remarks>
        /// <returns>An enumerator over the area's live shapes.</returns>
        public Enumerator GetEnumerator() => new(this);

        IEnumerator<PhysicsShape> IEnumerable<PhysicsShape>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>
        /// A zero-allocation enumerator over an area's live shapes.
        /// </summary>
        public struct Enumerator : IEnumerator<PhysicsShape>
        {
            // Reads through the area's indexer rather than its shape storage, which is freed when the area disables.
            private readonly PhysicsArea m_Area;
            private int m_Index;

            internal Enumerator(PhysicsArea area)
            {
                m_Area = area;
                m_Index = -1;
            }

            /// <summary>
            /// The shape at the current position.
            /// </summary>
            public PhysicsShape Current => m_Area[m_Index];

            object IEnumerator.Current => Current;

            /// <summary>
            /// Advance to the next shape.
            /// </summary>
            /// <returns>Whether a next shape exists.</returns>
            public bool MoveNext() => m_Area != null && ++m_Index < m_Area.shapeCount;

            /// <summary>
            /// Reset to before the first shape.
            /// </summary>
            public void Reset() => m_Index = -1;

            /// <summary>
            /// No-op; present to satisfy the disposable interface.
            /// </summary>
            /// <remarks>
            /// See <see cref="IDisposable"/>.
            /// </remarks>
            public void Dispose() { }
        }

        // The live shapes as a read-only span, for a multi-shape area that rewrites every shape's geometry in one batch call.
        // Returns an empty span when no storage exists; the span is a view over the shape storage and must be consumed before the next rebuild.
        private protected ReadOnlySpan<PhysicsShape> shapeSpan => m_Shapes.IsCreated ? m_Shapes.AsArray().AsReadOnlySpan() : default;

        /// <summary>Raised after this area's shape is (re)created; the shape handles are valid.
        /// Mirrors PhysicsPose's body events.</summary>
        public event Action<PhysicsArea> ShapeCreated;

        /// <summary>
        /// Raised when some or all of this area's shapes are destroyed.
        /// </summary>
        /// <remarks>
        /// When the area destroys all of its shapes, such as on disable or a rebuild, this is raised just before they are destroyed.
        /// When the owning pose's body is destroyed, the engine destroys the shapes along with it first, so they're already gone when this is raised.
        /// When an update removes some of the shapes, this is raised after they're gone.
        /// In every case, drop any references to the destroyed shapes and don't use them after this event.
        /// </remarks>
        public event Action<PhysicsArea> ShapeDestroyed;

        /// <summary>
        /// Re-applies this area's geometry to its live shapes.
        /// The default rebuilds the shapes, which is correct when the geometry can produce a varying number of shapes.
        /// A single-shape primitive overrides this to update its one shape in place without recreating it.
        /// Builds the shapes when none exist, such as after a new geometry asset replaces one that was deleted.
        /// When the owning pose is in Composite Mode this area has no shape of its own, so a composite watching it recomposes instead.
        /// </summary>
        public virtual void ApplyGeometry()
        {
            RaiseContributionChanged();
            Rebuild();
        }

        /// <summary>
        /// Called to produce this area's shapes on the body of the owning pose.
        /// </summary>
        /// <remarks>
        /// Create every shape through <paramref name="context"/>, placing the authored geometry with <see cref="PhysicsAreaShapeContext.relative"/> first, because the shapes are built in the body's local space rather than the area's.
        /// The area owns each shape from the moment it is created, and configures, draws and destroys it, so do not destroy the shapes yourself or keep their handles beyond the next rebuild.
        /// Keep any working storage native and transient, allocated with Allocator.Temp and disposed before returning, and allocate no managed memory: this runs on every rebuild.
        /// The default calls the obsolete overload, so an area written against it still builds.
        /// </remarks>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shapes.</param>
        protected virtual void GenerateShapes(in PhysicsAreaShapeContext context)
        {
            var shapes = new NativeList<PhysicsShape>(Allocator.Temp);

#pragma warning disable CS0618
            GenerateShapes(context.body, context.relative, context.applyScaleRadius, context.definition, shapes);
#pragma warning restore CS0618

            context.AdoptShapes(shapes.AsArray().AsReadOnlySpan());
            shapes.Dispose();
        }

        /// <summary>
        /// Called to produce this area's shapes on the body of the owning pose, by an area that does not override the overload taking a <see cref="PhysicsAreaShapeContext"/>.
        /// </summary>
        /// <remarks>
        /// Append every shape to <paramref name="shapes"/>, which is empty on entry. The base takes ownership of whatever is appended once this returns.
        /// Transform the authored geometry by <paramref name="relative"/> to place it, because the shapes are built in the body's local space rather than the area's.
        /// The default does nothing.
        /// </remarks>
        /// <param name="body">Body to create the shapes on.</param>
        /// <param name="relative">Matrix mapping geometry authored in this area's space into the body's local space.</param>
        /// <param name="applyScaleRadius">Whether the scale carried by <paramref name="relative"/> also scales the geometry's radius.</param>
        /// <param name="shapeDefinition">Shape definition to create every shape with.</param>
        /// <param name="shapes">List to append the created shapes to.</param>
        [Obsolete("Override GenerateShapes(in PhysicsAreaShapeContext) instead, which creates every shape already owned by the area.")]
        protected virtual void GenerateShapes(PhysicsBody body, Matrix4x4 relative, bool applyScaleRadius, PhysicsShapeDefinition shapeDefinition, NativeList<PhysicsShape> shapes)
        {
        }

        /// <summary>
        /// Called to change some of this area's shapes without rebuilding all of them, when <see cref="RequestUpdate"/> is called or the area is edited.
        /// </summary>
        /// <remarks>
        /// Read <see cref="PhysicsAreaShapeContext.reasons"/> to find out why it was called, and call <see cref="PhysicsPoseProvider.Rebuild"/> for any reason the area does not handle itself.
        /// A change to the definition, user data or callbacks can be written to the existing shapes with <see cref="ApplyDefinitionChanges"/>.
        /// An area that does this must override <see cref="customSettingsHash"/>, or an edit that changed one of its own settings together with a shared setting reports only the shared setting, and the shapes keep the old value of its own.
        /// Override it in an area whose geometry changes a piece at a time, where one change disturbs only a few of its shapes.
        /// Create each new shape through <paramref name="context"/>, and pass every shape that is no longer needed to <see cref="PhysicsAreaShapeContext.DestroyShapes"/>.
        /// A shape that is still needed but whose geometry changed keeps its handle, so write the new geometry to it directly rather than replacing it.
        /// The body's mass is updated once after this returns, and <see cref="ShapeDestroyed"/> and <see cref="ShapeCreated"/> are raised once each if any shape was destroyed or created.
        /// The default rebuilds every shape, which is always correct but gives up the saving.
        /// </remarks>
        /// <param name="context">The body, placement and definition the area's shapes were built with, and the calls that create and destroy them.</param>
        protected virtual void UpdateShapes(in PhysicsAreaShapeContext context) => Rebuild();

        /// <summary>
        /// Changes some of this area's shapes in place, by calling <see cref="UpdateShapes"/>.
        /// </summary>
        /// <remarks>
        /// Call it after a change to whatever the area derives its geometry from, when only part of that geometry changed.
        /// The shapes are created and destroyed before the call returns.
        /// Does nothing while the area is disabled or has no body to build on, because the next build creates every shape from the current state anyway.
        /// </remarks>
        protected void RequestUpdate() => RequestUpdate(UpdateReasons.Requested);

        // Change some of this area's shapes in place by calling UpdateShapes with the given reasons, which it reads from the context.
        private protected void RequestUpdate(UpdateReasons reasons)
        {
            // A composite consuming this area's pose builds from the area's geometry, so it has to hear about the change whether or not the area has shapes of its own.
            RaiseContributionChanged();

            if (!isActiveAndEnabled || !m_Shapes.IsCreated || !TryGetRelativeMatrix(out var relative))
                return;

            // A build that could not place anything, such as at a zero in-plane scale, made no owner key or group for an update to add shapes under.
            // The first build that can place them has to make those, so the update becomes that build.
            if (m_OwnerKey == 0)
            {
                Rebuild();
                return;
            }

            var body = anchorBody;

            // The definition a build creates shapes with, so a shape added now is no different from one the build made.
            var updateDefinition = activeDefinition;
            updateDefinition.startMassUpdate = false;

            m_ShapesAddedByUpdate = false;
            m_ShapesRemovedByUpdate = false;
            m_RebuiltByUpdate = false;
            m_Updating = true;

            try
            {
                // Fold the compound transformation into the pose-relative matrix, the same as a build does.
                using (s_UpdateShapesMarker.Auto())
                    UpdateShapes(new PhysicsAreaShapeContext(this, m_OwnerKey, body, m_Transformation.ComposeWith(relative), m_Transformation.scaleRadius, updateDefinition, default, reasons));
            }
            finally
            {
                m_Updating = false;
            }

            // Changed geometry moves the mass as much as an added or removed shape does, so the mass is updated whatever the update did.
            // An update that rebuilt every shape instead has already had its mass updated by that build.
            if (body.isValid && !m_RebuiltByUpdate)
            {
                using (s_ApplyMassMarker.Auto())
                    body.ApplyMassFromShapes();
            }

            if (m_ShapesRemovedByUpdate)
                RaiseShapeDestroyed();

            if (m_ShapesAddedByUpdate)
                RaiseShapeCreated();
        }

        /// <summary>
        /// The key that owns every shape this area currently has.
        /// </summary>
        /// <remarks>
        /// Pass it to a shape call that asks for the owner key, such as writing owner user data, when working on this area's shapes outside <see cref="GenerateShapes(in PhysicsAreaShapeContext)"/> or <see cref="UpdateShapes"/>.
        /// A new key is created each time the shapes are built, so read it again after a rebuild rather than keeping it. It is zero while the area has no shapes built.
        /// </remarks>
        protected int ownerKey => m_OwnerKey;

        /// <summary>
        /// Ways a derived area tells the base how it uses its shapes, so the base can prepare for that use when it builds them.
        /// </summary>
        /// <remarks>
        /// Return them from <see cref="areaOptions"/>, combining several with a bitwise OR.
        /// </remarks>
        [Flags]
        public enum AreaOptions
        {
            /// <summary>
            /// No options are set.
            /// </summary>
            None = 0,

            /// <summary>
            /// Finding one of the area's shapes costs the same however many shapes the area has.
            /// </summary>
            /// <remarks>
            /// Set it on an area with a large number of shapes that destroys a few of them at a time in <see cref="UpdateShapes"/>, such as an area with shapes for every tile of a large map.
            /// Without it, destroying some of the area's shapes through <see cref="PhysicsAreaShapeContext.DestroyShapes"/> takes time in proportion to every shape the area has.
            /// With it, the time follows only the number destroyed, but the area holds extra memory for every shape it has, so leave it off for an area that only ever rebuilds its shapes whole.
            /// </remarks>
            FastShapeSearches = 1 << 0
        }

        /// <summary>
        /// Why an area's shapes are being built or changed, read from <see cref="PhysicsAreaShapeContext.reasons"/>.
        /// </summary>
        /// <remarks>
        /// An edit to the area, made in the Inspector, from a script that triggers validation, or inside an asset the area uses, calls <see cref="UpdateShapes"/> with the reasons for what changed.
        /// The reasons cover what this base class holds, and <see cref="CustomSettings"/> covers the settings a derived area reports through <see cref="customSettingsHash"/>.
        /// An edit with no reasons set changed something the derived area holds and does not report, so the derived area checks its own settings.
        /// The default <see cref="UpdateShapes"/> rebuilds every shape whatever the reasons are.
        /// Several reasons can be set at once, such as after an undo that restores several values.
        /// </remarks>
        [Flags]
        public enum UpdateReasons
        {
            /// <summary>
            /// Nothing this base class holds changed, so the change was to something the derived area holds.
            /// </summary>
            None = 0,

            /// <summary>
            /// Every shape is being built from nothing, such as when the area is enabled.
            /// </summary>
            /// <remarks>
            /// Only <see cref="GenerateShapes(in PhysicsAreaShapeContext)"/> is given this reason.
            /// </remarks>
            Build = 1 << 0,

            /// <summary>
            /// The derived area asked for the update itself by calling <see cref="RequestUpdate"/>.
            /// </summary>
            Requested = 1 << 1,

            /// <summary>
            /// A part of the shape definition other than the surface material and the contact filter changed.
            /// </summary>
            Definition = 1 << 2,

            /// <summary>
            /// The surface material of the shape definition changed.
            /// </summary>
            SurfaceMaterial = 1 << 3,

            /// <summary>
            /// The contact filter of the shape definition changed.
            /// </summary>
            ContactFilter = 1 << 4,

            /// <summary>
            /// The user data given to every shape changed.
            /// </summary>
            UserData = 1 << 5,

            /// <summary>
            /// The callback target or callback source changed, so the object the shapes report their callbacks to changed.
            /// </summary>
            Callbacks = 1 << 6,

            /// <summary>
            /// The area's <see cref="transformation"/> changed, so every shape has to be placed again.
            /// </summary>
            Transformation = 1 << 7,

            /// <summary>
            /// One or more of the settings a derived area adds itself changed.
            /// </summary>
            /// <remarks>
            /// Only an area that overrides <see cref="customSettingsHash"/> is given this reason.
            /// </remarks>
            CustomSettings = 1 << 8
        }

        /// <summary>
        /// The options describing how this area uses its shapes, read each time its shapes are built.
        /// </summary>
        /// <remarks>
        /// Override it to add the options a derived area needs, combined with what its base class returns: for example, return <c>base.areaOptions | AreaOptions.FastShapeSearches</c>.
        /// Returning a value that ignores the base class drops any option a class between yours and this one has set.
        /// A change takes effect at the next build of the shapes.
        /// See <see cref="AreaOptions"/>.
        /// </remarks>
        protected virtual AreaOptions areaOptions => AreaOptions.None;

        /// <summary>
        /// A hash of the settings a derived area adds itself, which lets an edit to them be told apart from an edit to the settings every shape shares.
        /// </summary>
        /// <remarks>
        /// Override it in an area that writes shared settings to its existing shapes from <see cref="UpdateShapes"/> rather than rebuilding them.
        /// Return a hash of every setting the area builds its shapes from, such as an output mode or a flip, so the value changes whenever one of them changes.
        /// When an edit in the Editor finds the value differs from the one the shapes were built with, <see cref="UpdateReasons.CustomSettings"/> is added to the reasons.
        /// Without it, an edit that changes a shared setting and one of these settings together, such as a prefab revert or a preset, reports only the shared setting.
        /// The value is read on every edit, so keep it cheap and leave out large data such as vertex arrays.
        /// An area holding large data on the component cannot tell whether it changed alongside a shared setting, so it rebuilds its shapes for every edit instead.
        /// The base implementation returns a hash that never changes, so an area that does not override it is never given <see cref="UpdateReasons.CustomSettings"/>.
        /// See <see cref="PhysicsAreaSprite"/> for an area that overrides it.
        /// </remarks>
        protected virtual Hash128 customSettingsHash => default;

        // Take shapes just created owned by this area: give them the per-shape settings a batch create does not set and hold them in the shape list.
        // The context calls this for every shape it creates, during a build and during an update alike.
        internal void RegisterShapes(ReadOnlySpan<PhysicsShape> shapes)
        {
            if (!m_Shapes.IsCreated)
                return;

            var start = m_Shapes.Length;

            for (var i = 0; i < shapes.Length; i++)
            {
                var physicsShape = shapes[i];
                if (!physicsShape.isValid)
                    continue;

                if (m_ShapeIndices.IsCreated)
                    m_ShapeIndices[physicsShape] = m_Shapes.Length;

                m_Shapes.Add(physicsShape);
            }

            if (m_Shapes.Length == start)
                return;

            // The user data, callback target and group are the same for every shape, so each is written to the shapes just added in one call rather than one call per shape.
            // Only valid shapes were added, so no call skips one.
            // The group is created before every build and kept until the shapes are destroyed, so it is never empty here.
            var added = m_Shapes.AsReadOnlySpan().Slice(start);
            PhysicsShape.SetUserData(added, userData);
            PhysicsShape.SetCallbackTarget(added, resolvedCallbackTarget);
            PhysicsShape.SetPhysicsGroup(added, m_PhysicsGroup);

            // Shapes a build creates are announced by that build, whether or not an update asked for it, so only shapes an update adds on its own count here.
            if (!m_Updating || m_RebuiltByUpdate)
                return;

            // These arrive outside a rebuild, so the Editor never sees them created and cannot enable the selected drawing itself.
            if (isSelected)
                PhysicsShape.SetSelectedDrawing(added, true);

            m_ShapesAddedByUpdate = true;
        }

        // Destroy some of the shapes this area owns and drop them from the shape list.
        // Only shapes this area holds are destroyed, since its key can destroy no other.
        // An area with the FastShapeSearches option finds each shape through its index table; any other area walks its shape list once.
        internal void DestroyOwnedShapes(ReadOnlySpan<PhysicsShape> shapes)
        {
            if (!m_Shapes.IsCreated || m_Shapes.Length == 0)
                return;

            using var destroyScope = s_DestroyOwnedShapesMarker.Auto();

            var owned = new NativeList<PhysicsShape>(shapes.Length, Allocator.Temp);

            if (m_ShapeIndices.IsCreated)
                RemoveIndexedShapes(shapes, owned);
            else
                RemoveListedShapes(shapes, owned);

            if (owned.Length > 0)
            {
                PhysicsShape.DestroyBatch(owned.AsArray().AsReadOnlySpan(), updateBodyMass: false, m_OwnerKey);

                if (m_Updating)
                    m_ShapesRemovedByUpdate = true;
            }

            owned.Dispose();
        }

        // Drop the given shapes from the shape list by finding each one through the index table and moving the last shape into its place.
        // The ones this area holds are added to the owned list. The time follows the number given, not the number the area holds.
        private void RemoveIndexedShapes(ReadOnlySpan<PhysicsShape> shapes, NativeList<PhysicsShape> owned)
        {
            for (var i = 0; i < shapes.Length; i++)
            {
                // A shape this area does not hold, or one already removed earlier in the span, has no index.
                var physicsShape = shapes[i];
                if (!m_ShapeIndices.TryGetValue(physicsShape, out var index))
                    continue;

                owned.Add(physicsShape);
                m_ShapeIndices.Remove(physicsShape);

                var last = m_Shapes.Length - 1;
                if (index != last)
                {
                    var moved = m_Shapes[last];
                    m_Shapes[index] = moved;
                    m_ShapeIndices[moved] = index;
                }

                m_Shapes.Resize(last, NativeArrayOptions.UninitializedMemory);
            }
        }

        // Drop the given shapes from the shape list in one walk of it, closing up the gaps they leave.
        // The ones this area holds are added to the owned list. The time follows the number of shapes the area holds.
        private void RemoveListedShapes(ReadOnlySpan<PhysicsShape> shapes, NativeList<PhysicsShape> owned)
        {
            var removing = new NativeHashSet<PhysicsShape>(shapes.Length, Allocator.Temp);
            for (var i = 0; i < shapes.Length; i++)
                removing.Add(shapes[i]);

            var kept = 0;

            for (var i = 0; i < m_Shapes.Length; i++)
            {
                var physicsShape = m_Shapes[i];
                if (removing.Contains(physicsShape))
                {
                    owned.Add(physicsShape);
                    continue;
                }

                m_Shapes[kept++] = physicsShape;
            }

            m_Shapes.Resize(kept, NativeArrayOptions.UninitializedMemory);
            removing.Dispose();
        }

        // Create the table from each shape to its place in the shape list, from the shapes a build has just created.
        // Only an area with the FastShapeSearches option has one. Every later add and destroy keeps it up to date until the shapes are torn down.
        private void BuildShapeIndices()
        {
            if (m_ShapeIndices.IsCreated)
                m_ShapeIndices.Dispose();

            // A quarter more room than the shapes need, so the updates that follow can add shapes without the table growing, which rehashes every entry.
            m_ShapeIndices = new NativeHashMap<PhysicsShape, int>(m_Shapes.Length + m_Shapes.Length / 4, Allocator.Persistent);

            for (var i = 0; i < m_Shapes.Length; i++)
                m_ShapeIndices[m_Shapes[i]] = i;
        }

        #region Overrides

        /// <summary>
        /// Allocates this area's shape storage and starts watching its Transform.
        /// </summary>
        /// <remarks>
        /// Transform watching is active while the simulation is not running; once it is, the shape rides the body instead.
        /// </remarks>
        protected override void OnProviderEnable()
        {
            if (!m_Shapes.IsCreated)
                m_Shapes = new NativeList<PhysicsShape>(Allocator.Persistent);

            PhysicsWorld.RegisterTransformChange(transform, this);

#if UNITY_EDITOR
            if (Application.isPlaying)
            {
                contactBegin = 0;
                contactEnd = 0;
                triggerBegin = 0;
                triggerEnd = 0;
                preContact = 0;
                preContinuous = 0;
                contactFilter = 0;
            }
#endif
        }

        /// <summary>
        /// Detaches from a consuming composite, stops watching this area's Transform, and frees its shape storage.
        /// </summary>
        /// <remarks>
        /// The shapes were already destroyed earlier in the disable sequence, so freeing the storage here is safe.
        /// </remarks>
        protected override void OnProviderDisable()
        {
            // Detach from the composite consuming this area's pose, so disabling it (or its GameObject) drops it from the composite right away.
            // An area on a Composite Mode pose has no shapes of its own, so no shape event fires to signal this.
            if (resolvedPose != null && resolvedPose.composite != null)
                resolvedPose.composite.DetachArea(this);

            PhysicsWorld.UnregisterTransformChange(transform, this);

            if (m_Shapes.IsCreated)
                m_Shapes.Dispose();

            if (m_ShapeIndices.IsCreated)
                m_ShapeIndices.Dispose();
        }

        /// <summary>
        /// Attaches this area to the composite consuming its owning pose, now that the pose has resolved.
        /// </summary>
        /// <remarks>
        /// A pose in Composite Mode names the one composite that claimed it, so the area announces itself directly instead of waiting to be found.
        /// </remarks>
        protected override void OnProviderEnableComplete()
        {
            if (resolvedPose != null && resolvedPose.composite != null)
                resolvedPose.composite.AttachArea(this, resolvedPose);
        }

        // Attach this area to the composite claiming its pose when that pose becomes enabled.
        // Disabling only the pose leaves this area enabled, so it has no enable of its own to attach with, and a disabled pose has no body for the composite to read it from.
        // An area the composite already holds is left alone, since the composite recomposes on the pose's enable by itself.
        internal override void OnResolvedPoseEnabledChanged() => AttachToClaimingComposite();

        // Attach this area to the composite claiming its pose after an undo.
        // An undo that restores a deleted composite gives it no record of the areas it composes, and an area only announces itself on its own enable, which an undo rebuild does not repeat.
        private protected override void OnRebuiltAfterUndo() => AttachToClaimingComposite();

        // Attach this area to the composite claiming its enabled pose, unless the composite already holds it.
        private void AttachToClaimingComposite()
        {
            if (!isActiveAndEnabled || resolvedPose == null || !resolvedPose.isActiveAndEnabled)
                return;

            var composite = resolvedPose.composite;
            if (composite != null && !composite.HasAttachedArea(this))
                composite.AttachArea(this, resolvedPose);
        }

        /// <summary>
        /// Subscribes to this area's configuration assets, then calls <see cref="OnAreaEnable"/>.
        /// </summary>
        protected override void OnBeforeCreatePhysics()
        {
            SubscribeAssets();
            OnAreaEnable();
        }

        /// <summary>
        /// Calls <see cref="OnAreaDisable"/>, then unsubscribes from this area's configuration assets.
        /// </summary>
        protected override void OnAfterDestroyPhysics()
        {
            UnsubscribeAssets();
            OnAreaDisable();
        }

        /// <summary>
        /// Builds this area's shapes onto the resolved body.
        /// </summary>
        /// <remarks>
        /// The relative transform can still be degenerate even with a valid body, in which case no shape is built.
        /// It also builds no shape when an assigned definition, contact or material asset has been deleted.
        /// </remarks>
        /// <param name="resolvedBody">Body to build the shapes onto.</param>
        protected override void OnCreatePhysics(PhysicsBody resolvedBody)
        {
            // A deleted definition, contact or material asset leaves no settings to build from, so no shape is created rather than one from the local values the asset was shadowing.
            // Deleting the asset from the project while the shapes exist disables and re-enables this area (see PhysicsAssetDeletionWatcher), which lands here.
            if (definitionAssetsMissing)
                return;

            if (!TryGetRelativeMatrix(out var relative))
                return;

            // Fold the compound transformation into the pose-relative matrix so the offset and scale apply on top of the GameObject hierarchy.
            BuildShapes(resolvedBody, m_Transformation.ComposeWith(relative), m_Transformation.scaleRadius, activeDefinition);

#if UNITY_EDITOR
            PhysicsSelectableBridge.Created(this);
#endif
        }

        /// <summary>
        /// Destroys this area's shapes.
        /// </summary>
        /// <remarks>
        /// Safe when the body was already cascaded away, because the destroy skips any shape that is no longer valid.
        /// </remarks>
        protected override void OnDestroyPhysics() => DestroyShapes();

        // Restores the Custom pose and the callback target.
        private protected override bool RestoreReferencesAfterUndo() => base.RestoreReferencesAfterUndo() | PhysicsUndoReference.TryRestore(ref m_CallbackTarget);

        /// <summary>
        /// Called before this area's shapes are built, on enable and again after an undo.
        /// </summary>
        /// <remarks>
        /// Acquire whatever the geometry needs before it can be built, such as native storage or a subscription to something the geometry is derived from.
        /// Runs once the definition assets are subscribed, so the resolved definition is already current here.
        /// Paired with <see cref="OnAreaDisable"/>.
        /// </remarks>
        protected virtual void OnAreaEnable()
        {
        }

        /// <summary>
        /// Called after this area's shapes are destroyed, on disable and again during an undo.
        /// </summary>
        /// <remarks>
        /// Release whatever <see cref="OnAreaEnable"/> acquired. The shapes are already gone by this point, so any storage backing them is safe to free.
        /// </remarks>
        protected virtual void OnAreaDisable()
        {
        }

        // Notify the composite consuming this area's pose that its contribution changed (geometry / transform edit).
        // A direct call rather than an event: a claimed pose already names the one composite that cares.
        private protected void RaiseContributionChanged()
        {
            if (resolvedPose != null && resolvedPose.composite != null)
                resolvedPose.composite.AreaChanged(this);
        }

        /// <summary>
        /// Restores this area's own definition to its default value.
        /// </summary>
        protected override void OnProviderReset()
        {
            m_Definition = PhysicsShapeDefinition.defaultDefinition;
        }

        /// <summary>
        /// Returns the area's type name and current shape count.
        /// </summary>
        /// <returns>A short string identifying the area, for logging and debugging.</returns>
        public override string ToString() => $"{GetType().Name} ({shapeCount} shapes)";

        #endregion

        // Build this area's shapes on the body and take ownership, holding them in the reused native list.
        private void BuildShapes(PhysicsBody body, Matrix4x4 relative, bool applyScaleRadius, PhysicsShapeDefinition shapeDefinition)
        {
            if (!m_Shapes.IsCreated)
                return;

            // An update whose UpdateShapes rebuilds instead, as the default does, gets its mass update and shape-created event from this build rather than from the update.
            m_RebuiltByUpdate = m_Updating;

            // Generate the shapes without per-shape mass updates, then update the body mass once below.
            // A mass update walks every shape already on the body rather than only the new one, so leaving it on would cost
            // this area's shape count times the body's, and would charge that to whatever else shares the body.
            var buildDefinition = shapeDefinition;
            buildDefinition.startMassUpdate = false;

            // One owner key protects every shape this area owns, and one group identifies them all so grouped contact and trigger events report one begin and end per area pair.
            // Both exist before anything is created so every shape is owned and grouped from creation, and both are kept so shapes an update adds later join them.
            m_OwnerKey = PhysicsWorld.CreateOwnerKey(this);
            m_PhysicsGroup = PhysicsWorld.CreateGroup();

            using (s_GenerateShapesMarker.Auto())
                GenerateShapes(new PhysicsAreaShapeContext(this, m_OwnerKey, body, relative, applyScaleRadius, buildDefinition, default, UpdateReasons.Build));

            // Made even when the build created nothing, since an update can still add shapes for a later one to destroy.
            if ((areaOptions & AreaOptions.FastShapeSearches) != 0)
                BuildShapeIndices();

            if (m_Shapes.Length == 0)
                return;

            // The shapes were just created from this definition and placement and given this user data and callback target, so nothing needs re-applying to them yet.
            RecordAppliedState();

            if (body.isValid)
            {
                using (s_ApplyMassMarker.Auto())
                    body.ApplyMassFromShapes();
            }

            RaiseShapeCreated();
        }

        /// <summary>
        /// Raises the shape-created event, which a derived class cannot invoke directly.
        /// </summary>
        /// <remarks>
        /// See <see cref="ShapeCreated"/>.
        /// </remarks>
        protected void RaiseShapeCreated() => ShapeCreated?.Invoke(this);

        /// <summary>
        /// Raises the shape-destroyed event, which a derived class cannot invoke directly.
        /// </summary>
        /// <remarks>
        /// See <see cref="ShapeDestroyed"/>.
        /// </remarks>
        protected void RaiseShapeDestroyed() => ShapeDestroyed?.Invoke(this);

        /// <summary>
        /// Try to get the relative transform matrix from the owning pose to this area (the matrix the shapes are
        /// built with), sanitized for 2D so the out-of-plane scale is ignored, and rejected when the relative
        /// transform is degenerate. Returns false (with <paramref name="relative"/> set to the identity) when there
        /// is no resolved pose with a valid body, when an in-plane axis is too small to build with, or when the
        /// relative transform is not finite. Editor tooling uses this to place handles on the same transform the
        /// shapes use and to skip a degenerate object rather than log a NaN rotation.
        /// </summary>
        internal bool TryGetRelativeMatrix(out Matrix4x4 relative)
        {
            relative = Matrix4x4.identity;

            if (resolvedPose == null)
                return false;

            var body = resolvedPose.body;
            if (!body.isValid)
                return false;

            return TryGetRelativeMatrix(resolvedPose.transform, transform, body.world, out relative);
        }

        // Try to get the relative transform matrix this area's shapes are actually built with.
        // Covers both a normal pose (relative to its body) and a Composite-Mode pose (which never creates a body, see PhysicsPose.OnCreatePhysics).
        // Returns false, with 'relative' set to the identity, when neither can be resolved.
        // Editor tooling (BuildProxyShapes and the scene handle context) must both resolve through this single method.
        // That way a handle is always placed and read back with the exact matrix its proxy geometry was built with.
        internal bool TryGetGeometryRelativeMatrix(out Matrix4x4 relative)
        {
            if (resolvedPose != null && resolvedPose.compositeMode)
                return TryGetRelativeMatrix(resolvedPose.transform, transform, resolvedPose.resolvedWorld, out relative);

            return TryGetRelativeMatrix(out relative);
        }

        /// <summary>
        /// Try to get the relative transform matrix that maps geometry authored in <paramref name="local"/>'s space into <paramref name="poseTransform"/>'s space,
        /// sanitized for 2D on the world's plane so the out-of-plane scale is ignored, and rejected when the relative transform is degenerate.
        /// Returns false (with <paramref name="relative"/> set to the identity) when an in-plane axis is too small to build with or the relative transform is not finite.
        /// This is the guarded path: it pre-checks finiteness with a non-logging call before the logging one, so a degenerate transform is skipped rather than spamming a NaN rotation.
        /// The instance overload uses the owning pose's Transform and this area as the local; the composer uses its own pose's Transform and a source area as the local.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsMath.GetRelativePose2D"/> and <see cref="PhysicsMath.GetRelativeMatrix2D"/>.
        /// </remarks>
        internal static bool TryGetRelativeMatrix(Transform poseTransform, Transform local, PhysicsWorld world, out Matrix4x4 relative, bool localIsPose = false)
        {
            relative = Matrix4x4.identity;

            if (poseTransform == null || local == null || !world.isValid)
                return false;

            var plane = world.transformPlane;

            // Only in-plane axes matter; the out-of-plane scale (e.g. Z for XY) must not affect the geometry or invalidate the transform.
            // TryGetPlaneMatrix validates the in-plane scale and yields a valid TRS even when the out-of-plane scale is zero.
            if (!TryGetPlaneMatrix(poseTransform, plane, out _) ||
                !TryGetPlaneMatrix(local, plane, out var localMatrix))
                return false;

            // The pose's body is built from its position and rotation alone, so its scale and any mirror must not affect where the geometry is placed.
            var poseMatrix = Matrix4x4.TRS(poseTransform.position, poseTransform.rotation, Vector3.one);

            // A local that is itself a pose is placed the same way, by the position and rotation its own body would be built from.
            if (localIsPose)
                localMatrix = Matrix4x4.TRS(local.position, local.rotation, Vector3.one);

            // A custom plane is applied here rather than passed on, by bringing both matrices into the plane's own space first and then asking for a plain XY relative.
            // The plane is a change of basis, so its inverse belongs on the left of each matrix; PhysicsMath composes it on the right, which rotates a position the wrong way.
            if (plane == PhysicsWorld.TransformPlane.Custom)
            {
                var fromCustom = world.transformPlaneCustom.fromCustom;
                poseMatrix = fromCustom * poseMatrix;
                localMatrix = fromCustom * localMatrix;
                plane = PhysicsWorld.TransformPlane.XY;
            }

            // A tiny in-plane scale passes the per-transform ValidTRS check in TryGetPlaneMatrix yet still yields a degenerate RELATIVE transform,
            // which TryGetRelativeMatrix2D rejects rather than returning a matrix with a NaN rotation.
            return PhysicsMath.TryGetRelativeMatrix2D(poseMatrix, localMatrix, plane, world.transformPlaneCustom, out relative);
        }

        // Build the world matrix used for the 2D relative transform, ignoring the out-of-plane scale.
        // The shape is authored 2D data; the transform plane is only a 2D<->3D mapping, so only the IN-PLANE scale matters.
        // Returns false when an in-plane axis is degenerate (zero area) or the matrix is not a valid TRS.
        // When the out-of-plane axis is ~0, the matrix is rebuilt from position/rotation with that axis forced to 1.
        // Both are well-defined at zero scale, unlike a rotation extracted from the singular localToWorldMatrix.
        // This ensures a flattened (e.g. Z = 0) 2D object still builds.
        private static bool TryGetPlaneMatrix(Transform t, PhysicsWorld.TransformPlane plane, out Matrix4x4 matrix)
        {
            matrix = default;

            // Swizzle orders the two in-plane axes first and the ignored (out-of-plane) axis last.
            // It is its own inverse, and is the identity for the Custom plane (a remap of the XY authoring plane, whose out-of-plane axis is already Z).
            var swizzled = PhysicsMath.Swizzle(t.lossyScale, plane);
            if (Mathf.Abs(swizzled.x) < PhysicsMath.Epsilon || Mathf.Abs(swizzled.y) < PhysicsMath.Epsilon)
                return false;

            // A safely-positive out-of-plane scale uses the real matrix.
            // A zero or negative out-of-plane scale is rebuilt with that axis forced to +1 (re-swizzled back to the real axis order).
            // Sign and magnitude are irrelevant to 2D; a negative out-of-plane scale reflects the matrix and causes GetRelativeMatrix2D to return NaN.
            if (swizzled.z >= PhysicsMath.Epsilon)
            {
                matrix = t.localToWorldMatrix;
                return matrix.ValidTRS();
            }

            var sanitized = PhysicsMath.Swizzle(new Vector3(swizzled.x, swizzled.y, 1f), plane);
            matrix = Matrix4x4.TRS(t.position, t.rotation, sanitized);
            return true;
        }

        // Destroy this area's shapes and release ownership.
        private void DestroyShapes()
        {
            // The next build reads the options again, so it decides afresh whether the area has an index table.
            if (m_ShapeIndices.IsCreated)
                m_ShapeIndices.Dispose();

            if (!m_Shapes.IsCreated || m_Shapes.Length == 0)
            {
                // A build that created nothing still made a key and a group for an update to add shapes under.
                m_OwnerKey = 0;
                m_PhysicsGroup = default;
                return;
            }

            RaiseShapeDestroyed();

            // Find the body to update the mass on before the shapes are gone, since a destroyed shape no longer reports one.
            var body = default(PhysicsBody);
            for (var i = 0; i < m_Shapes.Length; i++)
            {
                var physicsShape = m_Shapes[i];
                if (physicsShape.isValid)
                {
                    body = physicsShape.body;
                    break;
                }
            }

            // Destroy the whole batch without per-shape mass updates, then update the body mass once.
            // The owner key releases every shape this area owns in one call; anything already invalid is skipped.
            using (s_DestroyShapesMarker.Auto())
                PhysicsShape.DestroyBatch(m_Shapes.AsReadOnlySpan(), updateBodyMass: false, m_OwnerKey);

            m_Shapes.Clear();
            m_OwnerKey = 0;
            m_PhysicsGroup = default;

            if (body.isValid)
            {
                using (s_ApplyMassMarker.Auto())
                    body.ApplyMassFromShapes();
            }
        }

        void PhysicsCallbacks.ITransformChangedCallback.OnTransformChanged(PhysicsEvents.TransformChangeEvent transformChangeEvent)
        {
            // The shape rebuilds to reflect the new placement, in both edit mode and play mode.
            // NB: do NOT gate on hasShapes here.
            // A transform change that previously invalidated the shape (e.g. scale driven to zero) leaves no shape.
            // The change that makes it valid again must still trigger a rebuild, otherwise recovery would require a manual disable/enable.
            if (!isActiveAndEnabled)
                return;

            if ((transformChangeEvent.changeReason & RebuildTransformReasons) == 0)
                return;

            // A parent change can move an Auto area into or out of a pose's hierarchy, so it looks for its pose again before rebuilding.
            if (source == PoseSource.Auto && (transformChangeEvent.changeReason & PhysicsWorld.TransformChangeReason.ParentHierarchy) != 0)
                ResolvePoseAfterParentChange();

            // Notify any composite watching this area, whether or not it currently has a live shape of its own to rebuild.
            RaiseContributionChanged();

            // On the same GameObject as the body, position/rotation are already the body's.
            // The body pose sync covers them in play, and the handle placement already reflects them in edit mode.
            // So only scale/parent changes alter the shape.
            // An offset area rebuilds on any watched change.
            // This "shape rides the body" skip is valid only when the geometry is fixed in the area's own local space.
            // An area whose geometry is DERIVED from external transforms overrides rebuildOnOwnTransformMove to bypass it.
            // PhysicsAreaComposite is such an area: it recomposes from its layers and its own world transform.
            const PhysicsWorld.TransformChangeReason scaleOrParent =
                PhysicsWorld.TransformChangeReason.WorldScale | PhysicsWorld.TransformChangeReason.LocalScale |
                PhysicsWorld.TransformChangeReason.ParentHierarchy;
            if (!rebuildOnOwnTransformMove && resolvedPose != null && resolvedPose.gameObject == gameObject && (transformChangeEvent.changeReason & scaleOrParent) == 0)
                return;

            RequestRebuild();
        }

        // Look for this Auto area's pose again after a parent change.
        // Apply moves the area between the composites claiming the old and new pose when the pose changed (see OnResolvedPoseChanged).
        private void ResolvePoseAfterParentChange() => Apply();

        // Move this area between the composites claiming its previous and new pose.
        // A composite only learns about its areas as they announce themselves, so it has to be told when one now belongs to a different pose.
        // A disabled area is not attached: it announces itself when it is enabled.
        internal override void OnResolvedPoseChanged(PhysicsPose previousPose)
        {
            if (previousPose != null && previousPose.composite != null)
                previousPose.composite.DetachArea(this);

            if (isActiveAndEnabled && resolvedPose != null && resolvedPose.isActiveAndEnabled && resolvedPose.composite != null)
                resolvedPose.composite.AttachArea(this, resolvedPose);
        }

        /// <summary>
        /// Whether every watched change to this area's own Transform rebuilds its shapes.
        /// </summary>
        /// <remarks>
        /// Returns false by default, because geometry authored in the area's own space rides the body when the area sits on the same GameObject as its pose, leaving only a scale or parent change to rebuild for.
        /// Override it to return true for an area whose geometry is derived from something outside its own space, where any move changes the result. <see cref="PhysicsAreaComposite"/> does this, because it recomposes from its layers and its own world transform.
        /// </remarks>
        protected virtual bool rebuildOnOwnTransformMove => false;

        /// <summary>
        /// Whether this component's GameObject is currently selected in the Editor.
        /// </summary>
        /// <remarks>
        /// Use it during an incremental update to enable selected drawing on physics objects created outside a full rebuild, where the Editor cannot re-enable them itself.
        /// Always false in a player, which has no selection.
        /// </remarks>
        public bool isSelected
        {
            get
            {
#if UNITY_EDITOR
                return PhysicsSelectableBridge.IsSelected(transform);
#else
                return false;
#endif
            }
        }

        // Enabled unconditionally: the world draw options decide what is drawn, never whether the state is set.
        // The Editor is told as well, because an area whose pose is in Composite Mode has no shapes of its own for the state to sit on and needs drawing another way.
        void IPhysicsSelectable.Select()
        {
            SetSelectedDrawing(true);

#if UNITY_EDITOR
            PhysicsSelectableBridge.SelectionChanged(this, true);
#endif
        }

        // Only this area's own shapes are disabled, never every shape in the world: another package or a user script can be drawing objects this area does not own.
        void IPhysicsSelectable.Deselect()
        {
            SetSelectedDrawing(false);

#if UNITY_EDITOR
            PhysicsSelectableBridge.SelectionChanged(this, false);
#endif
        }

        // Write the selected-drawing state to every shape this area owns.
        // Written as one batch: the world is locked once for the whole batch (every shape here shares the body's world), and any invalid shape is skipped natively.
        private void SetSelectedDrawing(bool selectedDrawing)
        {
            if (!m_Shapes.IsCreated || m_Shapes.Length == 0)
                return;

            PhysicsShape.SetSelectedDrawing(m_Shapes.AsReadOnlySpan(), selectedDrawing);
        }

        #region Internal

        [SerializeField] internal PhysicsCompoundTransform m_Transformation = PhysicsCompoundTransform.defaultValue;
        [SerializeField] internal PhysicsUserData m_UserData;
        [SerializeField] internal CallbackSourceType m_CallbackSource = CallbackSourceType.Area;
        [SerializeField] internal MonoBehaviour m_CallbackTarget;
        [SerializeField] internal bool m_AreasOnly = true;
        [SerializeField] internal PhysicsAreaDefinition m_DefinitionAsset;
        [SerializeField] internal PhysicsShapeDefinition m_Definition = PhysicsShapeDefinition.defaultDefinition;
        [SerializeField] internal PhysicsContactFilter m_ContactAsset;
        [SerializeField] internal PhysicsSurfaceMaterial m_MaterialAsset;

        // The reasons for an edit to the settings every shape shares, which ApplyDefinitionChanges writes to the existing shapes.
        private const UpdateReasons k_SharedSettingsReasons = UpdateReasons.Definition | UpdateReasons.SurfaceMaterial | UpdateReasons.ContactFilter | UpdateReasons.UserData | UpdateReasons.Callbacks;

#if UNITY_EDITOR
        // Editor-only running totals, bumped only when a callback is actually dispatched to a valid receiver, never merely received from the engine.
        // Each is reset when this area enables in Play mode (see OnProviderEnable), and read by the inspector's Info foldout.
        internal int contactBegin;
        internal int contactEnd;
        internal int triggerBegin;
        internal int triggerEnd;
        internal int preContact;
        internal int preContinuous;
        internal int contactFilter;
#endif

        // The contact/trigger UnityEvents, invoked when CallbackSource is Events.
        // Wire methods up in the inspector; no listeners is a cheap no-op.
        // Contact/trigger events still only fire when the shape has its contactEvents / triggerEvents enabled in the definition.
        // Invoked when a contact with one of this area's shapes begins.
        [SerializeField] internal ContactBeginUnityEvent onContactBegin = new();

        // Invoked when a contact with one of this area's shapes ends.
        [SerializeField] internal ContactEndUnityEvent onContactEnd = new();

        // Invoked when a trigger overlap with one of this area's shapes begins.
        [SerializeField] internal TriggerBeginUnityEvent onTriggerBegin = new();

        // Invoked when a trigger overlap with one of this area's shapes ends.
        [SerializeField] internal TriggerEndUnityEvent onTriggerEnd = new();

        // All shapes this area owns, held in a reused native list (Persistent, never churns the managed heap).
        // Allocated on enable and disposed on disable; cleared, not freed, between rebuilds.
        // A single-shape primitive (PhysicsAreaPrimitiveBase) stores its one shape here at index 0.
        private NativeList<PhysicsShape> m_Shapes;

        // Where each shape sits in the shape list, so destroying a few of many finds them without a walk of the list.
        // Only created by a build of an area with the FastShapeSearches option, and disposed when its shapes are torn down or the area disables.
        private NativeHashMap<PhysicsShape, int> m_ShapeIndices;

        // Transient runtime ownership key; one key owns the whole batch and is minted per build.
        private int m_OwnerKey;

        // The group every shape this area owns belongs to, kept so shapes an update adds join the same one as the build's.
        private PhysicsWorld.PhysicsGroup m_PhysicsGroup;

        // Set while UpdateShapes runs, and whether it added or removed shapes, so the shape events are raised once for the whole update.
        // An update that rebuilt every shape instead leaves the mass update and the shape-created event to that build.
        private bool m_Updating;
        private bool m_ShapesAddedByUpdate;
        private bool m_ShapesRemovedByUpdate;
        private bool m_RebuiltByUpdate;

#if UNITY_EDITOR
        // What the shapes were last given, by a build, an apply or an edit update, so an edit can tell which of these it changed.
        // Only an edit reads them, and every edit is in the Editor, so a player keeps none of them.
        // Each is held as a hash rather than a copy, because a copy of the definition is large and every area keeps these.
        // The definition hash covers everything but the surface material and contact filter, which each have their own.
        // The callback target is kept as the reference itself, since a hash of a reference is no smaller.
        private uint2 m_AppliedDefinitionHash;
        private uint2 m_AppliedSurfaceMaterialHash;
        private uint2 m_AppliedContactFilterHash;
        private uint2 m_AppliedUserDataHash;
        private uint2 m_AppliedTransformationHash;
        private object m_AppliedCallbackTarget;
        private Hash128 m_AppliedCustomSettingsHash;
#endif

        private PhysicsAreaDefinition m_SubscribedDefinitionAsset;
        private PhysicsContactFilter m_SubscribedContact;
        private PhysicsSurfaceMaterial m_SubscribedMaterial;
        private PhysicsAssetBase m_SubscribedGeometry;

        // Profiler markers for the stages a build, an update and a teardown spend their time in, so a large area's cost can be attributed in the Profiler.
        private static readonly ProfilerMarker s_GenerateShapesMarker = new("PhysicsCore2D.Area.GenerateShapes");
        private static readonly ProfilerMarker s_UpdateShapesMarker = new("PhysicsCore2D.Area.UpdateShapes");
        private static readonly ProfilerMarker s_ApplyMassMarker = new("PhysicsCore2D.Area.ApplyMassFromShapes");
        private static readonly ProfilerMarker s_DestroyShapesMarker = new("PhysicsCore2D.Area.DestroyShapes");
        private static readonly ProfilerMarker s_DestroyOwnedShapesMarker = new("PhysicsCore2D.Area.DestroyOwnedShapes");

        // Cached handler delegate, created once on first subscribe and reused for every subscribe/unsubscribe.
        // A method-group subscribe or unsubscribe allocates a fresh delegate per call; this field makes that a one-time cost per component.
        private Action m_OnAssetChangedHandler;

        #endregion
    }
}
