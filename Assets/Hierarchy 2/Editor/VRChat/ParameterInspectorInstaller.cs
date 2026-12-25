using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace Hierarchy2.VRChat
{
    /// <summary>
    /// Puts the inspector of this package in front of the one from the SDK. Unity has no priority for custom editors,
    /// and VRCSDK+ swaps the registry entry on its own, so a plain [CustomEditor] would lose at random.
    /// </summary>
    [InitializeOnLoad]
    internal static class ParameterInspectorInstaller
    {
        const string MENU = "CONTEXT/VRCExpressionParameters/Hierarchy 2 Parameter Inspector";
        const BindingFlags ANY = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static readonly Type registry = typeof(Editor).Assembly.GetType("UnityEditor.CustomEditorAttributes");
        static double nextCheck, watchUntil;
        static bool subscribed;

        static ParameterInspectorInstaller()
        {
            EditorApplication.update += Watch; Selection.selectionChanged += OnSelectionChanged;
        }

        // Other packages install theirs a few updates after the reload, so keep the order right until things settle.
        // The time starts with the first update, because the reload itself can take longer than the whole watch.
        static void Watch()
        {
            if (EditorApplication.timeSinceStartup < nextCheck)
            {
                return;
            }

            nextCheck = EditorApplication.timeSinceStartup + 0.2; watchUntil = watchUntil == 0 ? nextCheck + 5 : watchUntil; var settings = HierarchySettings.GetAssets();

            if (!subscribed)
            {
                settings.onSettingsChanged += OnSettingsChanged; subscribed = true;
            }

            Apply(settings.useParameterInspector);

            if (EditorApplication.timeSinceStartup > watchUntil)
            {
                EditorApplication.update -= Watch;
            }
        }

        // Whoever still managed to get in front loses again as soon as an asset is selected.
        static void OnSelectionChanged()
        {
            if (Selection.activeObject is VRCExpressionParameters)
            {
                Apply(HierarchySettings.GetAssets().useParameterInspector);
            }
        }

        static void OnSettingsChanged(string parameter)
        {
            if (string.IsNullOrEmpty(parameter) || parameter == nameof(HierarchySettings.useParameterInspector))
            {
                Apply(HierarchySettings.GetAssets().useParameterInspector);
            }
        }

        internal static void SetEnabled(bool enabled)
        {
            var settings = HierarchySettings.CreateAssets(); Undo.RecordObject(settings, "Change Settings");
            settings.useParameterInspector = enabled; settings.OnSettingsChanged(nameof(HierarchySettings.useParameterInspector));
        }

        static void Apply(bool enabled)
        {
            bool changed = Register("kSCustomEditors", enabled) | Register("kSCustomMultiEditors", enabled);
            if (changed && Selection.activeObject is VRCExpressionParameters)
            {
                ActiveEditorTracker.sharedTracker.ForceRebuild();
            }
        }

        static bool Register(string field, bool enabled)
        {
            var find = registry?.GetMethod("FindCustomEditorTypeByType", ANY); var entryType = registry?.GetNestedType("MonoEditorType", ANY); var inspector = entryType?.GetField("m_InspectorType", ANY);
            find?.Invoke(null, new object[] { typeof(VRCExpressionParameters), false }); // fills the registry on first use

            if (inspector == null || !(registry.GetField(field, ANY)?.GetValue(null) is IDictionary editors) || !(editors[typeof(VRCExpressionParameters)] is IList entries) || entries.Count == 0)
            {
                return false; // unknown Unity version: the SDK inspector simply stays
            }

            int index = -1;
            for (int i = 0; i < entries.Count && index < 0; ++i)
            {
                index = (Type)inspector.GetValue(entries[i]) == typeof(ParameterInspector) ? i : -1;
            }

            if (enabled ? index == 0 : index < 0)
            {
                return false;
            }

            if (index >= 0)
            {
                entries.RemoveAt(index);
            }

            if (enabled)
            {
                object entry = Activator.CreateInstance(entryType, true);
                foreach (var member in entryType.GetFields(ANY))
                {
                    member.SetValue(entry, member.GetValue(entries[0]));
                }

                inspector.SetValue(entry, typeof(ParameterInspector)); entries.Insert(0, entry);
            }

            return true;
        }

        [MenuItem(MENU)]
        static void Toggle() => SetEnabled(!HierarchySettings.GetAssets().useParameterInspector);

        [MenuItem(MENU, true)]
        static bool ValidateToggle()
        {
            Menu.SetChecked(MENU, HierarchySettings.GetAssets().useParameterInspector);
            return true;
        }
    }
}
