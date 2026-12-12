using System;
using System.Collections.Generic;

using Unity.Collections;
using Unity.Scripting.LifecycleManagement;
using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Single scene-view tool for editing any area's geometry.
    // It targets the abstract PhysicsArea so it serves every fixed-shape area component and the shape-switching PhysicsAreaPrimitive.
    // EditorTool matches the target type and its subclasses.
    // Dispatch is on the live shape type.
    // Edit mode, and during play only when the user has opted into play-mode area editing.
    // The `group` names the fold-out this tool sits in. Unity puts a component-targeting tool in a fold-out either way; without a group it falls back to labelling it by the target type.
    [EditorTool("Edit Physics Area", typeof(PhysicsArea), group = typeof(PhysicsCoreTools))]
    internal sealed partial class PhysicsAreaGeometryTool : EditorTool, IPhysicsGeometryToolSettings
    {
        // Static state the preferences page reads: whether this tool is active, and the live settings it binds to for live-apply.
        [AutoStaticsCleanup] internal static bool isActive { get; private set; }

        [AutoStaticsCleanup] internal static IPhysicsGeometryToolSettings activeSettings { get; private set; }

        // Exit immediately if play-mode area editing is switched off from the Preferences page while this tool is active mid-play.
        // Complements the [OnEnteringPlayMode] exit below, which only fires on the play-mode transition itself.
        static PhysicsAreaGeometryTool()
        {
            PhysicsPlayModeEditPrefs.Changed += () =>
            {
                if (isActive && !PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Area))
                    ToolManager.RestorePreviousTool();
            };
        }

        // Whether the tool is currently active with this area among its targets (so it is being edited in the scene through its edit-world proxy).
        // The inspector-side layer hint hides while this is true.
        internal static bool IsEditingArea(PhysicsArea area) =>
            area != null && isActive && activeSettings is PhysicsAreaGeometryTool tool && tool.HasProxy(area);

        internal static bool IsEditingComposite(PhysicsAreaComposite composite) => IsEditingArea(composite);

        // Consent before editing shared (asset-backed) geometry, because that changes every component using the asset.
        private enum SharedConsent { Unknown, Pending, Granted, Declined }

        // Tool-coloured copies of the edited shapes, drawn in the package edit world so the user's live shapes are never mutated for visualization.
        // One entry per selected area; areas sharing a body share its proxy body (reference-counted by PhysicsProxyWorld).
        // Reconciled against the current selection each frame, and torn down on deactivate / entering play (see ReconcileProxies / DestroyProxies).
        private struct ProxyEntry
        {
            public PhysicsArea area; // The selected area this proxy mirrors.
            public PhysicsBody sourceBody; // The live body whose proxy this area's shapes are built onto; invalid when isLoose.
            public PhysicsBody proxyBody; // The proxy body in the edit world: pooled (shared per sourceBody) or loose (isLoose).
            public bool isLoose; // True for a Composite-Mode pose's area, which has no live body to key a pooled proxy on.
            public bool isCompositeDriven; // True when this mirrors a composite-owned area onto its owning composite's body (built with the full composite chain), so the preview sits on the composited output. sourceBody is then the composite's body.
            public NativeList<PhysicsShape> shapes; // This area's proxy shapes (Persistent), rebuilt on a geometry edit.
            public NativeList<PhysicsShape> pickShapes; // A layered area's hidden per-layer pick shapes (Persistent), identity-stamped for the cursor query; uncreated otherwise.
            public NativeList<PhysicsShape> vertexShapes; // Hidden per-vertex query circles (Persistent) for areas with windowed vertex handles (contours, paths); uncreated otherwise.
            public NativeList<PhysicsShape> edgeShapes; // Hidden per-edge query segments (Persistent) for the same areas, resolving the edge grip and add-vertex previews; uncreated otherwise.
            public NativeList<PhysicsShape> outlineShapes; // Visible sharp-edge segments (Persistent) for a rounded polygon, so the vertex handles sit on drawn edges; uncreated otherwise.
            public List<int> selectedLayers; // The layer indices selected for editing (see the Picking partial); null for a non-layered area.
            public PhysicsAssetBase geometryAsset; // The geometry source last built from, so an inspector asset swap is detected and rebuilt (see RebuildStaleProxies).
            public Dictionary<int, (Vector2 min, Vector2 max)> contourBounds; // A contour group's own body-local bounds per contour, keyed by contour index; null for any other area kind.
        }

        // Re-arms the shared-edit prompt.
        // Called by the Physics Core preferences page reset (see PhysicsGeometryToolPreferences).
        internal static void ResetSharedConsent() => s_SharedConsent = SharedConsent.Unknown;

        // IPhysicsGeometryToolSettings - storage the preferences page reads/writes and persists.
        // No member carries an initializer: OnActivated fills them all via LoadSettings before any read, and the defaults live only in PhysicsGeometryToolPreferences.
        public bool confirmSharedEdit { get; set; }
        public PhysicsGeometryEditTarget localGeometryEdit { get; set; }
        public PhysicsGeometryEditTarget assetGeometryEdit { get; set; }
        public PhysicsGeometryEditSelection editShapeSelection { get; set; }
        public float handleScale { get; set; }
        public int maxHandles { get; set; }
        public float editingGizmoScale { get; set; }
        public float angleQuantizeDegrees { get; set; }
        public float handleEdgeRange { get; set; }
        public PhysicsSceneLabelMode labelMode { get; set; }
        public PhysicsSceneLabelSpace labelSpace { get; set; }
        public int labelPrecision { get; set; }
        public bool autoEdit { get; set; }
        public Color labelColor { get; set; }
        public Color labelBackgroundColor { get; set; }
        public Color lineColor { get; set; }
        public float highlightStrength { get; set; }
        public float dimmingStrength { get; set; }
        public Color handleIdleColor { get; set; }
        public Color centerColor { get; set; }
        public Color anchorColor { get; set; }
        public Color handleHoverColor { get; set; }
        public Color addColor { get; set; }
        public Color deleteColor { get; set; }
        public Color invalidColor { get; set; }
        public Color lowerLimitColor { get; set; }
        public Color upperLimitColor { get; set; }
        public Color editFillColor { get; set; }
        public Color zeroReferenceColor { get; set; }
        public Color currentAngleColor { get; set; }

        #region Overrides

        // Opts into Unity's grid snap system so Handles.Slider2D grid-snaps all move/vertex/edge handles when the user enables grid snap in the scene view.
        // Without this override the base returns false and EditorSnapSettings.gridSnapActive is never true for this tool.
        public override bool gridSnapEnabled => true;

        // The tool button is greyed out (unselectable) during play, since shapes ride the body then and in-scene editing is meaningless.
        // It is also unavailable unless at least one selected area is ENABLED and has hand-editable geometry.
        // The isActiveAndEnabled check matches OnToolGUI, which skips disabled areas.
        // Without it a disabled but editable area would light the button while the tool drew nothing for it.
        // This blocks selecting it; the [OnEnteringPlayMode] exit handles being active when Play starts.
        // A selection change to a single uneditable area while active needs no exit: OnToolGUI simply draws no handles for it.
        // A selection spanning several simulation worlds is never editable: the proxy world serves one world at a time.
        // Growing an already-active selection to span worlds DOES need its own exit, since every target still resolves individually; OnToolGUI checks the same condition itself.
        public override bool IsAvailable()
        {
            if (!PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Area))
                return false;

            if (PhysicsProxyWorld.SpansWorlds(targets))
                return false;

            return AnyTargetEditable();
        }

        // Whether any current target is editable right now, the same whole-selection decision IsAvailable makes.
        // OnToolGUI asks this too: the selection can lose its last editable area while the tool is already active, which IsAvailable (an entry decision) never re-polices.
        private bool AnyTargetEditable()
        {
            foreach (var obj in targets)
            {
                if (obj is PhysicsArea area && CanEditAreaGeometry(area))
                    return true;
            }

            return false;
        }

        // Whether the geometry tool can edit this one area right now.
        // This is the per-target decision behind IsAvailable, factored out so it can be tested directly (the tool's live targets come from the selection and cannot be set in a test).
        internal static bool CanEditAreaGeometry(PhysicsArea area)
        {
            if (!area || !area.isActiveAndEnabled || !area.supportsGeometryEditing)
                return false;

            // Editing needs somewhere to attach the shape and draw handles: with no resolved pose there is nothing to edit.
            // A normal pose needs a built body; a Composite-Mode pose has no body by design and is edited through its edit-world proxy shape instead (see OnToolGUI), so it stays editable.
            if (area.resolvedPose == null || (!area.resolvedPose.body.isValid && !area.resolvedPose.compositeMode))
                return false;

            // A composite is editable while any of its layers is: only a Geometry layer has geometry to edit here.
            // A Pose layer defers to the referenced pose, so it offers no handles of its own; edit that object directly instead.
            // Without this the button would light up for a composite made only of Pose layers yet draw nothing.
            if (area is PhysicsAreaComposite composite)
                return HasEditableLayer(composite);

            // A broken geometry asset has nothing to edit, so the tool would enter and draw nothing; keep the button unavailable for that area.
            return !PhysicsComponentEditor.IsBrokenAssetReference(area.geometryAssetBase);
        }

        public override GUIContent toolbarIcon
        {
            get
            {
                // Retry until the asset is loadable (the icon may be requested before the AssetDatabase has imported it on a fresh open/compile).
                if (m_Icon == null || m_Icon.image == null)
                    m_Icon = new GUIContent(
                        PhysicsEditorIcons.Load(PhysicsIcons.ToolIconPath + "ToolAreaGeometry.png"),
                        L10n.Tr("Edit Physics Area geometry"));
                return m_Icon;
            }
        }

        public override void OnActivated()
        {
            // Re-arm the shared-edit prompt each time the tool is entered.
            s_SharedConsent = SharedConsent.Unknown;

            // No drag can be in flight on entry.
            EndContourDrag();
            EndPathDrag();

            // Re-snapshot the transform plane on the next OnToolGUI.
            m_HasPlaneSnapshot = false;

            // Load persisted settings (from the preferences page, see PhysicsGeometryToolPreferences).
            // Publish ourselves so the page can live-apply edits to us while active.
            PhysicsGeometryToolPreferences.LoadSettings(this);
            activeSettings = this;
            isActive = true;

            // Rebuild the proxies after an undo/redo: it restores the geometry but does not re-run the edit path that rebuilds them.
            // OnToolGUI only re-syncs proxy poses and colors, not their shapes.
            m_RebuildProxiesPending = false;
            m_PendingProxyRebuilds.Clear();
            m_ExitPending = false;
            Undo.undoRedoPerformed += OnUndoRedoPerformed;

            // Also rebuild after an external in-place edit (e.g. reversing a contour winding in the inspector, or editing the shared geometry asset).
            // That updates live shapes via OnValidate / the asset Changed event but never calls RebuildProxy.
            // It is neither an undo nor an asset-reference swap.
            ObjectChangeEvents.changesPublished += OnChangesPublished;

            // Edit-mode only: a static [OnEnteringPlayMode] hook (below), gated on isActive, leaves the tool when entering Play.
            // That avoids lingering as a no-op with the draw override applied (see OnToolGUI's isPlaying guard).

            // The areas don't observe the world transform plane, so it may have changed since their shapes were last built (while this tool was inactive).
            // That leaves the live shapes built against the old plane; re-resolve geometry on entry so they sit under the proxies correctly.
            // The tool-coloured proxies themselves are built lazily by the first OnToolGUI (see ReconcileProxies).
            RebuildLiveGeometry();

            // A fresh session starts its click-cycling from scratch.
            ResetPickState();

            SceneView.RepaintAll();
        }

        public override void OnWillBeDeactivated()
        {
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            ObjectChangeEvents.changesPublished -= OnChangesPublished;

            // Drop any in-flight drag (uncommitted, so the live geometry is unchanged).
            EndContourDrag();
            EndPathDrag();

            DestroyProxies();

            ResetPickState();

            isActive = false;
            activeSettings = null;

            SceneView.RepaintAll();
        }

        // Always exit the tool on a play-mode transition, entering or leaving, even when play-mode edits are allowed.
        // An edit session that straddles the transition leaves redundant edit state and lets the drawn shapes drift out of sync with the live ones.
        // The user can re-enter the tool afterwards; editing during play stays available (IsAvailable / OnToolGUI honor the preference).
        // RestorePreviousTool triggers OnWillBeDeactivated, which restores the configured shapes.
        // Asked of the tool manager, not the isActive flag: the statics cleanup can reset that flag before this hook runs on the same transition, which would silently skip the exit.
        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeTransition()
        {
            if (ToolManager.activeToolType == typeof(PhysicsAreaGeometryTool))
                ToolManager.RestorePreviousTool();
        }

        public override void OnToolGUI(EditorWindow window)
        {
            // Edit-mode only, unless play-mode area editing is on: during play the shape rides the body, so in-scene editing is meaningless otherwise.
            if (!PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Area))
                return;

            // IsAvailable only blocks ENTERING the tool on a spanning selection; growing an already-active selection to span worlds needs its own exit here,
            // since every target still resolves its own pose and body fine on its own and would otherwise keep drawing handles regardless.
            if (PhysicsProxyWorld.SpansWorlds(targets))
                return;

            // The selection can lose its last editable area while the tool is active (a composite's only enabled layer toggled off).
            // The tool then exits rather than lingering with its proxies mirroring output it cannot edit; deferred, since switching tools mid-GUI-pass breaks the pass.
            if (!AnyTargetEditable())
            {
                if (!m_ExitPending)
                {
                    m_ExitPending = true;
                    EditorApplication.delayCall += ToolManager.RestorePreviousTool;
                }

                return;
            }

            // Repaint on mouse-move so the per-handle hover highlight tracks the cursor live.
            if (Event.current.type == EventType.MouseMove)
                window.Repaint();

            // Repaint on a reveal-key change so the center gizmos, delete arming, and the floating add-vertex handle appear and hide without waiting for the next mouse move.
            if (Event.current.type is EventType.KeyDown or EventType.KeyUp
                && Event.current.keyCode is KeyCode.LeftShift or KeyCode.RightShift or KeyCode.LeftCommand or KeyCode.RightCommand)
                window.Repaint();

            // The shape highlight follows the handle's own hover tint, which is decided when the view actually paints.
            // The hover answer (the nearest control) is being rebuilt during other events and reads wrongly mid-pass, so acting on it then flashes shapes whose handles are nowhere near the cursor.
            // Each pass only RECORDS what the handlers report (cleared here); the colors are applied once, at the end of the paint pass (see ApplyHoverHighlight).
            var isRepaint = Event.current.type == EventType.Repaint;
            m_FrameHoverArea = null;
            m_FrameHoverLayers.Clear();

            // A live plane switch rebuilds the targets so drawn shapes follow the new plane.
            // Handles already rebuild from the live plane each frame.
            RebuildTargetsIfPlaneChanged();

            // Match the proxy set to the current selection, keeping each proxy body on its source body's pose (the object can be moved mid-edit).
            // Reset every proxy to its idle color; the hovered area's proxy is highlighted from that color below.
            ReconcileProxies();

            // After an undo/redo the geometry was restored but the proxies were not rebuilt; do it now.
            // Membership is reconciled just above, so every remaining entry has a valid area and current geometry.
            if (m_RebuildProxiesPending)
            {
                RebuildAllProxies();
                m_RebuildProxiesPending = false;
            }

            // An inspector swap of the geometry source (a different asset, or asset <-> local) updates live shapes but never calls RebuildProxy.
            // Rebuild any proxy whose assigned asset changed.
            RebuildStaleProxies();

            // An area whose live shapes rebuilt outside this tool (a composite recomposing under a watched sprite change, a layer toggle) re-mirrors here.
            // The tool's own commits never reach this list: RebuildProxy clears its area's entry, having just rebuilt from the same geometry.
            // Backwards, because RebuildProxy removes the entry it consumes.
            for (var i = m_PendingProxyRebuilds.Count - 1; i >= 0; i--)
            {
                var pendingArea = m_PendingProxyRebuilds[i];
                if (pendingArea && HasProxy(pendingArea))
                    RebuildProxy(pendingArea);
            }

            m_PendingProxyRebuilds.Clear();

            SyncProxyPoses();

            // One-time consent before any shared (asset-backed) geometry is editable this activation.
            ResolveSharedConsentIfNeeded();

            // The cursor queries over the hidden vertex and edge shapes: one broadphase overlap each, answering which vertices, edges and contours are near the cursor.
            // The dense handle windows, the active-contour choice, the edge grip and the add-vertex previews all read these results during the dispatch below.
            CollectCursorQueries();

            // The cursor query over the hidden pick shapes: registers the picking control, applies a selection click, and records the hover preview.
            // Runs before the handle dispatch below so a Layout pass carries the picking control alongside the handles it competes with.
            HandlePicking();

            // The floating add-vertex handles (reveal-key gated inside): one click handle per area at the closest selected edge near the cursor.
            HandleVertexAdd();

            foreach (var obj in targets)
            {
                // The same per-area rule the toolbar button uses (see CanEditAreaGeometry), so an area that offers no editing never draws handles.
                // A sprite area is the one that makes this visible: its geometry is derived, so without this it falls through to the single-shape path below and draws handles for one piece of the decomposition.
                if (obj is not PhysicsArea area || !area.isActiveAndEnabled || area.resolvedPose == null || !area.supportsGeometryEditing)
                    continue;

                // Shared (asset-backed) geometry only edits once the user has consented.
                // Otherwise no handles are drawn for it (better than handles that can't commit).
                // Local edits freely.
                var shared = area.geometryAssetBase != null;
                if (shared && s_SharedConsent != SharedConsent.Granted)
                    continue;

                // Outline areas build many shapes from a contour group and have no single live shape;
                // they edit the contour data directly.
                if (area is PhysicsAreaContour outline)
                {
                    HandleContour(outline);
                    continue;
                }

                // A composite has no single live shape either (its layers merge into many).
                // Edit whichever layer is open in the inspector directly, the same authored-data approach as the outline above.
                if (area is PhysicsAreaComposite composite)
                {
                    HandleComposite(composite);
                    continue;
                }

                // A path builds many chain-segment shapes from a vertex list and has no single live shape; edit the vertex list directly, like the contour above.
                if (area is PhysicsAreaPath path)
                {
                    HandlePath(path);
                    continue;
                }

                var shape = area.shape;
                PhysicsBody handleBody;
                if (shape.isValid)
                {
                    handleBody = shape.body;
                }
                else if (area.resolvedPose != null && area.resolvedPose.compositeMode && TryGetProxyShape(area, out shape, out handleBody))
                {
                    // A Composite-Mode pose's area builds no live shape (its pose has no body).
                    // Edit its authored geometry through the edit-world proxy shape instead.
                    // The proxy is built from the same GenerateShapes path with the area's own relative transform, so it matches a live shape exactly.
                }
                else
                {
                    continue;
                }

                var context = BuildContext(area, handleBody);

                switch (shape.shapeType)
                {
                    case PhysicsShape.ShapeType.Circle:
                    {
                        var geometry = shape.circleGeometry;
                        // isValid gates the write: an edit that would be invalid is simply not committed.
                        if (PhysicsSceneHandles.Circle(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                        {
                            CommitCircle(area, geometry.InverseTransform(context.relativeMatrix, context.scaleRadius));
                            RebuildProxy(area);
                        }

                        if (motion.changed)
                        {
                            CommitTransformation(area, motion, context.transformationBaseMatrix);
                            RebuildProxy(area);
                        }

                        if (hovered) RequestAreaHover(area);
                        break;
                    }

                    case PhysicsShape.ShapeType.Capsule:
                    {
                        var geometry = shape.capsuleGeometry;
                        if (PhysicsSceneHandles.Capsule(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                        {
                            CommitCapsule(area, geometry.InverseTransform(context.relativeMatrix, context.scaleRadius));
                            RebuildProxy(area);
                        }

                        if (motion.changed)
                        {
                            CommitTransformation(area, motion, context.transformationBaseMatrix);
                            RebuildProxy(area);
                        }

                        if (hovered) RequestAreaHover(area);
                        break;
                    }

                    case PhysicsShape.ShapeType.Segment:
                    {
                        var geometry = shape.segmentGeometry;
                        // SegmentGeometry.InverseTransform(Matrix4x4) inverts internally; no radius scaling.
                        if (PhysicsSceneHandles.Segment(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                        {
                            CommitSegment(area, geometry.InverseTransform(context.relativeMatrix));
                            RebuildProxy(area);
                        }

                        if (motion.changed)
                        {
                            CommitTransformation(area, motion, context.transformationBaseMatrix);
                            RebuildProxy(area);
                        }

                        if (hovered) RequestAreaHover(area);
                        break;
                    }

                    case PhysicsShape.ShapeType.ChainSegment:
                    {
                        var geometry = shape.chainSegmentGeometry;
                        if (PhysicsSceneHandles.ChainSegment(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                        {
                            CommitChainSegment(area, geometry.InverseTransform(context.relativeMatrix));
                            RebuildProxy(area);
                        }

                        if (motion.changed)
                        {
                            CommitTransformation(area, motion, context.transformationBaseMatrix);
                            RebuildProxy(area);
                        }

                        if (hovered) RequestAreaHover(area);
                        break;
                    }

                    case PhysicsShape.ShapeType.Polygon:
                    {
                        var geometry = shape.polygonGeometry;
                        // Polygon validity (convexity, vertex count) is enforced inside the handle method;
                        // it only reports changed when the result is valid.
                        if (PhysicsSceneHandles.Polygon(ref geometry, context, out var hovered, out var motion) && geometry.isValid)
                        {
                            // InverseTransform recomputes the polygon's convex hull under the inverse matrix.
                            // Numerical precision in that recomputation can drop a vertex or invalidate the hull even though the scene-space edit was valid.
                            // Reject the commit unless the local result keeps the exact vertex count the scene-space edit produced.
                            var localGeometry = geometry.InverseTransform(context.relativeMatrix, context.scaleRadius);
                            if (localGeometry.isValid && localGeometry.count == geometry.count)
                            {
                                CommitPolygon(area, localGeometry);
                                RebuildProxy(area);
                            }
                        }

                        if (motion.changed)
                        {
                            CommitTransformation(area, motion, context.transformationBaseMatrix);
                            RebuildProxy(area);
                        }

                        if (hovered) RequestAreaHover(area);
                        break;
                    }
                }
            }

            // Apply the hover state recorded above, once per paint, from the settled hover answer (see ApplyHoverHighlight).
            if (isRepaint)
                ApplyHoverHighlight();

            // Keep the scene view ticking so gizmos refresh smoothly while editing.
            EditorApplication.QueuePlayerLoopUpdate();
        }

        #endregion

        #region Internal

        private GUIContent m_Icon;

        // Re-armed on each activation; whether we prompt at all is controlled by confirmSharedEdit.
        [AutoStaticsCleanup] private static SharedConsent s_SharedConsent;

        // Key EditorDialog persists the shared-consent dialog's "don't ask again" checkbox under, prefixed the same
        // way EditorDialog itself prefixes every opt-out key; that prefix is internal to EditorDialog so it is
        // reproduced here rather than referenced.
        private const string SharedConsentOptOutKey = "PhysicsAreaGeometryTool.ConfirmSharedEdit";
        private const string DialogOptOutPrefsPrefix = "DialogOptOut.";

        // The world transform plane is not observed by the area components.
        // A plane change in edit mode leaves the live shapes built against the previous plane.
        // A snapshot is taken per activation and targets are rebuilt when it changes (see RebuildTargetsIfPlaneChanged).
        private bool m_HasPlaneSnapshot;
        private PhysicsWorld.TransformPlane m_LastPlane;
        private PhysicsWorld.TransformPlaneCustom m_LastPlaneCustom;

        // One ProxyEntry per selected area; see ProxyEntry above for what each field holds.
        private readonly List<ProxyEntry> m_Proxies = new();

        // Set by the undo/redo callback; the next OnToolGUI rebuilds every proxy's shapes from the restored geometry.
        // Undo restores the geometry but never calls RebuildProxy (unlike an edit), so without this the tool-coloured proxies would keep the pre-undo shapes.
        private bool m_RebuildProxiesPending;

        // Areas whose live shapes rebuilt outside this tool (a composite recomposing because a watched sprite area changed, a layer toggled in the inspector).
        // Each gets its proxy rebuilt on the next OnToolGUI; the tool's own commits clear their area's entry inside RebuildProxy, having just rebuilt from the same geometry.
        private readonly List<PhysicsArea> m_PendingProxyRebuilds = new();

        // The cached handler the proxied areas' shape events subscribe, so unsubscribing removes the same delegate.
        private Action<PhysicsArea> m_OnAreaShapesChangedHandler;

        // Set once the tool has scheduled its own exit (the selection lost its last editable area); further GUI events must not schedule another.
        private bool m_ExitPending;

        // The hover-highlight state machine (see ApplyHoverHighlight for why colors are written only on a state change).
        // Frame fields: what the handlers and the pick preview recorded on this pass. Applied fields: what is actually lit.
        // The flush countdown repaints until the engine's one-paint-late display shows a write; the stale flag forces a full rewrite after an outside color change.
        private PhysicsArea m_FrameHoverArea;
        private PhysicsArea m_AppliedHoverArea;
        private readonly List<(PhysicsArea area, int layerIndex)> m_FrameHoverLayers = new();
        private readonly List<(PhysicsArea area, int layerIndex)> m_AppliedHoverLayers = new();
        private int m_HoverFlushTicks;
        private bool m_ProxyColorsStale;

        // The pickable layers under the cursor this event, sorted into the cycle order Single mode steps through (seeded by the current selection).
        private readonly List<PhysicsAreaPickSelection.Candidate> m_PickCandidates = new();

        // The shape drag a held pick click becomes past the movement threshold: where it started on screen, and the cursor's last plane position the per-event delta runs from.
        // The press snapshot holds what the mouse-down landed on; a release without a drag selects from it, a drag consults it to decide whether to select first.
        private bool m_ShapeDragActive;
        private Vector2 m_ShapeDragStart;
        private Vector2 m_ShapeDragLastPosition;
        private readonly List<PhysicsAreaPickSelection.Candidate> m_PressCandidates = new();

        // Commit-on-release state for contour editing.
        // A continuous drag would otherwise re-decompose the whole group, rebuild live shapes and proxy, and take an undo step every frame.
        // That is unusable on a large contour, so the drag mutates a held body-local working copy and draws the moving outline live.
        // The expensive commit (one decomposition + shape/proxy rebuild + one undo step) happens once when the drag ends.
        // Field m_DragOutline is the outline being dragged (null when idle).
        private PhysicsAreaContour m_DragOutline;
        private List<List<Vector2>> m_DragWorking;
        private int m_DragContourIndex = -1;

        // Whether the held drag state is currently valid, tracked incrementally per changed event (see IsVertexEditValid).
        // Only changed events re-evaluate it, so the invalid highlight persists across the repaints between them.
        private bool m_DragValid = true;
        private bool m_DragPathValid = true;

        // Held working copy of a path being dragged, so the attempted (possibly invalid) position persists across events and can be drawn.
        // Valid states commit as the drag moves; an invalid state is held and drawn in the invalid color but never committed.
        // Field m_DragPath is the path being dragged (null when idle).
        private PhysicsAreaPath m_DragPath;
        private List<Vector2> m_DragPathWorking;

        #endregion
    }
}
