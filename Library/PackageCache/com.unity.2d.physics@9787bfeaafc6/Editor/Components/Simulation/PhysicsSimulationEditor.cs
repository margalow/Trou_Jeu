using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // A simulation is never editable during play, and has no preference to opt in with, so playModeEditTarget is left at the base default of None.
    // Changing the world reference creates or destroys a world under a running scene, and Persist Across Scenes only decides anything before a scene loads.
    [CustomEditor(typeof(PhysicsSimulation))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsSimulationEditor : PhysicsComponentEditor
    {
        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime)
        {
            // The subscription is to a static event, so a step can still reach an editor whose target is no longer a simulation.
            var simulation = target as PhysicsSimulation;
            if (simulation == null || simulation.world != world)
                return;

            // Only read back live values that are actually on screen; a collapsed or hidden field is wasted effort.
            // Each struct is read independently so we never query counters while only the profile is shown, or vice versa.

            var readCounters = IsValueVisible(m_CountersField);
            var readProfile = IsValueVisible(m_ProfileField);
            if (!readCounters && !readProfile)
                return;

            if (!ThrottleInfo(deltaTime))
                return;

            if (readCounters)
                m_WorldCounters = world.counters;
            if (readProfile)
                m_WorldProfile = world.profile;
        }

        // True when the field's live value is actually visible, so it is worth reading from the simulation.
        // Requires the field's own struct foldout to be expanded (its numbers shown) and the field attached to a panel.
        // Also requires no collapsed ancestor (a closed Info foldout) hiding it.
        private static bool IsValueVisible(PropertyField field)
        {
            if (field?.panel == null)
                return false;

            // The struct renders as a Foldout; collapsed means its values are hidden, so reading them is wasted.
            var foldout = field.Q<Foldout>();
            if (foldout == null || !foldout.value)
                return false;

            // A collapsed Info foldout sets its content display to None, which hides this field.
            for (VisualElement element = field; element != null; element = element.parent)
                if (element.resolvedStyle.display == DisplayStyle.None)
                    return false;

            return true;
        }

        public override VisualElement CreateInspectorGUI()
        {
            BeginInspector();

            var root = new VisualElement();

            // The world this component keeps alive, addressed by its identity asset.
            // The slot offers Select when assigned and Make Asset when empty, matching the definition slots elsewhere; it has no local alternative, so no Make Local.
            var top = AddLockable(root);
            var worldProp = serializedObject.FindProperty(nameof(PhysicsSimulation.m_SimulationWorld));
            AddAssetSlot(top, worldProp, PhysicsWorldProviderEditor.SimulationWorldLabel,
                makeAssetOverride: () => PhysicsWorldProviderEditor.MakeWorldAsset(worldProp),
                fieldTooltip: L10n.Tr("The world this component keeps alive while enabled. Empty owns nothing."));

            // Warning: no world assigned, so this component owns nothing and has no effect.
            // Sits under the slot it is about, which is the only property this component has, so no section carries a notice icon for it.
            var noWorldHelp = new HelpBox(L10n.Tr("No Simulation World is assigned, so this component owns no world and has no effect."), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(noWorldHelp);
            noWorldHelp.style.marginTop = 6;
            noWorldHelp.style.marginBottom = 8;
            top.Add(noWorldHelp);

            void RefreshNoWorldWarning() => noWorldHelp.style.display = worldProp.objectReferenceValue == null ? DisplayStyle.Flex : DisplayStyle.None;

            RefreshNoWorldWarning();
            noWorldHelp.TrackPropertyValue(worldProp, _ => RefreshNoWorldWarning());

            // The assigned world asset's content, per the Definition Display preference (hidden, read-only, or edited inline).
            // A world is an asset-only reference (no local alternative), so the panel exists only while an asset is assigned.
            // With several objects selected referencing different worlds, the panel is cleared, since a single-asset preview would be misleading.
            var worldPanel = new VisualElement();
            top.Add(worldPanel);

            void RebuildWorldPanel()
            {
                worldPanel.Clear();

                if (worldProp.hasMultipleDifferentValues || IsBrokenAssetReference(worldProp) || worldProp.objectReferenceValue is not PhysicsSimulationWorld world)
                {
                    ApplyInlinePanelStyle(worldPanel, show: false);
                    return;
                }

                ApplyInlinePanelStyle(worldPanel, show: PhysicsSimulationWorldEditor.BuildWorldValuePanel(worldPanel, world, PhysicsInspectorPrefs.definitionDisplay));
            }

            RebuildWorldPanel();
            worldPanel.TrackPropertyValue(worldProp, _ => RebuildWorldPanel());

            // Persist Across Scenes: keeps the whole GameObject alive across every scene load, not just the world above.
            // Two conditions leave it with nothing to do, and it is disabled with an explanatory HelpBox in either: a GameObject with a parent, which is not a kind that can persist, and a Prefab being edited, which has to stay in the scene Unity gives it.
            // Neither is a SerializedProperty, so both are refreshed on EditorApplication.hierarchyChanged rather than TrackPropertyValue.
            var persistProp = serializedObject.FindProperty(nameof(PhysicsSimulation.m_PersistAcrossScenes));
            var persistField = new PropertyField(persistProp, L10n.Tr("Persist Across Scenes"))
            {
                tooltip = L10n.Tr("Keeps this GameObject alive across every scene load. Affects the whole GameObject, not just this component.")
            };
            top.Add(persistField);

            var persistHelp = new HelpBox(string.Empty, HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(persistHelp);
            persistHelp.style.marginTop = 6;
            persistHelp.style.marginBottom = 8;
            top.Add(persistHelp);

            // Match the runtime's own order: a parent rules persistence out whether or not a Prefab is open, so that message wins when both apply.
            void RefreshPersistState()
            {
                var simulation = (PhysicsSimulation)target;
                var isRoot = simulation.transform.parent == null;
                var isInPrefab = EditorSceneManager.IsPreviewSceneObject(simulation);
                var canPersist = isRoot && !isInPrefab;

                persistField.SetEnabled(canPersist);

                persistHelp.style.display = canPersist ? DisplayStyle.None : DisplayStyle.Flex;

                // Only a root inside a Prefab is stopped by the Prefab; every other case is the hierarchy one, including a non-root inside a Prefab, which matches the order the runtime applies them in.
                persistHelp.text = isRoot && isInPrefab
                    ? L10n.Tr("Persist Across Scenes is not available while editing a Prefab.")
                    : L10n.Tr("Persist Across Scenes is only available on a root GameObject with no parent.");
            }

            RefreshPersistState();
            persistField.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                EditorApplication.hierarchyChanged += RefreshPersistState;
                RefreshPersistState();
            });
            persistField.RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.hierarchyChanged -= RefreshPersistState);

            // Live info: the final top-level section (not lockable so it stays readable during play).
            var infoFoldout = CreateSection("Info", L10n.Tr("Info"), defaultExpanded: false);
            m_CountersField = AddInfoField(infoFoldout, nameof(m_WorldCounters));
            m_ProfileField = AddInfoField(infoFoldout, nameof(m_WorldProfile));
            root.Add(infoFoldout);

            // The live world handle, surfaced at the top of Info.
            // The world can appear or disappear without any property change here (an owner elsewhere, or this component enabling), so refresh on the registry's changed event.
            var sim = (PhysicsSimulation)target;
            var refreshHandleInfo = AddWorldHandleInfo(infoFoldout, () => sim.world.isValid, () => sim.world.index, () => sim.world.generation);
            void OnWorldsChanged() => infoFoldout.schedule.Execute(refreshHandleInfo);
            infoFoldout.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                PhysicsWorldRegistry.changed += OnWorldsChanged;
                refreshHandleInfo();
            });
            infoFoldout.RegisterCallback<DetachFromPanelEvent>(_ => PhysicsWorldRegistry.changed -= OnWorldsChanged);

            ApplyPlayModeLock();

            return root;
        }

        #region Internal

        // Live world info, surfaced read-only under the Info foldout.
        // Private storage (not API), serialized so this editor's SerializedObject can bind them; refreshed while the foldout is open.
        [SerializeField] private PhysicsWorld.WorldCounters m_WorldCounters;
        [SerializeField] private PhysicsWorld.WorldProfile m_WorldProfile;

        private PropertyField m_CountersField;
        private PropertyField m_ProfileField;

        #endregion
    }
}
