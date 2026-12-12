using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    internal sealed class PhysicsPropertyDropdown : AdvancedDropdown
    {
        // The options are already filtered to what can be added, so every one of them is listed.
        public PhysicsPropertyDropdown(List<PhysicsDefinitionCatalog.PropertyOption> options, Action<string> onPick)
            : base(new AdvancedDropdownState())
        {
            m_Options = options;
            m_OnPick = onPick;
            // Width floor so labels and the search field fit.
            // AdvancedDropdown has no public max-height; a long list opens a tall window at the screen edge, accepted since the package uses only public API.
            // The search field filters long lists.
            minimumSize = new Vector2(260, 120);
        }

        private sealed class PropertyOptionItem : AdvancedDropdownItem
        {
            public readonly string path;

            public PropertyOptionItem(string name, string path) : base(name) => this.path = path;
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(L10n.Tr("Add Property"));
            var groups = new Dictionary<string, AdvancedDropdownItem>();

            foreach (var option in m_Options)
            {
                var parent = root;
                var key = string.Empty;
                foreach (var segment in option.group)
                {
                    key = key.Length == 0 ? segment : key + "/" + segment;
                    if (!groups.TryGetValue(key, out var groupItem))
                    {
                        groupItem = new AdvancedDropdownItem(segment);
                        groups[key] = groupItem;
                        parent.AddChild(groupItem);
                    }

                    parent = groupItem;
                }

                parent.AddChild(new PropertyOptionItem(option.label, option.path));
            }

            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is PropertyOptionItem option)
                m_OnPick(option.path);
        }

        #region Internal

        private readonly List<PhysicsDefinitionCatalog.PropertyOption> m_Options;
        private readonly Action<string> m_OnPick;

        #endregion
    }
}
