using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Picker of eligible concrete component types not yet configured.
    internal sealed class PhysicsComponentTypeDropdown : AdvancedDropdown
    {
        public PhysicsComponentTypeDropdown(List<Type> types, List<Type> families, Action<Type> onPick) : base(new AdvancedDropdownState())
        {
            m_Types = types;
            m_Families = families;
            m_OnPick = onPick;
            // Width floor so labels and the search field fit.
            // AdvancedDropdown has no public max-height; a long list opens a tall window at the screen edge, accepted since the package uses only public API.
            // The search field filters long lists.
            minimumSize = new Vector2(260, 120);
        }

        private sealed class TypeItem : AdvancedDropdownItem
        {
            public readonly Type type;

            public TypeItem(string name, Type type) : base(name) => this.type = type;
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(L10n.Tr("Add Component"));

            // Family groups (e.g. Physics Area Group) listed flat at the top, above concrete types, each with the shared group glyph rather than a script icon.
            // A separator closes the block, so a group entry is not mistaken for one of the alphabetical concrete types below it.
            if (m_Families != null && m_Families.Count > 0)
            {
                foreach (var t in m_Families)
                {
                    var item = new TypeItem(PhysicsDefinitionCatalog.FamilyLabel(t), t);
                    item.icon = PhysicsDefinitionCatalog.FamilyIcon();
                    root.AddChild(item);
                }

                root.AddSeparator();
            }

            foreach (var t in m_Types)
            {
                var item = new TypeItem(ObjectNames.NicifyVariableName(t.Name), t);
                // The component's own icon (honors a [Icon] attribute or custom script icon), same source as the list headers.
                item.icon = EditorGUIUtility.ObjectContent(null, t).image as Texture2D;
                root.AddChild(item);
            }

            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is TypeItem t)
                m_OnPick(t.type);
        }

        #region Internal

        private readonly List<Type> m_Types;
        private readonly List<Type> m_Families;
        private readonly Action<Type> m_OnPick;

        #endregion
    }
}
