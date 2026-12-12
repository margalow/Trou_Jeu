using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Shared output path for the geometry-producing areas: turn decomposed polygon / chain-segment geometry into shapes on a body.
    /// The back half (the polygon and segment emit methods) transforms, compacts, then batch-creates each piece.
    /// Compaction drops degenerate pieces, the bulk-geometry skip-invalid contract.
    /// The contour area and the composer-driven areas all funnel through this back half.
    /// The front half (the compose method) runs a built composer and passes its output to the back half.
    /// Only the composer-driven areas use that front half.
    /// </summary>
    /// <remarks>
    /// See <see cref="EmitPolygons"/>, <see cref="EmitSegments"/>, <see cref="Compose"/>, and <see cref="PhysicsComposer"/>.
    /// </remarks>
    internal static class PhysicsComposerOutput
    {
        // Run a built composer (layers already added) and emit its composite as shapes on the body.
        // The relative transform from composer-local space to the body frame is supplied pre-split into a vertexScale and a scale-free postTransform.
        // The scale travels as vertexScale, applied when compositing so small-distance geometry is not rejected (the composer's own recommendation).
        // The residual rotation and translation travel as postTransform, applied to the output.
        // Splitting it this way is the caller's job because the clean 2D scale comes from the pose decomposition, not from re-decomposing a matrix here.
        // Returns the composer's rejectedGeometryCount from this composite build (a build-time stat surfaced under Info).
        internal static int Compose(PhysicsComposer composer, PhysicsAreaComposite.CompositeSettings settings, in PhysicsAreaShapeContext context, Vector2 vertexScale, Matrix4x4 postTransform)
        {
            settings.Apply(composer);

            switch (settings.output)
            {
                case PhysicsAreaComposite.CompositeSettings.OutputType.Polygons:
                {
                    var polygons = composer.CreatePolygonGeometry(vertexScale);
                    if (polygons.IsCreated)
                    {
                        // The composer output carries no radius, so radius scaling does not apply.
                        EmitPolygons(polygons, context, postTransform, scaleRadius: false);
                        polygons.Dispose();
                    }

                    break;
                }

                case PhysicsAreaComposite.CompositeSettings.OutputType.Segments:
                {
                    var chains = composer.CreateChainGeometry(out var vertices, vertexScale);
                    if (chains.IsCreated)
                    {
                        EmitChains(chains, context, postTransform);
                        chains.Dispose();
                    }

                    // The shared vertices buffer is owned by the caller of CreateChainGeometry and must be disposed even when no chains came back.
                    if (vertices.IsCreated)
                        vertices.Dispose();

                    break;
                }
            }

            return composer.rejectedGeometryCount;
        }

        // Transform the polygon batch into body space, compact to the valid pieces, then batch-create.
        // The skip-invalid contract replaces any degenerate piece with a zero-vertex polygon.
        // CreateShapeBatch asserts on < 3 vertices, so compaction must run before the create.
        internal static void EmitPolygons(NativeArray<PolygonGeometry> polygons, in PhysicsAreaShapeContext context, Matrix4x4 relative, bool scaleRadius)
        {
            PolygonGeometry.Transform(polygons.AsSpan(), relative, scaleRadius);

            var valid = 0;
            for (var i = 0; i < polygons.Length; i++)
            {
                if (polygons[i].isValid)
                    polygons[valid++] = polygons[i];
            }

            if (valid == 0)
                return;

            var created = context.CreateShapeBatch(polygons.AsReadOnlySpan().Slice(0, valid));
            if (created.IsCreated)
                created.Dispose();
        }

        // Mirror of EmitPolygons for the chain-segment output (no scaleRadius; segments carry no radius).
        internal static void EmitSegments(NativeArray<ChainSegmentGeometry> segments, in PhysicsAreaShapeContext context, Matrix4x4 relative)
        {
            ChainSegmentGeometry.Transform(segments.AsSpan(), relative);

            var valid = 0;
            for (var i = 0; i < segments.Length; i++)
            {
                if (segments[i].isValid)
                    segments[valid++] = segments[i];
            }

            if (valid == 0)
                return;

            var created = context.CreateShapeBatch(segments.AsReadOnlySpan().Slice(0, valid));
            if (created.IsCreated)
                created.Dispose();
        }

        // Convert the composer's chain output into chain-segment geometry, then emit it through the standalone EmitSegments path.
        // The composer produces ChainGeometry (a whole chain over a shared vertex buffer), but the area owns standalone PhysicsShapes that it destroys per-shape;
        // a PhysicsChain's segments cannot be destroyed individually, so each chain is expanded to ChainSegmentGeometry and batch-created as standalone segments instead.
        // Each chain loops (the composer outline is closed); the vertices are already vertexScale-scaled, so the segments are built at identity and EmitSegments applies the rotation/translation.
        // The composer guarantees every chain it returns is valid (or returns none), so there is no pre-check here: we build the segments and keep whatever was created.
        internal static void EmitChains(NativeArray<ChainGeometry> chains, in PhysicsAreaShapeContext context, Matrix4x4 relative)
        {
            using var accumulated = new NativeList<ChainSegmentGeometry>(Allocator.Temp);
            for (var i = 0; i < chains.Length; i++)
            {
                var segments = ChainSegmentGeometry.CreateSegments(chains[i].vertices, PhysicsTransform.identity, isLoop: true);
                if (!segments.IsCreated)
                    continue;

                accumulated.AddRange(segments);
                segments.Dispose();
            }

            if (accumulated.IsEmpty)
                return;

            using var segmentArray = accumulated.ToArray(Allocator.Temp);
            EmitSegments(segmentArray, context, relative);
        }
    }
}
