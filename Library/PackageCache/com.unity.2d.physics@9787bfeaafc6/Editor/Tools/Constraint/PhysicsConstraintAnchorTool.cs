using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Single scene-view tool for editing any constraint's local anchors.
    // It targets the abstract PhysicsConstraint, so it serves every joint type (EditorTool matches the target type and its subclasses).
    // For now it edits only the anchor POSITIONS, one draggable handle per anchor, on the local definition.
    // Edit mode, and during play only when the user has opted into play-mode constraint editing.
    [EditorTool("Edit Physics Constraint Anchors", typeof(PhysicsConstraint), group = typeof(PhysicsCoreTools))]
    internal sealed partial class PhysicsConstraintAnchorTool : EditorTool
    {
        // Static state the preferences page reads: whether this tool is active, and the live settings it binds to for live-apply.
        [AutoStaticsCleanup] internal static bool isActive { get; private set; }

        // Exposed so PhysicsGeometryToolPreferences.Apply can push live preference changes here.
        // Matches the same pattern as PhysicsAreaGeometryTool.activeSettings.
        [AutoStaticsCleanup] internal static IPhysicsGeometryToolSettings activeSettings { get; private set; }

        // Exit immediately if play-mode constraint editing is switched off from the Preferences page while this tool is active mid-play.
        // Complements the [OnEnteringPlayMode] exit below, which only fires on the play-mode transition itself.
        static PhysicsConstraintAnchorTool()
        {
            PhysicsPlayModeEditPrefs.Changed += () =>
            {
                if (isActive && !PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Constraint))
                    ToolManager.RestorePreviousTool();
            };
        }

        // Consent before editing a shared (asset-backed) definition, because that changes every component using the asset.
        private enum SharedConsent { Unknown, Pending, Granted, Declined }

        #region Overrides

        // Opts into Unity's grid snap so Handles.Slider2D grid-snaps the anchor handles when the user enables grid snap in the scene view.
        // Without this the base returns false and grid snap never engages.
        public override bool gridSnapEnabled => true;

        // The tool button grays out (unselectable) during play unless play-mode constraint editing is on, when the joint rides the bodies.
        // The [OnEnteringPlayMode] exit handles being active when Play starts.
        // Also unavailable unless at least one selected constraint is ENABLED.
        // This matches OnToolGUI, which skips disabled constraints, so a disabled constraint does not light the button.
        public override bool IsAvailable()
        {
            if (!PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Constraint))
                return false;

            foreach (var obj in targets)
                if (obj is PhysicsConstraint constraint && CanEditConstraintAnchors(constraint))
                    return true;

            return false;
        }

        // Whether this tool can edit this one constraint's anchors right now.
        // This is the per-target decision behind IsAvailable, factored out so the auto-edit selection handler can ask it without a live tool instance.
        // Editing needs body A to anchor to: with no resolved Pose A, or a pose whose body is not built, there is nothing to edit.
        // The last two conditions match what OnToolGUI actually draws, so the tool is never offered for a constraint it would draw no handles for.
        internal static bool CanEditConstraintAnchors(PhysicsConstraint constraint)
            => constraint && constraint.isActiveAndEnabled
               && constraint.resolvedPoseA != null && constraint.resolvedPoseA.body.isValid
               && !PhysicsComponentEditor.IsBrokenAssetReference(constraint.definitionAssetBase)
               && constraint.hasAnchors;

        public override GUIContent toolbarIcon
        {
            get
            {
                // Retry until the asset is loadable (it may be requested before the AssetDatabase imports it on a fresh open/compile).
                if (m_Icon == null || m_Icon.image == null)
                    m_Icon = new GUIContent(
                        PhysicsEditorIcons.Load(PhysicsIcons.ToolIconPath + "ToolConstraintAnchor.png"),
                        L10n.Tr("Edit Physics Constraint anchors"));
                return m_Icon;
            }
        }

        public override void OnActivated()
        {
            // Pick up the current "Handle Size" and hover color from the shared preferences page.
            PhysicsGeometryToolPreferences.LoadSettings(m_Settings);

            // Re-arm the shared-edit prompt each time the tool is entered.
            s_SharedConsent = SharedConsent.Unknown;

            isActive = true;
            activeSettings = m_Settings;
            SceneView.RepaintAll();
        }

        public override void OnWillBeDeactivated()
        {
            isActive = false;
            activeSettings = null;
            SceneView.RepaintAll();
        }

        // Always exit on a play-mode transition, entering or leaving, so an edit session never straddles it.
        // Asked of the tool manager, not the isActive flag: the statics cleanup can reset that flag before this hook runs on the same transition, which would silently skip the exit.
        [OnEnteringPlayMode]
        [OnExitingPlayMode]
        private static void OnPlayModeTransition()
        {
            if (ToolManager.activeToolType == typeof(PhysicsConstraintAnchorTool))
                ToolManager.RestorePreviousTool();
        }

        public override void OnToolGUI(EditorWindow window)
        {
            // During play the anchors ride the bodies, so in-scene editing only makes sense once the user has opted into it.
            if (!PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Constraint))
                return;

            // Repaint on mouse-move so handles stay responsive.
            if (Event.current.type == EventType.MouseMove)
                window.Repaint();

            // Capture the event type before any handle's slider runs this frame.
            // A slider calls evt.Use(), flipping evt.type to Used.
            // A later read would then miss the MouseDown/Drag/Up that the rotation gesture switches on.
            // Every anchor across the selection shares this one capture.
            var evtType = Event.current.type;

            // One-time consent before any shared (asset-backed) definition is editable this activation.
            ResolveSharedConsentIfNeeded();

            foreach (var obj in targets)
            {
                if (obj is not PhysicsConstraint constraint || !constraint.isActiveAndEnabled)
                    continue;

                // The ignore joint has no anchors, so there is nothing to draw for it.
                if (!constraint.hasAnchors)
                    continue;

                // A shared (asset-backed) definition only edits once the user has consented.
                // Otherwise no handles are drawn for it, which is better than handles that cannot commit.
                // A local definition edits freely.
                if (constraint.hasDefinitionAsset && s_SharedConsent != SharedConsent.Granted)
                    continue;

                var poseA = constraint.resolvedPoseA;
                var poseB = constraint.resolvedPoseB;

                var hasA = poseA != null && poseA.body.isValid;
                var hasB = poseB != null && poseB.body.isValid;

                // A link between the two anchors, when both are resolvable.
                // Uses the effective anchors, so an auto-anchored side links from where the live joint actually placed it, not the ignored authored value.
                if (hasA && hasB)
                {
                    var originA = BuildContext(poseA).ToScenePosition(EffectiveAnchor(constraint, isA: true));
                    var originB = BuildContext(poseB).ToScenePosition(EffectiveAnchor(constraint, isA: false));
                    using (new Handles.DrawingScope(m_Settings.lineColor))
                        Handles.DrawAAPolyLine(2f, originA, originB);
                }

                // Auto axis (slider/wheel): the affected frame rotations are engine-derived, so those anchors draw no rotation element (the axis is the anchor link itself).
                // The slider bakes the axis into both frames; the wheel into frame A alone.
                // The wheel's anchor B rotation is never read by the solver at all (the wheel spins freely), so its rotation element is hidden regardless.
                var hideRotationA = constraint.autoAxis;
                var hideRotationB = constraint is PhysicsConstraintWheel || (constraint.autoAxis && constraint is PhysicsConstraintSlider);

                if (hasA)
                    AnchorHandle(constraint, BuildContext(poseA), isA: true, evtType, hideRotationA);
                if (hasB)
                    AnchorHandle(constraint, BuildContext(poseB), isA: false, evtType, hideRotationB);

                // Per-joint length/limit grips.
                // Distance uses the anchor-A-to-anchor-B axis (needs body B); slider and wheel use the slide axis (need only anchor A, though the auto-axis derivation consults pose B).
                if (hasA && hasB && constraint is PhysicsConstraintDistance distance)
                    DistanceHandles(distance, poseA, poseB);
                else if (hasA && constraint is PhysicsConstraintSlider slider)
                    SliderLimitHandles(slider, poseA, hasB ? poseB : null);
                else if (hasA && constraint is PhysicsConstraintWheel wheel)
                    WheelLimitHandles(wheel, poseA, hasB ? poseB : null);
                else if (hasA && constraint is PhysicsConstraintHinge hinge)
                    HingeLimitHandles(hinge, poseA, evtType);
            }

            // Keep the scene view ticking so the handles refresh smoothly.
            EditorApplication.QueuePlayerLoopUpdate();
        }

        #endregion

        // Re-arms the shared-edit prompt.
        // Called by the Physics Core preferences page reset (see PhysicsGeometryToolPreferences).
        internal static void ResetSharedConsent() => s_SharedConsent = SharedConsent.Unknown;

        // Prompt once per editing context if the selection contains a shared (asset-backed) definition.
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
                if (obj is PhysicsConstraint constraint && constraint && constraint.isActiveAndEnabled && constraint.hasDefinitionAsset)
                {
                    anyShared = true;
                    break;
                }
            }

            if (!anyShared)
                return;

            // "Asset Edit Confirmation" off: edit shared definitions silently, no prompt.
            if (!m_Settings.confirmSharedEdit)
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
                "Edit Shared Definition Asset(s)",
                "Some of the selected constraints take their definition from a shared asset. Editing a shared asset here changes every component that uses it.",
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
                    m_Settings.confirmSharedEdit = false;
                    PhysicsGeometryToolPreferences.SaveSettings(m_Settings);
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

        // The object an edit is recorded against for undo: the shared definition asset when one is assigned, otherwise the constraint itself.
        private static Object UndoTarget(PhysicsConstraint constraint)
            => constraint.definitionAssetBase != null ? constraint.definitionAssetBase : constraint;

        // Push a committed edit to the live joint(s).
        // A shared asset edit marks the asset dirty and raises its Changed event, so every constraint using it updates (each rebuilds or applies in place).
        // A local edit applies to this constraint alone.
        private static void CommitEdit(PhysicsConstraint constraint)
        {
            var asset = constraint.definitionAssetBase;
            if (asset != null)
            {
                EditorUtility.SetDirty(asset);
                asset.NotifyChanged();
                return;
            }

            constraint.ApplyDefinition();
        }

        // The handle/plane context for one body.
        // The anchor is already in that body's local space, so the body-to-shape relative matrix is identity (no area offset to undo).
        // HandleScale comes from the shared preferences so the handle size tracks the "Handle Size" setting.
        private PhysicsSceneHandleContext BuildContext(PhysicsPose pose)
        {
            var body = pose.body;
            var world = body.world;
            return new PhysicsSceneHandleContext
            {
                body = body,
                areaPosition = pose.transform.position,
                plane = world.transformPlane,
                planeCustom = world.transformPlaneCustom,
                relativeMatrix = Matrix4x4.identity,
                handleScale = m_Settings.handleScale,
                editingGizmoScale = m_Settings.editingGizmoScale,
                angleQuantizeDegrees = m_Settings.angleQuantizeDegrees,
                handleIdleColor = m_Settings.handleIdleColor,
                handleHoverColor = m_Settings.handleHoverColor,
                editFillColor = m_Settings.editFillColor,
                zeroReferenceColor = m_Settings.zeroReferenceColor,
                currentAngleColor = m_Settings.currentAngleColor,
                labelMode = m_Settings.labelMode,
                labelSpace = m_Settings.labelSpace,
                labelDigits = m_Settings.labelPrecision,
                labelColor = m_Settings.labelColor,
                labelBackgroundColor = m_Settings.labelBackgroundColor
            };
        }

        // One editable anchor drawn as the shared frame element: the cube at the anchor moves it, the grip on the angle line rotates its frame.
        // The dashed zero reference is the owning body's own +X, since the anchor's rotation is authored in that body's frame.
        // An auto-anchored side is recomputed at build time, so its frame is shown read-only (a smaller, dimmed box + axis) rather than as an editable handle.
        // hideRotation drops the rotation element (and the auto presentation's axis line) entirely: the joint does not read this frame's authored rotation
        // (a slider/wheel side with auto axis on, whose axis is the anchor link itself, or the wheel's anchor B, whose rotation the solver never reads).
        // Position stays editable.
        // When labels are on, Pose A's labels are drawn above the point and Pose B's below, so they do not stack when anchors coincide.
        // The caller captures evtType before any slider runs this frame (see OnToolGUI).
        private void AnchorHandle(PhysicsConstraint constraint, in PhysicsSceneHandleContext context, bool isA, EventType evtType, bool hideRotation = false)
        {
            var color = m_Settings.anchorColor;
            var auto = isA ? constraint.autoAnchorA : constraint.autoAnchorB;
            var anchor = isA ? constraint.localAnchorA : constraint.localAnchorB;
            var labelPrefix = isA ? "[A] " : "[B] ";

            // Auto-anchored: draw the frame where the live joint placed the anchor (read-only).
            // Falls back to the authored value when there is no live joint yet.
            if (auto)
            {
                var autoTransform = constraint.hasJoint
                    ? (isA ? constraint.joint.localAnchorA : constraint.joint.localAnchorB)
                    : anchor;
                var autoOrigin = context.ToScenePosition(autoTransform.position);
                var autoSize = context.HandleSize(autoOrigin);
                using (new Handles.DrawingScope(new Color(color.r, color.g, color.b, AutoAnchorAlpha)))
                {
                    // Only drawn during an actual repaint: forcing EventType.Repaint into the cap on every event issues draws outside the render pass, which corrupts rendering on Metal.
                    if (Event.current.type == EventType.Repaint)
                        Handles.CubeHandleCap(0, autoOrigin, Quaternion.identity, autoSize * 0.5f, EventType.Repaint);

                    // A hidden-rotation frame skips the axis line: the rotation carries no meaning for this side.
                    if (!hideRotation)
                    {
                        var autoAxis = context.TransformedVector(autoTransform.rotation.direction);
                        Handles.DrawAAPolyLine(2f, autoOrigin, autoOrigin + autoAxis * autoSize * 2f);
                    }
                }

                // An auto-anchored side is read-only (no draggable handle to hover), so it has no interacted state; show its label only in the On mode.
                // Pose A above the point, Pose B below, so coincident anchors do not stack their labels.
                // A hidden-rotation frame labels its position alone.
                if (context.ShowLabel(false))
                    DrawLabel(context, autoOrigin + PhysicsSceneHandles.LabelOffset(context, autoSize, above: isA),
                        labelPrefix + (hideRotation ? context.PointLabel(autoTransform.position) : context.AnchorLabel(autoTransform.position, autoTransform.rotation)));

                return;
            }

            // Editable: the frame element in plane angles.
            // The anchor's zero is its body's +X, so the element's zero rides the body's rotation and the drag reads back as a body-local angle.
            // The label prints the frame angle in the selected label space: body-local, or composed with the body's rotation for World.
            var bodyDegrees = context.body.rotation.degrees;
            var zeroPlaneDegrees = bodyDegrees;
            var currentPlaneDegrees = bodyDegrees + anchor.rotation.degrees;
            var shownDegrees = (context.labelSpace == PhysicsSceneLabelSpace.World ? context.body.rotation.MultiplyRotation(anchor.rotation) : anchor.rotation).degrees;

            var changed = PhysicsSceneHandles.FrameElement(context, anchor.position, zeroPlaneDegrees, currentPlaneDegrees, shownDegrees, color, evtType,
                out var planeMoveDelta, out var newPlaneDegrees, out var rotated, out var moveInteracted, out _, labelAbove: isA, labelPrefix: labelPrefix, rotatable: !hideRotation);

            // The anchor's position label at the centre cube; the element draws the angle label at its grip.
            if (context.ShowLabel(moveInteracted))
            {
                var origin = context.ToScenePosition(anchor.position);
                var size = context.HandleSize(origin);
                DrawLabel(context, origin + PhysicsSceneHandles.LabelOffset(context, size, above: isA), labelPrefix + context.PointLabel(anchor.position));
            }

            if (!changed)
                return;

            if (rotated)
                anchor.rotation = PhysicsRotate.FromDegrees(newPlaneDegrees - bodyDegrees);
            else
                anchor.position += context.body.rotation.InverseRotateVector(planeMoveDelta);

            Undo.RecordObject(UndoTarget(constraint), "Edit Constraint Anchor");
            if (isA)
                constraint.localAnchorA = anchor;
            else
                constraint.localAnchorB = anchor;

            // An anchor edit moves the derived slide axis, which only re-resolves at create, so an auto-axis constraint recreates its joint
            // instead of writing in place (which keeps the live joint's resolved rotations and would leave the axis stale).
            // Play mode keeps the in-place write: the captured resolution is deliberately stable there.
            // A shared-asset edit already rebuilds through the asset's Changed event (see CommitEdit).
            if (constraint.autoAxis && !Application.isPlaying && !constraint.hasDefinitionAsset)
                constraint.Apply();
            else
                CommitEdit(constraint);
        }

        // The distance joint's grips along the live anchor-A-to-anchor-B axis, all measured from anchor A (the datum).
        // Shows the rest-length grip when the rest distance is authored (not auto-computed).
        // When the limit is enabled, also shows min/max grips with a band marking the allowed length range.
        // Only reached with both bodies resolved (see OnToolGUI).
        private void DistanceHandles(PhysicsConstraintDistance distance, PhysicsPose poseA, PhysicsPose poseB)
        {
            var contextA = BuildContext(poseA);
            var anchorAScene = contextA.ToScenePosition(EffectiveAnchor(distance, isA: true));
            var anchorBScene = BuildContext(poseB).ToScenePosition(EffectiveAnchor(distance, isA: false));

            // The axis is the live anchor-A-to-anchor-B direction.
            // Falls back to body A's local X in the degenerate case where the two anchors coincide (direction undefined).
            var delta = anchorBScene - anchorAScene;
            var direction = delta.sqrMagnitude > 1e-10f ? delta.normalized : contextA.TransformedVector(Vector3.right);

            // Distance limit (min/max length, non-negative) measured along the A-to-B axis from anchor A.
            if (distance.activeDefinition.enableLimit
                && LinearLimitHandles(contextA, anchorAScene, direction, distance.localMinDistance, distance.localMaxDistance, clampNonNegative: true, out var newMin, out var newMax))
            {
                Undo.RecordObject(UndoTarget(distance), "Edit Constraint Limit");
                distance.localMinDistance = newMin;
                distance.localMaxDistance = newMax;
                CommitEdit(distance);
            }

            // Rest-length grip (only when the rest distance is authored, not auto-computed at build).
            // It sits on the value side of the axis, opposite the limit band, at the same along-axis position; the axis itself carries only the anchors and the joint line.
            // Its only extra drawing is a short tie from the grip back to the joint line, marking the length the grip reads on the line itself.
            if (!distance.activeDefinition.autoDistance)
            {
                var onAxis = anchorAScene + direction * (distance.localDistance * contextA.PlaneScale);
                var valueOffset = -LimitSideOffset(contextA, direction, onAxis);

                using (new Handles.DrawingScope(m_Settings.handleIdleColor))
                    Handles.DrawAAPolyLine(2f, onAxis + valueOffset, onAxis);

                if (PhysicsSceneHandles.DistanceHandle(contextA, anchorAScene + valueOffset, direction, distance.localDistance, m_Settings.handleIdleColor, out var newDistance, drawConnector: false))
                {
                    Undo.RecordObject(UndoTarget(distance), "Edit Constraint Distance");
                    distance.localDistance = newDistance;
                    CommitEdit(distance);
                }
            }
        }

        // The slider's translation limit grips: a SIGNED range along the slide axis (anchor A's frame direction, or the derived axis with auto axis on).
        // Grips are measured from anchor A (translation is zero where anchors coincide) and may sit either side of it.
        // Only reached with anchor A resolved (see OnToolGUI); poseB may be null and is consulted only by the auto-axis derivation.
        private void SliderLimitHandles(PhysicsConstraintSlider slider, PhysicsPose poseA, PhysicsPose poseB)
        {
            if (!slider.activeDefinition.enableLimit)
                return;

            var contextA = BuildContext(poseA);
            if (!LinearLimitHandlesAlongSlideAxis(slider, contextA, poseA, poseB, slider.localLowerTranslation, slider.localUpperTranslation, out var lower, out var upper))
                return;

            Undo.RecordObject(UndoTarget(slider), "Edit Constraint Limit");
            slider.localLowerTranslation = lower;
            slider.localUpperTranslation = upper;
            CommitEdit(slider);
        }

        // The wheel's translation limit grips: identical model to the slider (signed range along the slide axis).
        private void WheelLimitHandles(PhysicsConstraintWheel wheel, PhysicsPose poseA, PhysicsPose poseB)
        {
            if (!wheel.activeDefinition.enableLimit)
                return;

            var contextA = BuildContext(poseA);
            if (!LinearLimitHandlesAlongSlideAxis(wheel, contextA, poseA, poseB, wheel.localLowerTranslation, wheel.localUpperTranslation, out var lower, out var upper))
                return;

            Undo.RecordObject(UndoTarget(wheel), "Edit Constraint Limit");
            wheel.localLowerTranslation = lower;
            wheel.localUpperTranslation = upper;
            CommitEdit(wheel);
        }

        // The hinge's angle limit gizmo: the shared frame-element language about anchor A, with two angles instead of one.
        // The 0 reference is anchor A's frame direction (its body-local angle), drawn as the dashed zero line; the limits are signed degrees from there.
        // Reached with anchor A resolved (see OnToolGUI). evtType is captured before any handle ran this frame.
        private void HingeLimitHandles(PhysicsConstraintHinge hinge, PhysicsPose poseA, EventType evtType)
        {
            if (!hinge.activeDefinition.enableLimit)
                return;

            var contextA = BuildContext(poseA);
            var anchorA = EffectiveAnchorTransform(hinge, isA: true);
            var center = contextA.ToScenePosition(anchorA.position);
            var referenceAngle = anchorA.rotation.degrees;
            var radius = PhysicsSceneHandles.EditingGizmoSize(contextA, center);

            if (!PhysicsSceneHandles.ArcLimitHandles(contextA, center, referenceAngle, hinge.localLowerAngle, hinge.localUpperAngle, radius, m_Settings.lowerLimitColor, m_Settings.upperLimitColor, evtType, out var lower, out var upper))
                return;

            Undo.RecordObject(UndoTarget(hinge), "Edit Constraint Limit");
            hinge.localLowerAngle = lower;
            hinge.localUpperAngle = upper;
            CommitEdit(hinge);
        }

        // Slider/wheel share this: draw signed translation-limit grips from anchor A along the slide axis,
        // which is anchor A's frame direction, or the derived axis when auto axis is on.
        private bool LinearLimitHandlesAlongSlideAxis(PhysicsConstraint constraint, in PhysicsSceneHandleContext contextA, PhysicsPose poseA, PhysicsPose poseB, float lower, float upper, out float newLower, out float newUpper)
        {
            var anchorA = EffectiveAnchorTransform(constraint, isA: true);
            var datum = contextA.ToScenePosition(anchorA.position);
            var axis = constraint.autoAxis ? DerivedSlideAxis(constraint, poseA, poseB) : contextA.TransformedVector(anchorA.rotation.direction);
            return LinearLimitHandles(contextA, datum, axis, lower, upper, clampNonNegative: false, out newLower, out newUpper);
        }

        // The scene-space slide axis a slider/wheel with auto axis shows: the anchor A to anchor B direction, so the gizmo stays on the anchor link
        // regardless of how far the solver lets the bodies rotate away from the constrained axis.
        // With no usable direction (an unresolved pose B, or coincident anchors), a live joint's resolved frame A answers, else the world X axis
        // (matching the engine's own degenerate fallback).
        private Vector3 DerivedSlideAxis(PhysicsConstraint constraint, PhysicsPose poseA, PhysicsPose poseB)
        {
            var contextA = BuildContext(poseA);

            if (poseB != null && poseB.body.isValid)
            {
                var anchorAScene = contextA.ToScenePosition(EffectiveAnchor(constraint, isA: true));
                var anchorBScene = BuildContext(poseB).ToScenePosition(EffectiveAnchor(constraint, isA: false));

                var delta = anchorBScene - anchorAScene;
                if (delta.sqrMagnitude > 1e-10f)
                    return delta.normalized;
            }

            if (constraint.hasJoint)
                return contextA.TransformedVector(constraint.joint.localAnchorA.rotation.direction);

            // TransformedVector composes the body rotation in, so undo it first to leave the plane's own X (the engine's world X).
            return contextA.TransformedVector(contextA.body.rotation.InverseRotateVector(Vector2.right));
        }

        // Draws a lower/upper limit range along an axis from a datum.
        // The allowed range is a filled band, the linear twin of the angle-limit arc: it runs min to max along the axis where the grips ride,
        // extending perpendicular to it so it does not blend into the anchor link or renderer joint line, with its outline drawn over the fill.
        // The band grows from the axis to the limits' side ONLY (see LimitSideOffset), leaving the axis itself to the anchors and the joint line;
        // value grips (the distance rest length) sit on the opposite side, so nothing competes for the same pixels.
        // The witness line at each end takes that end's limit color, so the limit colors sit on lines while the grips stay standard handles.
        // Each limit has one grip, riding the outer end of its witness line, clear of everything sharing the axis.
        // Returns true when either end changed this frame, with the swap-normalized new lower/upper.
        // Pass clampNonNegative=true to force grips non-negative (distance min/max); false allows signed values (translation limit either side of datum).
        private bool LinearLimitHandles(in PhysicsSceneHandleContext context, Vector3 datum, Vector3 axis, float lower, float upper, bool clampNonNegative, out float newLower, out float newUpper)
        {
            newLower = lower;
            newUpper = upper;

            var lowerScene = datum + axis * (lower * context.PlaneScale);
            var upperScene = datum + axis * (upper * context.PlaneScale);

            var offset = LimitSideOffset(context, axis, (lowerScene + upperScene) * 0.5f);
            if (offset != Vector3.zero)
            {
                var fill = m_Settings.editFillColor;
                var outline = new Color(fill.r, fill.g, fill.b, 1f);
                Handles.DrawSolidRectangleWithOutline(new[] { lowerScene, upperScene, upperScene + offset, lowerScene + offset }, fill, outline);

                using (new Handles.DrawingScope(m_Settings.lowerLimitColor))
                    Handles.DrawAAPolyLine(3f, lowerScene, lowerScene + offset);
                using (new Handles.DrawingScope(m_Settings.upperLimitColor))
                    Handles.DrawAAPolyLine(3f, upperScene, upperScene + offset);
            }

            // Both labels sit above their grips; the grips are separated along the axis, so the readouts only meet when min and max themselves do.
            var changed = false;
            if (PhysicsSceneHandles.DistanceHandle(context, datum + offset, axis, lower, m_Settings.handleIdleColor, out var l,
                    drawConnector: false, valueName: "Min", labelAbove: true, clampNonNegative: clampNonNegative))
            {
                newLower = l;
                changed = true;
            }

            if (PhysicsSceneHandles.DistanceHandle(context, datum + offset, axis, upper, m_Settings.handleIdleColor, out var u,
                    drawConnector: false, valueName: "Max", labelAbove: true, clampNonNegative: clampNonNegative))
            {
                newUpper = u;
                changed = true;
            }

            // Normalize an inverted pair so grips cross/swap colors and the local definition matches the live joint (which the native engine also swaps).
            if (changed && newLower > newUpper)
                (newLower, newUpper) = (newUpper, newLower);

            return changed;
        }

        // The one-sided layout convention for linear constraint gizmos: limits sit on the side this offset points to, value grips on the opposite side.
        // The side is fixed relative to the axis direction (it rotates with the constraint), computed from the same cross product the old band used.
        // The magnitude is half the editing gizmo size, the grips' familiar distance from the axis, following the Editing Gizmo Scale setting.
        // Zero when the axis is degenerate against the view plane, which leaves everything on the axis with no band drawn.
        private static Vector3 LimitSideOffset(in PhysicsSceneHandleContext context, Vector3 axis, Vector3 at)
        {
            var perpendicular = Vector3.Cross(context.HandleDirection, axis);
            if (perpendicular.sqrMagnitude <= 1e-6f)
                return Vector3.zero;

            return perpendicular.normalized * (PhysicsSceneHandles.EditingGizmoSize(context, at) * 0.5f);
        }

        // The anchor frame currently shown for one side.
        // When that side is auto-anchored, returns the live joint's anchor (recomputed at build, so the authored value is not the actual position).
        // Otherwise returns the authored anchor.
        private static PhysicsTransform EffectiveAnchorTransform(PhysicsConstraint constraint, bool isA)
        {
            var auto = isA ? constraint.autoAnchorA : constraint.autoAnchorB;
            if (auto && constraint.hasJoint)
                return isA ? constraint.joint.localAnchorA : constraint.joint.localAnchorB;

            return isA ? constraint.localAnchorA : constraint.localAnchorB;
        }

        // The anchor position currently shown for one side (see EffectiveAnchorTransform).
        // Keeps the distance grip rooted at the same spot as the anchor handle the user sees.
        private static Vector2 EffectiveAnchor(PhysicsConstraint constraint, bool isA) => EffectiveAnchorTransform(constraint, isA).position;

        // Draws a coordinate label at the given position (world, or local to the current Handles drawing scope).
        // Shares the geometry handles' label style so both tools use the same colors and background plate.
        private static void DrawLabel(in PhysicsSceneHandleContext context, Vector3 position, string text)
            => Handles.Label(position, text, PhysicsSceneHandles.LabelStyle(context));

        #region Internal

        // Dims the read-only auto-anchor frame relative to the editable one, using the same color at a lower alpha.
        private const float AutoAnchorAlpha = 0.6f;

        // Key EditorDialog persists the shared-consent dialog's "don't ask again" checkbox under, prefixed the same
        // way EditorDialog itself prefixes every opt-out key; that prefix is internal to EditorDialog so it is
        // reproduced here rather than referenced.
        private const string SharedConsentOptOutKey = "PhysicsConstraintAnchorTool.ConfirmSharedEdit";
        private const string DialogOptOutPrefsPrefix = "DialogOptOut.";

        // Re-armed on each activation; whether we prompt at all is controlled by confirmSharedEdit.
        [AutoStaticsCleanup] private static SharedConsent s_SharedConsent;

        private GUIContent m_Icon;

        // The shared geometry-tool visual settings (the Preferences > 2D > PhysicsCore page).
        // Loaded on activation so the anchor handles use the same Handle Size, Anchor/Hover colors, and label mode as the geometry tool.
        private readonly PhysicsGeometryToolSettings m_Settings = new();

        #endregion
    }
}
