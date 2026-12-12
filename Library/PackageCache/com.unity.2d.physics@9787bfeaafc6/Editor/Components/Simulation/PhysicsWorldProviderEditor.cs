using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Reusable editor base for components that derive PhysicsWorldProvider (they build physics into a world addressed by a Physics Simulation World asset).
    // Mirrors the runtime base: it provides the shared World section as a builder a derived editor can place wherever it wants.
    // Also provides a modest default inspector for a subclass that ships no editor of its own, so a third-party provider is usable out of the box.
    // Targets child classes, so PhysicsPose's own PhysicsPoseEditor (more specific) still wins for PhysicsPose.
    [CustomEditor(typeof(PhysicsWorldProvider), editorForChildClasses: true)]
    [CanEditMultipleObjects]
    internal class PhysicsWorldProviderEditor : PhysicsComponentEditor
    {
        // The world-reference field label and tooltip, shared so any reuse stays identical if either is reworded.
        internal static readonly string SimulationWorldLabel = L10n.Tr("Simulation World");
        internal static readonly string SimulationWorldTooltip = L10n.Tr("The world this component builds into, identified by this asset. Created on demand if no other owner has it yet, and kept alive by this component while enabled.");

        // No live Info to refresh on the generic base; a concrete subclass editor overrides this if it has any.
        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime) { }

        // Default inspector for a PhysicsWorldProvider subclass with no editor of its own (e.g. a custom rope).
        // Shows the surfaced custom properties, then the subclass's own fields, then the shared Simulation section.
        public override VisualElement CreateInspectorGUI()
        {
            BeginInspector();

            var root = new VisualElement();

            AppendCustomPropertiesSection(root);
            BuildExternalSubclassFields(root, "Properties", L10n.Tr("Properties"));
            BuildSimulationSection(root);

            ApplyPlayModeLock();

            return root;
        }

        // The shared Simulation section: a source picker plus the one reference the chosen source uses.
        // Default World shows nothing; Simulation World shows the asset slot (Select when assigned, Make Asset when empty).
        // A warning appears when Simulation World is chosen with no asset assigned, since the component then has no effect until it is.
        protected void BuildSimulationSection(VisualElement root)
        {
            var simulationFoldout = CreateSection("Dependency", L10n.Tr("Simulation"), defaultExpanded: false);
            root.Add(simulationFoldout);
            var top = AddLockable(simulationFoldout);

            var sourceProp = serializedObject.FindProperty(nameof(PhysicsWorldProvider.m_Source));
            var worldProp = serializedObject.FindProperty(nameof(PhysicsWorldProvider.m_SimulationWorld));

            var sourceField = new PropertyField(sourceProp, L10n.Tr("Simulation Source"))
            {
                tooltip = L10n.Tr("How this component chooses its world: the default world, or a Simulation World asset it owns.")
            };
            top.Add(sourceField);

            // Simulation World source: the owned world-identity asset, in a slot with Select and Make Asset.
            // Wrapped in a row so the whole slot can be shown or hidden as one unit.
            var worldRow = new VisualElement();
            AddAssetSlot(worldRow, worldProp, SimulationWorldLabel, makeAssetOverride: () => MakeWorldAsset(worldProp), fieldTooltip: SimulationWorldTooltip);
            top.Add(worldRow);

            void UpdateSourceDisplay()
            {
                var source = (PhysicsWorldProvider.SimulationSource)sourceProp.enumValueIndex;
                worldRow.style.display = source == PhysicsWorldProvider.SimulationSource.SimulationWorld ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateSourceDisplay();
            sourceField.TrackPropertyValue(sourceProp, _ =>
            {
                // Clear the reference the new mode does not use so a stale value never lingers.
                // Write it through the SerializedProperty so the change is one undo step and OnValidate rebuilds.
                var source = (PhysicsWorldProvider.SimulationSource)sourceProp.enumValueIndex;
                if (source != PhysicsWorldProvider.SimulationSource.SimulationWorld)
                    worldProp.objectReferenceValue = null;
                serializedObject.ApplyModifiedProperties();

                UpdateSourceDisplay();
            });

            // Warning panel: Simulation World is selected but no asset is assigned, so this component has no effect.
            // Sits under the world slot it is about.
            var noWorldHelp = new HelpBox(L10n.Tr("Simulation Source is Simulation World but no asset is assigned, so this component has no effect."), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(noWorldHelp);
            noWorldHelp.style.marginTop = 6;
            top.Insert(top.IndexOf(worldRow) + 1, noWorldHelp);

            void RefreshNoWorldWarning()
            {
                var simulationWorldSourced = (PhysicsWorldProvider.SimulationSource)sourceProp.enumValueIndex == PhysicsWorldProvider.SimulationSource.SimulationWorld;
                var show = simulationWorldSourced && worldProp.objectReferenceValue == null;
                noWorldHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                SetSectionNotice(simulationFoldout, nameof(noWorldHelp), show ? HelpBoxMessageType.Warning : null);
            }

            noWorldHelp.TrackPropertyValue(sourceProp, _ => RefreshNoWorldWarning());
            noWorldHelp.TrackPropertyValue(worldProp, _ => RefreshNoWorldWarning());
            RefreshNoWorldWarning();

            // The assigned world asset's content, per the Definition Display preference (hidden, read-only, or edited inline).
            // A world is an asset-only reference (no local alternative), so the panel exists only while an asset is assigned.
            // With several objects selected referencing different worlds, the panel is cleared, since a single-asset preview would be misleading.
            var worldPanel = new VisualElement();
            top.Add(worldPanel);

            void RebuildWorldPanel()
            {
                worldPanel.Clear();

                var simulationWorldSourced = !sourceProp.hasMultipleDifferentValues && (PhysicsWorldProvider.SimulationSource)sourceProp.enumValueIndex == PhysicsWorldProvider.SimulationSource.SimulationWorld;
                if (!simulationWorldSourced || worldProp.hasMultipleDifferentValues || IsBrokenAssetReference(worldProp) || worldProp.objectReferenceValue is not PhysicsSimulationWorld world)
                {
                    ApplyInlinePanelStyle(worldPanel, show: false);
                    return;
                }

                ApplyInlinePanelStyle(worldPanel, show: PhysicsSimulationWorldEditor.BuildWorldValuePanel(worldPanel, world, PhysicsInspectorPrefs.definitionDisplay));
            }

            RebuildWorldPanel();
            worldPanel.TrackPropertyValue(sourceProp, _ => RebuildWorldPanel());
            worldPanel.TrackPropertyValue(worldProp, _ => RebuildWorldPanel());
        }

        // Create a new Simulation World asset and assign it to the slot.
        // This is the Make Asset action for the world slot, giving an empty field a one-click way to author its world, matching Make Asset on the definition slots.
        internal static void MakeWorldAsset(SerializedProperty worldProp)
        {
            CreateAssetAndAssign(CreateInstance<PhysicsSimulationWorld>(), nameof(PhysicsSimulationWorld), worldProp);
        }

        // Ask where to save a new asset, then assign it to the slot on every inspected target.
        // The assignment waits for the file to exist: assigning an unsaved instance leaves a reference that is dropped on serialization, most visibly when the inspected object is itself an asset.
        internal static void CreateAssetAndAssign(ScriptableObject asset, string defaultName, SerializedProperty slot)
        {
            if (!PhysicsAssetCreation.SaveNewAsset(asset, defaultName))
                return;

            slot.objectReferenceValue = asset;
            slot.serializedObject.ApplyModifiedProperties();
        }
    }
}
