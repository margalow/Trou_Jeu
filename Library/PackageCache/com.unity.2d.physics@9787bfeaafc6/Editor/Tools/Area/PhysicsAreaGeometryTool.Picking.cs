using System;
using System.Collections.Generic;

using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Scene-view layer picking: hidden per-layer pick shapes in the edit world, the cursor overlap query, and the click that selects which layers show handles.
    // A layered area (a composite's geometry layers, a contour group's contours) only draws edit handles for its selected layers.
    // Every other editable area (primitives, paths) is one always-selected pickable unit: clicking it changes nothing, but it hover-highlights and drags like a layer does.
    // Clicking a drawn shape selects its layer: Single mode picks one and cycles through stacked candidates on repeat clicks, Multiple selects everything under the cursor.
    // The pick shapes mirror each layer's geometry invisibly (world drawing off) so the true geometry is what the query tests, with the owning area and layer index stamped in the shape's owner user data.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        // Whether this area's editing is split into pickable layers at all.
        // Everything else (primitives, paths) edits as a single always-selected unit with its handles always shown; its pick shapes carry one layer that can never deselect.
        private static bool IsLayeredArea(PhysicsArea area) => area is PhysicsAreaComposite or PhysicsAreaContour;

        // How many pickable layers the area currently has.
        // A non-layered editable area is one pickable unit; an area with derived geometry (a sprite area) offers no editing and never picks.
        private static int PickLayerCount(PhysicsArea area)
        {
            switch (area)
            {
                case PhysicsAreaComposite composite:
                    return composite.activeGeometry?.layerCount ?? 0;

                case PhysicsAreaContour outline:
                    return outline.activeGeometry?.contourCount ?? 0;

                default:
                    return area.supportsGeometryEditing ? 1 : 0;
            }
        }

        // Whether the layer at the index can be selected for editing.
        // A composite's Pose layer defers to the referenced pose's own areas, so it is never selectable here.
        // A disabled layer contributes nothing to the composite, so it is not scene-editable either, even while its inspector card is expanded.
        private static bool IsSelectableLayer(PhysicsArea area, int layerIndex)
        {
            if (area is PhysicsAreaComposite composite)
            {
                var geometry = composite.activeGeometry;
                if (geometry == null || layerIndex < 0 || layerIndex >= geometry.layerCount)
                    return false;

                var layer = geometry[layerIndex];
                return layer.layerKind != PhysicsAreaComposite.LayerKind.Pose && layer.enabled;
            }

            return layerIndex >= 0 && layerIndex < PickLayerCount(area);
        }

        // Seed a fresh proxy's layer selection from the inspector's open cards, so entering the tool edits what the user already had open.
        // A recorded-but-empty open set is a deliberate everything-closed and seeds nothing.
        // A never-visited area (no record at all) selects its first selectable layer and opens its card,
        // matching the inspector's own fresh default of the first card open: handles up the moment editing starts.
        // A non-layered area has no cards and lands in the same path, giving it its permanent layer-zero selection.
        // Internal for the editor tests, which exercise the seeding rules without a live tool.
        internal static void SeedSelectionFromOpenCards(PhysicsArea area, List<int> selection)
        {
            if (TryGetOpenCards(area, out var open))
            {
                foreach (var index in open)
                {
                    if (IsSelectableLayer(area, index) && !selection.Contains(index))
                        selection.Add(index);
                }

                return;
            }

            var count = PickLayerCount(area);

            for (var i = 0; i < count; i++)
            {
                if (!IsSelectableLayer(area, i))
                    continue;

                selection.Add(i);
                WriteOpenCards(area, selection);
                return;
            }
        }

        // The open layer cards recorded for the area's inspector, in opening order; false when the area has never been touched this session (or has no cards at all).
        private static bool TryGetOpenCards(PhysicsArea area, out IReadOnlyList<int> openIndices)
        {
            switch (area)
            {
                case PhysicsAreaComposite composite:
                    return PhysicsCompositeActiveLayer.TryGetOpen(composite, out openIndices);

                case PhysicsAreaContour outline:
                    return PhysicsContourGroupActiveIndex.TryGetOpen(outline, out openIndices);

                default:
                    openIndices = null;
                    return false;
            }
        }

        // Restate the area's open cards from the scene selection; the inspectors follow through the trackers' change events.
        private static void WriteOpenCards(PhysicsArea area, IReadOnlyList<int> openIndices)
        {
            switch (area)
            {
                case PhysicsAreaComposite composite:
                    PhysicsCompositeActiveLayer.SetOpen(composite, openIndices);
                    break;

                case PhysicsAreaContour outline:
                    PhysicsContourGroupActiveIndex.SetOpen(outline, openIndices);
                    break;
            }
        }

        // Drop selected indices the current layer list no longer has (or that stopped being selectable).
        // Layer identity is positional, so after a rebuild that changed the list the honest state is a smaller selection, not a guess at what moved where.
        // An emptied selection stays empty: it is a valid state, and re-seeding here would resurrect a selection the user deliberately cleared from the inspector.
        private static void EnsureSelectionValid(in ProxyEntry entry)
        {
            var selection = entry.selectedLayers;
            if (selection == null)
                return;

            for (var i = selection.Count - 1; i >= 0; i--)
            {
                if (!IsSelectableLayer(entry.area, selection[i]))
                    selection.RemoveAt(i);
            }
        }

        // The selected layer indices for an area, or null when it offers no picking at all (or has no proxy yet).
        // A non-layered editable area always holds its single index; only layered areas' sets actually change.
        private List<int> SelectedLayersFor(PhysicsArea area)
        {
            foreach (var entry in m_Proxies)
                if (entry.area == area)
                    return entry.selectedLayers;

            return null;
        }

        // Rebuild an area's hidden pick shapes onto its proxy body, one batch per pickable layer (a non-layered area is one batch).
        // contourBounds is filled for a contour group only: each contour's own body-local bounds, keyed by contour index, used to size the exact-distance lookup when a click lands inside its fill (see ResolveContourOutlineDistanceSqr).
        private static void BuildPickShapes(PhysicsArea area, PhysicsBody proxyBody, NativeList<PhysicsShape> pickShapes, Dictionary<int, (Vector2 min, Vector2 max)> contourBounds = null)
        {
            switch (area)
            {
                case PhysicsAreaComposite composite:
                    BuildCompositePickShapes(composite, proxyBody, pickShapes);
                    break;

                case PhysicsAreaContour outline:
                    BuildContourPickShapes(outline, proxyBody, pickShapes, contourBounds);
                    break;

                default:
                    BuildWholeAreaPickShapes(area, proxyBody, pickShapes);
                    break;
            }
        }

        // The definition every hidden pick shape is created with: the shared edit-world stripping, the pick category so queries can address these shapes exclusively, and drawing off.
        // Carrying both on the definition means a batch create needs no per-shape writes afterwards; ApplyPickShapeBaseState later turns drawing on for the layered shapes that show dimmed.
        private static PhysicsShapeDefinition PreparePickDefinition(PhysicsShapeDefinition definition)
        {
            definition = PhysicsArea.PrepareEditWorldDefinition(definition);
            definition.contactFilter = new PhysicsShape.ContactFilter(PhysicsProxyWorld.PickCategory, PhysicsProxyWorld.PickCategory, 0);
            definition.worldDrawing = false;

            return definition;
        }

        // Build a non-layered area's pick shapes: its whole output mirrored as one batch, stamped as the single always-selected layer.
        // The shapes are pick-only and never drawn: the proxy's own mirror already draws the identical geometry, and drawing both would double the fill.
        // Hovering therefore highlights through the whole-proxy path (see PreviewPickSelection) rather than by recoloring these.
        internal static void BuildWholeAreaPickShapes(PhysicsArea area, PhysicsBody proxyBody, NativeList<PhysicsShape> pickShapes)
        {
            DestroyProxyShapes(pickShapes);

            if (!area.supportsGeometryEditing)
                return;

            var definition = PreparePickDefinition(area.activeDefinition);

            // The same placement the proxy mirror uses: the composite chain for a composite-owned area, its own resolved matrix otherwise.
            if (TryGetOwningCompositeRelative(area, out var relative, out _))
                area.BuildProxyShapes(proxyBody, pickShapes, relative, definition);
            else
                area.BuildProxyShapes(proxyBody, pickShapes, definition);

            StampPickShapes(pickShapes, 0, area, 0, pickOnly: true);
        }

        // Build one hidden pick shape set per composite geometry layer (a Pose layer is skipped: it is edited through its referenced pose).
        // Each layer's shapes are the same shapes its editing preview draws, so what the query hits is exactly the geometry the user sees when the layer is selected.
        internal static void BuildCompositePickShapes(PhysicsAreaComposite composite, PhysicsBody proxyBody, NativeList<PhysicsShape> pickShapes)
        {
            DestroyProxyShapes(pickShapes);

            var geometry = composite.activeGeometry;
            if (geometry == null)
                return;

            var definition = PreparePickDefinition(composite.activeDefinition);

            for (var i = 0; i < geometry.layerCount; i++)
            {
                var layer = geometry[i];

                // A disabled layer contributes nothing and is not scene-editable, so it gets no pick shapes at all: a click on it lands on whatever is underneath.
                if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose || !layer.enabled)
                    continue;

                var start = pickShapes.Length;
                BuildCompositeLayerShapes(composite, layer, proxyBody, pickShapes, definition);

                StampPickShapes(pickShapes, start, composite, i);
            }
        }

        // Build one hidden pick shape set per contour: a closed run of chain segments along the authored outline, plus (for Polygons output) a pick-only interior fill.
        // The segments give precise outline picking however deeply contours nest; the fills make a filled-looking contour clickable in its interior, the way its drawn output reads.
        // A fill is pick-only and never drawn: a contour may be forming a hole, and painting its interior would show the hole as solid.
        // contourBounds, when supplied, receives each contour's own body-local bounds (min/max over its authored vertices), keyed by contour index.
        internal static void BuildContourPickShapes(PhysicsAreaContour outline, PhysicsBody proxyBody, NativeList<PhysicsShape> pickShapes, Dictionary<int, (Vector2 min, Vector2 max)> contourBounds = null)
        {
            DestroyProxyShapes(pickShapes);
            contourBounds?.Clear();

            var group = outline.activeGeometry;
            if (group == null)
                return;

            // The same placement the outline's handles and proxy shapes use: the composite chain for a composite-owned outline, its own resolved matrix otherwise, then its compound transformation.
            if (!TryGetOwningCompositeRelative(outline, out var relative, out _) && !outline.TryGetGeometryRelativeMatrix(out relative))
                return;
            relative = outline.transformation.ComposeWith(relative);

            var definition = PreparePickDefinition(outline.activeDefinition);

            for (var c = 0; c < group.contourCount; c++)
            {
                var contour = group[c];
                if (contour.vertexCount < 3)
                    continue;

                // Each contour's own placement sits inside the area's matrix, so its pick shapes land where it is drawn.
                var placed = ContourRelativeMatrix(group, c, relative);

                // Editor tooling may allocate, so the transient vertex buffer is fine.
                var vertices = new Vector2[contour.vertexCount];
                for (var i = 0; i < vertices.Length; i++)
                    vertices[i] = placed.MultiplyPoint3x4(contour[i]);

                // The contour's own bounds, from its authored vertices directly: unlike any one decomposed fill piece, this always contains the whole authored boundary.
                if (contourBounds != null)
                {
                    var min = vertices[0];
                    var max = vertices[0];
                    for (var i = 1; i < vertices.Length; i++)
                    {
                        min = Vector2.Min(min, vertices[i]);
                        max = Vector2.Max(max, vertices[i]);
                    }

                    contourBounds[c] = (min, max);
                }

                // Merge too-close vertices in the transformed space the engine sees: the relative matrix can carry scale, so authored spacing alone does not guarantee valid segment lengths here.
                var keptCount = ContourGeometry.WeldVertices(vertices, isLoop: true);
                if (keptCount < 3)
                    continue;

                // The outline is drawn over the area's own segments, so it runs the same way as them, including when Reverse Winding flips their winding.
                // Otherwise its normals point the other way to the area's, and both sets show.
                if (outline.output == PhysicsAreaContourBase.OutputType.Segments && outline.reverseWinding)
                    Array.Reverse(vertices, 0, keptCount);

                using var segments = ChainSegmentGeometry.CreateSegments(vertices.AsSpan(0, keptCount), PhysicsTransform.identity, isLoop: true, Allocator.Temp);
                if (!segments.IsCreated || segments.Length == 0)
                    continue;

                // Compact to the valid segments before the batch create, which rejects degenerate geometry outright.
                var segmentArray = segments;
                var valid = 0;
                for (var i = 0; i < segmentArray.Length; i++)
                {
                    if (segmentArray[i].isValid)
                        segmentArray[valid++] = segmentArray[i];
                }

                if (valid == 0)
                    continue;

                var start = pickShapes.Length;
                var created = proxyBody.CreateShapeBatch(segmentArray.AsReadOnlySpan().Slice(0, valid), definition);
                if (created.IsCreated)
                {
                    pickShapes.AddRange(created);
                    created.Dispose();
                }

                StampPickShapes(pickShapes, start, outline, c);

                // Interior fill, only when the output is filled polygons: a Segments output looks hollow, so its interior should not pick.
                if (outline.output == PhysicsAreaContourBase.OutputType.Polygons)
                    BuildContourPickFill(outline, proxyBody, pickShapes, vertices.AsSpan(0, keptCount), c, definition);
            }
        }

        // Decompose one contour alone into convex fill pieces and append them as pick-only shapes (never drawn) stamped with the contour's index.
        // The single-contour decomposition ignores hole semantics deliberately: a hole's own interior must pick the hole, so it needs a solid fill of its own.
        // A contour the decomposer rejects simply adds no fill, and its outline segments remain the way to pick it.
        private static void BuildContourPickFill(PhysicsAreaContour outline, PhysicsBody proxyBody, NativeList<PhysicsShape> pickShapes, ReadOnlySpan<Vector2> vertices, int contourIndex, PhysicsShapeDefinition definition)
        {
            using var polygons = PolygonGeometry.CreatePolygons(vertices, PhysicsTransform.identity, Allocator.Temp);
            if (!polygons.IsCreated || polygons.Length == 0)
                return;

            var polygonArray = polygons;
            var valid = 0;
            for (var i = 0; i < polygonArray.Length; i++)
            {
                if (polygonArray[i].isValid)
                    polygonArray[valid++] = polygonArray[i];
            }

            if (valid == 0)
                return;

            var start = pickShapes.Length;
            var created = proxyBody.CreateShapeBatch(polygonArray.AsReadOnlySpan().Slice(0, valid), definition);
            if (created.IsCreated)
            {
                pickShapes.AddRange(created);
                created.Dispose();
            }

            StampPickShapes(pickShapes, start, outline, contourIndex, pickOnly: true);
        }

        // Stamp a freshly built run of pick shapes with their identity in one batched call.
        // The owner user data carries the owning area (object value), the layer index (int value), and whether the shape is pick-only (bool value): queryable but never drawn, like a contour interior fill.
        // The pick category filter and the hidden draw state already rode in on the creation definition (see PreparePickDefinition).
        private static void StampPickShapes(NativeList<PhysicsShape> pickShapes, int fromIndex, PhysicsArea area, int layerIndex, bool pickOnly = false)
        {
            var stampCount = pickShapes.Length - fromIndex;
            if (stampCount <= 0)
                return;

            var identity = new PhysicsUserData
            {
                objectValue = area,
                intValue = layerIndex,
                boolValue = pickOnly
            };

            // Editor tooling may allocate, so the transient buffer is fine (filled before the using statement, whose locals are read-only).
            var userDatas = new NativeArray<PhysicsUserData>(stampCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (var i = 0; i < stampCount; i++)
                userDatas[i] = identity;

            using (userDatas)
                PhysicsShape.SetOwnerUserData(pickShapes.AsArray().AsReadOnlySpan().Slice(fromIndex, stampCount), userDatas.AsReadOnlySpan());
        }

        // The cursor's position on the editing plane: the mouse ray intersected with the edit world's plane at the first pickable proxy's depth.
        // All proxies share the edit world's single plane; only the depth along its normal can differ per object, which matters solely under perspective.
        // At a grazing view angle the cursor maps to an enormous smear on the plane and picking has no user value, so this reports failure instead of degrading.
        private bool TryGetCursorPlanePosition(out Vector2 position, out Vector3 hit)
        {
            position = default;
            hit = default;

            var hasReference = false;
            var planePoint = Vector3.zero;
            foreach (var entry in m_Proxies)
            {
                if (!entry.proxyBody.isValid || entry.area == null || !entry.pickShapes.IsCreated || entry.pickShapes.Length == 0)
                    continue;

                planePoint = entry.area.transform.position;
                hasReference = true;
                break;
            }

            if (!hasReference)
                return false;

            var world = PhysicsProxyWorld.World;
            var plane = world.transformPlane;
            var planeCustom = world.transformPlaneCustom;
            var planeNormal = plane != PhysicsWorld.TransformPlane.Custom
                ? PhysicsMath.GetTranslationIgnoredAxes(plane)
                : (Vector3)planeCustom.toCustom.MultiplyVector(Vector3.forward);

            var ray = HandleUtility.GUIPointToWorldRay(Event.current.mousePosition);
            if (Mathf.Abs(Vector3.Dot(ray.direction.normalized, planeNormal.normalized)) < GrazingPickCutoff)
                return false;

            if (!PhysicsSceneHandles.TryIntersectMousePlane(planePoint, planeNormal, out hit))
                return false;

            position = PhysicsMath.ToPosition2D(hit, plane, planeCustom);
            return true;
        }

        // Collect the pickable layers under the cursor this event, sorted into the stable cycle order.
        // A small screen-constant circle at the cursor's plane position is overlap-tested against the pick shapes in the edit world.
        private void CollectPickCandidates()
        {
            m_PickCandidates.Clear();

            if (!TryGetCursorPlanePosition(out var position, out var hit))
                return;

            var world = PhysicsProxyWorld.World;
            var geometry = new CircleGeometry
            {
                center = position,
                radius = HandleUtility.GetHandleSize(hit) * PickRadiusScale
            };

            var filter = new PhysicsQuery.QueryFilter(PhysicsProxyWorld.PickCategory, PhysicsProxyWorld.PickCategory, PhysicsWorld.IgnoreFilter.None);
            using var results = world.OverlapGeometry(geometry, filter, Allocator.Temp);

            for (var i = 0; i < results.Length; i++)
            {
                var shape = results[i].shape;
                if (!shape.isValid)
                    continue;

                var userData = shape.ownerUserData;
                if (userData.objectValue is not PhysicsArea area || area == null)
                    continue;

                // Only shapes belonging to a current target pick; anything else in the edit world (including a stale proxy) is ignored.
                var areaOrder = TargetOrder(area);
                if (areaOrder < 0)
                    continue;

                var layerIndex = userData.intValue;
                if (!IsSelectableLayer(area, layerIndex))
                    continue;

                // The click's distance to this shape ranks the candidates (see PhysicsAreaPickSelection.Sort).
                // A pick-only shape (a contour's interior fill, a whole-area batch) is solid, so the click sits inside it and its distance says nothing about what was aimed at:
                // it qualifies the layer as clickable but never ranks it, so only outline hits carry a real distance.
                var distanceSqr = userData.boolValue ? float.MaxValue : (shape.ClosestPoint(position) - position).sqrMagnitude;

                // Several shapes can carry the same layer (a decomposed fill, a segment chain); the one candidate keeps the nearest shape's distance.
                var existing = CandidateIndex(area, layerIndex);
                if (existing >= 0)
                {
                    var candidate = m_PickCandidates[existing];
                    if (distanceSqr < candidate.distanceSqr)
                    {
                        candidate.distanceSqr = distanceSqr;
                        m_PickCandidates[existing] = candidate;
                    }

                    continue;
                }

                m_PickCandidates.Add(new PhysicsAreaPickSelection.Candidate
                {
                    area = area,
                    areaOrder = areaOrder,
                    layerIndex = layerIndex,
                    distanceSqr = distanceSqr
                });
            }

            // A contour's fill carries no usable distance of its own (the click is inside it); resolve the real one from that contour's own boundary.
            for (var i = 0; i < m_PickCandidates.Count; i++)
            {
                var candidate = m_PickCandidates[i];
                if (candidate.distanceSqr != float.MaxValue || candidate.area is not PhysicsAreaContour)
                    continue;

                candidate.distanceSqr = ResolveContourOutlineDistanceSqr(candidate.area, candidate.layerIndex, position, world);
                m_PickCandidates[i] = candidate;
            }

            PhysicsAreaPickSelection.Sort(m_PickCandidates);
        }

        // The click's exact distance to one contour's own authored boundary, with no radius guessed from outside that contour.
        // The contour's own bounds (built alongside its pick shapes from its authored vertices) size a second, contour-scoped query: the bounds diagonal is always long enough to reach every point of that contour's own boundary from any point inside it, whatever piece of it a click's fill happened to hit.
        // Only that one contour's own boundary segments are matched among the results, so nesting or overlap with any other contour never enters into it.
        private float ResolveContourOutlineDistanceSqr(PhysicsArea area, int layerIndex, Vector2 position, PhysicsWorld world)
        {
            var proxyBody = default(PhysicsBody);
            var bounds = default((Vector2 min, Vector2 max));
            var found = false;

            foreach (var entry in m_Proxies)
            {
                if (entry.area != area || entry.contourBounds == null || !entry.contourBounds.TryGetValue(layerIndex, out bounds))
                    continue;

                proxyBody = entry.proxyBody;
                found = true;
                break;
            }

            if (!found || !proxyBody.isValid)
                return float.MaxValue;

            // A body carries no scale, so a length measured in its body-local space (the bounds diagonal) is the same length in world/plane space.
            var radius = Vector2.Distance(bounds.min, bounds.max);

            var geometry = new CircleGeometry { center = position, radius = radius };
            var filter = new PhysicsQuery.QueryFilter(PhysicsProxyWorld.PickCategory, PhysicsProxyWorld.PickCategory, PhysicsWorld.IgnoreFilter.None);
            using var results = world.OverlapGeometry(geometry, filter, Allocator.Temp);

            var best = float.MaxValue;
            for (var i = 0; i < results.Length; i++)
            {
                var shape = results[i].shape;
                if (!shape.isValid)
                    continue;

                // Only this contour's own boundary segments (never its own fill, and never another contour's shapes that happened to fall in the same radius).
                var userData = shape.ownerUserData;
                if (userData.boolValue || userData.objectValue is not PhysicsArea shapeArea || shapeArea != area || userData.intValue != layerIndex)
                    continue;

                var distanceSqr = (shape.ClosestPoint(position) - position).sqrMagnitude;
                if (distanceSqr < best)
                    best = distanceSqr;
            }

            return best;
        }

        // The area's position within the tool's targets, the primary key of the cycle order; -1 when it is not a target.
        private int TargetOrder(PhysicsArea area)
        {
            var order = 0;
            foreach (var obj in targets)
            {
                if (ReferenceEquals(obj, area))
                    return order;
                order++;
            }

            return -1;
        }

        // The collected candidate carrying this layer, or -1 when the layer has no candidate yet.
        private int CandidateIndex(PhysicsArea area, int layerIndex)
        {
            for (var i = 0; i < m_PickCandidates.Count; i++)
            {
                var candidate = m_PickCandidates[i];
                if (candidate.area == area && candidate.layerIndex == layerIndex)
                    return i;
            }

            return -1;
        }

        // The picking control: an invisible handle that claims a click landing on a pick shape, so selecting a layer never deselects the object.
        // It reports a constant distance just under the pick threshold, so any real handle near the cursor (which reports a smaller distance) always wins the click over it.
        // An empty candidate list registers nothing, and the click falls through to the scene view as it always did.
        // Holding the click and moving past a small threshold turns it into a shape drag: the selected layers move with the cursor, the same edit the center handle's move performs.
        // With the Move Pose shortcut held as the drag starts, the drag moves the pose instead (see the PoseDrag partial).
        private void HandlePicking()
        {
            CollectPickCandidates();

            var pickId = GUIUtility.GetControlID(PickControlHint, FocusType.Passive);
            var evt = Event.current;
            switch (evt.GetTypeForControl(pickId))
            {
                case EventType.Layout:
                    if (m_PickCandidates.Count > 0 && GUIUtility.hotControl == 0)
                        HandleUtility.AddControl(pickId, PickControlDistance);
                    break;

                case EventType.MouseDown:
                    if (evt.button == 0 && !evt.alt && HandleUtility.nearestControl == pickId && m_PickCandidates.Count > 0)
                    {
                        // Nothing selects yet: the press only snapshots what it landed on and arms the drag.
                        // A release without a drag is the click (with cycling); a drag past the threshold moves the selection instead.
                        m_PressCandidates.Clear();
                        m_PressCandidates.AddRange(m_PickCandidates);

                        // A pose drag whose release never arrived is recorded now, so its move is never left without an undo step.
                        EndPoseDrag();

                        m_ShapeDragActive = false;
                        m_ShapeDragStart = evt.mousePosition;
                        TryGetCursorPlanePosition(out m_ShapeDragLastPosition, out _);

                        GUIUtility.hotControl = pickId;
                        evt.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == pickId)
                    {
                        UpdateShapeDrag(evt.mousePosition);
                        evt.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == pickId)
                    {
                        // A release that never became a drag is the click: apply the selection from what the press landed on.
                        // A contour drag's held working copy is committed by HandleContour once the hot control clears (its own commit-on-release flow).
                        if (!m_ShapeDragActive)
                            ApplyPickSelection();
                        EndPoseDrag();
                        m_ShapeDragActive = false;
                        m_PressCandidates.Clear();

                        GUIUtility.hotControl = 0;
                        evt.Use();

                        SceneView.RepaintAll();
                    }
                    break;
            }

            // Hover preview: highlight exactly what the next click would select, only while that click would actually go to the picker rather than a nearer handle.
            if (m_PickCandidates.Count > 0 && GUIUtility.hotControl == 0 && HandleUtility.nearestControl == pickId)
                PreviewPickSelection();
        }

        // Advance the shape drag: activate it past the movement threshold, then move every selected layer by the cursor's plane-space delta.
        // A drag moves the current selection; pressing on something unselected selects it first (the top of the stack, never a cycle advance), so grab-and-move stays one gesture.
        private void UpdateShapeDrag(Vector2 mousePosition)
        {
            if (!m_ShapeDragActive)
            {
                if ((mousePosition - m_ShapeDragStart).sqrMagnitude < ShapeDragThresholdSqr)
                    return;

                m_ShapeDragActive = true;

                // Whether the drag moves a pose is decided once, here, so the key can be released mid-drag without changing what the drag does.
                // A pose drag leaves the selection alone, since it edits no layer.
                m_ShapeDragMovesPose = BeginPoseDrag();

                if (!m_ShapeDragMovesPose && !AnyPressCandidateSelected())
                {
                    SelectCandidates(m_PressCandidates, editShapeSelection == PhysicsGeometryEditSelection.Single ? 0 : -1);
                    MarkProxyColorsStale();
                }
            }

            if (!TryGetCursorPlanePosition(out var position, out _))
                return;

            var planeDelta = position - m_ShapeDragLastPosition;
            m_ShapeDragLastPosition = position;
            if (planeDelta == Vector2.zero)
                return;

            if (m_ShapeDragMovesPose)
            {
                MovePose(planeDelta);
                SceneView.RepaintAll();
                return;
            }

            foreach (var entry in m_Proxies)
            {
                if (entry.area == null || entry.selectedLayers == null || entry.selectedLayers.Count == 0)
                    continue;

                switch (entry.area)
                {
                    case PhysicsAreaComposite composite:
                        DragCompositeLayers(composite, entry.selectedLayers, planeDelta);
                        break;

                    case PhysicsAreaContour outline:
                        DragContour(outline, entry.selectedLayers, planeDelta);
                        break;

                    // A non-layered area is always selected, so being selected cannot mean "grabbed" for it: it only moves when the press actually landed on it.
                    // Layered areas keep the selection-wide move: their selections were isolated by the click that made them.
                    case PhysicsAreaPath path:
                        if (HasPressCandidate(path))
                            DragPath(path, planeDelta);
                        break;

                    default:
                        if (HasPressCandidate(entry.area))
                            DragWholeShape(entry.area, planeDelta);
                        break;
                }
            }

            SceneView.RepaintAll();
        }

        // Move a composite's selected layers by the plane-space delta, through the same write targets the center handle uses.
        // Every layer follows the geometry-editing preference: its own Transformation, or the authored geometry.
        private void DragCompositeLayers(PhysicsAreaComposite composite, List<int> selectedLayers, Vector2 planeDelta)
        {
            var body = composite.resolvedPose?.body ?? default;
            if (!body.isValid)
                return;

            if (!composite.TryGetRelativeMatrix(out var compositeRelative))
                return;
            compositeRelative = composite.transformation.ComposeWith(compositeRelative);

            var geometry = composite.activeGeometry;
            if (geometry == null)
                return;

            var bodyDelta = body.rotation.InverseRotateVector(planeDelta);
            var moved = false;

            foreach (var index in selectedLayers)
            {
                if (index < 0 || index >= geometry.layerCount)
                    continue;

                var layer = geometry[index];
                if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose || !layer.enabled || layer.scale <= 0f)
                    continue;

                if (PhysicsComponentEditor.IsBrokenAssetReference(GetLayerAsset(layer)))
                    continue;

                // The same consent condition the handle paths apply: no shared asset moves before the user has agreed to edit shared assets.
                if (GetLayerAsset(layer) != null && s_SharedConsent != SharedConsent.Granted)
                    continue;

                if (ResolveCenterEditTarget(GetLayerAsset(layer) != null) == PhysicsGeometryEditTarget.Transformation)
                {
                    var motion = new PhysicsCenterMotion
                    {
                        changed = true,
                        offset = bodyDelta
                    };
                    CommitLayerTransformation(composite, index, layer, motion, compositeRelative);
                    moved = true;
                    continue;
                }

                if (DragLayerGeometry(composite, index, layer, compositeRelative, bodyDelta))
                    moved = true;
            }

            if (moved)
                RebuildProxy(composite);
        }

        // Translate a primitive layer's authored geometry by the body-space delta mapped back into the layer's own space.
        // The mapping inverts the same placement chain the layer is built with (its scale, its transform, the composite's relative matrix); a delta only needs the linear part.
        private static bool DragLayerGeometry(PhysicsAreaComposite composite, int index, PhysicsAreaComposite.CompositeLayer layer, Matrix4x4 compositeRelative, Vector2 bodyDelta)
        {
            var placement = compositeRelative
                * PhysicsAreaComposite.PlacementMatrix(compositeRelative, layer.transformation.transform)
                * Matrix4x4.Scale(new Vector3(layer.scale, layer.scale, 1f));
            var layerDelta = (Vector2)placement.inverse.MultiplyVector(bodyDelta);

            var proxy = ResolveLayerGeometry(layer);
            switch (proxy.shapeType)
            {
                case PhysicsShape.ShapeType.Circle:
                {
                    var geometry = proxy.circleGeometry;
                    geometry.center += layerDelta;
                    layer.geometry = new PhysicsShape.ShapeProxy(geometry);
                    break;
                }

                case PhysicsShape.ShapeType.Capsule:
                {
                    var geometry = proxy.capsuleGeometry;
                    geometry.center1 += layerDelta;
                    geometry.center2 += layerDelta;
                    layer.geometry = new PhysicsShape.ShapeProxy(geometry);
                    break;
                }

                case PhysicsShape.ShapeType.Polygon:
                {
                    var geometry = proxy.polygonGeometry.Transform(Matrix4x4.Translate(layerDelta), scaleRadius: false);
                    if (!geometry.isValid)
                        return false;
                    layer.geometry = new PhysicsShape.ShapeProxy(geometry);
                    break;
                }

                default:
                    return false;
            }

            CommitCompositeLayer(composite, index, layer);
            return true;
        }

        // Move an outline's selected contours by the delta, through the same held working copy a contour handle drag uses.
        // HandleContour draws the moving outline from that copy while the drag is live, validates it, and commits it once (one undo step) when the hot control clears.
        private void DragContour(PhysicsAreaContour outline, List<int> selectedLayers, Vector2 planeDelta)
        {
            if (!TryGetHandleBody(outline, out var body))
                return;

            var group = outline.activeGeometry;
            if (group == null || group.contourCount == 0)
                return;

            if (!outline.TryGetGeometryRelativeMatrix(out _))
                return;

            // The same consent condition OnToolGUI applies before drawing this outline's handles: without it HandleContour never runs, so a held copy would never commit.
            if (outline.geometryAssetBase != null && s_SharedConsent != SharedConsent.Granted)
                return;

            // On Transformation the drag moves each selected contour's own placement and leaves every vertex as authored, the same split the composite layer drag makes.
            // A placement write is cheap, so it commits per frame directly rather than through the held working copy.
            if (ResolveCenterEditTarget(outline.geometryAssetBase != null) == PhysicsGeometryEditTarget.Transformation)
            {
                var motion = new PhysicsCenterMotion
                {
                    changed = true,
                    offset = body.rotation.InverseRotateVector(planeDelta)
                };

                var areaRelative = BuildContext(outline, body).relativeMatrix;
                foreach (var contourIndex in selectedLayers)
                    CommitContourTransformation(outline, contourIndex, motion, areaRelative);

                return;
            }

            // The held working copy is single-outline state; a second selected outline waits for its own drag.
            if (m_DragOutline != null && m_DragOutline != outline)
                return;

            if (m_DragOutline != outline)
            {
                var context = BuildContext(outline, body);
                m_DragOutline = outline;
                m_DragWorking = BuildBodyLocalContours(group, context);
                m_DragContourIndex = selectedLayers.Count > 0 ? Mathf.Clamp(selectedLayers[0], 0, m_DragWorking.Count - 1) : -1;
            }

            var bodyDelta = body.rotation.InverseRotateVector(planeDelta);

            foreach (var contourIndex in selectedLayers)
            {
                if (contourIndex < 0 || contourIndex >= m_DragWorking.Count)
                    continue;

                var vertices = m_DragWorking[contourIndex];
                for (var i = 0; i < vertices.Count; i++)
                    vertices[i] += bodyDelta;
            }
        }

        // Move a non-layered area's whole shape by the plane-space delta, the same edit its center handle's move performs.
        // The geometry/transformation preference decides the write target, exactly as the handle paths resolve it.
        private void DragWholeShape(PhysicsArea area, Vector2 planeDelta)
        {
            if (!area.supportsGeometryEditing)
                return;

            if (PhysicsComponentEditor.IsBrokenAssetReference(area.geometryAssetBase))
                return;

            // The same consent condition the handle paths apply: no shared asset moves before the user has agreed to edit shared assets.
            var shared = area.geometryAssetBase != null;
            if (shared && s_SharedConsent != SharedConsent.Granted)
                return;

            // The live shape, or the edit-world proxy shape for a Composite-Mode pose's area (which builds no live shape), matching the handle dispatch.
            var shape = area.shape;
            PhysicsBody body;
            if (shape.isValid)
                body = shape.body;
            else if (area.resolvedPose != null && area.resolvedPose.compositeMode && TryGetProxyShape(area, out shape, out body)) { }
            else
                return;

            var context = BuildContext(area, body);
            var bodyDelta = body.rotation.InverseRotateVector(planeDelta);

            if (ResolveCenterEditTarget(shared) == PhysicsGeometryEditTarget.Transformation)
            {
                var motion = new PhysicsCenterMotion
                {
                    changed = true,
                    offset = bodyDelta
                };
                CommitTransformation(area, motion, context.transformationBaseMatrix);
                RebuildProxy(area);
                return;
            }

            switch (shape.shapeType)
            {
                case PhysicsShape.ShapeType.Circle:
                {
                    var geometry = shape.circleGeometry;
                    geometry.center += bodyDelta;
                    CommitCircle(area, geometry.InverseTransform(context.relativeMatrix, context.scaleRadius));
                    break;
                }

                case PhysicsShape.ShapeType.Capsule:
                {
                    var geometry = shape.capsuleGeometry;
                    geometry.center1 += bodyDelta;
                    geometry.center2 += bodyDelta;
                    CommitCapsule(area, geometry.InverseTransform(context.relativeMatrix, context.scaleRadius));
                    break;
                }

                case PhysicsShape.ShapeType.Segment:
                {
                    var geometry = shape.segmentGeometry;
                    geometry.point1 += bodyDelta;
                    geometry.point2 += bodyDelta;
                    CommitSegment(area, geometry.InverseTransform(context.relativeMatrix));
                    break;
                }

                case PhysicsShape.ShapeType.ChainSegment:
                {
                    var geometry = shape.chainSegmentGeometry;
                    var segment = geometry.segment;
                    segment.point1 += bodyDelta;
                    segment.point2 += bodyDelta;
                    geometry.segment = segment;
                    geometry.ghost1 += bodyDelta;
                    geometry.ghost2 += bodyDelta;
                    CommitChainSegment(area, geometry.InverseTransform(context.relativeMatrix));
                    break;
                }

                case PhysicsShape.ShapeType.Polygon:
                {
                    var geometry = shape.polygonGeometry.Transform(Matrix4x4.Translate(bodyDelta), scaleRadius: false);
                    if (!geometry.isValid)
                        return;

                    // The same precision guard the polygon handle applies: the inverse transform recomputes the hull, so reject a commit that lost a vertex to it.
                    var localGeometry = geometry.InverseTransform(context.relativeMatrix, context.scaleRadius);
                    if (!localGeometry.isValid || localGeometry.count != geometry.count)
                        return;

                    CommitPolygon(area, localGeometry);
                    break;
                }

                default:
                    return;
            }

            RebuildProxy(area);
        }

        // Move a path's whole vertex list by the plane-space delta (or its transformation, per the same preference the other drags honor).
        // A pure translation preserves every pairwise vertex distance, so a valid path stays valid and the commit needs no re-validation.
        private void DragPath(PhysicsAreaPath path, Vector2 planeDelta)
        {
            if (PhysicsComponentEditor.IsBrokenAssetReference(path.geometryAssetBase))
                return;

            // The same consent condition the handle paths apply: no shared asset moves before the user has agreed to edit shared assets.
            var shared = path.geometryAssetBase != null;
            if (shared && s_SharedConsent != SharedConsent.Granted)
                return;

            if (!TryGetHandleBody(path, out var body))
                return;

            var geometry = path.activeGeometry;
            if (geometry.vertexCount < 2)
                return;

            // Skip a degenerate transform (e.g. scaled to near-zero): there is no finite relative transform to edit on.
            if (!path.TryGetGeometryRelativeMatrix(out _))
                return;

            var context = BuildContext(path, body);
            var bodyDelta = body.rotation.InverseRotateVector(planeDelta);

            if (ResolveCenterEditTarget(shared) == PhysicsGeometryEditTarget.Transformation)
            {
                var motion = new PhysicsCenterMotion
                {
                    changed = true,
                    offset = bodyDelta
                };
                CommitTransformation(path, motion, context.transformationBaseMatrix);
                RebuildProxy(path);
                return;
            }

            var localDelta = (Vector2)context.relativeMatrix.inverse.MultiplyVector(bodyDelta);
            var vertices = geometry.vertices;
            for (var i = 0; i < vertices.Length; i++)
                vertices[i] += localDelta;

            geometry.vertices = vertices;
            CommitPath(path, geometry);
            RebuildProxy(path);
        }

        // Apply the click (on release): Single selects the cycle winner among what the press landed on, Multiple selects all of it.
        // The cycle is seeded by the current selection, so a click on a stack that already contains a selected layer steps straight to the next one; a wasted click re-selecting the top cannot happen.
        private void ApplyPickSelection()
        {
            if (m_PressCandidates.Count == 0)
                return;

            SelectCandidates(m_PressCandidates, editShapeSelection == PhysicsGeometryEditSelection.Single ? NextWinnerIndex(m_PressCandidates) : -1);

            MarkProxyColorsStale();
            SceneView.RepaintAll();
        }

        // The candidate a Single-mode click takes: the one after the first currently selected candidate in the stack (wrapping), or the first when none of the stack is selected.
        // The selection itself is the cycle state, so this needs no click-position memory and behaves the same at a fresh spot as at a repeated one.
        private int NextWinnerIndex(List<PhysicsAreaPickSelection.Candidate> candidates)
        {
            foreach (var candidate in candidates)
            {
                var selection = SelectedLayersFor(candidate.area);
                if (selection != null && selection.Contains(candidate.layerIndex))
                    return PhysicsAreaPickSelection.WinnerIndex(candidates, candidate.area, candidate.layerIndex);
            }

            return PhysicsAreaPickSelection.WinnerIndex(candidates, null, -1);
        }

        // Replace the selection across every layered area with the given candidate (or all of them when onlyIndex is -1).
        // A click states the whole new selection, so areas not under the cursor end up with nothing selected rather than keeping a stale set.
        // A non-layered area's single layer never deselects: it has no alternative to select, so it stays permanently editable.
        // The new selection is restated to the inspectors' layer cards: the selected layers' cards open and everything else (Pose cards included) collapses.
        private void SelectCandidates(List<PhysicsAreaPickSelection.Candidate> candidates, int onlyIndex)
        {
            foreach (var entry in m_Proxies)
            {
                if (IsLayeredArea(entry.area))
                    entry.selectedLayers?.Clear();
            }

            for (var i = 0; i < candidates.Count; i++)
            {
                if (onlyIndex >= 0 && i != onlyIndex)
                    continue;

                var candidate = candidates[i];
                var selection = SelectedLayersFor(candidate.area);
                if (selection != null && !selection.Contains(candidate.layerIndex))
                    selection.Add(candidate.layerIndex);
            }

            foreach (var entry in m_Proxies)
            {
                if (entry.selectedLayers != null && IsLayeredArea(entry.area))
                    WriteOpenCards(entry.area, entry.selectedLayers);
            }
        }

        // A layer card was opened by hand in the inspector: while this tool is editing that area, the layer joins the scene selection.
        // A card the tool cannot select (a Pose layer) is ignored, as is any card activity while the tool is not editing the area.
        internal static void NotifyCardOpened(PhysicsArea area, int layerIndex)
        {
            if (!TryGetEditedSelection(area, out var tool, out var selection) || !IsSelectableLayer(area, layerIndex) || selection.Contains(layerIndex))
                return;

            selection.Add(layerIndex);
            tool.MarkProxyColorsStale();
            SceneView.RepaintAll();
        }

        // The closing counterpart: the layer leaves the scene selection, and an emptied selection is a valid end state.
        internal static void NotifyCardClosed(PhysicsArea area, int layerIndex)
        {
            if (!TryGetEditedSelection(area, out var tool, out var selection) || !selection.Remove(layerIndex))
                return;

            tool.MarkProxyColorsStale();
            SceneView.RepaintAll();
        }

        // The live selection list for an area currently under edit by the active tool; false when the tool is inactive or not editing the area.
        private static bool TryGetEditedSelection(PhysicsArea area, out PhysicsAreaGeometryTool tool, out List<int> selection)
        {
            tool = null;
            selection = null;

            if (area == null || !isActive || activeSettings is not PhysicsAreaGeometryTool activeTool)
                return false;

            tool = activeTool;
            selection = activeTool.SelectedLayersFor(area);
            return selection != null;
        }

        // Whether the press landed on this area at all, which is what lets an always-selected (non-layered) area join a drag.
        private bool HasPressCandidate(PhysicsArea area)
        {
            foreach (var candidate in m_PressCandidates)
                if (candidate.area == area)
                    return true;

            return false;
        }

        // Whether anything the press landed on is already part of the current selection, which decides what a drag moves.
        private bool AnyPressCandidateSelected()
        {
            foreach (var candidate in m_PressCandidates)
            {
                var selection = SelectedLayersFor(candidate.area);
                if (selection != null && selection.Contains(candidate.layerIndex))
                    return true;
            }

            return false;
        }

        // Record the would-be selection as this pass's layer hover, so the hover highlight always previews exactly what a click would do.
        private void PreviewPickSelection()
        {
            if (editShapeSelection == PhysicsGeometryEditSelection.Single)
            {
                RequestCandidateHover(m_PickCandidates[NextWinnerIndex(m_PickCandidates)]);
                return;
            }

            foreach (var candidate in m_PickCandidates)
                RequestCandidateHover(candidate);
        }

        // A layered candidate highlights its layer's pick shapes; a non-layered one has pick-only shapes that never draw, so its whole proxy mirror highlights instead.
        private void RequestCandidateHover(in PhysicsAreaPickSelection.Candidate candidate)
        {
            if (IsLayeredArea(candidate.area))
                RequestLayerHover(candidate.area, candidate.layerIndex);
            else
                RequestAreaHover(candidate.area);
        }

        // Clear the transient picking state (tool entry/exit); the cycle itself needs no clearing, since the selection is its only memory.
        private void ResetPickState()
        {
            // A pose drag in progress when the tool exits is recorded rather than left without an undo step.
            EndPoseDrag();
            m_MovedPoses.Clear();

            m_PickCandidates.Clear();
            m_PressCandidates.Clear();
            m_ShapeDragActive = false;
            m_ShapeDragStart = default;
            m_ShapeDragLastPosition = default;
        }

        #region Internal

        // The distance the picking control reports, in pixels: just under the editor's pick threshold (five pixels).
        // Any real handle within grab range reports a smaller distance and wins the click; anywhere else on a shape, the picker is nearest and takes it.
        private const float PickControlDistance = 4.9f;

        // The pick circle radius as a fraction of the screen-constant handle base size, roughly four pixels on screen at any zoom.
        private const float PickRadiusScale = 0.05f;

        // Picking turns off when the view ray is within about five degrees of lying in the editing plane (the value is the sine of that angle).
        private const float GrazingPickCutoff = 0.0872f;

        // How far (squared pixels) the cursor must move with the button held before the click becomes a shape drag.
        // Below it the gesture stays a pure click, so cycling clicks that wobble a pixel never nudge geometry.
        private const float ShapeDragThresholdSqr = 16f;

        // Control-id hint for the picking control.
        private static readonly int PickControlHint = "PhysicsAreaLayerPick".GetHashCode();

        #endregion
    }
}
