using System.Collections.Generic;

using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Proxy lifecycle: build, reconcile, sync, and tear down the hidden preview bodies and shapes that back the handles.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        // The area components don't observe the world transform plane, so switching it in edit mode leaves the live shapes built against the old plane.
        // The handles are rebuilt from the live plane each frame and diverge from the drawn shapes.
        // This is most visible on the outline, whose many shapes are baked into body-local space at build time.
        // Detect the change off the first valid target's world and rebuild the targets so the displayed shapes track the handles.
        private void RebuildTargetsIfPlaneChanged()
        {
            foreach (var obj in targets)
            {
                if (obj is not PhysicsArea area || !area.isActiveAndEnabled || area.resolvedPose == null)
                    continue;

                var body = area.resolvedPose.body;
                if (!body.isValid)
                    continue;

                var world = body.world;
                var plane = world.transformPlane;
                var custom = world.transformPlaneCustom;

                if (!m_HasPlaneSnapshot)
                {
                    m_LastPlane = plane;
                    m_LastPlaneCustom = custom;
                    m_HasPlaneSnapshot = true;
                    return;
                }

                if (plane == m_LastPlane && custom.toCustom == m_LastPlaneCustom.toCustom)
                    return;

                m_LastPlane = plane;
                m_LastPlaneCustom = custom;

                // Re-resolve the live shapes against the new plane.
                // Drop the proxies so the next ReconcileProxies rebuilds them on the synced plane (their shapes were built against the old one).
                RebuildLiveGeometry();
                DestroyProxies();
                return;
            }
        }

        // Re-resolve every selected area's live geometry against the current world transform plane.
        // The areas don't observe the plane, so a switch leaves their live shapes built against the old one.
        // ApplyGeometry rebuilds them from the current plane.
        // Called on tool entry and on a live plane change.
        private void RebuildLiveGeometry()
        {
            foreach (var obj in targets)
                if (obj is PhysicsArea area && area && area.isActiveAndEnabled)
                    area.ApplyGeometry();
        }

        // The world this selection's proxies belong to, resolved from the first area that can name one: its owning composite's body, its pose's live body, or its Composite-Mode pose's resolved world.
        // A selection spanning several worlds never enters the tool, so the first hit speaks for the whole selection.
        private bool TryResolveContextWorld(out PhysicsWorld world)
        {
            foreach (var obj in targets)
            {
                if (obj is not PhysicsArea area || !area || !area.isActiveAndEnabled || area.resolvedPose == null)
                    continue;

                if (TryGetOwningCompositeRelative(area, out _, out var compositeBody))
                {
                    world = compositeBody.world;
                    return true;
                }

                if (area.resolvedPose.body.isValid)
                {
                    world = area.resolvedPose.body.world;
                    return true;
                }

                if (area.resolvedPose.compositeMode && area.resolvedPose.resolvedWorld.isValid)
                {
                    world = area.resolvedPose.resolvedWorld;
                    return true;
                }
            }

            world = default;
            return false;
        }

        // Match the proxy set to the current selection: drop entries whose area left the selection or went invalid.
        // Create a proxy for any newly-selected area.
        // Areas sharing a body share one reference-counted proxy body.
        // Runs each frame, so selection changes while the tool is active are handled without re-entry.
        private void ReconcileProxies()
        {
            // Claim the proxy world for this selection's world before anything else, evicting a stale holder: another world's preview, or this tool's own proxies when the source world itself was destroyed and recreated (an undo can do that).
            // The active tool always wins the context; force never touches proxies already in the same world, so this is a no-op every frame the context is settled.
            // Claiming before the teardown pass matters: an eviction kills outstanding proxy bodies, and the pass below then sweeps their entries up rather than having validated them moments earlier.
            if (TryResolveContextWorld(out var contextWorld))
                PhysicsProxyWorld.SyncWorld(contextWorld, force: true);

            // Drop proxies for areas no longer selected, now invalid, evicted from the proxy world, or whose source body was swapped out from under them.
            for (var i = m_Proxies.Count - 1; i >= 0; i--)
            {
                var entry = m_Proxies[i];
                if (entry.area && entry.area.isActiveAndEnabled && IsSelected(entry.area) && ProxyBodyCurrent(entry, entry.area))
                    continue;

                TearDownProxy(entry);
                if (entry.area)
                {
                    InvalidateWorkingCaches(entry.area);
                    UnsubscribeAreaShapeEvents(entry.area);
                }
                m_Proxies.RemoveAt(i);
            }

            // Create proxies for newly-selected areas: a pooled proxy for one with a valid body.
            // A Composite-Mode pose's area has no body to key a pooled proxy on, so it gets a loose proxy placed at the pose's own Transform.
            foreach (var obj in targets)
            {
                if (obj is not PhysicsArea area || !area || !area.isActiveAndEnabled || area.resolvedPose == null || HasProxy(area))
                    continue;

                PhysicsBody sourceBody;
                PhysicsBody proxyBody;
                var isLoose = false;
                var isCompositeDriven = false;

                // An area contributing to a composite: mirror it onto a proxy of the OWNING COMPOSITE's body, built with the full composite chain, so the editable preview sits on the composited output the user sees, not the area's own frame.
                if (TryGetOwningCompositeRelative(area, out var compositeRelative, out var compositeBody))
                {
                    proxyBody = PhysicsProxyWorld.AcquireProxyBody(compositeBody);
                    sourceBody = compositeBody;
                    isCompositeDriven = true;
                }
                else if (area.resolvedPose.body.isValid)
                {
                    sourceBody = area.resolvedPose.body;
                    proxyBody = PhysicsProxyWorld.AcquireProxyBody(sourceBody);
                }
                else if (area.resolvedPose.compositeMode && area.resolvedPose.resolvedWorld.isValid)
                {
                    sourceBody = default;
                    var world = area.resolvedPose.resolvedWorld;
                    proxyBody = PhysicsProxyWorld.SyncWorld(world) ? PhysicsProxyWorld.CreateLooseProxyBody(ResolvePosePosition(area.resolvedPose, world), ResolvePoseRotation(area.resolvedPose, world), area.resolvedPose.transform) : default;
                    isLoose = true;
                }
                else
                {
                    continue;
                }

                // A refused claim means another world's proxies occupy the proxy world; this area draws nothing until it frees up.
                if (!proxyBody.isValid)
                    continue;

                var shapes = new NativeList<PhysicsShape>(Allocator.Persistent);
                if (isCompositeDriven)
                    area.BuildProxyShapes(proxyBody, shapes, compositeRelative);
                else
                    area.BuildProxyShapes(proxyBody, shapes);

                // A layered area also carries hidden per-layer pick shapes: the cursor query hits them to select layers, and a selected composite layer's set doubles as its editing preview.
                // That preview is what makes a subtractive (NOT) layer editable at all: the merged output shows only the hole it leaves.
                // A non-layered editable area carries them too, as one always-selected layer, so it hover-highlights and drags through the same path.
                var pickShapes = default(NativeList<PhysicsShape>);
                List<int> selectedLayers = null;
                Dictionary<int, (Vector2 min, Vector2 max)> contourBounds = null;
                if (IsLayeredArea(area) || area.supportsGeometryEditing)
                {
                    pickShapes = new NativeList<PhysicsShape>(Allocator.Persistent);
                    if (area is PhysicsAreaContour)
                        contourBounds = new Dictionary<int, (Vector2 min, Vector2 max)>();
                    BuildPickShapes(area, proxyBody, pickShapes, contourBounds);

                    // Entering the tool edits what the inspector already had open (see SeedSelectionFromOpenCards for the never-visited and single-layer rules).
                    selectedLayers = new List<int>();
                    SeedSelectionFromOpenCards(area, selectedLayers);
                }

                // An area with windowed vertex handles also carries hidden per-vertex and per-edge query shapes (see the QueryProxies partial).
                var vertexShapes = default(NativeList<PhysicsShape>);
                var edgeShapes = default(NativeList<PhysicsShape>);
                if (area is PhysicsAreaContour or PhysicsAreaPath or PhysicsAreaComposite)
                {
                    vertexShapes = new NativeList<PhysicsShape>(Allocator.Persistent);
                    BuildVertexShapes(area, proxyBody, vertexShapes);

                    edgeShapes = new NativeList<PhysicsShape>(Allocator.Persistent);
                    BuildEdgeShapes(area, proxyBody, edgeShapes);
                }

                // A rounded polygon's drawn surface floats off the authored vertices, so its sharp edges are drawn too (see BuildOutlineShapes).
                // The primitive area can hold polygon geometry too, and a composite layer can be a rounded polygon as well; the build itself skips every non-polygon and zero-radius shape.
                var outlineShapes = default(NativeList<PhysicsShape>);
                if (area is PhysicsAreaPolygon or PhysicsAreaPrimitive or PhysicsAreaComposite)
                    outlineShapes = new NativeList<PhysicsShape>(Allocator.Persistent);

                var entry = new ProxyEntry
                {
                    area = area,
                    sourceBody = sourceBody,
                    proxyBody = proxyBody,
                    isLoose = isLoose,
                    isCompositeDriven = isCompositeDriven,
                    shapes = shapes,
                    pickShapes = pickShapes,
                    vertexShapes = vertexShapes,
                    edgeShapes = edgeShapes,
                    outlineShapes = outlineShapes,
                    selectedLayers = selectedLayers,
                    geometryAsset = area.geometryAssetBase,
                    contourBounds = contourBounds
                };

                // The idle color is resolved from the entry, so it is applied once the entry exists rather than as each shape list is built.
                // The pick shapes get their base state (selected layers drawn) here too, so a fresh entry never waits a paint to show its selection.
                var newIdleColor = ResolveIdleColor(entry);
                SetProxyColor(shapes, newIdleColor);
                ApplyPickShapeBaseState(entry, newIdleColor);
                BuildOutlineShapes(entry);

                m_Proxies.Add(entry);
                MarkProxyColorsStale();

                // The area's live shapes can rebuild without this tool's involvement (a composite recomposes when a watched area changes); the proxy mirror re-mirrors on that signal.
                SubscribeAreaShapeEvents(area);
            }
        }

        // Subscribe one proxied area's shape events, so a live rebuild outside this tool queues its proxy for a re-mirror.
        // Both events are needed: a recompose raises created, and a rebuild whose new output is empty raises only destroyed.
        private void SubscribeAreaShapeEvents(PhysicsArea area)
        {
            m_OnAreaShapesChangedHandler ??= OnAreaShapesChanged;

            area.ShapeCreated += m_OnAreaShapesChangedHandler;
            area.ShapeDestroyed += m_OnAreaShapesChangedHandler;
        }

        private void UnsubscribeAreaShapeEvents(PhysicsArea area)
        {
            if (m_OnAreaShapesChangedHandler == null)
                return;

            area.ShapeCreated -= m_OnAreaShapesChangedHandler;
            area.ShapeDestroyed -= m_OnAreaShapesChangedHandler;
        }

        // A proxied area's live shapes rebuilt; queue its proxy for a re-mirror on the next OnToolGUI.
        // Never rebuilt here: the event can fire mid-commit or mid-simulation, when the proxy world must not be touched.
        private void OnAreaShapesChanged(PhysicsArea area)
        {
            if (m_PendingProxyRebuilds.Contains(area))
                return;

            m_PendingProxyRebuilds.Add(area);
            SceneView.RepaintAll();
        }

        // Map a pose's Transform into the 2D position/rotation the given world's plane uses, the same mapping PhysicsPose seeds a body from.
        // Used only for a Composite-Mode pose's loose proxy, which has no live body pose to read instead.
        internal static Vector2 ResolvePosePosition(PhysicsPose pose, PhysicsWorld world) =>
            PhysicsMath.ToPosition2D(pose.transform.position, world.transformPlane, world.transformPlaneCustom);

        internal static PhysicsRotate ResolvePoseRotation(PhysicsPose pose, PhysicsWorld world) =>
            PhysicsRotate.FromRadians(PhysicsMath.ToRotation2D(pose.transform.rotation, world.transformPlane, world.transformPlaneCustom));

        // Keep each proxy body on its source body's current pose so the tool-coloured proxy tracks live shapes when the object moves.
        // The proxy body is created at a fixed pose; shapes are in body-local space, so only the body pose needs updating.
        private void SyncProxyPoses()
        {
            foreach (var entry in m_Proxies)
            {
                if (!entry.proxyBody.isValid)
                    continue;

                if (!entry.isLoose)
                {
                    if (entry.sourceBody.isValid)
                        entry.proxyBody.transform = entry.sourceBody.transform;
                    continue;
                }

                // A loose proxy has no live body to copy; re-derive its pose from the resolved pose's Transform every frame instead.
                if (entry.area == null || entry.area.resolvedPose == null)
                    continue;

                var world = entry.area.resolvedPose.resolvedWorld;
                if (!world.isValid)
                    continue;

                entry.proxyBody.transform = new PhysicsTransform
                {
                    position = ResolvePosePosition(entry.area.resolvedPose, world),
                    rotation = ResolvePoseRotation(entry.area.resolvedPose, world)
                };
            }
        }

        private bool IsSelected(PhysicsArea area)
        {
            foreach (var obj in targets)
                if (ReferenceEquals(obj, area))
                    return true;
            return false;
        }

        private bool HasProxy(PhysicsArea area)
        {
            foreach (var entry in m_Proxies)
                if (entry.area == area)
                    return true;
            return false;
        }

        // Whether this entry's proxy is still built on the area's current source body.
        // A pooled (non-loose) proxy is keyed on a specific body; a body rebuild (recompile, re-resolve, object toggle) or a pose change replaces that body.
        // The cached handle then no longer matches, and SyncProxyPoses silently skips the stale entry, freezing the proxy where it was created.
        // Dropping it here lets the create pass rebuild it on the live body.
        // A loose proxy is correct only while the pose still has no body of its own (a Composite-Mode pose); it is dropped once the pose gains one.
        private static bool ProxyBodyCurrent(in ProxyEntry entry, PhysicsArea area)
        {
            // The proxy world can destroy proxies underneath the tool (a forced context eviction drops every outstanding proxy), so a dead proxy body always means rebuild, whatever the source looks like.
            if (!entry.proxyBody.isValid)
                return false;

            if (area.resolvedPose == null)
                return false;

            // A composite-driven proxy lives on its owning composite's body; it is current while the same composite still owns the area and that body is unchanged.
            if (entry.isCompositeDriven)
                return TryGetOwningCompositeRelative(area, out _, out var compositeBody) && entry.sourceBody == compositeBody;

            var body = area.resolvedPose.body;
            return entry.isLoose ? !body.isValid : entry.sourceBody == body;
        }

        // The pose-relative matrix that places a composite-owned area's geometry on the composited output, plus the owning composite's body.
        // Mirrors the runtime Pose-layer build in PhysicsAreaComposite.EmitCompound, so the proxy and handles sit on exactly what the composite produces.
        // The area's own compound transformation is NOT folded in here; the callers append it (BuildContext and the matrix BuildProxyShapes overload both do).
        // Returns false when the area is not owned by a composite, or the owner has no valid body or relative matrix.
        // Internal so the selection-driven preview (PhysicsComposedAreaPreview) places its shapes with the same chain, rather than duplicating it.
        internal static bool TryGetOwningCompositeRelative(PhysicsArea area, out Matrix4x4 relative, out PhysicsBody compositeBody)
        {
            relative = Matrix4x4.identity;
            compositeBody = default;

            var pose = area == null ? null : area.resolvedPose;
            if (pose == null || !pose.compositeMode)
                return false;

            if (!CompositePoseOwnership.TryFindOwner(pose, out var composite, out var layerIndex))
                return false;

            compositeBody = composite.resolvedPose != null ? composite.resolvedPose.body : default;
            if (!compositeBody.isValid || !composite.TryGetRelativeMatrix(out var compositeRelative))
                return false;

            var geo = composite.activeGeometry;
            if (geo == null || layerIndex < 0 || layerIndex >= geo.layerCount)
                return false;

            // The area's placement relative to its own pose (the same factor the runtime uses).
            if (!area.TryGetGeometryRelativeMatrix(out var areaToPose))
                return false;

            var layer = geo[layerIndex];

            var compositePlacement = composite.transformation.ComposeWith(compositeRelative);
            relative = compositePlacement
                * PhysicsAreaComposite.PlacementMatrix(compositePlacement, layer.transformation.transform)
                * layer.m_PoseOffset
                * areaToPose;

            return true;
        }

        // Rebuild one entry's proxy shapes with the relative transform matching its kind.
        // A composite-owned area uses the full composite chain, so the preview stays on the composited output; every other proxy uses the area's own resolved matrix.
        private void BuildEntryProxyShapes(in ProxyEntry entry)
        {
            if (entry.isCompositeDriven && TryGetOwningCompositeRelative(entry.area, out var relative, out _))
                entry.area.BuildProxyShapes(entry.proxyBody, entry.shapes, relative);
            else
                entry.area.BuildProxyShapes(entry.proxyBody, entry.shapes);
        }

        // A rounded polygon draws only its inflated surface, so the vertex handles appear to float inside it.
        // Draw the sharp authored edges as segment shapes in the world's line color, so the handles sit at the meeting points of visible edges.
        // The segments keep the default category, which the pick queries never address, so they draw but are never pickable.
        // Every qualifying polygon's sharp edges are collected into one span first, so the whole outline is one batched create instead of one native call per edge.
        private static void BuildOutlineShapes(in ProxyEntry entry)
        {
            if (!entry.outlineShapes.IsCreated)
                return;

            DestroyProxyShapes(entry.outlineShapes);

            var definition = PhysicsArea.PrepareEditWorldDefinition(entry.area.activeDefinition);

            // Editor tooling may allocate, so the transient buffer is fine; its final length is whatever qualifies, unknown until the scan below completes.
            using var segments = new NativeList<SegmentGeometry>(Allocator.Temp);

            if (entry.area is PhysicsAreaComposite composite)
                CollectSelectedLayerOutlineSegments(composite, entry.selectedLayers, segments);
            else
                CollectProxyOutlineSegments(entry.shapes, segments);

            if (segments.Length == 0)
                return;

            var created = entry.proxyBody.CreateShapeBatch(segments.AsArray().AsReadOnlySpan(), definition);
            if (created.IsCreated)
            {
                using (created)
                    entry.outlineShapes.AddRange(created);
            }

            SetProxyColor(entry.outlineShapes, ResolveLineColor(entry));
        }

        // The sharp edges of every rounded polygon among an area's own mirrored proxy shapes.
        private static void CollectProxyOutlineSegments(NativeList<PhysicsShape> shapes, NativeList<SegmentGeometry> segments)
        {
            for (var i = 0; i < shapes.Length; i++)
            {
                var shape = shapes[i];
                if (!shape.isValid || shape.shapeType != PhysicsShape.ShapeType.Polygon)
                    continue;

                var polygonGeometry = shape.polygonGeometry;
                if (polygonGeometry.radius > 0f)
                    AppendPolygonEdges(polygonGeometry, segments);
            }
        }

        // The sharp edges of a composite's SELECTED rounded polygon layers, each placed with the same chain its handles use (layer scale, layer transform, composite placement).
        // A composite's own composed output cannot serve here: composing boolean-merges overlapping layers into polygons that carry no per-layer identity,
        // and an unselected layer must not show an outline, matching the handles only running for selected layers.
        private static void CollectSelectedLayerOutlineSegments(PhysicsAreaComposite physicsAreaComposite, List<int> selectedLayers, NativeList<SegmentGeometry> segments)
        {
            var geometry = physicsAreaComposite.activeGeometry;
            if (geometry == null || selectedLayers == null || !physicsAreaComposite.TryGetRelativeMatrix(out var compositeRelative))
                return;

            compositeRelative = physicsAreaComposite.transformation.ComposeWith(compositeRelative);

            foreach (var index in selectedLayers)
            {
                if (index < 0 || index >= geometry.layerCount)
                    continue;

                var layer = geometry[index];
                if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose || !layer.enabled || layer.scale <= 0f)
                    continue;

                var proxy = ResolveLayerGeometry(layer);
                if (proxy.shapeType != PhysicsShape.ShapeType.Polygon)
                    continue;

                var scaled = proxy.polygonGeometry.Transform(Matrix4x4.Scale(new Vector3(layer.scale, layer.scale, 1f)), layer.scaleRadius);
                if (!scaled.isValid || scaled.radius <= 0f)
                    continue;

                var placed = PlaceLayerGeometry(scaled, layer, compositeRelative);
                if (placed.isValid)
                    AppendPolygonEdges(placed, segments);
            }
        }

        // Place a composite layer's scaled geometry into body-local space with the same placement the runtime build uses (see CompositeLayer.AddToComposer).
        // A placement turned under a non-uniform or mirrored composite scale is applied as a matrix that turns after that scale; any other is applied as the rigid placement, as before.
        private static CircleGeometry PlaceLayerGeometry(CircleGeometry scaled, PhysicsAreaComposite.CompositeLayer layer, Matrix4x4 compositeRelative)
        {
            var rigid = layer.transformation.transform;
            var placed = PhysicsCompoundTransform.TryGetPlacementAfterScale(compositeRelative, rigid, out var placement) ? scaled.Transform(placement, scaleRadius: false) : scaled.Transform(rigid);
            return placed.isValid ? placed.Transform(compositeRelative, scaleRadius: true) : placed;
        }

        private static CapsuleGeometry PlaceLayerGeometry(CapsuleGeometry scaled, PhysicsAreaComposite.CompositeLayer layer, Matrix4x4 compositeRelative)
        {
            var rigid = layer.transformation.transform;
            var placed = PhysicsCompoundTransform.TryGetPlacementAfterScale(compositeRelative, rigid, out var placement) ? scaled.Transform(placement, scaleRadius: false) : scaled.Transform(rigid);
            return placed.isValid ? placed.Transform(compositeRelative, scaleRadius: true) : placed;
        }

        private static PolygonGeometry PlaceLayerGeometry(PolygonGeometry scaled, PhysicsAreaComposite.CompositeLayer layer, Matrix4x4 compositeRelative)
        {
            var rigid = layer.transformation.transform;
            var placed = PhysicsCompoundTransform.TryGetPlacementAfterScale(compositeRelative, rigid, out var placement) ? scaled.Transform(placement, scaleRadius: false) : scaled.Transform(rigid);
            return placed.isValid ? placed.Transform(compositeRelative, scaleRadius: true) : placed;
        }

        // One segment per authored edge of one polygon, including the closing edge.
        private static void AppendPolygonEdges(in PolygonGeometry polygonGeometry, NativeList<SegmentGeometry> segments)
        {
            var vertexSpan = polygonGeometry.AsReadOnlySpan();

            for (var v = 0; v < vertexSpan.Length; v++)
            {
                var next = (v + 1) % vertexSpan.Length;
                segments.Add(SegmentGeometry.Create(vertexSpan[v], vertexSpan[next]));
            }
        }

        // The line color of the world the area's live shapes draw in, the same color that world's joints and other line drawing use.
        private static Color ResolveLineColor(in ProxyEntry entry)
        {
            var pose = entry.area != null ? entry.area.resolvedPose : null;
            var world = entry.sourceBody.isValid ? entry.sourceBody.world : pose != null ? pose.resolvedWorld : default;

            return world.isValid ? PhysicsProxyWorld.ResolveDrawColors(world).jointLine : Color.white;
        }

        // The first proxy shape for an area, used to drive handles when the area has no live shape of its own (an area contributing to a composite).
        // The proxy is built from the authored geometry via the same GenerateShapes path, so it stands in for the missing live shape exactly.
        private bool TryGetProxyShape(PhysicsArea area, out PhysicsShape shape, out PhysicsBody body)
        {
            foreach (var entry in m_Proxies)
            {
                if (entry.area != area)
                    continue;

                if (entry.shapes.IsCreated && entry.shapes.Length > 0)
                {
                    shape = entry.shapes[0];
                    body = entry.proxyBody;
                    return shape.isValid;
                }

                break;
            }

            shape = default;
            body = default;
            return false;
        }

        // Rebuild one area's proxy shapes from its current geometry (destroy the old, build and recolour the new).
        // Called after a geometry edit commits so the tool-coloured proxy tracks the edit.
        private void RebuildProxy(PhysicsArea area)
        {
            // The cached working copies were built from the pre-edit geometry.
            InvalidateWorkingCaches(area);

            // A tool commit rebuilds the live shapes, whose events queue the area here; this rebuild consumes that signal, so the queue's later re-mirror of identical geometry is dropped.
            m_PendingProxyRebuilds.Remove(area);

            foreach (var entry in m_Proxies)
            {
                if (entry.area != area)
                    continue;

                DestroyProxyShapes(entry.shapes);
                BuildEntryProxyShapes(entry);

                SetProxyColor(entry.shapes, ResolveIdleColor(entry));

                // The geometry just changed under an edit, so the per-layer pick shapes are rebuilt from it and the selection re-checked against the new layer list.
                if (entry.pickShapes.IsCreated)
                {
                    BuildPickShapes(entry.area, entry.proxyBody, entry.pickShapes, entry.contourBounds);
                    EnsureSelectionValid(entry);

                    // The rebuilt shapes must land already in their drawn state.
                    // Deferring that to the next paint's stale-state pass leaves them hidden for a frame, which flickers on every drag-frame rebuild.
                    ApplyPickShapeBaseState(entry, ResolveIdleColor(entry));
                }

                if (entry.vertexShapes.IsCreated)
                    BuildVertexShapes(entry.area, entry.proxyBody, entry.vertexShapes);

                if (entry.edgeShapes.IsCreated)
                    BuildEdgeShapes(entry.area, entry.proxyBody, entry.edgeShapes);

                BuildOutlineShapes(entry);

                ReapplyHover(area);

                // The rebuild still changed this entry outside the hover state machine, so the next paint rewrites every proxy color from the settled hover answer.
                MarkProxyColorsStale();
                return;
            }
        }

        // Relight one area's freshly rebuilt shapes with the hover that is currently lit, so a rebuild never leaves them idle.
        // A paint draws the colors the previous pass left, and a drag rebuilds on every move (the tool's own commits also trigger RebuildAllProxies), so shapes rebuilt idle would show idle for as long as the drag keeps moving.
        private void ReapplyHover(PhysicsArea area)
        {
            if (m_AppliedHoverArea == area)
                SetAreaHoverColor(area);

            foreach (var (hoverArea, layerIndex) in m_AppliedHoverLayers)
            {
                if (hoverArea == area)
                    SetLayerHoverColor(area, layerIndex);
            }
        }

        // Rebuild every proxy's shapes from its area's current geometry.
        // The next OnToolGUI calls this when an undo/redo is pending, since that path restores the geometry without going through RebuildProxy.
        private void RebuildAllProxies()
        {
            // Anything could have changed under the tool (an undo, an external edit), so no cached working copy survives.
            ClearWorkingCaches();

            for (var i = 0; i < m_Proxies.Count; i++)
            {
                var entry = m_Proxies[i];
                if (!entry.area)
                    continue;

                DestroyProxyShapes(entry.shapes);
                BuildEntryProxyShapes(entry);

                SetProxyColor(entry.shapes, ResolveIdleColor(entry));

                // An undo can restore a different layer list, so rebuild the pick shapes and re-check the selection against it.
                if (entry.pickShapes.IsCreated)
                {
                    BuildPickShapes(entry.area, entry.proxyBody, entry.pickShapes, entry.contourBounds);
                    EnsureSelectionValid(entry);

                    // The rebuilt shapes must land already in their drawn state.
                    // Deferring that to the next paint's stale-state pass leaves them hidden for a frame, which flickers on every drag-frame rebuild.
                    ApplyPickShapeBaseState(entry, ResolveIdleColor(entry));
                }

                if (entry.vertexShapes.IsCreated)
                    BuildVertexShapes(entry.area, entry.proxyBody, entry.vertexShapes);

                if (entry.edgeShapes.IsCreated)
                    BuildEdgeShapes(entry.area, entry.proxyBody, entry.edgeShapes);

                BuildOutlineShapes(entry);
                ReapplyHover(entry.area);

                // An undo can restore a different geometry source; resync the cache so RebuildStaleProxies does not rebuild again next frame.
                entry.geometryAsset = entry.area.geometryAssetBase;
                m_Proxies[i] = entry;
            }

            // The rebuilds reset every entry to idle outside the hover state machine; reapply the highlight on the next paint.
            MarkProxyColorsStale();
        }

        // Rebuild any proxy whose geometry source changed via the inspector (a different asset, or asset <-> local).
        // Such a swap updates the live shapes through OnValidate -> ApplyGeometry but never calls RebuildProxy.
        // Without this the tool-colored proxy would keep the old shapes.
        // Detected by the assigned asset reference, the same per-frame reconciliation the tool already does for pose and color.
        private void RebuildStaleProxies()
        {
            for (var i = 0; i < m_Proxies.Count; i++)
            {
                var entry = m_Proxies[i];
                if (!entry.area)
                    continue;

                var asset = entry.area.geometryAssetBase;
                if (ReferenceEquals(asset, entry.geometryAsset))
                    continue;

                // The cached working copies were built from the previous geometry source.
                InvalidateWorkingCaches(entry.area);

                DestroyProxyShapes(entry.shapes);
                BuildEntryProxyShapes(entry);

                SetProxyColor(entry.shapes, ResolveIdleColor(entry));

                // The swapped source can carry a different layer list, so rebuild the pick shapes and re-check the selection against it.
                if (entry.pickShapes.IsCreated)
                {
                    BuildPickShapes(entry.area, entry.proxyBody, entry.pickShapes, entry.contourBounds);
                    EnsureSelectionValid(entry);

                    // The rebuilt shapes must land already in their drawn state.
                    // Deferring that to the next paint's stale-state pass leaves them hidden for a frame, which flickers on every drag-frame rebuild.
                    ApplyPickShapeBaseState(entry, ResolveIdleColor(entry));
                }

                if (entry.vertexShapes.IsCreated)
                    BuildVertexShapes(entry.area, entry.proxyBody, entry.vertexShapes);

                if (entry.edgeShapes.IsCreated)
                    BuildEdgeShapes(entry.area, entry.proxyBody, entry.edgeShapes);

                BuildOutlineShapes(entry);

                entry.geometryAsset = asset;
                m_Proxies[i] = entry;

                // The rebuild reset this entry to idle outside the hover state machine; reapply the highlight on the next paint.
                MarkProxyColorsStale();
            }
        }

        // Undo/redo restores the edited geometry but does not call RebuildProxy (only an explicit edit does).
        // Without this the tool-coloured proxies would stay on the pre-undo shapes even though the live shapes were rebuilt by PhysicsUndoRebuild.
        // Defer to the next OnToolGUI so proxy membership is reconciled first.
        private void OnUndoRedoPerformed()
        {
            ReseedMovedPoses();

            m_RebuildProxiesPending = true;

            SceneView.RepaintAll();
        }

        // An external geometry edit (a winding flip, an inspector vertex edit, or a shared asset edit) updates live shapes.
        // Updates arrive via OnValidate or the asset Changed event.
        // It does not call RebuildProxy and is neither an undo nor an asset-reference swap.
        // Without this the tool-coloured proxies would keep the pre-edit shapes.
        // Reacts to Unity's editor change stream (event-driven, not polling) and defers to the next OnToolGUI so proxy membership is reconciled first.
        // The pending flag coalesces a burst.
        // Deliberately broad: the tool's own commits also publish changes, but RebuildAllProxies is idempotent and runs at most once per frame.
        private void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            for (var i = 0; i < stream.length; i++)
            {
                var kind = stream.GetEventType(i);
                if (kind is ObjectChangeKind.ChangeGameObjectOrComponentProperties or ObjectChangeKind.ChangeAssetObjectProperties)
                {
                    m_RebuildProxiesPending = true;
                    SceneView.RepaintAll();
                    return;
                }
            }
        }

        // Tear down every proxy and release its body.
        // Called on deactivate and on entering play.
        private void DestroyProxies()
        {
            foreach (var entry in m_Proxies)
            {
                TearDownProxy(entry);
                if (entry.area)
                    UnsubscribeAreaShapeEvents(entry.area);
            }
            m_Proxies.Clear();
            m_PendingProxyRebuilds.Clear();

            ClearWorkingCaches();
        }

        private static void TearDownProxy(in ProxyEntry entry)
        {
            DestroyProxyShapes(entry.shapes);
            if (entry.shapes.IsCreated)
                entry.shapes.Dispose();

            DestroyProxyShapes(entry.pickShapes);
            if (entry.pickShapes.IsCreated)
                entry.pickShapes.Dispose();

            DestroyProxyShapes(entry.vertexShapes);
            if (entry.vertexShapes.IsCreated)
                entry.vertexShapes.Dispose();

            DestroyProxyShapes(entry.edgeShapes);
            if (entry.edgeShapes.IsCreated)
                entry.edgeShapes.Dispose();

            DestroyProxyShapes(entry.outlineShapes);
            if (entry.outlineShapes.IsCreated)
                entry.outlineShapes.Dispose();

            // A loose proxy is destroyed directly; a pooled proxy is released and destroyed once nothing else references it.
            if (entry.isLoose)
                PhysicsProxyWorld.DestroyLooseProxyBody(entry.proxyBody);
            else
                PhysicsProxyWorld.ReleaseProxyBody(entry.sourceBody);
        }

        // One batched destroy covers the whole list; the batch skips invalid entries itself.
        internal static void DestroyProxyShapes(NativeList<PhysicsShape> shapes)
        {
            if (!shapes.IsCreated || shapes.Length == 0)
                return;

            PhysicsShape.DestroyBatch(shapes.AsReadOnlySpan(), updateBodyMass: false);
            shapes.Clear();
        }

        // Reset every proxy to its base state: the mirrored shapes at their own idle color, and the pick shapes showing only the selected layers.
        private void SetAllProxyIdleColor()
        {
            foreach (var entry in m_Proxies)
            {
                var idleColor = ResolveIdleColor(entry);
                SetProxyColor(entry.shapes, idleColor);
                ApplyPickShapeBaseState(entry, idleColor);
            }
        }

        // The pick shapes' resting state: every pickable layer draws dimmed so it can be found (a subtractive layer in particular leaves no other trace), and a selected layer draws at its normal color.
        private void ApplyPickShapeBaseState(in ProxyEntry entry, Color idleColor)
        {
            if (!entry.pickShapes.IsCreated)
                return;

            // A non-layered area's pick shapes are all pick-only (see BuildWholeAreaPickShapes) and never drawn, so there is no base state to write.
            if (!IsLayeredArea(entry.area))
                return;

            var dimmed = DimColor(idleColor, dimmingStrength);

            for (var i = 0; i < entry.pickShapes.Length; i++)
            {
                var shape = entry.pickShapes[i];
                if (!shape.isValid)
                    continue;

                var userData = shape.ownerUserData;

                // A pick-only shape (a contour interior fill) is queryable but never drawn: its contour may be forming a hole.
                if (userData.boolValue)
                    continue;

                var selected = entry.selectedLayers != null && entry.selectedLayers.Contains(userData.intValue);
                shape.worldDrawing = true;
                shape.drawTarget = PhysicsWorld.DrawTarget.SceneView;
                shape.customColor = selected ? idleColor : dimmed;
            }
        }

        // Highlight one area's proxy shapes, because a handle of theirs is hovered.
        private void SetAreaHoverColor(PhysicsArea area)
        {
            foreach (var entry in m_Proxies)
                if (entry.area == area)
                    SetProxyColor(entry.shapes, HighlightColor(ResolveIdleColor(entry), highlightStrength));
        }

        // Mark one layer's pick shapes as the hover focus: highlighted from the resting color they draw in (dimmed when unselected, normal when selected), so zero highlight strength leaves them exactly as they rest.
        private void SetLayerHoverColor(PhysicsArea area, int layerIndex)
        {
            foreach (var entry in m_Proxies)
            {
                if (entry.area != area || !entry.pickShapes.IsCreated)
                    continue;

                var idleColor = ResolveIdleColor(entry);
                var selected = entry.selectedLayers != null && entry.selectedLayers.Contains(layerIndex);
                var hoverColor = HighlightColor(selected ? idleColor : DimColor(idleColor, dimmingStrength), highlightStrength);

                for (var i = 0; i < entry.pickShapes.Length; i++)
                {
                    var shape = entry.pickShapes[i];
                    if (!shape.isValid)
                        continue;

                    var userData = shape.ownerUserData;
                    if (userData.boolValue || userData.intValue != layerIndex)
                        continue;

                    shape.worldDrawing = true;
                    shape.drawTarget = PhysicsWorld.DrawTarget.SceneView;
                    shape.customColor = hoverColor;
                }

                return;
            }
        }

        // Record that a handle of this area is hovered on this pass; the highlight itself is applied once, at the end of the paint pass (see ApplyHoverHighlight).
        private void RequestAreaHover(PhysicsArea area) => m_FrameHoverArea = area;

        // The layer counterpart: records a layer whose pick shapes should highlight, either because its handles are hovered or because a click would select it.
        private void RequestLayerHover(PhysicsArea area, int layerIndex)
        {
            foreach (var (hoverArea, hoverLayer) in m_FrameHoverLayers)
                if (hoverArea == area && hoverLayer == layerIndex)
                    return;

            m_FrameHoverLayers.Add((area, layerIndex));
        }

        // Invalidate the applied hover state so the next paint rewrites every proxy color.
        // Called after anything that rewrote proxy colors outside ApplyHoverHighlight (a proxy rebuild) or changed what the colors resolve to (a live preferences edit, a selection change).
        // The stale flag alone forces the rewrite, so the applied hover record is kept: a rebuild between paints reads it to land its shapes already lit (see RebuildProxy).
        internal void MarkProxyColorsStale() => m_ProxyColorsStale = true;

        // Apply the hover state the handlers recorded this paint, writing colors only when it differs from what is already applied.
        // The proxy colors persist engine-side and the engine shows a change one paint late, so a per-paint reset-and-rewrite briefly holds the idle state.
        // A stray final paint (a tooltip, an inspector tick) can then display that transient idle while the handle still reads hovered.
        // Writing only on a state change means no transient state ever exists; the two-paint countdown then repaints until the engine's delayed display has caught up.
        private void ApplyHoverHighlight()
        {
            // A composite's outline follows its SELECTED layers, and a selection change reports through the stale flag (never through a hover diff), so this is where it rebuilds.
            if (m_ProxyColorsStale)
            {
                foreach (var entry in m_Proxies)
                {
                    if (entry.area is PhysicsAreaComposite)
                        BuildOutlineShapes(entry);
                }
            }

            if (m_ProxyColorsStale || m_FrameHoverArea != m_AppliedHoverArea || !LayerHoverEquals(m_FrameHoverLayers, m_AppliedHoverLayers))
            {
                SetAllProxyIdleColor();

                if (m_FrameHoverArea != null)
                    SetAreaHoverColor(m_FrameHoverArea);

                foreach (var (area, layerIndex) in m_FrameHoverLayers)
                    SetLayerHoverColor(area, layerIndex);

                m_AppliedHoverArea = m_FrameHoverArea;
                m_AppliedHoverLayers.Clear();
                m_AppliedHoverLayers.AddRange(m_FrameHoverLayers);
                m_ProxyColorsStale = false;
                m_HoverFlushTicks = 2;
            }

            if (m_HoverFlushTicks > 0)
            {
                m_HoverFlushTicks--;

                SceneView.RepaintAll();
            }
        }

        // Whether two recorded layer-hover lists carry the same layers in the same order.
        // Both are built by the same per-pass recording, so an order-sensitive compare never reports a false difference.
        private static bool LayerHoverEquals(List<(PhysicsArea area, int layerIndex)> a, List<(PhysicsArea area, int layerIndex)> b)
        {
            if (a.Count != b.Count)
                return false;

            for (var i = 0; i < a.Count; i++)
            {
                if (a[i].area != b[i].area || a[i].layerIndex != b[i].layerIndex)
                    return false;
            }

            return true;
        }

        // Rebuild one composite layer's shapes onto the proxy body, addressed by index.
        // Static and internal so the inspector-side hint (CompositeLayerHintPreview) can build the same open-layer preview when the tool is not active.
        // Uses no instance state: everything comes from the arguments and static helpers, so the hint and the tool share one build path.
        internal static void BuildCompositeLayerPreview(PhysicsAreaComposite composite, int layerIndex, PhysicsBody proxyBody, NativeList<PhysicsShape> shapes)
        {
            DestroyProxyShapes(shapes);

            var geometry = composite.activeGeometry;
            if (geometry == null || layerIndex < 0 || layerIndex >= geometry.layerCount)
                return;

            BuildCompositeLayerShapes(composite, geometry[layerIndex], proxyBody, shapes);
        }

        // Append one composite layer's shapes onto the proxy body, so the specific layer can be drawn (or pick-tested) alongside the merged output.
        // This is essential for a subtractive (NOT) layer, whose contribution is otherwise invisible: the merged output shows only the hole it leaves.
        // The geometry is placed with the SAME hops the handles use (the layer's own scale, then its transform, then the composite's relative matrix), so the shapes sit exactly under the handles.
        // Appends nothing for a Pose layer (edited through its referenced pose), a missing body (no finite relative transform), or a scale that collapses the geometry: the handles skip those too.
        // A caller building hidden pick shapes supplies its own prepared definition; the default builds drawable preview shapes.
        internal static void BuildCompositeLayerShapes(PhysicsAreaComposite composite, PhysicsAreaComposite.CompositeLayer layer, PhysicsBody proxyBody, NativeList<PhysicsShape> shapes, PhysicsShapeDefinition? definitionOverride = null)
        {
            if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose)
                return;

            if (!composite.TryGetRelativeMatrix(out var compositeRelative))
                return;

            // Fold in the composite's own compound transformation, matching HandleComposite and the live/proxy build.
            compositeRelative = composite.transformation.ComposeWith(compositeRelative);

            if (layer.scale <= 0f)
                return;

            var definition = definitionOverride ?? PhysicsArea.PrepareEditWorldDefinition(composite.activeDefinition);
            var scaleMatrix = Matrix4x4.Scale(new Vector3(layer.scale, layer.scale, 1f));

            var proxy = ResolveLayerGeometry(layer);
            switch (proxy.shapeType)
            {
                // Each of the three branches below checks after every transform, rather than only checking the final result:
                // a collapsed result is handed back as degenerate geometry, and passing that into the next transform is rejected outright.
                case PhysicsShape.ShapeType.Circle:
                {
                    var geometry = proxy.circleGeometry.Transform(scaleMatrix, layer.scaleRadius);
                    if (!geometry.isValid)
                        break;

                    geometry = PlaceLayerGeometry(geometry, layer, compositeRelative);
                    if (!geometry.isValid)
                        break;

                    shapes.Add(proxyBody.CreateShape(geometry, definition));
                    break;
                }

                case PhysicsShape.ShapeType.Capsule:
                {
                    var geometry = proxy.capsuleGeometry.Transform(scaleMatrix, layer.scaleRadius);
                    if (!geometry.isValid)
                        break;

                    geometry = PlaceLayerGeometry(geometry, layer, compositeRelative);
                    if (!geometry.isValid)
                        break;

                    shapes.Add(proxyBody.CreateShape(geometry, definition));
                    break;
                }

                case PhysicsShape.ShapeType.Polygon:
                {
                    var geometry = proxy.polygonGeometry.Transform(scaleMatrix, layer.scaleRadius);
                    if (!geometry.isValid)
                        break;

                    geometry = PlaceLayerGeometry(geometry, layer, compositeRelative);
                    if (!geometry.isValid)
                        break;

                    shapes.Add(proxyBody.CreateShape(geometry, definition));
                    break;
                }
            }
        }

        // The color a proxy's shapes draw in when nothing is hovering them, matching what the world renderer would have drawn for the real shapes.
        // The renderer's own order is followed (see PhysicsWorldDrawer2D::DrawQueryCallback): an authored custom color wins, then a trigger, then the body type.
        // The transient states the renderer also colors for (asleep, disabled, moving fast, speed capped) are deliberately skipped, so a shape keeps one steady color while it is being edited.
        // One color serves the whole area: its proxy shapes are all generated from a single resolved definition, so they share one surface material.
        // Internal and body-explicit so the inspector-side layer hint (CompositeLayerHintPreview) resolves the same color from its own proxy, rather than duplicating the order below.
        // Pass an invalid sourceBody for a Composite-Mode pose, which has none.
        internal static Color ResolveIdleColor(PhysicsArea area, PhysicsBody sourceBody)
        {
            var definition = area.activeDefinition;

            // An authored custom color is the user's explicit choice, so nothing below overrides it.
            // Clear means none was authored; the alpha is ignored either way.
            var customColor = (Color)definition.surfaceMaterial.customColor;
            if (customColor != Color.clear)
                return customColor;

            // Read the colors from the world the real shapes live in, so the proxy matches what that world would draw.
            // Without a source body the Composite-Mode pose supplies the world and the body type instead.
            var pose = area.resolvedPose;
            var hasSourceBody = sourceBody.isValid;
            if (!hasSourceBody && pose == null)
                return Color.clear;

            var world = hasSourceBody ? sourceBody.world : pose.resolvedWorld;
            if (!world.isValid)
                return Color.clear;

            var drawColors = PhysicsProxyWorld.ResolveDrawColors(world);
            if (definition.isTrigger)
                return drawColors.shapeTrigger;

            var bodyType = hasSourceBody ? sourceBody.type : pose.activeDefinition.type;
            return bodyType switch
            {
                PhysicsBody.BodyType.Static => drawColors.bodyStatic,
                PhysicsBody.BodyType.Kinematic => drawColors.bodyKinematic,
                _ => drawColors.bodyAwake
            };
        }

        private Color ResolveIdleColor(in ProxyEntry entry) => ResolveIdleColor(entry.area, entry.sourceBody);

        // Fade a color to mark a shape as present but not the focus, derived from the color it normally draws in.
        // The inverse companion to HighlightColor below: dimming recedes where highlighting advances, and both keep the hue so the shape stays recognizable.
        // The brightness fades toward a faint floor rather than black, so even full-strength dimming stays findable over a dark scene.
        internal static Color DimColor(Color color, float strength)
        {
            strength = Mathf.Clamp01(strength);
            Color.RGBToHSV(color, out var hue, out var saturation, out var value);

            return Color.HSVToRGB(hue, saturation * (1f - strength * MaxDimDesaturate), Mathf.Lerp(value, DimValueFloor, strength));
        }

        // Highlight a color to mark the shape the user is working with, derived from the color that shape already draws in.
        // Deriving rather than replacing keeps the shape recognizable: a green shape highlights green, a blue one blue, so the highlight never fights the color the world chose.
        // Hue is always kept. A near-white color has no room to brighten, so it darkens instead; everything else brightens and desaturates, which stays visible even on an almost-black color.
        // Strength runs 0 (no change at all) to 1 (as far as the color can go), so one number covers both directions.
        // Internal so the inspector-side layer hint highlights the same way, keeping one look for "this is the shape you are working with".
        internal static Color HighlightColor(Color color, float strength)
        {
            strength = Mathf.Clamp01(strength);
            Color.RGBToHSV(color, out var hue, out var saturation, out var value);

            if (value > NearWhiteValue && saturation < NearWhiteSaturation)
                return Color.HSVToRGB(hue, saturation, value * Mathf.Lerp(1f, MaxDarkenScale, strength));

            return Color.HSVToRGB(hue, saturation * Mathf.Lerp(1f, MaxDesaturateScale, strength), Mathf.Min(1f, value + strength * MaxBrighten));
        }

        // Force the proxy shapes to draw in the tool color, in the Scene view only.
        // The customColor property ignores its alpha (the renderer uses the shape's configured fill alpha), matching the old live-shape override.
        // These are authoring proxies, so they are pinned to the Scene view: the edit world itself draws into both, and each thing in it says where it belongs.
        // No batch setter exists for worldDrawing/drawTarget, so those two still ride a per-shape loop; the color, the part that scales with vertex count on a dense
        // contour, rides one broadcast SetSurfaceMaterial call instead. Entries are only ever added as a freshly created batch and only ever cleared as a whole
        // (see DestroyProxyShapes), so the list is either empty or entirely valid; a broadcast call needs no per-shape validity check.
        internal static void SetProxyColor(NativeList<PhysicsShape> shapes, Color color)
        {
            if (!shapes.IsCreated || shapes.Length == 0)
                return;

            for (var i = 0; i < shapes.Length; i++)
            {
                var shape = shapes[i];
                shape.worldDrawing = true;
                shape.drawTarget = PhysicsWorld.DrawTarget.SceneView;
            }

            var material = shapes[0].surfaceMaterial;
            material.customColor = color;
            PhysicsShape.SetSurfaceMaterial(shapes.AsReadOnlySpan(), material);
        }

        #region Internal

        // What counts as too light to brighten any further, so the highlight darkens instead (see HighlightColor).
        private const float NearWhiteValue = 0.85f;
        private const float NearWhiteSaturation = 0.2f;

        // How far a highlight at full strength moves the color it is derived from; the Highlight setting scales all three.
        // Brightening also drops saturation, which is what keeps the highlight visible on an almost-black color.
        private const float MaxBrighten = 0.6f;
        private const float MaxDesaturateScale = 0.3f;
        private const float MaxDarkenScale = 0.4f;

        // How much of the saturation full dimming removes; kept below one so a dimmed shape retains a hint of its hue rather than fading to plain gray.
        private const float MaxDimDesaturate = 0.5f;

        // The brightness a fully dimmed shape settles at, chosen to read as a trace against both the dark and light editor scene backgrounds.
        private const float DimValueFloor = 0.15f;

        #endregion
    }
}
