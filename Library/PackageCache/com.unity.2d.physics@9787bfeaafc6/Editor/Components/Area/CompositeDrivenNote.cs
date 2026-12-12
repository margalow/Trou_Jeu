using System;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Builds the shared "driven by a composite" info box, shown identically on a referenced PhysicsPose and on every area belonging to it.
    // It names the single owning PhysicsAreaComposite in a read-only field, so the relationship is obvious from either side without a scene label.
    // The relationship is authored on the composite's Pose layer, so the box carries no control of its own; to detach, the user deletes that Pose layer.
    internal static class CompositeDrivenNote
    {
        // Unity's warning amber, used for the panel border only (the box stays an Info box, not a Warning).
        // The border tint makes composite-driven components stand out in a stacked pose/area list, without the cry-wolf of a real warning; it approximates the warning icon color, which has no API to read exactly.
        private static readonly Color DrivenBorderColor = new(0.98f, 0.73f, 0.02f, 0.75f);

        // Create the box and a refresh action.
        // Call the action with the relevant pose (the inspected pose, or an area's resolved pose), or null to hide the box.
        // The box shows only when the pose is actually owned by a composite, so an unowned pose leaves no empty note behind.
        internal static HelpBox Create(out Action<PhysicsPose> refresh)
        {
            var help = new HelpBox(L10n.Tr("This component is driven by the following:"), HelpBoxMessageType.Info);
            PhysicsComponentEditor.ApplyHelpBoxPanelStyle(help);
            help.style.marginTop = 6;

            // Override the shared gray border with the warning amber so the box stands out in a stacked list, while staying an Info box.
            help.style.borderTopColor = DrivenBorderColor;
            help.style.borderBottomColor = DrivenBorderColor;
            help.style.borderLeftColor = DrivenBorderColor;
            help.style.borderRightColor = DrivenBorderColor;

            // A row inside the help box holds the owning-composite field below the message; the same structure that carried the field (and its Disable button) before.
            // flexGrow on the row makes it fill the box width, so the field's own flexGrow can then extend to the right edge (without it the row is only content-wide and leaves a gap).
            var ownerRow = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    marginTop = 4,
                    flexGrow = 1
                }
            };

            // Read-only: it names which composite drives this so the user can find it; editing happens on the composite's Pose layer, not here.
            var ownerField = new ObjectField(L10n.Tr("Composite"))
            {
                objectType = typeof(PhysicsAreaComposite),
                style = { flexGrow = 1 }
            };
            ownerField.SetEnabled(false);
            ownerRow.Add(ownerField);
            help.Add(ownerRow);

            refresh = pose =>
            {
                PhysicsAreaComposite owner = null;
                var owned = pose != null && CompositePoseOwnership.TryFindOwner(pose, out owner, out _);
                help.style.display = owned ? DisplayStyle.Flex : DisplayStyle.None;
                if (owned)
                    ownerField.SetValueWithoutNotify(owner);
            };

            return help;
        }
    }
}
