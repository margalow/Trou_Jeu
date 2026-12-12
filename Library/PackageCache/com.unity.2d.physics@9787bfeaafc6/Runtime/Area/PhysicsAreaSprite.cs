using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Builds physics shapes from a sprite's physics outline, so the physics matches the artwork without you drawing it by hand.
    /// The outline is part of the sprite asset, edited in the Sprite Editor's Custom Physics Shape. A sprite with no outline produces no shapes, which is the usual reason this component appears to do nothing.
    /// </summary>
    /// <remarks>
    /// The sprite comes from a <see cref="UnityEngine.SpriteRenderer"/> on this GameObject, or from one you assign yourself. See <see cref="spriteSource"/>.
    /// With the renderer as the source, <see cref="spriteRendererUpdate"/> decides whether swapping the renderer's sprite updates the shapes straight away or only when you ask for it.
    /// The outline is turned into shapes the same way a <see cref="PhysicsAreaContour"/> is, so it can be concave and can contain holes, and it can produce either filled polygons or one-sided segments. The shapes attach to the physics body of the <see cref="PhysicsPose"/> on this GameObject or a parent.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Area Sprite", 36)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsAreaSprite.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsAreaSprite : PhysicsAreaContourBase
    {
        /// <summary>
        /// Where the driving sprite is read from.
        /// </summary>
        public enum SpriteSourceType
        {
            /// <summary>
            /// The SpriteRenderer on this GameObject supplies the sprite.
            /// </summary>
            /// <remarks>
            /// See <see cref="UnityEngine.SpriteRenderer"/>.
            /// </remarks>
            SpriteRenderer,

            /// <summary>
            /// The explicitly assigned sprite supplies the sprite.
            /// </summary>
            /// <remarks>
            /// See <see cref="sprite"/>.
            /// </remarks>
            Custom
        }

        /// <summary>
        /// Whether the SpriteRenderer source follows the renderer's sprite in real time.
        /// </summary>
        public enum SpriteRendererUpdateType
        {
            /// <summary>
            /// The area does not track the renderer; a sprite swap is picked up only by a manual Read Sprite Renderer or a rebuild.
            /// </summary>
            Off,

            /// <summary>
            /// The area registers for the renderer's sprite-change callback and re-reads its geometry and flip automatically on every swap.
            /// </summary>
            Auto
        }

        /// <summary>
        /// Where the driving sprite is read from.
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public SpriteSourceType spriteSource { get => m_SpriteSource; set => m_SpriteSource = value; }

        /// <summary>
        /// Whether the SpriteRenderer source follows the renderer's sprite in real time (Auto) or only on demand (Off).
        /// Used only when the sprite source is SpriteRenderer.
        /// Assigning while the sprite source is not SpriteRenderer throws (it would be ignored).
        /// </summary>
        /// <remarks>
        /// See <see cref="spriteSource"/> and <see cref="SpriteSourceType.SpriteRenderer"/>.
        /// </remarks>
        public SpriteRendererUpdateType spriteRendererUpdate
        {
            get => m_SpriteRendererUpdate;
            set
            {
                PhysicsSourceGuard.Require(spriteSource == SpriteSourceType.SpriteRenderer, nameof(spriteRendererUpdate), nameof(spriteSource), nameof(SpriteSourceType.SpriteRenderer));
                m_SpriteRendererUpdate = value;
                ReconcileSpriteCallback();
            }
        }

        /// <summary>
        /// The sprite whose physics outline(s) drive this area's shapes.
        /// Used only when the sprite source is Custom.
        /// Assigning a non-null value while the sprite source is not Custom throws (it would be ignored); clearing to null is always allowed.
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// See <see cref="spriteSource"/>, <see cref="SpriteSourceType.Custom"/>, and <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public Sprite sprite
        {
            get => m_Sprite;
            set
            {
                if (value != null)
                    PhysicsSourceGuard.Require(spriteSource == SpriteSourceType.Custom, nameof(sprite), nameof(spriteSource), nameof(SpriteSourceType.Custom));
                m_Sprite = value;
            }
        }

        /// <summary>
        /// Mirror the outline horizontally.
        /// Editable only when the sprite source is Custom.
        /// With the SpriteRenderer source this is a read-only copy of the renderer's flipX, refreshed whenever the geometry is read.
        /// Assigning while the sprite source is not Custom throws (it would be ignored).
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// See <see cref="spriteSource"/>, <see cref="SpriteSourceType.Custom"/>, <see cref="UnityEngine.SpriteRenderer.flipX"/>, and <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public bool flipX
        {
            get => m_FlipX;
            set
            {
                PhysicsSourceGuard.Require(spriteSource == SpriteSourceType.Custom, nameof(flipX), nameof(spriteSource), nameof(SpriteSourceType.Custom));
                m_FlipX = value;
            }
        }

        /// <summary>
        /// Mirror the outline vertically.
        /// Editable only when the sprite source is Custom.
        /// With the SpriteRenderer source this is a read-only copy of the renderer's flipY, refreshed whenever the geometry is read.
        /// Assigning while the sprite source is not Custom throws (it would be ignored).
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// See <see cref="spriteSource"/>, <see cref="SpriteSourceType.Custom"/>, <see cref="UnityEngine.SpriteRenderer.flipY"/>, and <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public bool flipY
        {
            get => m_FlipY;
            set
            {
                PhysicsSourceGuard.Require(spriteSource == SpriteSourceType.Custom, nameof(flipY), nameof(spriteSource), nameof(SpriteSourceType.Custom));
                m_FlipY = value;
            }
        }

        // Unity raises OnDidApplyAnimationProperties after the animation system applies a property to THIS component.
        // It only fires on an actual change for reference/enum fields, so this is event-driven (no polling).
        // Animating our own fields (Custom-source Sprite, SpriteSource, Output, or pose Source) rebuilds here.
        // A SpriteRenderer sprite swap animates the renderer, not us; the sprite-change callback below follows that instead.
        private void OnDidApplyAnimationProperties() => ApplyGeometry();

        // The SpriteRenderer source can follow the renderer's sprite live via SpriteRenderer.RegisterSpriteChangeCallback (an event, not polling).
        // Registration is reconciled on enable, dropped on disable, and reconciled whenever the geometry is applied.
        // Reconciling on apply covers the inspector's Sprite Source / Sprite Renderer Update edits, which route through OnValidate -> ApplyGeometry.

        /// <summary>
        /// Re-applies this area's geometry to its live shapes and reconciles the SpriteRenderer sprite-change registration.
        /// </summary>
        public override void ApplyGeometry()
        {
            ReconcileSpriteCallback();
            base.ApplyGeometry();
        }

        /// <summary>
        /// Brings this area's shapes in step with an edit, keeping them when only the settings every shape shares changed and re-applying its geometry otherwise.
        /// </summary>
        /// <remarks>
        /// Every shape of this area takes the same definition, user data and callbacks, so a change to those is written to the existing shapes.
        /// Any other change re-applies the geometry, which rebuilds the shapes and also reconciles the SpriteRenderer sprite-change registration.
        /// See <see cref="PhysicsArea.ApplyDefinitionChanges"/> and <see cref="ApplyGeometry"/>.
        /// </remarks>
        /// <param name="context">The body, placement and definition the shapes were built with, and why they are being changed.</param>
        protected override void UpdateShapes(in PhysicsAreaShapeContext context)
        {
            if (IsSharedSettingsOnly(context.reasons))
            {
                ApplyDefinitionChanges(context.reasons);
                return;
            }

            ApplyGeometry();
        }

        /// <summary>
        /// Reconciles the SpriteRenderer sprite-change registration and starts watching for outline cache invalidation.
        /// </summary>
        protected override void OnAreaEnable()
        {
            ReconcileSpriteCallback();
            PhysicsSpriteExtensions.physicsGeometryChanged += m_OnSpriteGeometryChangedHandler ??= OnSpriteGeometryChanged;
        }

        /// <summary>
        /// Drops the SpriteRenderer sprite-change registration and stops watching for outline cache invalidation.
        /// </summary>
        protected override void OnAreaDisable()
        {
            UnregisterSpriteCallback();
            PhysicsSpriteExtensions.physicsGeometryChanged -= m_OnSpriteGeometryChangedHandler;
        }

        // The renderer swapped its sprite; re-read the geometry and flip from it.
        private void OnSpriteRendererChanged(SpriteRenderer renderer) => ApplyGeometry();

        // The active sprite's cached geometry was invalidated (e.g. its outline was edited and reimported); rebuild from the fresh outline.
        private void OnSpriteGeometryChanged(Sprite changedSprite)
        {
            if (changedSprite == ResolveSprite())
                ApplyGeometry();
        }

        // Whether this area should currently be following its SpriteRenderer's sprite changes.
        private bool followsSpriteRenderer =>
            isActiveAndEnabled && spriteSource == SpriteSourceType.SpriteRenderer && spriteRendererUpdate == SpriteRendererUpdateType.Auto;

        // Register or unregister the renderer's sprite-change callback so it matches the current state.
        // It only touches the registration when the target renderer actually changes, so it is idempotent and safe to call from the callback itself.
        private void ReconcileSpriteCallback()
        {
            var renderer = followsSpriteRenderer && TryGetComponent<SpriteRenderer>(out var r) ? r : null;
            if (m_RegisteredRenderer == renderer)
                return;

            UnregisterSpriteCallback();

            if (renderer != null)
            {
                renderer.RegisterSpriteChangeCallback(m_OnSpriteRendererChangedHandler ??= OnSpriteRendererChanged);
                m_RegisteredRenderer = renderer;
            }
        }

        // Drop any live sprite-change registration.
        private void UnregisterSpriteCallback()
        {
            if (m_RegisteredRenderer == null)
                return;

            m_RegisteredRenderer.UnregisterSpriteChangeCallback(m_OnSpriteRendererChangedHandler);
            m_RegisteredRenderer = null;
        }

        // No supportsGeometryEditing override: the sprite outline is derived from the sprite, not hand-authored, so the base default of false is correct.
        // This deliberately also excludes the area from the scene tool entirely, so its transformation cannot be edited (or the shape dragged) in the Scene view either.
        // The transformation stays editable in the inspector; if scene editing of it is ever wanted, the tool needs a transformation-only mode rather than flipping this to true.

        #region Overrides

        /// <summary>
        /// Returns the active sprite's cached contour group.
        /// </summary>
        /// <remarks>
        /// The active sprite's outline and its decomposition are held by the shared <see cref="PhysicsSpriteCache"/>, so N instances of one sprite tessellate once. This only resolves the active sprite and reads the shared cache; it applies no transform of its own.
        /// </remarks>
        protected override ContourGroupGeometry ResolveContourGroup() => PhysicsSpriteCache.GetContourGroup(ResolveSprite());

        /// <summary>
        /// Returns a copy of the active sprite's cached polygon decomposition, flipped per <see cref="flipX"/>/<see cref="flipY"/>.
        /// </summary>
        /// <param name="allocator">Allocator to create the returned copy with.</param>
        /// <returns>The flipped copy, or an uncreated array when the sprite has no cached decomposition.</returns>
        protected override NativeArray<PolygonGeometry> GetIdentityPolygons(Allocator allocator)
        {
            // Read the shared cache with this area's decomposition settings, capturing how many pieces the composer rejected.
            var cached = PhysicsSpriteCache.GetPolygons(ResolveSprite(), clampedMaxPolygonVertices, m_UseDelaunay, out var rejected);
            rejectedShapeCount = rejected;
            if (cached.Length == 0)
                return default;

            // Copy the shared span so the flip can mirror it in place without touching the cache.
            var copy = new NativeArray<PolygonGeometry>(cached.Length, allocator);
            cached.CopyTo(copy.AsSpan());

            ResolveFlip(out var resolvedFlipX, out var resolvedFlipY);
            MirrorPolygons(copy, resolvedFlipX, resolvedFlipY);
            return copy;
        }

        /// <summary>
        /// Returns the active sprite's outline as chain segments, flipped per <see cref="flipX"/>/<see cref="flipY"/>.
        /// </summary>
        /// <remarks>
        /// Segments are traced straight from the outline with no decomposition step, so nothing is ever rejected.
        /// </remarks>
        /// <param name="allocator">Allocator to create the returned array with.</param>
        /// <returns>The flipped segments, or an uncreated array when the sprite has no outline.</returns>
        protected override NativeArray<ChainSegmentGeometry> GetIdentitySegments(Allocator allocator)
        {
            // Segments come straight from the outline with no decomposition, so there is nothing for the composer to reject.
            rejectedShapeCount = 0;

            var copy = ResolveSprite().CreatePhysicsSegments(allocator);
            if (!copy.IsCreated)
                return default;

            ResolveFlip(out var resolvedFlipX, out var resolvedFlipY);
            MirrorSegments(copy, resolvedFlipX, resolvedFlipY);
            return copy;
        }

        /// <summary>
        /// A hash of the output settings, where the sprite comes from, the sprite assigned here, and the flips.
        /// </summary>
        /// <remarks>
        /// An edit that changes any of these together with a shared setting rebuilds the shapes, rather than writing only the shared setting to them.
        /// A new sprite on the <see cref="UnityEngine.SpriteRenderer"/>, or a change to the sprite's physics outline, updates the shapes on its own and is not part of the hash.
        /// See <see cref="PhysicsArea.customSettingsHash"/>.
        /// </remarks>
        protected override Hash128 customSettingsHash
        {
            get
            {
                var hash = new Hash128();
                hash.Append((int)m_Output);
                hash.Append(m_MaxPolygonVertices);
                hash.Append(m_UseDelaunay ? 1 : 0);
                hash.Append(m_ReverseWinding ? 1 : 0);
                hash.Append((int)m_SpriteSource);
                hash.Append((int)m_SpriteRendererUpdate);

                var spriteId = m_Sprite ? m_Sprite.GetEntityId() : default;
                hash.Append(ref spriteId);

                hash.Append(m_FlipX ? 1 : 0);
                hash.Append(m_FlipY ? 1 : 0);

                return hash;
            }
        }

        #endregion

        // The sprite currently driving this area: the sibling SpriteRenderer's sprite, or the explicit sprite field, per spriteSource.
        // Resolved live (not baked at authoring time) so a SpriteRenderer sprite swap is reflected on the next rebuild.
        internal Sprite ResolveSprite()
        {
            switch (spriteSource)
            {
                case SpriteSourceType.SpriteRenderer:
                    return TryGetComponent<SpriteRenderer>(out var renderer) ? renderer.sprite : null;

                case SpriteSourceType.Custom:
                    return sprite;

                default:
                    return null;
            }
        }

        // The active flip flags: the sibling SpriteRenderer's flipX/flipY, or the explicit flipX/flipY fields, per spriteSource.
        // In SpriteRenderer mode the renderer's flip is copied into our own fields so the read-only inspector toggles show the active state.
        // The renderer's flip has no change event of its own, so a standalone flip toggle is picked up only on the next read (a sprite swap in Auto, or a manual read).
        internal void ResolveFlip(out bool resolvedFlipX, out bool resolvedFlipY)
        {
            switch (spriteSource)
            {
                case SpriteSourceType.SpriteRenderer:
                    if (TryGetComponent<SpriteRenderer>(out var renderer))
                    {
                        m_FlipX = renderer.flipX;
                        m_FlipY = renderer.flipY;
                        resolvedFlipX = m_FlipX;
                        resolvedFlipY = m_FlipY;
                        return;
                    }

                    break;

                case SpriteSourceType.Custom:
                    resolvedFlipX = flipX;
                    resolvedFlipY = flipY;
                    return;
            }

            resolvedFlipX = false;
            resolvedFlipY = false;
        }

        // Flip mirrors each instance's own copy of the cached geometry, so the shared cache stays pristine.
        // A mirror on a single axis reverses winding, so the vertex order is reversed to restore it.
        // Mirroring both axes is a 180-degree rotation and preserves winding.
        private static void MirrorPolygons(NativeArray<PolygonGeometry> polygons, bool flipX, bool flipY)
        {
            if (!flipX && !flipY)
                return;

            var reverse = flipX ^ flipY;
            for (var i = 0; i < polygons.Length; i++)
                polygons[i] = MirrorPolygon(polygons[i], flipX, flipY, reverse);
        }

        private static PolygonGeometry MirrorPolygon(PolygonGeometry polygon, bool flipX, bool flipY, bool reverse)
        {
            var count = polygon.count;
            var source = polygon.AsReadOnlySpan();

            Span<Vector2> vertices = stackalloc Vector2[count];
            for (var i = 0; i < count; i++)
                vertices[reverse ? count - 1 - i : i] = Mirror(source[i], flipX, flipY);

            // Create recomputes normals and centroid for the mirrored winding; the radius is unaffected.
            return PolygonGeometry.Create(vertices, polygon.radius);
        }

        private static void MirrorSegments(NativeArray<ChainSegmentGeometry> segments, bool flipX, bool flipY)
        {
            if (!flipX && !flipY)
                return;

            var reverse = flipX ^ flipY;
            for (var i = 0; i < segments.Length; i++)
                segments[i] = MirrorSegment(segments[i], flipX, flipY, reverse);

            // A single-axis mirror reverses each contour's traversal direction (the chain segments' one-sided collision side).
            // Reversing the whole array reverses each contour's segment run in place.
            // A contiguous run stays contiguous under a full reversal, so the original collision side is restored.
            // This works for multi-contour chain segments without tracking contour boundaries.
            if (reverse)
            {
                for (int i = 0, j = segments.Length - 1; i < j; i++, j--)
                    (segments[i], segments[j]) = (segments[j], segments[i]);
            }
        }

        private static ChainSegmentGeometry MirrorSegment(ChainSegmentGeometry segment, bool flipX, bool flipY, bool reverse)
        {
            var line = segment.segment;
            var point1 = Mirror(line.point1, flipX, flipY);
            var point2 = Mirror(line.point2, flipX, flipY);
            var ghost1 = Mirror(segment.ghost1, flipX, flipY);
            var ghost2 = Mirror(segment.ghost2, flipX, flipY);

            // Reversing a run of chain segments swaps each segment's endpoints and its leading/trailing ghosts.
            return reverse
                ? new ChainSegmentGeometry(SegmentGeometry.Create(point2, point1), ghost2, ghost1)
                : new ChainSegmentGeometry(SegmentGeometry.Create(point1, point2), ghost1, ghost2);
        }

        private static Vector2 Mirror(Vector2 value, bool flipX, bool flipY)
        {
            if (flipX)
                value.x = -value.x;
            if (flipY)
                value.y = -value.y;
            return value;
        }

        // The renderer we currently hold a sprite-change registration on; null when not registered.
        // Tracked so we always unregister from the exact renderer we registered on.
        private SpriteRenderer m_RegisteredRenderer;

        // Cached handler delegates, created once on first subscribe and reused for every subscribe/unsubscribe.
        // A method-group subscribe or unsubscribe allocates a fresh delegate per call; these fields make that a one-time cost per component.
        private Action<Sprite> m_OnSpriteGeometryChangedHandler;
        private UnityAction<SpriteRenderer> m_OnSpriteRendererChangedHandler;

        #region Internal

        [SerializeField] internal SpriteSourceType m_SpriteSource = SpriteSourceType.SpriteRenderer;
        [SerializeField] internal SpriteRendererUpdateType m_SpriteRendererUpdate = SpriteRendererUpdateType.Auto;
        [SerializeField] internal Sprite m_Sprite;
        [SerializeField] internal bool m_FlipX;
        [SerializeField] internal bool m_FlipY;

        #endregion
    }
}
