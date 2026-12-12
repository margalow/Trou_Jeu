using System.Collections.Generic;

using Unity.Collections;
using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Geometry editing: per-frame handle dispatch for pose, contour, and composite-layer editing, plus their commits.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        // Prompt once per editing context if the selection contains shared (asset-backed) geometry.
        // Choosing "Always Edit" turns off confirmSharedEdit (persisted), so the prompt stays away until the user re-enables it.
        // This runs inside OnToolGUI, which is part of the scene view's IMGUI repaint, where a modal dialog cannot open.
        // So the dialog is deferred to PromptSharedConsent (via delayCall) and this only marks the request Pending.
        // Every editing path treats anything other than Granted as "not yet", so no handles draw while Pending and the request is not re-queued each frame.
        private void ResolveSharedConsentIfNeeded()
        {
            if (s_SharedConsent != SharedConsent.Unknown)
                return;

            var anyShared = false;
            foreach (var obj in targets)
            {
                if (obj is not PhysicsArea area || !area || !area.isActiveAndEnabled)
                    continue;

                // Covers single-shape areas and multi-shape outlines (which have no single live shape).
                if (area.geometryAssetBase != null)
                {
                    anyShared = true;
                    break;
                }

                // A composite's layers each have their own, independent asset-or-local choice; see GetLayerAsset.
                // Every layer is scanned, not just the selected ones, since a later selection click can reach any of them without re-running this.
                if (area is PhysicsAreaComposite composite && AnyLayerAsset(composite))
                {
                    anyShared = true;
                    break;
                }
            }

            if (!anyShared)
                return;

            // "Confirm Asset Edit" off: edit shared geometry silently, no prompt.
            if (!confirmSharedEdit)
            {
                s_SharedConsent = SharedConsent.Granted;
                return;
            }

            // Defer the modal dialog out of the repaint pass; PromptSharedConsent resolves the request on the next editor tick.
            s_SharedConsent = SharedConsent.Pending;
            EditorApplication.delayCall += PromptSharedConsent;
        }

        // Show the shared-edit consent dialog outside the GUI pass and resolve the pending request.
        // Deferred from ResolveSharedConsentIfNeeded because a modal dialog cannot open during the scene view repaint.
        private void PromptSharedConsent()
        {
            // The tool may have been left (and possibly re-entered) before this deferred call ran.
            // Only act while the request is still pending and this is still the active tool, so a dialog never pops after the user has moved on.
            if (s_SharedConsent != SharedConsent.Pending || ToolManager.activeToolType != GetType())
                return;

            var edit = EditorDialog.DisplayDecisionDialogWithOptOut(
                "Edit Shared Geometry Asset(s)",
                "Some of the selected areas take their geometry from a shared asset. Editing a shared asset here changes every component that uses it.",
                "Edit",
                "Cancel",
                DialogOptOutDecisionType.ForThisUser,
                SharedConsentOptOutKey);

            if (edit)
            {
                s_SharedConsent = SharedConsent.Granted;

                // The dialog tracks its own "don't ask again" checkbox under a separate EditorPrefs key.
                // Fold that choice into the persisted confirmSharedEdit preference and erase the dialog's own record,
                // so Preferences stays the only place this setting lives, and re-enabling it there brings the dialog back.
                var optOutKey = DialogOptOutPrefsPrefix + SharedConsentOptOutKey;
                if (EditorPrefs.HasKey(optOutKey) && (DialogResult)EditorPrefs.GetInt(optOutKey) == DialogResult.DefaultAction)
                {
                    confirmSharedEdit = false;
                    PhysicsGeometryToolPreferences.SaveSettings(this);
                    PhysicsGeometryToolPreferences.RefreshConfirmSharedEdit();
                }
                EditorPrefs.DeleteKey(optOutKey);
            }
            else
            {
                // Cancel aborts editing entirely: leave the tool rather than dropping into local-only editing.
                s_SharedConsent = SharedConsent.Declined;
                ToolManager.RestorePreviousTool();
            }

            // Consent resolved outside the GUI pass, so repaint to draw (or stop drawing) handles for the new state.
            SceneView.RepaintAll();
        }

        // Which of the two "Geometry Editing" preferences applies, decided by where the geometry being edited is stored.
        // The same asset test the commit path uses, so the preference and the write destination can never disagree.
        private PhysicsGeometryEditTarget ResolveCenterEditTarget(bool hasAsset) => hasAsset ? assetGeometryEdit : localGeometryEdit;

        private PhysicsSceneHandleContext BuildContext(PhysicsArea area, PhysicsBody body)
        {
            var world = body.world;

            // An area contributing to a composite is edited on the composited output, so its handles ride the full composite chain (the composite's placement plus the Pose layer's offset), matching the proxy built the same way.
            // Otherwise use the area's own guarded relative transform (the one its shapes are built with) rather than
            // recomputing from the raw localToWorldMatrix: it ignores the out-of-plane scale and, crucially, returns
            // false instead of logging a NaN rotation when the transform is degenerate (a tiny in-plane scale, where
            // GetRelativeMatrix2D extracts a NaN relative rotation). The identity fallback keeps placement finite;
            // the contour entry paths bail before drawing on a degenerate transform, and primitives gate on a valid shape.
            // TryGetGeometryRelativeMatrix also covers a Composite-Mode pose (no body), the same resolver BuildProxyShapes
            // uses to build the proxy geometry this handle edits, so placement and the drag readback never disagree.
            // The out-of-plane depth reference for placing handles: a normal area uses its own object position.
            // A composite-owned area's shapes render at the composite body's depth, not its own object's, so on a non-XY plane the handles must use the composite's depth or they float off the shapes.
            var areaPosition = area.transform.position;
            if (TryGetOwningCompositeRelative(area, out var relative, out var compositeBody))
            {
                if (compositeBody.transformObject != null)
                    areaPosition = compositeBody.transformObject.position;
            }
            else
            {
                area.TryGetGeometryRelativeMatrix(out relative);
            }

            // Fold in the area's compound transformation so handles sit on the built shapes (which include it) and a drag reads back the base geometry.
            // The matrix before that fold is kept too: it is what maps the transformation's own space to body-local, so a center handle editing the transformation can bring its motion back.
            var transformationBase = relative;
            relative = area.transformation.ComposeWith(relative);

            return new PhysicsSceneHandleContext
            {
                body = body,
                areaPosition = areaPosition,
                plane = world.transformPlane,
                planeCustom = world.transformPlaneCustom,
                relativeMatrix = relative,
                transformationBaseMatrix = transformationBase,
                centerEditTarget = ResolveCenterEditTarget(area.geometryAssetBase != null),
                transformationDegrees = area.transformation.transform.rotation.degrees,
                selectedVertex = -1,
                windowCenterVertex = -1,
                gripEdgeVertex = -1,
                outlineDistance = s_EdgeWorldDistance,
                scaleRadius = area.scaleRadius,
                handleScale = handleScale,
                maxHandles = maxHandles,
                editingGizmoScale = editingGizmoScale,
                angleQuantizeDegrees = angleQuantizeDegrees,
                handleEdgeRange = handleEdgeRange,
                labelMode = labelMode,
                labelSpace = labelSpace,
                labelDigits = labelPrecision,
                labelColor = labelColor,
                labelBackgroundColor = labelBackgroundColor,
                handleIdleColor = handleIdleColor,
                centerColor = centerColor,
                handleHoverColor = handleHoverColor,
                addColor = addColor,
                deleteColor = deleteColor,
                invalidEditColor = invalidColor,
                editFillColor = editFillColor,
                zeroReferenceColor = zeroReferenceColor,
                currentAngleColor = currentAngleColor
            };
        }

        // The body an area's handles ride: its own, else the owning composite's (a composite-owned area edits on the composited output),
        // else its edit-world proxy body (a Composite-Mode pose's area referenced by no composite has no other body at all).
        private bool TryGetHandleBody(PhysicsArea area, out PhysicsBody body)
        {
            body = area.resolvedPose != null ? area.resolvedPose.body : default;
            if (body.isValid)
                return true;

            if (area.resolvedPose == null || !area.resolvedPose.compositeMode)
                return false;

            if (TryGetOwningCompositeRelative(area, out _, out body) && body.isValid)
                return true;

            foreach (var entry in m_Proxies)
            {
                if (entry.area == area && entry.proxyBody.isValid)
                {
                    body = entry.proxyBody;
                    return true;
                }
            }

            body = default;
            return false;
        }

        // The contour that stays active when the cursor's vertex query found none near: the one holding an inspector-selected vertex, so its pinned handle survives.
        // Returns -1 when no selected contour has a selected vertex, leaving the group with no active contour (and so no handles) until the cursor comes near.
        private static int ContourWithSelectedVertex(PhysicsArea area, List<int> selectedContours, int contourCount)
        {
            foreach (var index in selectedContours)
            {
                if (index >= 0 && index < contourCount && PhysicsActiveVertex.TryGetSelected(area, index, out _))
                    return index;
            }

            return -1;
        }

        // The matrix placing one contour's authored vertices into body-local space: the area's own relative matrix with that contour's placement folded in.
        // An index outside the group falls back to the area's matrix alone, which is what an unplaced contour would give anyway.
        private static Matrix4x4 ContourRelativeMatrix(ContourGroupGeometry group, int contourIndex, Matrix4x4 areaRelative) =>
            group != null && contourIndex >= 0 && contourIndex < group.contourCount
                ? areaRelative * PhysicsAreaComposite.PlacementMatrix(areaRelative, group[contourIndex].transformation)
                : areaRelative;

        // Body-local working copies of every contour in the group (area-local -> body-local via that contour's own placed relative matrix).
        // This is the space the handle methods and the dense-contour cursor test operate in.
        private static List<List<Vector2>> BuildBodyLocalContours(ContourGroupGeometry group, in PhysicsSceneHandleContext context)
        {
            var areaRelative = context.relativeMatrix;
            var working = new List<List<Vector2>>(group.contourCount);
            for (var c = 0; c < group.contourCount; c++)
            {
                var contour = group[c];
                var placed = ContourRelativeMatrix(group, c, areaRelative);

                var verts = new List<Vector2>(contour.vertexCount);
                for (var i = 0; i < contour.vertexCount; i++)
                    verts.Add(placed.MultiplyPoint3x4(contour[i]));
                working.Add(verts);
            }

            return working;
        }

        // Edit an outline's contour group in the scene.
        // The group (local or shared) is read into body-local working lists, the selected contours' handles run, and the whole group is rebuilt and committed.
        // Only the SELECTED contours (see the Picking partial) show handles at all; the rest are visible through the area's drawn output and select by clicking their outline.
        // Editor tooling may allocate, so the transient lists are fine.
        private void HandleContour(PhysicsAreaContour outline)
        {
            if (!TryGetHandleBody(outline, out var body))
                return;

            var group = outline.activeGeometry;
            if (group == null || group.contourCount == 0)
                return;

            // Skip a degenerate transform (e.g. scaled to near-zero): there is no finite relative transform to edit on.
            // Forcing one would draw meaningless handles; BuildContext would fall back to identity here.
            if (!outline.TryGetGeometryRelativeMatrix(out _))
                return;

            var selectedLayers = SelectedLayersFor(outline);
            if (selectedLayers == null || selectedLayers.Count == 0)
                return;

            var context = BuildContext(outline, body);

            // The area's own relative matrix, before any contour's placement: the space each contour's placement is stored in, and so the base a Transformation edit measures against.
            var areaRelative = context.relativeMatrix;

            // During a continuous drag of THIS outline, keep mutating the held working copy so the drag accumulates without committing.
            // Otherwise the cached body-local copies serve every idle event, rebuilt only when the geometry or placement actually changed.
            var dragActive = m_DragOutline == outline;
            var working = dragActive ? m_DragWorking : GetContourWorking(outline, context);

            // Past the Max Handles setting (summed across the whole group), only one contour shows handles (a bounded subset), matching the path's use of the same setting.
            // This stops the per-frame cost from scaling with the total vertex count.
            var totalVertices = 0;
            foreach (var contour in working)
                totalVertices += contour.Count;
            var dense = totalVertices > (maxHandles > 0 ? maxHandles : PhysicsSceneHandles.DenseContourVertexThreshold);

            // In dense mode the handle-bearing contour is the one being dragged, otherwise the selected contour nearest the cursor (from this event's vertex query).
            // One contour at most among several selected: the dense handle subset is a single shared cache, so it cannot serve two contours in one pass,
            // and arbitrating by cursor proximity is what keeps the per-frame cost from scaling with how many are selected at once.
            // A single selected contour has nothing to arbitrate: it is always active, so it never loses its handles just because the cursor moved away.
            // With several selected and the cursor near none of them, the contour holding an inspector-selected vertex stays active so its pinned handle survives; otherwise none is active and no handles show.
            var activeContour = -1;
            if (dense)
            {
                if (selectedLayers.Count == 1)
                    activeContour = selectedLayers[0];
                else
                {
                    activeContour = dragActive ? Mathf.Clamp(m_DragContourIndex, 0, working.Count - 1) : NearestContourFromHits(outline, 0, selectedLayers);
                    if (activeContour < 0 && !dragActive)
                        activeContour = ContourWithSelectedVertex(outline, selectedLayers, working.Count);
                }
            }

            var changed = false;
            var structural = false;
            var anyHovered = false;
            var placementEdited = false;
            var editedContour = -1;
            var vertexEdit = PhysicsSceneHandles.VertexEdit.None;
            for (var s = 0; s < selectedLayers.Count; s++)
            {
                var i = selectedLayers[s];
                if (i < 0 || i >= working.Count)
                    continue;

                var verts = working[i];

                // The vertex selected in this contour's inspector list draws larger, so it is clear which vertex an inspector tweak will change.
                // Grabbing a scene vertex handle records it back the other way, so the inspector row follows the scene.
                var contourContext = context;
                contourContext.selectedVertex = PhysicsActiveVertex.TryGetSelected(outline, i, out var selectedVertex) ? selectedVertex : -1;
                contourContext.windowCenterVertex = WindowCenterVertex(outline, 0, i);
                contourContext.gripEdgeVertex = NearestEdgeEnd(outline, 0, i);

                // This contour's own placement is the one a Transformation edit writes, so its stored angle is the one the gizmo shows,
                // its base is the area's relative matrix (the space that placement is stored in), and the handles' own space includes it.
                contourContext.relativeMatrix = ContourRelativeMatrix(group, i, areaRelative);
                contourContext.transformationBaseMatrix = areaRelative;
                contourContext.transformationDegrees = i < group.contourCount ? group[i].transformation.rotation.degrees : 0f;

                // The cached derived values serve idle events; a drag (this tool's or the picker's) leaves them null so everything follows the mutating copy.
                contourContext.cachedCentroid = dragActive ? null : CachedCentroid(outline, 0, i);
                contourContext.outlinePoints = dragActive ? null : CachedOutlinePoints(outline, 0, i, contourContext, closed: true);

                PhysicsSceneHandles.grabbedVertex = -1;
                var contourChanged = PhysicsSceneHandles.Contour(verts, contourContext, allowRemove: verts.Count > 3, index: i, dense: dense, active: !dense || i == activeContour, out var contourHovered, out var contourEdit, out var structureChanged, out var motion);
                if (PhysicsSceneHandles.grabbedVertex >= 0)
                    PhysicsActiveVertex.SetSelected(outline, i, PhysicsSceneHandles.grabbedVertex);

                anyHovered |= contourHovered;

                // A Transformation edit leaves the vertices alone, so it is cheap to recompute and commits every frame, exactly like a composite layer's.
                // The loop runs on regardless, so every other selected contour still reserves its handles' control ids and a live drag never loses the id it grabbed.
                if (motion.changed)
                {
                    CommitContourTransformation(outline, i, motion, areaRelative);
                    placementEdited = true;
                }

                if (!contourChanged)
                    continue;

                changed = true;
                editedContour = i;
                vertexEdit = contourEdit;

                // A vertex add/remove/winding-flip changes the count/order, which shifts control IDs.
                // Commit now and let the next frame redraw with the new layout.
                if (structureChanged)
                {
                    structural = true;
                    break;
                }
            }

            // The shape highlight is recorded here and applied at the end of the paint pass, matching the primitives (see OnToolGUI / ApplyHoverHighlight).
            if (anyHovered)
                RequestAreaHover(outline);

            // The placement commit rebuilt the proxy and dropped the cached working copies, so nothing below has anything left to do this pass.
            if (placementEdited)
                return;

            var dragging = GUIUtility.hotControl != 0;

            // Only a frame that might commit (or needs the invalid highlight) needs the area-local conversion, so an idle frame does none of it.
            if (!structural && !dragging && !dragActive)
                return;

            // A structural edit (add/remove/reverse) is a discrete click, not a drag: commit it immediately, with the full validation the commit demands.
            if (structural)
            {
                var edited = BuildAreaLocalContourGroup(working, group, areaRelative);
                if (AreContoursValid(edited))
                    CommitContourEdit(outline, edited);

                EndContourDrag();
                return;
            }

            // A continuous move/rotate sets the hot control.
            // Hold the working copy and defer the expensive commit (decomposition + shape/proxy rebuild + undo) until the drag ends.
            if (dragging)
            {
                if (changed && !dragActive)
                {
                    m_DragOutline = outline;
                    m_DragWorking = working;
                    m_DragContourIndex = activeContour;
                    m_DragValid = true;

                    // The drag now owns the cached lists; the next idle event after it ends rebuilds a fresh cache from the committed geometry.
                    DetachWorkingCache(outline, 0);
                }

                // Validity is tracked incrementally: a rigid motion preserves every distance, and a vertex move can only change its own adjacent edges.
                // A valid local edit on a Segments-output contour also patches the affected chain segments in place, so the real shapes follow the drag.
                if (changed)
                {
                    m_DragValid = vertexEdit.rigid || editedContour < 0 || IsVertexEditValid(working[editedContour], ContourRelativeMatrix(group, editedContour, areaRelative).inverse, vertexEdit, closed: true);
                    if (m_DragValid)
                        PatchContourSegments(outline, working, editedContour, vertexEdit);
                }

                // Held invalid: highlight the offending edges so it is clear why the drag will not take (the full conversion runs only in this shown-invalid state).
                if (!m_DragValid)
                    DrawInvalidContourEdges(working, BuildAreaLocalContourGroup(working, group, areaRelative), context);

                return;
            }

            // Not dragging, so a drag on this outline just ended: commit the held copy once.
            // Validity was tracked incrementally through the drag: only the edited vertices' edges can have changed, so a pre-existing too-close pair elsewhere in the authored data never discards the edit.
            // An invalid final position is not committed: the shapes resync from the authored state, snapping the display back.
            if (m_DragValid)
            {
                CommitContourEdit(outline, BuildAreaLocalContourGroup(working, group, areaRelative));
            }
            else
            {
                outline.ApplyGeometry();
                RebuildProxy(outline);
            }

            EndContourDrag();
        }

        // Build the area-local group (what the runtime stores and validates) from the edited body-local working copies.
        // Each contour goes back through its own placed matrix, and carries that placement over to the rebuilt contour, so a vertex edit never disturbs where the contour sits.
        private static ContourGroupGeometry BuildAreaLocalContourGroup(List<List<Vector2>> working, ContourGroupGeometry source, Matrix4x4 areaRelative)
        {
            var edited = new ContourGroupGeometry();
            for (var c = 0; c < working.Count; c++)
            {
                var verts = working[c];
                var contour = new ContourGeometry(verts.Count);

                if (source != null && c < source.contourCount)
                    contour.transformation = source[c].transformation;

                var inverse = ContourRelativeMatrix(source, c, areaRelative).inverse;
                for (var i = 0; i < verts.Count; i++)
                    contour.Add(inverse.MultiplyPoint3x4(verts[i]));

                edited.Add(contour);
            }

            return edited;
        }

        // Whether the engine can build shapes from every contour in the group: no two adjacent vertices closer than the minimum it accepts.
        // Contours are closed loops, so the wrap-around edge (last -> first) is checked as well as the interior ones.
        // PathGeometry exposes the public form of this shared minimum-distance rule.
        // A contour too short to produce anything is skipped rather than reported invalid, so it never blocks editing the rest of the group.
        private static bool AreContoursValid(ContourGroupGeometry group)
        {
            for (var c = 0; c < group.contourCount; c++)
            {
                var contour = group[c];
                var count = contour.vertexCount;

                if (count < 2)
                    continue;

                for (int i = 0, j = count - 1; i < count; j = i++)
                {
                    if (PathGeometry.AreTooClose(contour[j], contour[i]))
                        return false;
                }
            }

            return true;
        }

        // Validate only the edges an edit could have changed: the moved vertex (and its grip partner) against their immediate neighbors, in the authored space the commit rule uses.
        // A failing pair reports invalid exactly as the full check would; every other edge is untouched by construction, so nothing else needs re-checking.
        private static bool IsVertexEditValid(List<Vector2> working, Matrix4x4 inverse, PhysicsSceneHandles.VertexEdit edit, bool closed) =>
            IsVertexEditValid(working, v => (Vector2)inverse.MultiplyPoint3x4(v), edit, closed);

        private static bool IsVertexEditValid(List<Vector2> working, System.Func<Vector2, Vector2> toLocal, PhysicsSceneHandles.VertexEdit edit, bool closed)
        {
            var count = working.Count;
            if (edit.vertex < 0 || edit.vertex >= count || count < 2)
                return true;

            if (!EdgesAroundVertexValid(working, toLocal, edit.vertex, closed))
                return false;

            if (edit.pair)
            {
                var partner = edit.vertex == 0 ? count - 1 : edit.vertex - 1;
                if (!EdgesAroundVertexValid(working, toLocal, partner, closed))
                    return false;
            }

            return true;
        }

        private static bool EdgesAroundVertexValid(List<Vector2> working, System.Func<Vector2, Vector2> toLocal, int vertex, bool closed)
        {
            var count = working.Count;
            var local = toLocal(working[vertex]);

            var previous = vertex - 1;
            if (previous < 0)
                previous = closed ? count - 1 : -1;
            if (previous >= 0 && PathGeometry.AreTooClose(toLocal(working[previous]), local))
                return false;

            var next = vertex + 1;
            if (next >= count)
                next = closed ? 0 : -1;
            if (next >= 0 && PathGeometry.AreTooClose(local, toLocal(working[next])))
                return false;

            return true;
        }

        // The proxy mirror's shape list for one area, or an uncreated list when it has no proxy entry.
        private NativeList<PhysicsShape> ProxyShapesFor(PhysicsArea area)
        {
            foreach (var entry in m_Proxies)
                if (entry.area == area)
                    return entry.shapes;

            return default;
        }

        // Write one patched segment geometry into a shape, leaving everything else about it untouched.
        private static void PatchSegmentShape(PhysicsShape shape, in ChainSegmentGeometry geometry)
        {
            if (shape.isValid && shape.shapeType == PhysicsShape.ShapeType.ChainSegment)
                shape.chainSegmentGeometry = geometry;
        }

        // Patch the chain segments a moved path vertex touches, in place, on both the live shapes and the tool's proxy mirror.
        // Segment k spans vertices k and k+1; the moved vertex also rides two neighbors as their ghost, and the end segments carry reflected ghosts, all within the same neighborhood.
        // Anything that breaks the one-to-one mapping (welded vertices) patches nothing: the outline preview still tracks the drag, and the release commit rebuilds everything.
        private void PatchPathSegments(PhysicsAreaPath path, List<Vector2> working, PhysicsSceneHandles.VertexEdit edit)
        {
            if (edit.vertex < 0)
                return;

            var count = working.Count;
            if (count < 2 || path.shapeCount != count - 1)
                return;

            var proxyShapes = ProxyShapesFor(path);

            var first = (edit.pair ? edit.vertex - 1 : edit.vertex) - 2;
            var last = edit.vertex + 1;

            for (var k = first; k <= last; k++)
            {
                if (k < 0 || k > count - 2)
                    continue;

                var point1 = working[k];
                var point2 = working[k + 1];
                if (PathGeometry.AreTooClose(point1, point2))
                    continue;

                var geometry = new ChainSegmentGeometry
                {
                    segment = new SegmentGeometry { point1 = point1, point2 = point2 },
                    ghost1 = k > 0 ? working[k - 1] : working[0] * 2f - working[1],
                    ghost2 = k < count - 2 ? working[k + 2] : working[count - 1] * 2f - working[count - 2]
                };

                PatchSegmentShape(path[k], geometry);
                if (proxyShapes.IsCreated && k < proxyShapes.Length)
                    PatchSegmentShape(proxyShapes[k], geometry);
            }
        }

        // The contour counterpart: only a Segments-output contour has a one-to-one vertex-to-segment mapping to patch.
        // The shape list is ordered contour by contour, one segment per vertex of an unwelded closed contour; welding (or an open contour) breaks that, detected by the total count.
        private void PatchContourSegments(PhysicsAreaContour outline, List<List<Vector2>> working, int contourIndex, PhysicsSceneHandles.VertexEdit edit)
        {
            if (outline.output != PhysicsAreaContourBase.OutputType.Segments || edit.vertex < 0 || contourIndex < 0 || contourIndex >= working.Count)
                return;

            var total = 0;
            foreach (var verts in working)
                total += verts.Count;
            if (outline.shapeCount != total)
                return;

            var offset = 0;
            for (var c = 0; c < contourIndex; c++)
                offset += working[c].Count;

            var contour = working[contourIndex];
            var count = contour.Count;
            if (count < 3)
                return;

            var proxyShapes = ProxyShapesFor(outline);

            var first = (edit.pair ? edit.vertex - 1 : edit.vertex) - 2;
            var last = edit.vertex + 1;

            for (var k = first; k <= last; k++)
            {
                var index = ((k % count) + count) % count;
                var point1 = contour[index];
                var point2 = contour[(index + 1) % count];
                if (PathGeometry.AreTooClose(point1, point2))
                    continue;

                var geometry = new ChainSegmentGeometry
                {
                    segment = new SegmentGeometry { point1 = point1, point2 = point2 },
                    ghost1 = contour[(index - 1 + count) % count],
                    ghost2 = contour[(index + 2) % count]
                };

                PatchSegmentShape(outline[offset + index], geometry);
                if (proxyShapes.IsCreated && offset + index < proxyShapes.Length)
                    PatchSegmentShape(proxyShapes[offset + index], geometry);
            }
        }

        // Commit an edited group (one undo step) and rebuild the tool proxy.
        // Called once per discrete edit or once when a drag ends, never per drag frame.
        private void CommitContourEdit(PhysicsAreaContour outline, ContourGroupGeometry edited)
        {
            CommitContourGroup(outline, edited);
            RebuildProxy(outline);
        }

        // Folds a center handle's reported move or rotate into one contour's own placement.
        // The placement is part of the contour, so it commits where the vertices do: the shared group asset when one is assigned, otherwise the component's local group.
        // The contour is edited in place rather than through a rebuilt group, since nothing but its placement changes.
        private void CommitContourTransformation(PhysicsAreaContour outline, int contourIndex, in PhysicsCenterMotion motion, Matrix4x4 baseMatrix)
        {
            var group = outline.activeGeometry;
            if (group == null || contourIndex < 0 || contourIndex >= group.contourCount)
                return;

            var contour = group[contourIndex];
            var placement = PhysicsCenterMotion.Apply(contour.transformation, motion, baseMatrix);

            if (outline.geometryAssetBase is PhysicsGeometry<ContourGroupGeometry> asset && asset)
            {
                Undo.RecordObject(asset, "Edit Contour Transformation");
                contour.transformation = placement;
                EditorUtility.SetDirty(asset);
                asset.NotifyChanged();
            }
            else
            {
                Undo.RecordObject(outline, "Edit Contour Transformation");
                contour.transformation = placement;
                outline.ApplyGeometry();
            }

            RebuildProxy(outline);
        }

        // Draw each too-close edge of the held contour group, and its two vertices, in the invalid color.
        // The offending pairs are found with the same rule the commit uses, so the highlight matches exactly what is being rejected.
        private void DrawInvalidContourEdges(List<List<Vector2>> working, ContourGroupGeometry edited, in PhysicsSceneHandleContext context)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            using (new Handles.DrawingScope(context.invalidEditColor))
            {
                for (var c = 0; c < working.Count && c < edited.contourCount; c++)
                {
                    var verts = working[c];
                    var contour = edited[c];
                    var count = verts.Count;

                    for (int i = 0, j = count - 1; i < count; j = i++)
                    {
                        if (!PathGeometry.AreTooClose(contour[j], contour[i]))
                            continue;

                        var a = context.ToScenePosition(verts[j]);
                        var b = context.ToScenePosition(verts[i]);
                        Handles.DrawAAPolyLine(6f, a, b);
                        Handles.DotHandleCap(0, a, Quaternion.identity, context.HandleSize(a) * 0.5f, EventType.Repaint);
                        Handles.DotHandleCap(0, b, Quaternion.identity, context.HandleSize(b) * 0.5f, EventType.Repaint);
                    }
                }
            }
        }

        // Clear the held drag state.
        // Safe to call when no drag is active.
        private void EndContourDrag()
        {
            m_DragOutline = null;
            m_DragWorking = null;
            m_DragContourIndex = -1;
            m_DragValid = true;
        }

        // ── Path editing ────────────────────────────────────────────────────────────

        // Edit a path's vertex list in the scene.
        // The open-polyline handles run on a body-local working copy; each edit is validated against the engine's minimum-length rule and only committed when valid, so no invalid geometry ever reaches the engine.
        // While a vertex is dragged the working copy is held across events, so an attempted too-close position persists long enough to be drawn: the offending edge and its two vertices are shown in the invalid color, and nothing is committed until the drag returns to a valid position.
        // Editor tooling may allocate, so the transient lists are fine.
        private void HandlePath(PhysicsAreaPath path)
        {
            if (!TryGetHandleBody(path, out var body))
                return;

            var geometry = path.activeGeometry;
            if (geometry.vertexCount < 2)
                return;

            // Skip a degenerate transform (e.g. scaled to near-zero): there is no finite relative transform to edit on.
            if (!path.TryGetGeometryRelativeMatrix(out _))
                return;

            var context = BuildContext(path, body);

            // While dragging THIS path, reuse the held working copy so the attempted position survives to the repaint that draws it.
            // Otherwise the cached body-local copy serves every idle event, rebuilt only when the geometry or placement actually changed.
            var dragActive = m_DragPath == path;
            var working = dragActive ? m_DragPathWorking : GetPathWorking(path, context);

            // The vertex selected in the inspector's vertex list draws larger (a path is contour zero of its component).
            // Grabbing a scene vertex handle records it back the other way, so the inspector row follows the scene.
            context.selectedVertex = PhysicsActiveVertex.TryGetSelected(path, 0, out var selectedVertex) ? selectedVertex : -1;
            context.windowCenterVertex = WindowCenterVertex(path, 0, 0);
            context.gripEdgeVertex = NearestEdgeEnd(path, 0, 0);

            // The cached outline serves idle events; a drag (this tool's or the picker's) leaves it null so the drawing follows the mutating copy.
            context.outlinePoints = dragActive ? null : CachedOutlinePoints(path, 0, 0, context, closed: false);

            PhysicsSceneHandles.grabbedVertex = -1;
            var changed = PhysicsSceneHandles.Path(working, context, allowRemove: working.Count > 2, out var pathHovered, out var vertexEdit, out var structureChanged);
            if (PhysicsSceneHandles.grabbedVertex >= 0)
                PhysicsActiveVertex.SetSelected(path, 0, PhysicsSceneHandles.grabbedVertex);

            // The shape highlight is recorded here and applied at the end of the paint pass, matching the primitives (see OnToolGUI / ApplyHoverHighlight).
            if (pathHovered)
                RequestAreaHover(path);

            var inverse = context.relativeMatrix.inverse;

            // A vertex add/remove is a discrete click, not a held drag: commit it immediately when valid (with the full validation the commit demands), and never hold it.
            if (structureChanged)
            {
                var edited = BuildAreaLocalPath(working, inverse);
                if (PathGeometry.AreVerticesValid(edited))
                {
                    geometry.vertices = edited;
                    CommitPath(path, geometry);
                    RebuildProxy(path);
                }

                EndPathDrag();
                return;
            }

            // A move sets the hot control: hold the working copy so the attempted position (valid or not) persists across events.
            // A shape drag through the picker commits translations directly, so it must not hold a copy here: the handles rebuild from the committed geometry and follow the moving shape.
            var dragging = GUIUtility.hotControl != 0 && !m_ShapeDragActive;
            if (dragging)
            {
                // The drag takes ownership of the cached list; the next idle event after it ends rebuilds a fresh cache from the committed geometry.
                if (!dragActive)
                {
                    DetachWorkingCache(path, 0);
                    m_DragPathValid = true;
                }

                m_DragPath = path;
                m_DragPathWorking = working;

                // Validity is tracked incrementally: a rigid motion preserves every distance, and a vertex move can only change its own adjacent edges.
                // A valid local edit patches the affected chain segments in place (live and proxy), so the real shapes follow the drag at constant cost.
                // Nothing is committed until release; the authored data stays pre-drag, which is what makes the release a single clean undo step.
                if (changed)
                {
                    m_DragPathValid = vertexEdit.rigid || IsVertexEditValid(working, inverse, vertexEdit, closed: false);
                    if (m_DragPathValid)
                        PatchPathSegments(path, working, vertexEdit);
                }

                // Held invalid: draw the offending edge and its vertices in the invalid color and commit nothing.
                if (!m_DragPathValid)
                    DrawInvalidPathEdges(working, BuildAreaLocalPath(working, inverse), context);

                return;
            }

            // Not dragging: a drag on this path just ended, so commit the held copy once.
            // Validity was tracked incrementally through the drag: only the edited vertices' edges can have changed, so a pre-existing too-close pair elsewhere in the authored data never discards the edit.
            // An invalid final position is not committed: the shapes resync from the authored state, snapping the display back.
            if (dragActive)
            {
                if (m_DragPathValid)
                {
                    geometry.vertices = BuildAreaLocalPath(working, inverse);
                    CommitPath(path, geometry);
                    RebuildProxy(path);
                }
                else
                {
                    path.ApplyGeometry();
                    RebuildProxy(path);
                }

                EndPathDrag();
            }
        }

        // Convert the body-local working copy back to the area-local space the runtime stores and validates.
        private static Vector2[] BuildAreaLocalPath(List<Vector2> working, Matrix4x4 inverse)
        {
            var edited = new Vector2[working.Count];
            for (var i = 0; i < working.Count; i++)
                edited[i] = inverse.MultiplyPoint3x4(working[i]);

            return edited;
        }

        // Draw each too-close edge of the held path, and its two vertices, in the invalid color.
        // The offending pairs are found with the same rule the commit uses, so the highlight matches exactly what is being rejected.
        private void DrawInvalidPathEdges(List<Vector2> working, Vector2[] edited, in PhysicsSceneHandleContext context)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            using (new Handles.DrawingScope(context.invalidEditColor))
            {
                for (var i = 1; i < working.Count; i++)
                {
                    if (!PathGeometry.AreTooClose(edited[i - 1], edited[i]))
                        continue;

                    var a = context.ToScenePosition(working[i - 1]);
                    var b = context.ToScenePosition(working[i]);
                    Handles.DrawAAPolyLine(6f, a, b);
                    Handles.DotHandleCap(0, a, Quaternion.identity, context.HandleSize(a) * 0.5f, EventType.Repaint);
                    Handles.DotHandleCap(0, b, Quaternion.identity, context.HandleSize(b) * 0.5f, EventType.Repaint);
                }
            }
        }

        // Body-local working copy of a path's vertices: area-local -> (context.relativeMatrix, which folds in the compound transformation) -> body-local.
        private static List<Vector2> BuildBodyLocalPath(PathGeometry geometry, in PhysicsSceneHandleContext context)
        {
            var vertices = geometry.vertices;
            var working = new List<Vector2>(vertices?.Length ?? 0);
            if (vertices != null)
            {
                for (var i = 0; i < vertices.Length; i++)
                    working.Add(context.relativeMatrix.MultiplyPoint3x4(vertices[i]));
            }

            return working;
        }

        // Clear the held path drag state.
        // Safe to call when no drag is active.
        private void EndPathDrag()
        {
            m_DragPath = null;
            m_DragPathWorking = null;
            m_DragPathValid = true;
        }

        // ── Composite layer editing ─────────────────────────────────────────────────

        // The layer's own shape asset, if any.
        // Independent of the composite's OWN top-level asset (PhysicsAreaComposite.geometryAssetBase).
        // That is a separate, outer level of asset-or-local: a whole shared PhysicsAreaComposite.CompositeGeometry containing every layer.
        private static PhysicsAssetBase GetLayerAsset(PhysicsAreaComposite.CompositeLayer layer) => layer.geometryAsset;

        // Whether any of the composite's layers carries its own shared asset, so the shared-edit consent covers everything a selection click can reach.
        private static bool AnyLayerAsset(PhysicsAreaComposite composite)
        {
            var geometry = composite.activeGeometry;
            if (geometry == null)
                return false;

            for (var i = 0; i < geometry.layerCount; i++)
            {
                var layer = geometry[i];
                if (layer.layerKind != PhysicsAreaComposite.LayerKind.Pose && GetLayerAsset(layer) != null)
                    return true;
            }

            return false;
        }

        // Whether the composite has at least one layer the scene tool can edit: an ENABLED non-Pose layer whose own asset reference is not broken.
        internal static bool HasEditableLayer(PhysicsAreaComposite composite)
        {
            var geometry = composite.activeGeometry;
            if (geometry == null)
                return false;

            for (var i = 0; i < geometry.layerCount; i++)
            {
                var layer = geometry[i];
                if (layer.layerKind != PhysicsAreaComposite.LayerKind.Pose && layer.enabled && !PhysicsComponentEditor.IsBrokenAssetReference(GetLayerAsset(layer)))
                    return true;
            }

            return false;
        }

        // The layer's effective shape proxy: its own asset's value when assigned, else the local field.
        // Same bare-ternary asset-or-local resolution used throughout the package.
        // A non-shape asset has no single proxy to give, so it falls back to the invalid default local proxy.
        private static PhysicsShape.ShapeProxy ResolveLayerGeometry(PhysicsAreaComposite.CompositeLayer layer) =>
            layer.geometryAsset != null && layer.geometryAsset.TryGetShapeProxy(out var proxy) ? proxy : layer.geometry;

        // Edit the composite's SELECTED layers (see the Picking partial); each selected Geometry layer draws its own full handle set.
        // The authored layers are edited directly, never the merged composer output (which does not map 1:1 to layers).
        private void HandleComposite(PhysicsAreaComposite composite)
        {
            var body = composite.resolvedPose.body;
            if (!body.isValid)
                return;

            // Skip a degenerate transform (e.g. scaled to near-zero): there is no finite relative transform to edit on.
            if (!composite.TryGetRelativeMatrix(out var compositeRelative))
                return;

            // Fold in the composite's own compound transformation, matching its live/proxy build, so the layer handles sit on the drawn shapes.
            compositeRelative = composite.transformation.ComposeWith(compositeRelative);

            var geometry = composite.activeGeometry;
            var selectedLayers = SelectedLayersFor(composite);
            if (geometry == null || selectedLayers == null)
                return;

            for (var s = 0; s < selectedLayers.Count; s++)
            {
                var index = selectedLayers[s];
                if (index < 0 || index >= geometry.layerCount)
                    continue;

                var layer = geometry[index];

                // A Pose layer's geometry belongs to the referenced pose's own areas, not this composite; edit them by selecting the pose directly.
                // A disabled layer contributes nothing and is not scene-editable.
                // Neither is selectable, so these only defend against a stale selection (a layer disabled in the inspector while already selected here).
                if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose || !layer.enabled)
                    continue;

                // A broken asset reference has nothing to edit; the other selected layers still do.
                if (PhysicsComponentEditor.IsBrokenAssetReference(GetLayerAsset(layer)))
                    continue;

                // An asset-backed layer edits the same way a standalone area's asset-backed geometry does.
                // Only once ResolveSharedConsentIfNeeded has granted consent (it scans every layer's own asset).
                if (GetLayerAsset(layer) != null && s_SharedConsent != SharedConsent.Granted)
                    continue;

                var context = BuildContext(composite, body);

                // A layer's geometry is placed by the LAYER's own transformation, sitting inside the composite's, so that is the one a center handle edits.
                // Which preference applies is decided by the layer's own asset, not the composite's.
                // The layer paths pass compositeRelative as the base for that transformation, rather than the context's own (which is the composite's).
                context.centerEditTarget = ResolveCenterEditTarget(GetLayerAsset(layer) != null);

                // The layer's own transformation is the one a Transformation edit writes, so its stored angle is the one the gizmo shows,
                // and its base is the composite's relative matrix (the same base the layer commits pass to CommitLayerTransformation), not the composite's own.
                context.transformationDegrees = layer.transformation.transform.rotation.degrees;
                context.transformationBaseMatrix = compositeRelative;

                // The layer's number is the passive identity label at the hidden center; displayed 1-based, matching the inspector's layer cards.
                context.centerLabelPrefix = $"#{index + 1}";

                HandleCompositeGeometryLayer(composite, index, layer, context, compositeRelative);
            }
        }

        // A Geometry-kind layer (Circle/Capsule/Polygon) is cheap to recompute, so it commits every frame, exactly like a primitive.
        // The geometry is placed into body space by three hops: the layer's own scale, then its transform, then the composite's relative matrix.
        // This mirrors the build order in PhysicsAreaComposite (scale is applied in the geometry's own local space before any placement).
        // The same three hops, reversed, recover the authored value from an edit.
        private void HandleCompositeGeometryLayer(PhysicsAreaComposite composite, int index, PhysicsAreaComposite.CompositeLayer layer, in PhysicsSceneHandleContext context, Matrix4x4 compositeRelative)
        {
            // A scale of 0 or less collapses the geometry; there is nothing finite to edit, same as the degenerate-composite-transform skip in HandleComposite.
            if (layer.scale <= 0f)
                return;

            var proxy = ResolveLayerGeometry(layer);
            var scaleMatrix = Matrix4x4.Scale(new Vector3(layer.scale, layer.scale, 1f));

            // The layer's placement turns its geometry after the composite's scale when a rigid placement would skew it, matching the runtime build (see CompositeLayer.AddToComposer).
            var rigid = layer.transformation.transform;
            var placedAfterScale = PhysicsCompoundTransform.TryGetPlacementAfterScale(compositeRelative, rigid, out var placement);

            switch (proxy.shapeType)
            {
                case PhysicsShape.ShapeType.Circle:
                {
                    var scaled = proxy.circleGeometry.Transform(scaleMatrix, layer.scaleRadius);
                    if (!scaled.isValid)
                        break;

                    var geometry = (placedAfterScale ? scaled.Transform(placement, scaleRadius: false) : scaled.Transform(rigid)).Transform(compositeRelative, scaleRadius: true);
                    if (PhysicsSceneHandles.Circle(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                    {
                        var unplaced = geometry.InverseTransform(compositeRelative, scaleRadius: true);
                        var local = (placedAfterScale ? unplaced.InverseTransform(placement, scaleRadius: false) : unplaced.InverseTransform(rigid)).InverseTransform(scaleMatrix, layer.scaleRadius);
                        if (local.isValid)
                        {
                            layer.geometry = new PhysicsShape.ShapeProxy(local);
                            CommitCompositeLayer(composite, index, layer);
                            RebuildProxy(composite);
                        }
                    }

                    if (motion.changed)
                    {
                        CommitLayerTransformation(composite, index, layer, motion, compositeRelative);
                        RebuildProxy(composite);
                    }

                    if (hovered) RequestLayerHover(composite, index);
                    break;
                }

                case PhysicsShape.ShapeType.Capsule:
                {
                    var scaled = proxy.capsuleGeometry.Transform(scaleMatrix, layer.scaleRadius);
                    if (!scaled.isValid)
                        break;

                    var geometry = (placedAfterScale ? scaled.Transform(placement, scaleRadius: false) : scaled.Transform(rigid)).Transform(compositeRelative, scaleRadius: true);
                    if (PhysicsSceneHandles.Capsule(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                    {
                        var unplaced = geometry.InverseTransform(compositeRelative, scaleRadius: true);
                        var local = (placedAfterScale ? unplaced.InverseTransform(placement, scaleRadius: false) : unplaced.InverseTransform(rigid)).InverseTransform(scaleMatrix, layer.scaleRadius);
                        if (local.isValid)
                        {
                            layer.geometry = new PhysicsShape.ShapeProxy(local);
                            CommitCompositeLayer(composite, index, layer);
                            RebuildProxy(composite);
                        }
                    }

                    if (motion.changed)
                    {
                        CommitLayerTransformation(composite, index, layer, motion, compositeRelative);
                        RebuildProxy(composite);
                    }

                    if (hovered) RequestLayerHover(composite, index);
                    break;
                }

                case PhysicsShape.ShapeType.Polygon:
                {
                    var scaled = proxy.polygonGeometry.Transform(scaleMatrix, layer.scaleRadius);
                    if (!scaled.isValid)
                        break;

                    var geometry = (placedAfterScale ? scaled.Transform(placement, scaleRadius: false) : scaled.Transform(rigid)).Transform(compositeRelative, scaleRadius: true);
                    if (PhysicsSceneHandles.Polygon(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                    {
                        // The first InverseTransform recomputes the convex hull under the inverse composite matrix.
                        // Numerical precision in that recomputation can drop a vertex or invalidate the hull even though the scene-space edit was valid.
                        // Reject the commit unless the local result keeps the exact vertex count the scene-space edit produced.
                        var unplaced = geometry.InverseTransform(compositeRelative, scaleRadius: true);
                        var localGeometry = (placedAfterScale ? unplaced.InverseTransform(placement, scaleRadius: false) : unplaced.InverseTransform(rigid)).InverseTransform(scaleMatrix, layer.scaleRadius);
                        if (localGeometry.isValid && localGeometry.count == geometry.count)
                        {
                            layer.geometry = new PhysicsShape.ShapeProxy(localGeometry);
                            CommitCompositeLayer(composite, index, layer);
                            RebuildProxy(composite);
                        }
                    }

                    if (motion.changed)
                    {
                        CommitLayerTransformation(composite, index, layer, motion, compositeRelative);
                        RebuildProxy(composite);
                    }

                    if (hovered) RequestLayerHover(composite, index);
                    break;
                }
            }
        }

        // Writes one edited layer back into its source.
        // The layer's OWN asset (if any) is a nested, independent asset-or-local choice, one level in from the composite's own.
        // It takes priority.
        // When written it is the whole edit.
        // The layer's other fields (transform, composite arguments, the asset reference itself) never change during a handle edit.
        // So nothing else reaches composite.geometry[index] in that case.
        // Otherwise falls through to the composite's own shared asset (notifying every component using it), or its local field.
        // Mirrors the shared Commit<TGeometry> helper, but specialised.
        // The outer asset here is keyed by the whole PhysicsAreaComposite.CompositeGeometry, not by a single layer.
        private static void CommitCompositeLayer(PhysicsAreaComposite composite, int index, PhysicsAreaComposite.CompositeLayer layer)
        {
            if (TryCommitLayerAsset(layer))
                return;

            CommitLayerToComposite(composite, index, layer, "Edit Area Geometry");
        }

        // Folds a center handle's reported move or rotate into the active layer's own transformation.
        // A layer's transformation lives in the composite's geometry list, never in the layer's geometry asset, so this deliberately skips the layer-asset write CommitCompositeLayer starts with.
        private static void CommitLayerTransformation(PhysicsAreaComposite composite, int index, PhysicsAreaComposite.CompositeLayer layer, in PhysicsCenterMotion motion, Matrix4x4 baseMatrix)
        {
            layer.transformation = PhysicsCenterMotion.Apply(layer.transformation, motion, baseMatrix);

            CommitLayerToComposite(composite, index, layer, "Edit Layer Transformation");
        }

        // Writes a layer back into the composite's own geometry list, through the composite-geometry asset when one is assigned.
        private static void CommitLayerToComposite(PhysicsAreaComposite composite, int index, PhysicsAreaComposite.CompositeLayer layer, string undoName)
        {
            if (composite.geometryAssetBase is PhysicsGeometry<PhysicsAreaComposite.CompositeGeometry> asset && asset)
            {
                Undo.RecordObject(asset, undoName);
                composite.activeGeometry.WriteLayer(index, layer);
                EditorUtility.SetDirty(asset);
                asset.NotifyChanged();
            }
            else
            {
                Undo.RecordObject(composite, undoName);
                composite.activeGeometry.WriteLayer(index, layer);
                composite.ApplyGeometry();
            }
        }

        // Writes the layer's current geometry into its own asset when one is assigned, and reports whether it did.
        private static bool TryCommitLayerAsset(PhysicsAreaComposite.CompositeLayer layer)
        {
            var layerAsset = GetLayerAsset(layer);
            if (layerAsset == null)
                return false;

            return layer.geometry.shapeType switch
            {
                PhysicsShape.ShapeType.Circle => CommitAssetValue(layerAsset as PhysicsGeometry<CircleGeometry>, layer.geometry.circleGeometry),
                PhysicsShape.ShapeType.Capsule => CommitAssetValue(layerAsset as PhysicsGeometry<CapsuleGeometry>, layer.geometry.capsuleGeometry),
                PhysicsShape.ShapeType.Polygon => CommitAssetValue(layerAsset as PhysicsGeometry<PolygonGeometry>, layer.geometry.polygonGeometry),
                _ => false
            };
        }

        // Writes geometry into a typed geometry asset's value and notifies its subscribers.
        // Returns false (a no-op) for a null or type-mismatched asset, so the caller falls through to its non-asset write.
        private static bool CommitAssetValue<TGeometry>(PhysicsGeometry<TGeometry> asset, TGeometry geometry)
        {
            if (!asset)
                return false;

            Undo.RecordObject(asset, "Edit Area Geometry");
            asset.value = geometry;
            EditorUtility.SetDirty(asset);
            asset.NotifyChanged();
            return true;
        }

    }
}
