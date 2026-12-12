using System;

using Unity.Collections;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Turns a sprite's physics outline into physics geometry you can use directly, without going through a <see cref="PhysicsAreaSprite"/> component.
    /// Each call hands you your own copy, which you own and must dispose, so you are free to transform it and to keep it for as long as you like.
    /// </summary>
    /// <remarks>
    /// The outline is part of the sprite asset, edited in the Sprite Editor's Custom Physics Shape. A sprite with no outline gives you an empty result rather than an error.
    /// Working out the geometry for a sprite is not cheap, so the result is kept and reused behind the scenes: asking for the same sprite again costs almost nothing, which means a hundred copies of one tile pay the cost once. You do not need to cache anything yourself.
    /// If you are reading many sprites and would rather not copy at all, <see cref="PhysicsSpriteCache"/> lends you the kept result instead, on the condition that you only read it and use it straight away. It also lets you choose the decomposition settings, which these methods do not.
    /// </remarks>
    public static partial class PhysicsSpriteExtensions
    {
        /// <summary>
        /// Raised when a sprite's cached physics geometry is invalidated, so consumers can rebuild from the fresh outline.
        /// The argument is the sprite whose geometry changed.
        /// </summary>
        /// <remarks>
        /// A consumer subscribes on enable, keeps only the events for the sprite it uses, and rebuilds (for example by calling its own ApplyGeometry).
        /// The editor raises this automatically when a sprite asset is reimported; call <see cref="InvalidatePhysicsGeometry"/> to raise it after changing a sprite yourself.
        /// </remarks>
        [AutoStaticsCleanup]
        public static event Action<Sprite> physicsGeometryChanged;

        /// <summary>
        /// Create the polygon decomposition of a sprite's physics outline.
        /// The returned array is owned by the caller and must be disposed.
        /// </summary>
        /// <param name="sprite">The sprite whose physics outline is decomposed; a null sprite or one with no outline yields a non-created result.</param>
        /// <param name="allocator">The allocator for the returned array.</param>
        /// <returns>An owned array of polygons, or a non-created default when the sprite has no physics outline.</returns>
        public static NativeArray<PolygonGeometry> CreatePhysicsPolygons(this Sprite sprite, Allocator allocator = Allocator.Temp)
        {
            var cached = PhysicsSpriteCache.GetPolygons(sprite, PhysicsConstants.MaxPolygonVertices, useDelaunay: true, out _);
            if (cached.Length == 0)
                return default;

            var result = new NativeArray<PolygonGeometry>(cached.Length, allocator);
            cached.CopyTo(result.AsSpan());
            return result;
        }

        /// <summary>
        /// Create the chain-segment decomposition of a sprite's physics outline.
        /// Each outline becomes its own closed run of segments, because a sprite outline always encloses a region.
        /// The returned array is owned by the caller and must be disposed.
        /// </summary>
        /// <param name="sprite">The sprite whose physics outline is decomposed; a null sprite or one with no outline yields a non-created result.</param>
        /// <param name="allocator">The allocator for the returned array.</param>
        /// <returns>An owned array of chain segments, or a non-created default when the sprite has no physics outline.</returns>
        public static NativeArray<ChainSegmentGeometry> CreatePhysicsSegments(this Sprite sprite, Allocator allocator = Allocator.Temp)
        {
            var cached = PhysicsSpriteCache.GetSegments(sprite);
            if (cached.Length == 0)
                return default;

            var result = new NativeArray<ChainSegmentGeometry>(cached.Length, allocator);
            cached.CopyTo(result.AsSpan());
            return result;
        }

        /// <summary>
        /// Drop the sprite's cached physics geometry and notify subscribers, so its shapes are rebuilt from the current outline.
        /// Call this after changing a sprite's physics outline at runtime; the editor does it automatically when the sprite asset is reimported.
        /// </summary>
        /// <param name="sprite">The sprite to invalidate; a null sprite is ignored.</param>
        public static void InvalidatePhysicsGeometry(this Sprite sprite) => PhysicsSpriteCache.Invalidate(sprite);

        // Raise physicsGeometryChanged; called by PhysicsSpriteCache after it clears a sprite's cached geometry.
        // It lives here because an event can only be raised from its declaring type, and the public event belongs on this public type rather than the internal cache.
        internal static void RaiseGeometryChanged(Sprite sprite) => physicsGeometryChanged?.Invoke(sprite);

        // Drop every subscriber before code unloads; a stale delegate would otherwise reference a dead domain.
        [OnCodeUnloading]
        private static void OnCodeUnloading() => physicsGeometryChanged = null;
    }
}
