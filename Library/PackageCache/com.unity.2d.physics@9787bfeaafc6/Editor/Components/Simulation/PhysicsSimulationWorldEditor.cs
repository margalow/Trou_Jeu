using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    [CustomEditor(typeof(PhysicsSimulationWorld))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsSimulationWorldEditor : UnityEditor.Editor
    {
        // The serialized backing-field names for the asset's private fields (not nameof-reachable from here).
        private const string DefinitionPath = "m_Definition";
        private const string UserDataPath = "m_UserData";

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();

            BuildWorldContent(root, serializedObject);

            return root;
        }

        // Build the world asset's content into a container: the Definition slot, the referenced definition's inline panel, and the User Data.
        // Shared by this asset inspector and the inline world panel a provider component shows beneath its Simulation World slot.
        private static void BuildWorldContent(VisualElement container, SerializedObject worldObject)
        {
            // Definition: the shared configuration this world is built from, in a slot with Select and Make Asset.
            // The world stores only a reference (no local definition), so Make Asset creates a fresh definition asset rather than converting local data.
            var definitionProp = worldObject.FindProperty(DefinitionPath);
            var definitionField = PhysicsComponentEditor.AddAssetSlot(container, definitionProp, L10n.Tr("Definition"),
                makeAssetOverride: () => MakeDefinitionAsset(definitionProp),
                fieldTooltip: L10n.Tr("The shared configuration this world is built from. When empty, the world uses the default settings."));

            // The referenced definition's values, per the Definition Display preference (hidden, read-only, or edited inline).
            // An asset-only slot: with nothing assigned there is no local alternative to show, so the panel is simply absent.
            var panel = new VisualElement();
            container.Add(panel);
            RebuildDefinitionPanel(panel, definitionProp);
            definitionField.TrackPropertyValue(definitionProp, _ => RebuildDefinitionPanel(panel, definitionProp));

            // User Data: the optional user data carried by this world, drawn by its own property drawer.
            // Bound explicitly: the asset inspector auto-binds its root, but the inline world panel has no bound ancestor.
            var userDataField = new PropertyField(worldObject.FindProperty(UserDataPath));
            userDataField.Bind(worldObject);
            container.Add(userDataField);
        }

        // Build the panel content for an assigned Simulation World asset per the given display mode: nothing (Off), read-only (View), or editable inline.
        // Mirrors PhysicsComponentEditor.BuildAssetValuePanel, but a world is not a value asset: its content is the Definition slot (with the definition's own inline panel) and the User Data.
        // No shared-asset notice of its own: the nested definition panel carries one when a definition is assigned, and two stacked notices read as a glitch.
        // Returns whether any content was built, which is whether the caller should show the panel.
        internal static bool BuildWorldValuePanel(VisualElement container, PhysicsSimulationWorld physicsSimulationWorld, AssetPanelDisplay display)
        {
            if (display == AssetPanelDisplay.Off)
                return false;

            var inner = new VisualElement();
            container.Add(inner);

            BuildWorldContent(inner, new SerializedObject(physicsSimulationWorld));

            if (display == AssetPanelDisplay.View)
                inner.SetEnabled(false);

            return true;
        }

        // Rebuild the definition panel for the currently referenced definition asset.
        private static void RebuildDefinitionPanel(VisualElement panel, SerializedProperty definitionProp)
        {
            panel.Clear();

            var asset = definitionProp.objectReferenceValue;
            if (asset == null || definitionProp.hasMultipleDifferentValues || PhysicsComponentEditor.IsBrokenAssetReference(definitionProp))
            {
                PhysicsComponentEditor.ApplyInlinePanelStyle(panel, show: false);
                return;
            }

            var show = PhysicsComponentEditor.BuildAssetValuePanel(panel, asset, PhysicsInspectorPrefs.definitionDisplay);
            PhysicsComponentEditor.ApplyInlinePanelStyle(panel, show: show);
        }

        // Create a new Simulation Definition asset and assign it to the slot.
        // This is the Make Asset action for the Definition slot, giving an empty field a one-click way to author its configuration, matching Make Asset elsewhere.
        private static void MakeDefinitionAsset(SerializedProperty definitionProp)
        {
            PhysicsWorldProviderEditor.CreateAssetAndAssign(CreateInstance<PhysicsSimulationDefinition>(), nameof(PhysicsSimulationDefinition), definitionProp);
        }
    }
}
