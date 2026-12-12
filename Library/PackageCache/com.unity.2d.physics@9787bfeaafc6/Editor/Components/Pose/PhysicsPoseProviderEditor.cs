using System;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Reusable editor base for components that derive PhysicsPoseProvider (they depend on an owning PhysicsPose).
    // Mirrors the runtime base: it provides the shared Pose dependency section as a builder a derived editor can place wherever it wants.
    // Also provides a modest default inspector for a subclass with no editor of its own.
    // Targets child classes, so PhysicsAreaEditor (more specific) still wins for areas.
    [CustomEditor(typeof(PhysicsPoseProvider), editorForChildClasses: true)]
    [CanEditMultipleObjects]
    internal class PhysicsPoseProviderEditor : PhysicsComponentEditor
    {
        // No live Info to refresh on the generic base; a concrete subclass editor overrides this if it has any.
        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime) { }

        // Default inspector for a PhysicsPoseProvider subclass with no editor of its own.
        // Shows the surfaced custom properties, then the shared Pose section, then the subclass's own fields.
        // Pose comes first to match the concrete editors, so the dependency sits in the same place on every component.
        public override VisualElement CreateInspectorGUI()
        {
            BeginInspector();

            var root = new VisualElement();

            AppendMultiWorldNotice(root);
            AppendCustomPropertiesSection(root);
            BuildPoseSection(root);
            BuildExternalSubclassFields(root, "Properties", L10n.Tr(((PhysicsPoseProvider)target).propertiesSectionTitle));

            ApplyPlayModeLock();

            return root;
        }

        // The shared Pose dependency section: the Source enum (Auto / Custom).
        // Auto shows a read-only read-out of the resolved pose plus a Refresh button that re-runs the hierarchy search.
        // Custom shows an editable explicit Pose Target.
        // Built once then toggled by style.display from a TrackPropertyValue.
        // Returns an action that re-reads the resolved pose.
        // A derived editor can call it from its own event handlers (e.g. after a rebuild that may change which pose resolves).
        protected Action BuildPoseSection(VisualElement root)
        {
            var poseFoldout = CreateSection("Dependency", L10n.Tr("Pose"), defaultExpanded: false);
            root.Add(poseFoldout);
            var top = AddLockable(poseFoldout);
            var sourceProp = serializedObject.FindProperty(nameof(PhysicsPoseProvider.m_Source));
            var poseProp = serializedObject.FindProperty(nameof(PhysicsPoseProvider.m_Pose));

            top.Add(new PropertyField(sourceProp, L10n.Tr("Pose Source"))
            {
                tooltip = L10n.Tr("How the owning pose is found: automatically from this GameObject and its parents, or an explicit reference.")
            });

            // Custom: the editable explicit reference.
            var customPoseField = new PropertyField(poseProp, L10n.Tr("Pose Target"))
            {
                tooltip = L10n.Tr("The pose whose body this component's physics is attached to.")
            };
            top.Add(customPoseField);

            // Warning: Custom is selected but nothing is assigned, so this component has no pose to attach its physics to.
            // Sits under the Pose Target property it is about; the section header carries the same warning while the foldout is collapsed.
            var noPoseHelp = new HelpBox(string.Format(L10n.Tr("No {0} assigned."), nameof(PhysicsPose)), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(noPoseHelp);
            noPoseHelp.style.marginTop = 6;
            top.Add(noPoseHelp);

            // Auto: a read-only display of the resolved pose, plus a button to re-run the search.
            // A raw ObjectField doesn't inherit the inspector's label alignment that PropertyField gets, so add the aligned-field class explicitly.
            var resolvedPoseField = new ObjectField(L10n.Tr("Pose Target"))
            {
                objectType = typeof(PhysicsPose),
                tooltip = L10n.Tr("The pose whose body this component's physics is attached to.")
            };
            resolvedPoseField.AddToClassList(ObjectField.alignedFieldUssClassName);
            resolvedPoseField.SetEnabled(false);
            top.Add(resolvedPoseField);

            var refreshButton = new Button
            {
                text = L10n.Tr("Refresh Pose")
            };
            var refreshRow = CreateValueColumnRow(refreshButton);
            top.Add(refreshRow);

            void SyncResolvedPose()
            {
                var provider = target as PhysicsPoseProvider;
                if (provider != null)
                    resolvedPoseField.SetValueWithoutNotify(provider.resolvedPose);
            }

            refreshButton.clicked += () =>
            {
                foreach (var t in targets)
                    (t as PhysicsPoseProvider)?.Apply();
                SyncResolvedPose();
                RepaintAllViews();
            };

            void RefreshNoPoseWarning()
            {
                var show = !sourceProp.hasMultipleDifferentValues
                    && !poseProp.hasMultipleDifferentValues
                    && sourceProp.enumValueIndex == (int)PhysicsPoseProvider.PoseSource.Custom
                    && poseProp.objectReferenceValue == null;

                noPoseHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                SetSectionNotice(poseFoldout, nameof(noPoseHelp), show ? HelpBoxMessageType.Warning : null);
            }

            void UpdatePoseSourceUI()
            {
                var auto = sourceProp.enumValueIndex == (int)PhysicsPoseProvider.PoseSource.Auto;
                customPoseField.style.display = auto ? DisplayStyle.None : DisplayStyle.Flex;
                resolvedPoseField.style.display = auto ? DisplayStyle.Flex : DisplayStyle.None;
                refreshRow.style.display = auto ? DisplayStyle.Flex : DisplayStyle.None;
                if (auto)
                    SyncResolvedPose();

                RefreshNoPoseWarning();
            }

            UpdatePoseSourceUI();
            top.TrackPropertyValue(sourceProp, _ => UpdatePoseSourceUI());
            top.TrackPropertyValue(poseProp, _ => RefreshNoPoseWarning());

            return SyncResolvedPose;
        }
    }
}
