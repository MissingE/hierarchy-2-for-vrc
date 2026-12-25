using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Hierarchy2.VRChat
{
    /// <summary>Searchable list of every parameter the avatar already knows, grouped by where it comes from.</summary>
    internal sealed class ParameterPicker : AdvancedDropdown
    {
        sealed class Item : AdvancedDropdownItem
        {
            public readonly ParameterUsage.Entry entry;

            public Item(ParameterUsage.Entry entry) : base(entry.name + "   (" + ParameterInspector.TypeOf(entry) + ")") => this.entry = entry;
        }

        readonly List<ParameterUsage.Entry> entries;
        readonly Action<ParameterUsage.Entry> picked;

        internal ParameterPicker(IEnumerable<ParameterUsage.Entry> entries, Action<ParameterUsage.Entry> picked) : base(new AdvancedDropdownState())
        {
            this.entries = entries.ToList(); this.picked = picked; minimumSize = new Vector2(260, 320);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(entries.Count == 0 ? Text.L("Nothing left to add", "추가할 파라미터가 없습니다") : "Parameters");

            foreach (var group in entries.GroupBy(entry => entry.sourceKind ?? entry.controllers.FirstOrDefault() ?? "Menu").OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                var folder = new AdvancedDropdownItem(group.Key);
                foreach (var entry in group.OrderBy(entry => entry.name, StringComparer.OrdinalIgnoreCase))
                {
                    folder.AddChild(new Item(entry) { icon = entry.source == null ? null : HierarchyEditor.IconOf(entry.source) as Texture2D });
                }

                root.AddChild(folder);
            }

            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is Item selected)
            {
                picked(selected.entry);
            }
        }
    }
}
