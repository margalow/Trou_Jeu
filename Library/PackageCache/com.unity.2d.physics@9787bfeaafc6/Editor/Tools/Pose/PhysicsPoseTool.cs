using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Scene-view tool for moving and rotating a body's own pose, as opposed to editing geometry inside the body.
    // It targets PhysicsPose directly, so it is offered for any selected pose, including one on a parent whose areas live on children.
    // A button in the Tools overlay is the only way in; there is no keyboard shortcut, so nothing of Unity's is shadowed.
    // Shares the geometry tool's group so both sit in one named fold-out rather than each getting its own, labelled by target type.
    [EditorTool("Edit Physics Pose", typeof(PhysicsPose), group = typeof(PhysicsCoreTools))]
    internal sealed partial class PhysicsPoseTool : EditorTool
    {
        // Static state the preferences page reads: whether this tool is active, and the live settings it binds to for live-apply.
        [AutoStaticsCleanup] internal static bool isActive { get; private set; }

        // Matches the same pattern as PhysicsAreaGeometryTool.activeSettings.
        [AutoStaticsCleanup] internal static IPhysicsGeometryToolSettings activeSettings { get; private set; }

        // Exit immediately if play-mode pose editing is switched off from the Preferences page while this tool is active mid-play.
        // Complements the [OnEnteringPlayMode] exit below, which only fires on the play-mode transition itself.
        static PhysicsPoseTool()
        {
            PhysicsPlayModeEditPrefs.Changed += () =>
            {
                if (isActive && !PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Pose))
                    ToolManager.RestorePreviousTool();
            };
        }

        #region Overrides

        // Opts into Unity's grid snap system so the move handle grid-snaps when the user enables grid snap in the scene view.
        public override bool gridSnapEnabled => true;

        // The tool button grays out (unselectable) during play unless play-mode pose editing is on: dragging then teleports a simulating body, which is rarely what is wanted.
        // It is also unavailable unless at least one selected pose is enabled and has a live body to move.
        // A selection spanning several simulation worlds is never editable: the proxy world serves one world at a time.
        // Growing an already-active selection to span worlds needs its own exit too, since every target still resolves individually; OnToolGUI checks the same condition itself.
        public override bool IsAvailable()
        {
            if (!PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Pose))
                return false;

            if (PhysicsProxyWorld.SpansWorlds(targets))
                return false;

            foreach (var obj in targets)
            {
                if (obj is PhysicsPose pose && CanEditPose(pose))
                    return true;
            }

            return false;
        }

        // Whether this tool can edit one pose right now.
        // A Composite Mode pose has no body of its own, but it still has a Transform to move and a composite that shows the result, so it stays editable.
        // Factored out so it can be tested directly, since the tool's live targets come from the selection and cannot be set in a test.
        internal static bool CanEditPose(PhysicsPose pose) => pose && pose.isActiveAndEnabled && (pose.body.isValid || pose.compositeMode);

        public override GUIContent toolbarIcon
        {
            get
            {
                // Retry until the asset is loadable (the icon may be requested before the AssetDatabase has imported it on a fresh open/compile).
                if (m_Icon == null || m_Icon.image == null)
                    m_Icon = new GUIContent(
                        PhysicsEditorIcons.Load(PhysicsIcons.ToolIconPath + "ToolPose.png"),
                        L10n.Tr("Edit Physics Pose"));
                return m_Icon;
            }
        }

        public override void OnActivated()
        {
            // Pick up the current Handle Size, colors and label mode from the shared preferences page.
            PhysicsGeometryToolPreferences.LoadSettings(m_Settings);

            m_DragTarget = null;
            isActive = true;
            activeSettings = m_Settings;

            // A drag records the Unity Transform, but the live body pose is written directly and is not serialized.
            // After undo/redo restores the Transform, the body has to be re-seeded from it (see OnUndoRedoPerformed).
            Undo.undoRedoPerformed += OnUndoRedoPerformed;

            SceneView.RepaintAll();
        }

        public override void OnWillBeDeactivated()
        {
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;

            DeselectAll();
            DestroyStandIns();

            // Drop any in-flight drag; the pose stays where the drag left it, without a trailing undo step.
            m_DragTarget = null;

            isActive = false;
            activeSettings = null;

            SceneView.RepaintAll();
        }

        // Re-seed each selected pose's body from its Unity Transform after an undo or redo.
        // A no-op for undos that did not move a Transform, since the body already matches it.
        private void OnUndoRedoPerformed()
        {
            foreach (var obj in targets)
            {
                if (obj is PhysicsPose pose && pose.body.isValid)
                    pose.ApplyDefinition();
            }

            SceneView.RepaintAll();
        }

        // Always exit on a play-mode transition, entering or leaving, so an edit session never straddles it.
        // Asked of the tool manager, not the isActive flag: the statics cleanup can reset that flag before this hook runs on the same transition, which would silently skip the exit.
        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeTransition()
        {
            if (ToolManager.activeToolType == typeof(PhysicsPoseTool))
                ToolManager.RestorePreviousTool();
        }

        public override void OnToolGUI(EditorWindow window)
        {
            // During play a drag teleports a simulating body, so the handles only appear once the user has opted into it.
            if (!PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Pose))
                return;

            // IsAvailable only blocks ENTERING the tool on a spanning selection; growing an already-active selection to span worlds needs its own exit here,
            // since every target still resolves its own body fine on its own and would otherwise keep drawing handles regardless.
            if (PhysicsProxyWorld.SpansWorlds(targets))
                return;

            // Repaint on mouse-move so the per-handle hover highlight tracks the cursor live.
            if (Event.current.type == EventType.MouseMove)
                window.Repaint();

            // Capture the event type before any handle slider runs (a slider's Use() flips the type to Used).
            var evtType = Event.current.type;

            // The target set changes as the user selects other objects, so the previous pass's selection is undone before this pass builds its own.
            DeselectAll();

            foreach (var obj in targets)
            {
                if (obj is not PhysicsPose pose || !CanEditPose(pose))
                    continue;

                // A Composite Mode pose has no body, so a loose stand-in body in the edit world carries the handle's frame instead.
                if (!TryGetHandleBody(pose, out var handleBody))
                    continue;

                SelectPoseGeometry(pose);
                PoseHandle(pose, handleBody, evtType);
            }

            // The drag ended (nothing holds the hot control): record the whole move as a single undo step.
            if (m_DragTarget != null && GUIUtility.hotControl == 0)
                CommitDrag();

            // Keep the scene view ticking so gizmos refresh smoothly while editing.
            EditorApplication.QueuePlayerLoopUpdate();
        }

        #endregion

        // The body whose frame the handle uses.
        // A normal pose supplies its own; a Composite Mode pose has none, so it gets a loose stand-in body in the edit world, kept on the pose's Transform and reused until the tool exits.
        private bool TryGetHandleBody(PhysicsPose pose, out PhysicsBody handleBody)
        {
            if (pose.body.isValid)
            {
                handleBody = pose.body;
                return true;
            }

            var world = pose.resolvedWorld;
            if (!world.isValid)
            {
                handleBody = default;
                return false;
            }

            // Claim the proxy world for this pose's world; the active tool forces the claim, evicting a stale holder from another world.
            PhysicsProxyWorld.SyncWorld(world, force: true);

            if (!m_StandIns.TryGetValue(pose, out handleBody) || !handleBody.isValid)
            {
                handleBody = PhysicsProxyWorld.CreateLooseProxyBody(
                    PhysicsAreaGeometryTool.ResolvePosePosition(pose, world),
                    PhysicsAreaGeometryTool.ResolvePoseRotation(pose, world),
                    pose.transform);
                m_StandIns[pose] = handleBody;
                return handleBody.isValid;
            }

            // Keep the stand-in on the pose's current Transform, so the handle follows as the pose is dragged.
            handleBody.transform = new PhysicsTransform
            {
                position = PhysicsAreaGeometryTool.ResolvePosePosition(pose, world),
                rotation = PhysicsAreaGeometryTool.ResolvePoseRotation(pose, world)
            };

            return true;
        }

        // Destroy every loose stand-in body created for a Composite Mode pose.
        private void DestroyStandIns()
        {
            foreach (var pair in m_StandIns)
                PhysicsProxyWorld.DestroyLooseProxyBody(pair.Value);

            m_StandIns.Clear();
        }

        // Select what this pose contributes, so dragging the handle moves something visible.
        // The selection hook only reaches components on the selected Transform, so a pose on a parent with its areas on children would otherwise show nothing but the handle.
        // A normal pose's areas draw their own live shapes; a Composite Mode pose has none of its own, so the composite consuming it is used instead.
        // Either way the shapes are live and their world's draw options stay in charge: with "selected shapes" off, nothing is drawn here either.
        private void SelectPoseGeometry(PhysicsPose pose)
        {
            if (pose.composite is IPhysicsSelectable composite)
            {
                SelectAndRecord(composite);
                return;
            }

            foreach (var area in pose.areas)
            {
                if (area is IPhysicsSelectable selectable)
                    SelectAndRecord(selectable);
            }
        }

        // Select one component and record it, so the next pass can deselect it again.
        private void SelectAndRecord(IPhysicsSelectable selectable)
        {
            selectable.Select();
            m_Selected.Add(selectable);
        }

        // Deselect everything the last pass selected.
        // Run at the start of every pass and again on exit, so what this tool selected never outlives the pass that wanted it.
        private void DeselectAll()
        {
            foreach (var selectable in m_Selected)
                selectable.Deselect();

            m_Selected.Clear();
        }

        // Draw the frame element for one body and write edits straight to the pose.
        // Dragging the cube at the origin shifts the body's world-plane position; dragging the grip on the angle line turns it about that origin.
        // The edit goes through PhysicsPose.SetPose, which writes the Unity Transform without raising a transform-change callback.
        // The drag records no undo per frame; the whole drag becomes one undo step in CommitDrag when it ends.
        private void PoseHandle(PhysicsPose pose, PhysicsBody body, EventType evtType)
        {
            var world = body.world;
            var context = new PhysicsSceneHandleContext
            {
                body = body,
                areaPosition = pose.transform.position,
                plane = world.transformPlane,
                planeCustom = world.transformPlaneCustom,
                relativeMatrix = Matrix4x4.identity,
                handleScale = m_Settings.handleScale,
                editingGizmoScale = m_Settings.editingGizmoScale,
                angleQuantizeDegrees = m_Settings.angleQuantizeDegrees,
                labelMode = m_Settings.labelMode,
                labelSpace = m_Settings.labelSpace,
                labelDigits = m_Settings.labelPrecision,
                labelColor = m_Settings.labelColor,
                labelBackgroundColor = m_Settings.labelBackgroundColor,
                handleIdleColor = m_Settings.handleIdleColor,
                handleHoverColor = m_Settings.handleHoverColor,
                editFillColor = m_Settings.editFillColor,
                zeroReferenceColor = m_Settings.zeroReferenceColor,
                currentAngleColor = m_Settings.currentAngleColor
            };

            // The pose read before this frame's edit; also the drag-start pose the first time a drag moves it.
            var currentPose = body.transform;

            if (!PhysicsSceneHandles.BodyPose(context, m_Settings.anchorColor, evtType, out var moveDelta, out var newRotationDegrees, out var rotated, out _))
                return;

            // Remember where the drag began so the whole drag commits as one undo step on release.
            if (m_DragTarget == null)
            {
                m_DragTarget = pose;
                m_DragBody = body;
                m_DragStart = currentPose;
            }

            // Quantize a body rotation to whole degrees; authoring a body pose rarely wants a fractional angle.
            // The rotation is an absolute plane angle read from the pointer, so quantizing it never accumulates error over a slow drag.
            // A plain translation leaves the rotation untouched (no snapping of an existing fractional angle).
            var rotation = rotated
                ? PhysicsRotate.FromDegrees(Mathf.Round(newRotationDegrees))
                : currentPose.rotation;

            WritePose(pose, body, new PhysicsTransform
            {
                position = currentPose.position + moveDelta,
                rotation = rotation
            });
        }

        // Apply a plane-space pose to the pose component.
        // A normal pose writes through its own body, which also writes the Unity Transform.
        // A Composite Mode pose has no body, and the stand-in lives in the edit world where transform writes are disabled by design, so the Transform is written directly.
        // The plane-space pose is converted back with the pose's own resolved world's plane, the exact inverse of the ResolvePosePosition / ResolvePoseRotation mapping the stand-in was placed with.
        // The stand-in's own world is the proxy world, whose plane merely mirrors that resolved world, so it is never the reference for this conversion.
        private static void WritePose(PhysicsPose pose, PhysicsBody handleBody, PhysicsTransform value)
        {
            if (pose.body.isValid)
            {
                pose.SetPose(value);
                return;
            }

            if (!handleBody.isValid)
                return;

            handleBody.transform = value;

            var world = pose.resolvedWorld;
            if (!world.isValid)
                return;

            var position = PhysicsMath.ToPosition3D(value.position, pose.transform.position, world.transformPlane, world.transformPlaneCustom);
            var rotation = PhysicsMath.ToRotationSlow3D(value.rotation.radians, pose.transform.rotation, world.transformPlane, world.transformPlaneCustom);

            pose.transform.SetPositionAndRotation(position, rotation);
        }

        // Record a finished drag as one undo step.
        // The drag applied the pose live without recording, so rewind to the pre-drag pose, record the Unity Transform, then re-apply the final pose.
        private void CommitDrag()
        {
            var pose = m_DragTarget;
            var body = m_DragBody;
            m_DragTarget = null;
            m_DragBody = default;

            if (pose == null || !body.isValid)
                return;

            var finalPose = body.transform;

            WritePose(pose, body, m_DragStart);
            Undo.RecordObject(pose.transform, "Edit Physics Pose");
            WritePose(pose, body, finalPose);
        }

        #region Internal

        private GUIContent m_Icon;

        // The shared geometry-tool visual settings (the Preferences > 2D > PhysicsCore page).
        // Loaded on activation so the pose handles use the same Handle Size, colors and label mode as the geometry tool.
        private readonly PhysicsGeometryToolSettings m_Settings = new();

        // Drag state: a live drag writes the pose every frame for feedback but records no undo.
        // Field m_DragTarget is the pose being dragged (null when idle); m_DragBody is the body carrying its frame; m_DragStart is its pose when the drag began.
        private PhysicsPose m_DragTarget;
        private PhysicsBody m_DragBody;
        private PhysicsTransform m_DragStart;

        // One loose stand-in body per Composite Mode pose being edited, since such a pose has no body of its own to hang the handle on.
        // Created on demand and destroyed when the tool exits.
        private readonly Dictionary<PhysicsPose, PhysicsBody> m_StandIns = new();

        // Everything this tool selected on the last pass, so it can deselect exactly that and nothing else.
        // The tool reaches components the Editor selection never covers (a consuming composite, areas on child GameObjects), so it owns undoing its own work.
        private readonly List<IPhysicsSelectable> m_Selected = new();

        #endregion
    }
}
