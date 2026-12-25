using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Hierarchy2.VRChat
{
    /// <summary>Lists every change that would shrink the asset, so nothing is applied unseen.</summary>
    internal sealed class BitSavingsPopup : PopupWindowContent
    {
        internal sealed class Option
        {
            public string name, change, reason;
            public int saved;
            public bool picked = true;
            public Action apply;
        }

        const float LINE = 22, WIDTH = 460;
        const int SHOWN = 12;

        readonly List<Option> options;
        readonly int total;
        readonly Action<IEnumerable<Option>> confirm;
        Vector2 scroll;

        internal BitSavingsPopup(List<Option> options, int total, Action<IEnumerable<Option>> confirm)
        {
            this.options = options; this.total = total; this.confirm = confirm;
        }

        public override Vector2 GetWindowSize() => new Vector2(WIDTH, Mathf.Min(options.Count, SHOWN) * LINE + 100);

        public override void OnGUI(Rect rect)
        {
            var picked = options.Where(option => option.picked).ToList(); int saved = picked.Sum(option => option.saved); var head = GUILayoutUtility.GetRect(0, LINE + 2);

            EditorGUI.showMixedValue = picked.Count > 0 && picked.Count < options.Count; EditorGUI.BeginChangeCheck();
            bool everything = EditorGUI.ToggleLeft(new Rect(head.x + 6, head.y, 160, head.height), Text.L("Everything", "모두 선택"), picked.Count == options.Count); EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
            {
                options.ForEach(option => option.picked = everything);
            }

            GUI.Label(new Rect(head.x, head.y, head.width - 8, head.height), $"{total} → {total - saved} bits", new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleRight });

            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Height(Mathf.Min(options.Count, SHOWN) * LINE));
            for (int i = 0; i < options.Count; ++i)
            {
                var option = options[i]; var line = GUILayoutUtility.GetRect(0, LINE); EditorGUI.DrawRect(line, new Color(0.5f, 0.5f, 0.5f, i % 2 == 0 ? 0.12f : 0.05f));
                option.picked = EditorGUI.ToggleLeft(new Rect(line.x + 6, line.y, 176, LINE), new GUIContent(option.name, option.name), option.picked);
                GUI.Label(new Rect(line.x + 188, line.y, 84, LINE), option.change, EditorStyles.boldLabel); GUI.Label(new Rect(line.x + 274, line.y, line.width - 278, LINE), new GUIContent(option.reason, option.reason), new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft });
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.HelpBox(Text.L("Only avatars in the open scenes are checked, and values sent by OSC apps are not visible from here. If PC and mobile use separate assets, change both the same way.", "지금 열린 씬의 아바타만 확인하며, OSC 앱이 보내는 값은 알 수 없습니다. PC와 모바일이 다른 에셋을 쓴다면 양쪽을 똑같이 바꿔야 합니다."), MessageType.Info);

            using (new EditorGUI.DisabledScope(picked.Count == 0))
            {
                if (GUILayout.Button(saved > 0 ? Text.L($"Apply {picked.Count}  (saves {saved} bits)", $"{picked.Count}개 적용  ({saved} bit 절약)") : Text.L($"Apply {picked.Count}", $"{picked.Count}개 적용"), GUILayout.Height(26)))
                {
                    confirm(picked); editorWindow.Close();
                }
            }
        }
    }
}
