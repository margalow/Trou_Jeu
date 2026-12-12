using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // One editor for every constraint component.
    // Each concrete type exposes its local definition and asset slot under the shared field names on PhysicsConstraint, bound generically here.
    [CustomEditor(typeof(PhysicsConstraint), editorForChildClasses: true)]
    [CanEditMultipleObjects]
    internal class PhysicsConstraintEditor : PhysicsComponentEditor
    {
        // A constraint is editable during play only when the user opts in, since applying a joint definition writes the joint's whole state at once.
        // That discards the solver's cached state for the joint and can destabilize the simulation, which is what the warning beside the preference is about.
        protected override PhysicsPlayModeEditPrefs.PlayModeEditTargets playModeEditTarget => PhysicsPlayModeEditPrefs.PlayModeEditTargets.Constraint;

        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime)
        {
            if (!showInfo)
                return;

            var constraint = target as PhysicsConstraint;
            if (constraint == null)
                return;

            if (m_InfoFoldout == null || !m_InfoFoldout.value || !constraint.hasJoint || constraint.joint.world != world)
                return;

            if (!ThrottleInfo(deltaTime))
                return;

            var joint = constraint.joint;
            m_ConstraintForce = joint.currentConstraintForce;
            m_ConstraintTorque = joint.currentConstraintTorque;
            m_JointThreshold = constraint.jointThreshold;
        }

        public override VisualElement CreateInspectorGUI()
        {
            BeginInspector();

            var root = new VisualElement();

            var constraint = (PhysicsConstraint)target;

            // Warning panel at the top: shown when the constraint is active but has no joint.
            // The cause is worked out from the constraint's state so it names the real one.
            // Stays live in play and refreshes on the constraint's joint events and its EnabledChanged signal (no polling).
            var jointHelp = new HelpBox(string.Empty, HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(jointHelp);
            jointHelp.style.marginTop = 4;
            jointHelp.style.marginBottom = 8;
            root.Add(jointHelp);

            // Warning panel for the one cause the user can fix from here: Pose A is searched for and none was found.
            // Kept separate from the box above because it carries an action, and because only this cause has one.
            var addPoseHelp = CreateAddPoseBox(L10n.Tr("This Physics Constraint will have no effect without a Physics Pose."), () =>
            {
                // Adds to every selected constraint's GameObject, skipping any that already resolved Pose A (a shared parent means one add can satisfy several).
                // Apply re-resolves both poses straight away, the same call the Refresh Poses button makes.
                foreach (var t in targets)
                {
                    if (t is not PhysicsConstraint selected || !selected.needsPoseOnThisGameObject)
                        continue;

                    Undo.AddComponent<PhysicsPose>(selected.gameObject);
                    selected.Apply();
                }

                RepaintAllViews();
            });
            root.Add(addPoseHelp);

            // A second warning, also at the top: this constraint is anchored to a pose in Composite Mode (never has a body).
            // Independent of the joint-missing warning above; both can show at once.
            var compositeModeHelp = new HelpBox(string.Empty, HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(compositeModeHelp);
            compositeModeHelp.style.marginBottom = 8;
            root.Add(compositeModeHelp);

            // A third top warning, for the slider/wheel only (autoAxis is always false elsewhere): Auto Axis needs the anchors apart to
            // derive a direction, but an auto anchor places them together at build, so the joint falls back to the world X axis.
            var autoAxisHelp = new HelpBox(L10n.Tr("Auto Axis cannot derive a slide axis because an Auto anchor makes the anchors coincide. The world X axis is used."), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(autoAxisHelp);
            autoAxisHelp.style.marginBottom = 8;
            root.Add(autoAxisHelp);

            // The surfaced custom properties, first of the sections but below the warnings, which have to stay at the very top to be seen.
            AppendCustomPropertiesSection(root);

            void RefreshAutoAxisWarning()
            {
                var show = constraint != null && constraint.autoAxis && (constraint.autoAnchorA || constraint.autoAnchorB);
                autoAxisHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }

            // The flags live in the definition, so refresh on any inspector edit (local definition) and on the joint events (asset-driven changes rebuild the joint).
            autoAxisHelp.TrackSerializedObjectValue(serializedObject, _ => RefreshAutoAxisWarning());

            // Pose dependency foldout, kept first so the connected-pose wiring reads before the authoring content.
            // Pose A uses Source Auto/Custom; Pose B is always an explicit reference.
            // Either one left unassigned warns under its own property, not in the box above.
            // Collapsed by default.
            var poseFoldout = CreateSection("Dependency", L10n.Tr("Pose"), defaultExpanded: false);
            root.Add(poseFoldout);
            var top = AddLockable(poseFoldout);
            var sourceProp = serializedObject.FindProperty(nameof(PhysicsConstraint.m_Source));
            var poseAProp = serializedObject.FindProperty(nameof(PhysicsConstraint.m_PoseA));
            var poseBProp = serializedObject.FindProperty(nameof(PhysicsConstraint.m_PoseB));

            top.Add(new PropertyField(sourceProp, L10n.Tr("Pose A Source"))
            {
                tooltip = L10n.Tr("How Pose A is found: automatically from this GameObject and its parents, or an explicit reference.")
            });

            // Custom: the editable explicit Pose A reference.
            var customPoseAField = new PropertyField(poseAProp, L10n.Tr("Pose A Target"))
            {
                tooltip = L10n.Tr("The first pose this constraint connects.")
            };
            top.Add(customPoseAField);

            // Warning: Pose A Source is Custom but nothing is assigned, so there is no first pose to connect.
            // Sits under the property it is about; the section header carries the same warning while the foldout is collapsed.
            var noPoseAHelp = new HelpBox(string.Format(L10n.Tr("No {0} assigned."), nameof(PhysicsPose)), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(noPoseAHelp);
            noPoseAHelp.style.marginTop = 6;
            top.Add(noPoseAHelp);

            // Auto: a read-only display of the resolved Pose A, plus a button to re-run the search.
            var resolvedPoseAField = new ObjectField(L10n.Tr("Pose A Target"))
            {
                objectType = typeof(PhysicsPose),
                tooltip = L10n.Tr("The first pose this constraint connects.")
            };
            resolvedPoseAField.AddToClassList(ObjectField.alignedFieldUssClassName);
            resolvedPoseAField.SetEnabled(false);
            top.Add(resolvedPoseAField);

            var refreshButton = new Button
            {
                text = L10n.Tr("Refresh Poses")
            };
            var refreshRow = CreateValueColumnRow(refreshButton);

            // Pose B: always the explicit reference.
            top.Add(new PropertyField(poseBProp, L10n.Tr("Pose B Target"))
            {
                tooltip = L10n.Tr("The second pose this constraint connects.")
            });

            // Warning: nothing is assigned, so there is no second pose to connect.
            // Sits under the property it is about; the section header carries the same warning while the foldout is collapsed.
            var noPoseBHelp = new HelpBox(string.Format(L10n.Tr("No {0} assigned."), nameof(PhysicsPose)), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(noPoseBHelp);
            noPoseBHelp.style.marginTop = 6;
            top.Add(noPoseBHelp);

            // Refresh Poses re-resolves both poses and recreates the joint; it sits below both pose fields.
            top.Add(refreshRow);

            void RefreshUnassignedPoseWarnings()
            {
                var showA = !sourceProp.hasMultipleDifferentValues
                    && !poseAProp.hasMultipleDifferentValues
                    && sourceProp.enumValueIndex == (int)PhysicsConstraint.PoseSource.Custom
                    && poseAProp.objectReferenceValue == null;

                var showB = !poseBProp.hasMultipleDifferentValues && poseBProp.objectReferenceValue == null;

                noPoseAHelp.style.display = showA ? DisplayStyle.Flex : DisplayStyle.None;
                noPoseBHelp.style.display = showB ? DisplayStyle.Flex : DisplayStyle.None;

                SetSectionNotice(poseFoldout, nameof(noPoseAHelp), showA ? HelpBoxMessageType.Warning : null);
                SetSectionNotice(poseFoldout, nameof(noPoseBHelp), showB ? HelpBoxMessageType.Warning : null);
            }

            void SyncResolvedPoseA()
            {
                if (constraint != null)
                    resolvedPoseAField.SetValueWithoutNotify(constraint.resolvedPoseA);
            }

            refreshButton.clicked += () =>
            {
                foreach (var t in targets)
                    (t as PhysicsConstraint)?.Apply();
                SyncResolvedPoseA();
                RepaintAllViews();
            };

            void UpdatePoseASourceUI()
            {
                var auto = sourceProp.enumValueIndex == (int)PhysicsConstraint.PoseSource.Auto;
                customPoseAField.style.display = auto ? DisplayStyle.None : DisplayStyle.Flex;
                resolvedPoseAField.style.display = auto ? DisplayStyle.Flex : DisplayStyle.None;
                if (auto)
                    SyncResolvedPoseA();

                RefreshUnassignedPoseWarnings();
            }

            UpdatePoseASourceUI();
            top.TrackPropertyValue(sourceProp, _ => UpdatePoseASourceUI());
            top.TrackPropertyValue(poseAProp, _ => RefreshUnassignedPoseWarnings());
            top.TrackPropertyValue(poseBProp, _ => RefreshUnassignedPoseWarnings());

            // Definition foldout: the Definition Asset slot, then the local definition (no asset) or nothing (asset assigned).
            var definitionProp = serializedObject.FindProperty(PhysicsConstraint.DefinitionAssetFieldName);
            if (definitionProp != null)
            {
                var definitionFoldout = CreateSection("Definition", L10n.Tr("Definition"), defaultExpanded: false);
                root.Add(definitionFoldout);
                var definitionContent = AddLockable(definitionFoldout);

                var definitionField = AddAssetSlot(definitionContent, definitionProp, L10n.Tr("Definition Asset"), PhysicsConstraint.DefinitionFieldName);

                var config = new VisualElement();
                definitionContent.Add(config);
                RebuildLocalPanel(config, definitionProp, PhysicsConstraint.DefinitionFieldName);
                definitionField.TrackPropertyValue(definitionProp, _ => RebuildLocalPanel(config, definitionProp, PhysicsConstraint.DefinitionFieldName));
            }

            // Events: top-level section.
            // How joint callbacks are dispatched: Target (default) sends to an explicit object; Events invokes this component's own UnityEvents.
            // Skipped for the ignore joint, whose threshold callback is unused.
            if (showEvents)
                BuildEventsSection(root);

            // User Data: top-level section.
            BuildUserDataSection(root, serializedObject.FindProperty(nameof(PhysicsConstraint.m_UserData)));

            // Live info: the final top-level section (not lockable so it stays readable during play).
            // The handle Info is shown for every constraint; the force/torque read-outs are skipped for joints that don't use them (Ignore).
            // The Callbacks sub-foldout is added first so it groups with Handle (inserted at index 0 below) at the top; the flat fields follow last.
            m_InfoFoldout = CreateSection("Info", L10n.Tr("Info"), defaultExpanded: false);

            // Callbacks: how many times the joint-threshold callback was actually dispatched to a valid receiver, Play mode only.
            // Skipped for the ignore joint, whose threshold callback is unused (see showEvents).
            // A sub-foldout for consistency with the area editor's grouping, even though there is only one counter here.
            if (showEvents)
            {
                var callbacks = CreateSection("InfoCallbacks", L10n.Tr("Callbacks"), defaultExpanded: false);
                GreyFoldoutHeader(callbacks);
                AddInfoField(callbacks, nameof(m_JointThreshold)).tooltip = L10n.Tr("How many times the joint-threshold callback was dispatched to a valid receiver this session.");
                m_InfoFoldout.Add(callbacks);

                // Hide the foldout when callbacks are Off, since nothing can be counted.
                void RefreshCallbackCountVisibility() => callbacks.style.display = constraint != null && constraint.callbackSource != PhysicsConstraint.CallbackSourceType.Off ? DisplayStyle.Flex : DisplayStyle.None;
                RefreshCallbackCountVisibility();
                callbacks.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsConstraint.m_CallbackSource)), _ => RefreshCallbackCountVisibility());
            }

            if (showInfo)
            {
                AddInfoField(m_InfoFoldout, nameof(m_ConstraintForce));
                AddInfoField(m_InfoFoldout, nameof(m_ConstraintTorque));
            }

            root.Add(m_InfoFoldout);

            // The constraint's single joint handle, surfaced at the top of Info.
            var refreshHandleInfo = AddHandleInfo(m_InfoFoldout, () => constraint.joint.isValid, () => constraint.joint.physicsHandle);

            // Info panel at the bottom: this constraint asks for joint-threshold callbacks, but its world has Auto Joint Threshold Callbacks off, so none are delivered.
            // Read from the constraint's own joint world; a constraint with no valid joint has no world to read, so the hint stays hidden.
            // Suppressed when the callback source is Off, and never shown for a joint with no threshold callback (see showEvents).
            var callbackSourceProp = serializedObject.FindProperty(nameof(PhysicsConstraint.m_CallbackSource));
            var worldCallbacksHelp = new HelpBox(L10n.Tr("World Joint Threshold Callbacks are Off."), HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(worldCallbacksHelp);
            worldCallbacksHelp.style.marginTop = 6;
            root.Add(worldCallbacksHelp);

            void RefreshWorldCallbacksHelp()
            {
                var show = showEvents
                    && constraint != null
                    && constraint.callbackSource != PhysicsConstraint.CallbackSourceType.Off
                    && constraint.hasJoint
                    && !constraint.joint.world.autoJointThresholdCallbacks;
                worldCallbacksHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }

            worldCallbacksHelp.TrackPropertyValue(callbackSourceProp, _ => RefreshWorldCallbacksHelp());

            void RefreshJointWarning()
            {
                var empty = constraint != null && constraint.isActiveAndEnabled && !constraint.hasJoint;
                var reason = empty ? PhysicsComponentDiagnostics.DescribeNoJointReason(constraint) : null;
                var show = !string.IsNullOrEmpty(reason);
                jointHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (show)
                    jointHelp.text = reason;

                // The two boxes are mutually exclusive: the reason above is null for the missing-pose case so this one owns it.
                addPoseHelp.style.display = empty && constraint.needsPoseOnThisGameObject ? DisplayStyle.Flex : DisplayStyle.None;
            }

            void RefreshCompositeModeWarning()
            {
                var reason = constraint != null ? PhysicsComponentDiagnostics.DescribeCompositeModeWarning(constraint) : null;
                var show = !string.IsNullOrEmpty(reason);
                compositeModeHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (show)
                    compositeModeHelp.text = reason;
            }

            void OnJointChanged(PhysicsConstraint _) => jointHelp.schedule.Execute(() =>
            {
                // The joint event may be the constraint's own destruction (deleting the GameObject destroys the joint with it).
                // This runs a tick later, when the target can already be gone and its SerializedObject dead, so there is nothing left to refresh.
                if (constraint == null)
                    return;

                // Pull edit-mode read-backs (the distance joint's auto-resolved rest distance, the slider/wheel auto-axis rotations) into the bound fields.
                serializedObject.Update();
                RefreshJointWarning();
                RefreshCompositeModeWarning();
                RefreshAutoAxisWarning();
                refreshHandleInfo();
                RefreshWorldCallbacksHelp();
                SyncResolvedPoseA();
            });

            // EnabledChanged fires from OnEnable/OnDisable, covering both component and GameObject toggles.
            // It handles the case where no joint event fires because no joint existed.
            void OnConstraintEnabledChanged() => OnJointChanged(constraint);
            jointHelp.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                constraint.JointCreated += OnJointChanged;
                constraint.JointDestroyed += OnJointChanged;
                constraint.EnabledChanged += OnConstraintEnabledChanged;
                RefreshJointWarning();
                RefreshCompositeModeWarning();
                RefreshAutoAxisWarning();
                refreshHandleInfo();
                RefreshWorldCallbacksHelp();
            });
            jointHelp.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                constraint.JointCreated -= OnJointChanged;
                constraint.JointDestroyed -= OnJointChanged;
                constraint.EnabledChanged -= OnConstraintEnabledChanged;
            });

            // Switching between Auto and Custom, or assigning Pose A by hand, changes which of the two boxes applies.
            // Neither raises a joint event while the constraint has no joint, so track the two properties directly.
            jointHelp.TrackPropertyValue(sourceProp, _ => RefreshJointWarning());
            jointHelp.TrackPropertyValue(poseAProp, _ => RefreshJointWarning());

            ApplyPlayModeLock();

            return root;
        }

        // Callbacks foldout: the Callback Source enum, then either the explicit Callback Target slot (Target) or the joint-threshold UnityEvent (Events).
        // The alternatives are built once and toggled by style.display from a TrackPropertyValue on the source (never re-Bind inside the callback).
        // An Info hint surfaces when the assigned target implements no matching callback interface; it sits under the Callback Target field, inside this foldout.
        private void BuildEventsSection(VisualElement parent)
        {
            var eventsFoldout = CreateSection("Callbacks", L10n.Tr("Callbacks"), defaultExpanded: false);
            parent.Add(eventsFoldout);

            var content = AddLockable(eventsFoldout);

            var sourceProp = serializedObject.FindProperty(nameof(PhysicsConstraint.m_CallbackSource));
            content.Add(new PropertyField(sourceProp, L10n.Tr("Callback Source"))
            {
                tooltip = L10n.Tr("How physics callbacks are delivered: none at all (Off), constraint-centric callbacks to a target (Constraint), raw engine callbacks to a target (Joints), or this component's own events (Events).")
            });

            // Target: the explicit target object that implements the callback interfaces itself.
            var targetProp = serializedObject.FindProperty(nameof(PhysicsConstraint.m_CallbackTarget));
            var customTarget = new PropertyField(targetProp, L10n.Tr("Callback Target"))
            {
                tooltip = L10n.Tr("The object that receives physics callbacks. It implements PhysicsCallbacks.IJointThresholdCallback (Joints) or PhysicsConstraintCallbacks.IJointThresholdCallback (Constraint).")
            };
            content.Add(customTarget);

            // Events: the joint-threshold UnityEvent this component invokes when it is the callback target.
            var events = new VisualElement();
            events.Add(new PropertyField(serializedObject.FindProperty(nameof(PhysicsConstraint.onJointThreshold))));
            content.Add(events);

            // Info hint: the assigned target receives nothing because it implements no matching callback interface.
            // Surface a silent no-op rather than leaving the user wondering why the threshold callback never arrives.
            // Sits under the Callback Target field it is about, rather than at the foot of the inspector.
            var targetHint = new HelpBox(string.Empty, HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(targetHint);
            targetHint.style.marginTop = 6;
            content.Insert(content.IndexOf(customTarget) + 1, targetHint);

            // Dropping a GameObject onto the target field lets Unity pick any MonoBehaviour on it, often a physics component sitting alongside, which never handles callbacks itself.
            // Swap such a pick for the first component on that GameObject that is not ours and implements what the current mode needs, or clear it when there is none.
            void ResolvePickedTarget()
            {
                if (targetProp.hasMultipleDifferentValues || sourceProp.hasMultipleDifferentValues)
                    return;

                if (targetProp.objectReferenceValue is not MonoBehaviour picked)
                    return;

                var source = (PhysicsConstraint.CallbackSourceType)sourceProp.enumValueIndex;
                var resolved = ResolvePickedCallbackTarget(picked, candidate => source == PhysicsConstraint.CallbackSourceType.Joints
                    ? candidate is PhysicsCallbacks.IJointThresholdCallback
                    : candidate is PhysicsConstraintCallbacks.IJointThresholdCallback);

                if (ReferenceEquals(resolved, picked))
                    return;

                targetProp.objectReferenceValue = resolved;
                serializedObject.ApplyModifiedProperties();
            }

            // Show the hint only when an external-target source has a target assigned that doesn't implement the interface that source dispatches to.
            void RefreshCallbackTargetHint()
            {
                var show = false;
                var callbackTarget = targetProp.objectReferenceValue;
                if (callbackTarget != null && !targetProp.hasMultipleDifferentValues && !sourceProp.hasMultipleDifferentValues)
                {
                    var source = (PhysicsConstraint.CallbackSourceType)sourceProp.enumValueIndex;
                    if (source == PhysicsConstraint.CallbackSourceType.Joints && callbackTarget is not PhysicsCallbacks.IJointThresholdCallback)
                    {
                        show = true;
                        targetHint.text = L10n.Tr("The assigned Callback Target doesn't implement PhysicsCallbacks.IJointThresholdCallback, so it receives no callbacks.");
                    }
                    else if (source == PhysicsConstraint.CallbackSourceType.Constraint && callbackTarget is not PhysicsConstraintCallbacks.IJointThresholdCallback)
                    {
                        show = true;
                        targetHint.text = L10n.Tr("The assigned Callback Target doesn't implement PhysicsConstraintCallbacks.IJointThresholdCallback, so it receives no callbacks.");
                    }
                }

                targetHint.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                SetSectionNotice(eventsFoldout, nameof(targetHint), show ? HelpBoxMessageType.Info : null);
            }

            void UpdateCallbackSourceUI()
            {
                var source = (PhysicsConstraint.CallbackSourceType)sourceProp.enumValueIndex;

                // Off shows only the Callback Source dropdown: there is nothing to configure and nothing that can fire.
                var useEvents = source == PhysicsConstraint.CallbackSourceType.Events;
                events.style.display = useEvents ? DisplayStyle.Flex : DisplayStyle.None;

                // The explicit target applies to the two target-driven modes (Joints and Constraint).
                var useTarget = source == PhysicsConstraint.CallbackSourceType.Joints || source == PhysicsConstraint.CallbackSourceType.Constraint;
                customTarget.style.display = useTarget ? DisplayStyle.Flex : DisplayStyle.None;

                RefreshCallbackTargetHint();
            }

            UpdateCallbackSourceUI();
            content.TrackPropertyValue(sourceProp, _ => UpdateCallbackSourceUI());
            content.TrackPropertyValue(targetProp, _ =>
            {
                ResolvePickedTarget();
                RefreshCallbackTargetHint();
            });
        }

        // Whether the Events foldout (joint-threshold callback) is shown.
        // False for the ignore joint, whose threshold callback is unused.
        protected virtual bool showEvents => true;

        // Whether the Info foldout (constraint force/torque) is shown.
        // False for the ignore joint, whose constraint force/torque are unused.
        protected virtual bool showInfo => true;

        #region Internal

        // Live joint state, surfaced read-only under the Info foldout, refreshed while it's open.
        // The m_ prefix is deliberate: an editor-mirror field must never share a name with an inspected component's field.
        // Two same-named binding paths collide and the component field silently stops persisting.
        // Unity nicifies "m_Foo" to the label "Foo", so labels are unaffected.
        [SerializeField] private Vector2 m_ConstraintForce;
        [SerializeField] private float m_ConstraintTorque;

        // Editor-mirror of the runtime callback counter, Play mode only; see PhysicsConstraint.jointThreshold.
        [SerializeField] private int m_JointThreshold;

        private Foldout m_InfoFoldout;

        #endregion
    }
}
