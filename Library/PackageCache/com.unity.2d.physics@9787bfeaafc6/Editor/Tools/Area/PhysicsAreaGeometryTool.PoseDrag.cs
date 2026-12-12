using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // A shape drag that moves the pose of the body the shape is on, instead of editing the shape.
    // It applies when the Move Pose shortcut is held as the drag starts, and lasts until the mouse is released whatever the key does meanwhile.
    // The pose moves by the cursor's translation in the world's transform plane, the same edit the pose tool's move performs, and the whole drag is one undo step.
    // The shortcut has no default key, so nothing changes until one is assigned in the Shortcuts window.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        // Track whether the Move Pose shortcut is held: a clutch shortcut reports a begin when its key goes down and an end when it comes up.
        [ClutchShortcut(MovePoseShortcutId, typeof(SceneView))]
        private static void MovePoseShortcut(ShortcutArguments arguments) => s_MovePoseHeld = arguments.stage == ShortcutStage.Begin;

        // Start a pose drag if the shortcut is held, returning whether the drag moves a pose rather than editing the shape.
        // A pose drag never falls back to editing the shape: with no pose it can move, the drag does nothing.
        // The pose moved is the one whose body carries the shape nearest the press.
        // A Composite Mode pose has no body, so its areas' shapes are carried by the body of the composite consuming them, and that composite's pose moves instead.
        private bool BeginPoseDrag()
        {
            m_PoseDragTarget = null;

            if (!s_MovePoseHeld)
                return false;

            // Moving a pose during play teleports a simulating body, so it needs the same play-mode permission the pose tool does.
            if (!PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Pose))
                return true;

            var area = m_PressCandidates.Count > 0 ? m_PressCandidates[0].area : null;
            var pose = area != null ? area.resolvedPose : null;
            if (pose != null && pose.compositeMode)
                pose = pose.composite.resolvedPose;

            if (pose == null || !pose.isActiveAndEnabled || !pose.body.isValid)
                return true;

            m_PoseDragTarget = pose;
            m_PoseDragStart = pose.body.transform;
            return true;
        }

        // Move the dragged pose by the cursor's movement in the world's transform plane, leaving its rotation as it is.
        // Each move is applied without recording undo; EndPoseDrag records the whole drag as one step.
        private void MovePose(Vector2 planeDelta)
        {
            if (m_PoseDragTarget == null || !m_PoseDragTarget.body.isValid)
                return;

            var current = m_PoseDragTarget.body.transform;
            m_PoseDragTarget.SetPose(new PhysicsTransform
            {
                position = current.position + planeDelta,
                rotation = current.rotation
            });
        }

        // Finish any pose drag, recording the whole move as one undo step.
        // The moves were applied without recording, so the pose is put back where the drag started, its Transform recorded, and the final pose applied again.
        // Safe to call with no pose drag in progress.
        private void EndPoseDrag()
        {
            var pose = m_PoseDragTarget;
            m_PoseDragTarget = null;
            m_ShapeDragMovesPose = false;

            if (pose == null || !pose.body.isValid)
                return;

            var finalPose = pose.body.transform;

            pose.SetPose(m_PoseDragStart);
            Undo.RecordObject(pose.transform, "Edit Physics Pose");
            pose.SetPose(finalPose);

            m_MovedPoses.Add(pose);
        }

        // Re-seed the body of every pose this tool has moved from its Transform after an undo or redo.
        // Undo restores the Transform, but the body is written directly and is not serialized, so it needs the Transform applied again.
        private void ReseedMovedPoses()
        {
            foreach (var pose in m_MovedPoses)
            {
                if (pose != null && pose.body.isValid)
                    pose.ApplyDefinition();
            }
        }

        #region Internal

        // The Move Pose shortcut's identifier, which is also its path in the Shortcuts window.
        private const string MovePoseShortcutId = "2D/Physics Core/Move Pose While Dragging Shape";

        // Whether the Move Pose shortcut is held right now.
        [AutoStaticsCleanup] private static bool s_MovePoseHeld;

        // The pose drag in progress: whether the current shape drag moves a pose, the pose it moves (null when there is none to move), and where that pose started.
        private bool m_ShapeDragMovesPose;
        private PhysicsPose m_PoseDragTarget;
        private PhysicsTransform m_PoseDragStart;

        // Every pose this tool has moved while active, so an undo or redo can re-seed their bodies.
        private readonly HashSet<PhysicsPose> m_MovedPoses = new();

        #endregion
    }
}
