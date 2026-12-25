using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using AnimatorController = UnityEditor.Animations.AnimatorController;
using ReorderableList = UnityEditorInternal.ReorderableList;
using ValueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType;

namespace Hierarchy2.VRChat
{
    /// <summary>
    /// Inspector for VRC Expression Parameters with the bit width, sign and lerp options of SDK 3.10.6.
    /// Those fields are looked up by name, so with an older SDK the inspector simply leaves them out.
    /// </summary>
    internal sealed class ParameterInspector : Editor
    {
        enum Filter
        {
            All,
            Synced,
            Local,
            Int,
            Float,
            Bool,
            Unused
        }

        sealed class Row
        {
            public SerializedProperty name, type, value, saved, synced, bits, flipped, customLerp, lerp;
            public ParameterUsage.Entry usage;
            public ParameterUsage.Suggestion? suggestion;
            public string issue;
            public MessageType severity;

            public Row(SerializedProperty property)
            {
                name = property.FindPropertyRelative("name"); type = property.FindPropertyRelative("valueType"); value = property.FindPropertyRelative("defaultValue");
                saved = property.FindPropertyRelative("saved"); synced = property.FindPropertyRelative("networkSynced");
                bits = property.FindPropertyRelative("bitWidth"); flipped = property.FindPropertyRelative("flippedRepresentation");
                customLerp = property.FindPropertyRelative("useCustomLerpDuration"); lerp = property.FindPropertyRelative("customLerpDuration");
            }

            public ValueType Type => (ValueType)type.intValue;
            public bool HasAdvanced => bits != null && Type != ValueType.Bool;
            public int Bits => Type == ValueType.Bool ? 1 : bits == null ? MAX_BITS : Mathf.Clamp(bits.intValue, MIN_BITS, MAX_BITS);
            public int Cost => synced.boolValue ? Bits : 0;
            public bool Signed => Type == ValueType.Float ? flipped == null || !flipped.boolValue : Type == ValueType.Int && flipped != null && flipped.boolValue;

            public void ChangeType(ValueType next)
            {
                type.intValue = (int)next;
                if (bits != null)
                {
                    bits.intValue = next == ValueType.Bool ? 1 : MAX_BITS; flipped.boolValue = false; customLerp.boolValue &= next != ValueType.Bool;
                }

                ClampValue();
            }

            public void ChangeRange(int width, bool signed)
            {
                if (HasAdvanced)
                {
                    bits.intValue = width; flipped.boolValue = signed != (Type == ValueType.Float); ClampValue();
                }
            }

            public void ClampValue()
            {
                float next = Type == ValueType.Bool ? value.floatValue != 0 ? 1 : 0 : Clamp(value.floatValue);
                if (next != value.floatValue)
                {
                    value.floatValue = next;
                }
            }

            public float Clamp(float number)
            {
                ParameterUsage.Range(Type, Bits, Signed, out float min, out float max);
                return Mathf.Clamp(Type == ValueType.Int ? Mathf.Round(number) : number, min, max);
            }
        }

        sealed class Issue
        {
            public string text, fixLabel;
            public MessageType severity;
            public Action fix;
        }

        enum Fit
        {
            Full,
            Compact,
            Stacked // too narrow for one line, so the name gets its own
        }

        /// <summary>Where everything goes in the header and in a row. The last four belong to the advanced line.</summary>
        readonly struct Columns
        {
            public readonly Rect name, picker, type, value, saved, synced, bits, remove, sign, range, lerp, seconds;

            public Columns(Rect rect, Fit fit)
            {
                bool full = fit == Fit.Full, stacked = fit == Fit.Stacked; float gap = full ? 7 : 3, x = rect.xMax, y = rect.y;

                Rect Take(float width)
                {
                    x -= width; var column = new Rect(x, y, width, LINE); x -= gap;
                    return column;
                }

                remove = Take(full ? 18 : 16); picker = stacked ? Take(16) : default; name = stacked ? new Rect(rect.x + 3, y, x - rect.x - 1, LINE) : default;

                if (stacked)
                {
                    x = rect.xMax; y += LINE + 2;
                }

                bits = Take(full || stacked ? 44 : 36); synced = Take(full ? 44 : 32); saved = Take(full ? 40 : 32);

                if (stacked)
                {
                    float width = x - rect.x - 3; value = Take((width - gap) / 2); type = Take((width - gap) / 2);
                }
                else
                {
                    value = Take(full ? 64 : 50); type = Take(full ? 60 : 50); picker = Take(full ? 18 : 16); name = new Rect(rect.x + 3, y, Mathf.Max(40, picker.x - rect.x - 4), LINE);
                }

                y += LINE + (stacked ? 2 : 3); float left = stacked ? type.x : name.x + 8, end = stacked ? type.xMax : picker.xMax;
                sign = new Rect(left, y, Mathf.Min(82, end - left), LINE); range = stacked ? default : new Rect(sign.xMax + 6, y, end - sign.xMax - 6, LINE);
                lerp = stacked ? new Rect(sign.xMax + gap, y, value.xMax - sign.xMax - gap, LINE) : new Rect(type.x, y, value.xMax - type.x, LINE); seconds = new Rect(saved.x, y, saved.width, LINE);
            }

            public static float Height(Fit fit, bool advanced) => (fit == Fit.Stacked ? LINE * 2 + 6 : LINE + 4) + (advanced ? LINE + 3 : 0);
        }

        static class Styles
        {
            public static readonly bool pro = EditorGUIUtility.isProSkin;
            public static readonly Color dim = pro ? new Color(1, 1, 1, 0.42f) : new Color(0, 0, 0, 0.5f), amber = pro ? new Color(1, 0.76f, 0.3f) : new Color(0.65f, 0.4f, 0), green = pro ? new Color(0.5f, 0.88f, 0.55f) : new Color(0.1f, 0.5f, 0.15f);
            public static readonly Color track = pro ? new Color(0, 0, 0, 0.35f) : new Color(0, 0, 0, 0.12f), stripe = pro ? new Color(1, 1, 1, 0.025f) : new Color(0, 0, 0, 0.03f), selected = pro ? new Color(0.17f, 0.36f, 0.53f, 0.75f) : new Color(0.23f, 0.45f, 0.69f, 0.45f);
            public static readonly GUIStyle hint = Tint(new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Italic }, dim), mismatch = Tint(new GUIStyle(hint), amber);
            public static readonly GUIStyle info = Tint(new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft }, dim), center = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter }, centerDim = Tint(new GUIStyle(center), dim);
            public static readonly GUIStyle header = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter }, headerLeft = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft };
            public static readonly GUIStyle total = Tint(new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter }, pro ? Color.white : Color.black), legend = new GUIStyle(EditorStyles.miniLabel) { richText = true }, legendRight = new GUIStyle(legend) { alignment = TextAnchor.MiddleRight };
            public static readonly GUIStyle name = new GUIStyle(EditorStyles.textField), issue = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(2, 2, 3, 3) }, chip = Tint(new GUIStyle(EditorStyles.miniButton) { fontStyle = FontStyle.Bold, padding = new RectOffset(2, 2, 0, 0) }, green);
            public static readonly Texture warning = EditorGUIUtility.IconContent("console.warnicon.sml").image, error = EditorGUIUtility.IconContent("console.erroricon.sml").image, info16 = EditorGUIUtility.IconContent("console.infoicon.sml").image, menu = EditorGUIUtility.IconContent("_Menu").image;

            static GUIStyle Tint(GUIStyle style, Color color)
            {
                style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = color;
                return style;
            }

            public static Texture IconOf(MessageType type) => type == MessageType.Error ? error : type == MessageType.Warning ? warning : info16;
        }

        const int MIN_BITS = 2, MAX_BITS = 8, MAX_LERP = 300; // VRCExpressionParameters.Parameter has these as constants, but only since SDK 3.10.6
        const float LINE = 18;
        const string ADVANCED_KEY = "VRC.ExpressionParameters.ShowAdvancedOptions"; // shared with the SDK inspector
        const string DOCUMENTATION = "https://creators.vrchat.com/avatars/animator-parameters/";

        static readonly string[] BOOLS = { "False", "True" }, SIGNS = { "Unsigned", "Signed" }, LERPS = { "Lerp: Default", "Lerp: Custom" }, LERPS_SHORT = { "Default", "Custom" };
        static readonly int[] WIDTHS = Enumerable.Range(MIN_BITS, MAX_BITS - MIN_BITS + 1).ToArray();
        static readonly string[] WIDTH_NAMES = WIDTHS.Select(width => width.ToString()).ToArray();
        static readonly Dictionary<ValueType, Color> COLORS = new Dictionary<ValueType, Color> { { ValueType.Int, new Color(0.31f, 0.64f, 0.93f) }, { ValueType.Float, new Color(0.36f, 0.75f, 0.42f) }, { ValueType.Bool, new Color(0.69f, 0.55f, 0.9f) } };

        static readonly HashSet<string> BUILT_IN = new HashSet<string>
        {
            "IsLocal", "PreviewMode", "Viseme", "Voice", "GestureLeft", "GestureRight", "GestureLeftWeight", "GestureRightWeight", "AngularY", "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude",
            "Upright", "Grounded", "Seated", "AFK", "TrackingType", "VRMode", "MuteSelf", "InStation", "Earmuffs", "IsOnFriendsList", "AvatarVersion", "IsAnimatorEnabled", "UserEyeTracking", "UserFaceTracking",
            "ScaleModified", "ScaleFactor", "ScaleFactorInverse", "EyeHeightAsMeters", "EyeHeightAsPercent"
        };

        // The list remembers the height of every row and has no public way to make it measure them again.
        static readonly MethodInfo forgetHeights = typeof(ReorderableList).GetMethod("InvalidateCache", BindingFlags.Instance | BindingFlags.NonPublic);

        readonly List<Row> rows = new List<Row>();
        readonly List<Issue> issues = new List<Issue>();
        SerializedProperty parameters, isEmpty;
        ReorderableList list;
        SearchField searchField;
        ParameterUsage usage;
        VRCAvatarDescriptor[] avatars = Array.Empty<VRCAvatarDescriptor>();
        string[] avatarNames = Array.Empty<string>();
        int avatarIndex, focusRow = -1, pressedRow, version;
        string search = "", notice;
        Filter filter;
        Rect savingsRect;
        bool advanced, measured, usageStale = true, analysisStale = true;
        double nextScan;
        Fit fit;
        Action deferred; // runs after the list is drawn, because removing a row mid-draw would shift the ones below

        bool Filtering => filter != Filter.All || search.Length > 0;

        internal static string TypeOf(ParameterUsage.Entry entry) => entry.source != null ? entry.sourceType.ToString() : entry.animatorType?.ToString() ?? "?";

        void OnEnable()
        {
            if (target == null)
            {
                return;
            }

            parameters = serializedObject.FindProperty("parameters"); isEmpty = serializedObject.FindProperty("isEmpty"); searchField = new SearchField(); advanced = EditorPrefs.GetBool(ADVANCED_KEY, true);

            list = new ReorderableList(serializedObject, parameters, true, true, true, true)
            {
                multiSelect = true, headerHeight = 22, elementHeightCallback = HeightOf, drawHeaderCallback = DrawHeader, drawElementCallback = DrawRow, drawElementBackgroundCallback = DrawRowBackground,
                drawNoneElementCallback = rect => GUI.Label(rect, Text.L("No parameters yet", "아직 파라미터가 없습니다"), Styles.centerDim),
                onAddCallback = _ => Add("", ValueType.Bool), onRemoveCallback = _ => Remove(list.selectedIndices.Count > 0 ? list.selectedIndices : new[] { parameters.arraySize - 1 } as IEnumerable<int>), onReorderCallback = _ => analysisStale = true
            };

            Undo.undoRedoPerformed += OnUndo; EditorApplication.hierarchyChanged += OnSceneChanged; EditorApplication.projectChanged += OnSceneChanged;
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndo; EditorApplication.hierarchyChanged -= OnSceneChanged; EditorApplication.projectChanged -= OnSceneChanged;
        }

        void OnUndo()
        {
            analysisStale = true; rows.Clear(); Repaint();
        }

        void OnSceneChanged()
        {
            usageStale = true; Repaint();
        }

        public override void OnInspectorGUI()
        {
            if (list == null)
            {
                return;
            }

            serializedObject.Update();

            if (Event.current.type == EventType.Layout)
            {
                fit = measured ? fit : FitOf(EditorGUIUtility.currentViewWidth - 24); measured = true; // a guess for the first frame, DrawList sees the real width
                RefreshUsage(); int current = EditorUtility.GetDirtyCount(target); analysisStale |= current != version; version = current;
            }

            BuildRows();

            if (Event.current.type == EventType.Layout && analysisStale)
            {
                Analyse();
            }

            HandleKeys(); DrawAvatar(); DrawMemory(); DrawToolbar(); DrawIssues(); DrawList(); DrawMerge();

            deferred?.Invoke(); deferred = null;
            if (serializedObject.ApplyModifiedProperties())
            {
                analysisStale = true; Repaint();
            }
        }

        // ---------------------------------------------------------------- data

        void BuildRows()
        {
            if (rows.Count == parameters.arraySize)
            {
                return;
            }

            rows.Clear(); analysisStale = true;
            for (int i = 0; i < parameters.arraySize; ++i)
            {
                rows.Add(new Row(parameters.GetArrayElementAtIndex(i)));
            }
        }

        void RefreshUsage()
        {
            if (!usageStale || EditorApplication.timeSinceStartup < nextScan || usage != null && EditorApplication.isPlaying)
            {
                return;
            }

            double started = EditorApplication.timeSinceStartup; var chosen = avatarIndex < avatars.Length ? avatars[avatarIndex] : null;

            var all = FindObjectsOfType<VRCAvatarDescriptor>(true).OrderByDescending(avatar => avatar.gameObject.activeInHierarchy).ThenBy(avatar => avatar.transform.GetSiblingIndex()).ToArray();
            var users = all.Where(avatar => avatar.expressionParameters == target).ToArray(); var shown = users.Length > 0 ? users : all;

            // A shared asset has to satisfy every avatar that uses it, so the first entry looks at all of them.
            avatars = users.Length > 1 ? new VRCAvatarDescriptor[] { null }.Concat(shown).ToArray() : shown;
            avatarNames = avatars.Select((avatar, i) => avatar == null ? Text.L($"All {users.Length} avatars with this asset", $"이 에셋을 쓰는 아바타 {users.Length}개 전부") : i + ". " + avatar.name.Replace('/', '∕')).ToArray();
            avatarIndex = Mathf.Max(0, Array.IndexOf(avatars, chosen));

            try
            {
                usage = new ParameterUsage(avatars.Length == 0 ? avatars : avatars[avatarIndex] == null ? users : new[] { avatars[avatarIndex] });
            }
            catch (Exception exception)
            {
                Debug.LogException(exception); usage = new ParameterUsage(Array.Empty<VRCAvatarDescriptor>());
            }

            usageStale = false; analysisStale = true; nextScan = EditorApplication.timeSinceStartup + Math.Max(1, (EditorApplication.timeSinceStartup - started) * 20);
        }

        void Analyse()
        {
            analysisStale = false; issues.Clear(); forgetHeights?.Invoke(list, null); var seen = new HashSet<string>(); int total = ((VRCExpressionParameters)target).CalcTotalCost();

            if (total > VRCExpressionParameters.MAX_PARAMETER_COST)
            {
                issues.Add(new Issue { severity = MessageType.Error, text = Text.L($"{total - VRCExpressionParameters.MAX_PARAMETER_COST} bits over the limit. The avatar cannot be uploaded like this.", $"한도를 {total - VRCExpressionParameters.MAX_PARAMETER_COST} bit 넘었습니다. 이대로는 업로드할 수 없습니다.") });
            }

            for (int i = 0; i < rows.Count; ++i)
            {
                var row = rows[i]; string name = row.name.stringValue; int index = i;
                row.usage = usage?.Find(name); row.issue = null; row.severity = MessageType.None;
                row.suggestion = row.synced.boolValue && row.HasAdvanced ? usage?.Suggest(name, row.Type, row.Bits, row.Signed, row.value.floatValue) : null;

                if (string.IsNullOrWhiteSpace(name))
                {
                    Report(row, MessageType.Error, Text.L($"Parameter {i + 1} has no name.", $"{i + 1}번째 파라미터에 이름이 없습니다."), Text.L("Remove", "삭제"), () => Remove(new[] { index }));
                    continue;
                }

                if (!seen.Add(name))
                {
                    Report(row, MessageType.Error, Text.L($"'{name}' is in the list twice.", $"'{name}'이(가) 두 번 들어 있습니다."), Text.L("Remove", "삭제"), () => Remove(new[] { index }));
                }

                if (BUILT_IN.Contains(name))
                {
                    Report(row, MessageType.Warning, Text.L($"'{name}' is built into VRChat and must not be added here.", $"'{name}'은(는) VRChat 기본 파라미터라 여기에 넣으면 안 됩니다."), Text.L("Remove", "삭제"), () => Remove(new[] { index }));
                }

                ParameterUsage.Range(row.Type, row.Bits, row.Signed, out float min, out float max); string range = Format(row.Type, min) + " ~ " + Format(row.Type, max);

                // Editors from before SDK 3.10.6 switch a Bool to Int or Float without touching the width, which leaves it at 1.
                if (row.HasAdvanced && row.bits.intValue != row.Bits)
                {
                    Report(row, MessageType.Warning, Text.L($"'{name}' is stored with {row.bits.intValue} bits and really runs with {row.Bits} ({range}).", $"'{name}'의 비트 수가 {row.bits.intValue}(으)로 저장돼 있어 실제로는 {row.Bits} bit({range})로 동작합니다."), Text.L("Set to 8", "8로"), () => row.ChangeRange(MAX_BITS, row.Signed));
                }

                if (row.Type != ValueType.Bool && row.value.floatValue != row.Clamp(row.value.floatValue))
                {
                    Report(row, MessageType.Warning, Text.L($"The default of '{name}' is outside {range}.", $"'{name}'의 기본값이 범위({range})를 벗어났습니다."), Text.L("Clamp", "맞추기"), row.ClampValue);
                }

                var found = row.usage; bool narrowed = row.Type == ValueType.Int && (row.Bits < MAX_BITS || row.Signed);
                bool writes = found != null && found.written && (found.writtenMin < min || found.writtenMax > max), reads = found != null && narrowed && found.ranged && (found.min < min || found.max > max);

                if (row.HasAdvanced && (writes && (row.synced.boolValue || found.menuMax > max) || reads && row.synced.boolValue) && !found.unbounded)
                {
                    float low = writes ? found.writtenMin : found.min, high = writes ? found.writtenMax : found.max; int needed = row.Type == ValueType.Int ? ParameterUsage.BitsFor(low, high) : row.Bits; bool fits = row.Type == ValueType.Int ? needed <= MAX_BITS : low >= -1 && high <= 1;
                    string where = found.menuMax > max ? Text.L($"menu item '{found.menuItem}' sets {found.menuMax:0.##}", $"메뉴 '{found.menuItem}'의 값 {found.menuMax:0.##}") : Text.L($"values from {low:0.##} to {high:0.##} are used", $"쓰이는 값 {low:0.##} ~ {high:0.##}");
                    Report(row, MessageType.Error, Text.L($"'{name}': {where}, but only {range} fits.", $"'{name}': {where}이(가) 범위({range})를 넘어 잘립니다."), fits ? Text.L("Make it fit", "범위 늘리기") : null, () => row.ChangeRange(needed, low < 0));
                }

                if (row.synced.boolValue && row.usage != null && row.usage.unbounded)
                {
                    Report(row, MessageType.Warning, Text.L($"'{name}' can leave -1 ~ 1, the only range a synced float carries.", $"'{name}'은(는) -1 ~ 1을 넘을 수 있는데, 동기화되는 Float은 그 범위까지만 전달합니다."), null, null);
                }

                if (row.synced.boolValue && row.usage?.sourceKind == "Face Tracking")
                {
                    Report(row, MessageType.Info, Text.L($"VRChat already sends face tracking to everyone. '{name}' only needs Synced if it has to stay exact at a distance.", $"페이스 트래킹은 VRChat이 따로 보내 줍니다. 멀리서도 정확해야 하는 값이 아니면 '{name}'의 Synced를 꺼도 됩니다."), Text.L($"Save {row.Cost} bits", $"{row.Cost} bit 줄이기"), () => row.synced.boolValue = false);
                }
            }

            var sorted = issues.OrderByDescending(issue => issue.severity).ToArray(); issues.Clear(); issues.AddRange(sorted);
        }

        void Report(Row row, MessageType severity, string text, string fixLabel, Action fix)
        {
            issues.Add(new Issue { severity = severity, text = text, fixLabel = fixLabel, fix = fix });
            row.issue = row.issue == null ? text : row.issue + "\n" + text; row.severity = severity > row.severity ? severity : row.severity;
        }

        /// <summary>Changes one row, or the whole selection when the row is part of it.</summary>
        void Edit(int index, Action<Row> change)
        {
            bool several = list.selectedIndices.Count > 1 && list.IsSelected(index);
            foreach (int target in several ? list.selectedIndices.Where(i => i < rows.Count).ToArray() : new[] { index })
            {
                change(rows[target]);
            }
        }

        /// <summary>For menus and popups, whose callbacks arrive outside of OnInspectorGUI.</summary>
        void Modify(string undoName, Action change)
        {
            serializedObject.Update(); BuildRows(); change();
            serializedObject.ApplyModifiedProperties(); Undo.SetCurrentGroupName(undoName); analysisStale = true; Repaint();
        }

        Row Add(string name, ValueType type, float value = 0)
        {
            int index = parameters.arraySize; parameters.InsertArrayElementAtIndex(index); rows.Clear(); BuildRows();
            var row = rows[index]; row.name.stringValue = name; row.saved.boolValue = row.synced.boolValue = true; row.value.floatValue = value; row.ChangeType(type);

            if (row.lerp != null)
            {
                row.customLerp.boolValue = false; row.lerp.floatValue = 0;
            }

            MarkEmpty(); list.index = index; focusRow = name.Length == 0 ? index : -1;
            return row;
        }

        void Remove(IEnumerable<int> indices)
        {
            foreach (int index in indices.Where(i => i >= 0 && i < parameters.arraySize).OrderByDescending(i => i).ToArray())
            {
                parameters.DeleteArrayElementAtIndex(index);
            }

            rows.Clear(); BuildRows(); list.ClearSelection(); MarkEmpty(); analysisStale = true;
        }

        // Without this flag the SDK inspector fills an empty list with its three defaults again.
        void MarkEmpty()
        {
            if (isEmpty != null)
            {
                isEmpty.boolValue = parameters.arraySize == 0;
            }
        }

        /// <summary>Adds what is not there yet and returns how many were new.</summary>
        int AddMissing(IEnumerable<(string name, ValueType type, float value)> candidates)
        {
            var known = new HashSet<string>(rows.Select(row => row.name.stringValue)); int count = 0;
            foreach (var (name, type, value) in candidates)
            {
                if (!BUILT_IN.Contains(name) && known.Add(name))
                {
                    Add(name, type, value); ++count;
                }
            }

            notice = count > 0 ? Text.L($"Added {count} parameters.", $"파라미터 {count}개를 추가했습니다.") : Text.L("Everything was already there.", "새로 추가할 파라미터가 없습니다.");
            return count;
        }

        static IEnumerable<(string, ValueType, float)> ParametersOf(AnimatorController controller)
        {
            foreach (var parameter in controller.parameters)
            {
                if (parameter.type == AnimatorControllerParameterType.Float)
                {
                    yield return (parameter.name, ValueType.Float, parameter.defaultFloat);
                }
                else if (parameter.type == AnimatorControllerParameterType.Int)
                {
                    yield return (parameter.name, ValueType.Int, parameter.defaultInt);
                }
                else if (parameter.type == AnimatorControllerParameterType.Bool)
                {
                    yield return (parameter.name, ValueType.Bool, parameter.defaultBool ? 1 : 0);
                }
            }
        }

        static string Format(ValueType type, float value) => value.ToString(type == ValueType.Int ? "0" : "0.##");

        // ---------------------------------------------------------------- drawing

        void HandleKeys()
        {
            var current = Event.current;
            if (current.type != EventType.KeyDown)
            {
                return;
            }

            if (current.keyCode == KeyCode.F && (current.control || current.command))
            {
                searchField.SetFocus(); current.Use();
            }
            else if (current.keyCode == KeyCode.Delete && list.HasKeyboardControl() && !EditorGUIUtility.editingTextField)
            {
                Remove(list.selectedIndices); current.Use();
            }
        }

        void DrawAvatar()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (avatars.Length == 0)
                {
                    GUILayout.Label(Text.L("Open a scene with an avatar to see animator types and suggestions.", "아바타가 있는 씬을 열면 애니메이터 타입과 추천이 표시됩니다."), Styles.issue);
                    return;
                }

                EditorGUI.BeginChangeCheck(); avatarIndex = EditorGUILayout.Popup("Active Avatar", avatarIndex, avatarNames);
                if (EditorGUI.EndChangeCheck())
                {
                    usageStale = true; nextScan = 0;
                }
            }
        }

        void DrawMemory()
        {
            int limit = VRCExpressionParameters.MAX_PARAMETER_COST, total = ((VRCExpressionParameters)target).CalcTotalCost();
            var rect = EditorGUILayout.GetControlRect(false, 20); EditorGUI.DrawRect(rect, Styles.track); float x = rect.x; string legend = "";

            foreach (var color in COLORS)
            {
                int bits = rows.Where(row => row.Type == color.Key).Sum(row => row.Cost); float width = rect.width * bits / Mathf.Max(limit, total);
                EditorGUI.DrawRect(new Rect(x, rect.y, width, rect.height), new Color(color.Value.r, color.Value.g, color.Value.b, 0.62f)); x += width;
                legend += $"<color=#{ColorUtility.ToHtmlStringRGB(color.Value)}>■</color> {color.Key} {bits}    ";
            }

            if (total > limit)
            {
                float allowed = rect.width * limit / total; EditorGUI.DrawRect(new Rect(rect.x + allowed, rect.y, rect.width - allowed, rect.height), new Color(1, 0.2f, 0.2f, 0.7f));
            }

            GUI.Label(rect, $"{total} / {limit} bits", Styles.total);

            int local = rows.Count(row => !row.synced.boolValue); var line = EditorGUILayout.GetControlRect(false, 14); GUI.Label(line, legend, Styles.legend);
            string left = total > limit ? Text.L($"{total - limit} over", $"{total - limit} bit 초과") : Text.L($"{limit - total} left", $"{limit - total} bit 남음"), more = local > 0 ? Text.L($"{local} local  ·  ", $"로컬 {local}개  ·  ") + left : left;
            float space = line.width - Styles.legend.CalcSize(new GUIContent(legend)).x; GUI.Label(line, Styles.legend.CalcSize(new GUIContent(more)).x < space ? more : Styles.legend.CalcSize(new GUIContent(left)).x < space ? left : "", Styles.legendRight);
        }

        void DrawToolbar()
        {
            var before = (search, filter, advanced); bool split = fit == Fit.Stacked;

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar); search = searchField.OnToolbarGUI(search) ?? "";

            if (split)
            {
                DrawMenuButton(); EditorGUILayout.EndHorizontal(); EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            }

            filter = (Filter)EditorGUILayout.EnumPopup(filter, EditorStyles.toolbarPopup, split ? GUILayout.MinWidth(50) : GUILayout.Width(66));

            if (rows.Count == 0 || rows[0].bits != null)
            {
                EditorGUI.BeginChangeCheck(); advanced = GUILayout.Toggle(advanced, new GUIContent("Advanced", Text.L("Bit width, sign and lerp duration of every Int and Float", "Int와 Float의 비트 수, 부호, Lerp Duration을 펼칩니다")), EditorStyles.toolbarButton, GUILayout.Width(68));
                if (EditorGUI.EndChangeCheck())
                {
                    EditorPrefs.SetBool(ADVANCED_KEY, advanced);
                }

                int saved = rows.Where(row => row.suggestion.HasValue).Sum(row => row.Bits - row.suggestion.Value.bits);
                using (new EditorGUI.DisabledScope(rows.All(row => !row.suggestion.HasValue)))
                {
                    if (GUILayout.Button(new GUIContent(Text.L("Save Bits", "비트 줄이기") + (saved > 0 ? "  −" + saved : ""), Text.L("Compares every parameter with the values your menus, animators and drivers really use", "메뉴, 애니메이터, 드라이버가 실제로 쓰는 값과 비교해 줄일 수 있는 비트를 보여 줍니다")), EditorStyles.toolbarButton, GUILayout.ExpandWidth(false)))
                    {
                        PopupWindow.Show(savingsRect, new BitSavingsPopup(SavingOptions(), rows.Sum(row => row.Cost), picked => Modify("Save Parameter Bits", () => picked.ToList().ForEach(option => option.apply()))));
                    }
                }

                if (Event.current.type == EventType.Repaint)
                {
                    savingsRect = GUILayoutUtility.GetLastRect();
                }
            }

            if (!split)
            {
                DrawMenuButton();
            }

            EditorGUILayout.EndHorizontal();

            if (before != (search, filter, advanced))
            {
                forgetHeights?.Invoke(list, null);
            }
        }

        void DrawMenuButton()
        {
            if (GUILayout.Button(new GUIContent(Styles.menu), EditorStyles.toolbarButton, GUILayout.Width(26)))
            {
                ShowOptions();
            }
        }

        List<BitSavingsPopup.Option> SavingOptions()
        {
            return rows.Select((row, index) => (row, index)).Where(item => item.row.suggestion.HasValue).Select(item =>
            {
                var suggestion = item.row.suggestion.Value; int index = item.index; string name = item.row.name.stringValue;
                return new BitSavingsPopup.Option
                {
                    name = name, saved = item.row.Bits - suggestion.bits, reason = suggestion.reason, change = item.row.Type == ValueType.Float ? "→ Unsigned" : $"{item.row.Bits} → {suggestion.bits} bit",
                    apply = () => rows[index].ChangeRange(suggestion.bits, suggestion.signed)
                };
            }).OrderByDescending(option => option.saved).ToList();
        }

        void DrawIssues()
        {
            if (!string.IsNullOrEmpty(notice))
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    GUILayout.Label(Styles.info16, GUILayout.Width(18), GUILayout.Height(18)); GUILayout.Label(notice, Styles.issue);
                    if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(20)))
                    {
                        notice = null;
                    }
                }
            }

            if (issues.Count == 0)
            {
                return;
            }

            const int shown = 6;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                foreach (var issue in issues.Take(shown).ToArray())
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label(Styles.IconOf(issue.severity), GUILayout.Width(18), GUILayout.Height(18)); GUILayout.Label(issue.text, Styles.issue);
                        if (issue.fix != null && issue.fixLabel != null && GUILayout.Button(issue.fixLabel, EditorStyles.miniButton, GUILayout.ExpandWidth(false), GUILayout.MinWidth(56)))
                        {
                            deferred = issue.fix;
                        }
                    }
                }

                if (issues.Count > shown)
                {
                    GUILayout.Label(Text.L($"and {issues.Count - shown} more, marked in the list", $"외 {issues.Count - shown}개는 목록에 표시했습니다"), Styles.info);
                }
            }
        }

        static Fit FitOf(float width) => width < 425 ? Fit.Stacked : width < 500 ? Fit.Compact : Fit.Full;

        void DrawList()
        {
            var selection = Event.current.type == EventType.MouseDown && list.selectedIndices.Count > 1 ? list.selectedIndices.ToArray() : null;
            pressedRow = -1; list.draggable = !Filtering; list.DoLayoutList();

            if (Event.current.type == EventType.Repaint && FitOf(GUILayoutUtility.GetLastRect().width) != fit)
            {
                fit = FitOf(GUILayoutUtility.GetLastRect().width); forgetHeights?.Invoke(list, null); Repaint();
            }

            // The list selects the row under the mouse even for a click on one of its fields, which would lose the selection that is about to be edited.
            if (selection != null && selection.Contains(pressedRow))
            {
                list.ClearSelection();
                foreach (int index in selection)
                {
                    list.Select(index, true);
                }
            }
        }

        bool IsVisible(Row row)
        {
            bool matches = filter == Filter.All || (filter == Filter.Synced ? row.synced.boolValue : filter == Filter.Local ? !row.synced.boolValue : filter == Filter.Unused ? row.usage == null || !row.usage.IsUsed : filter.ToString() == row.Type.ToString());
            return matches && row.name.stringValue.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        float HeightOf(int index)
        {
            if (index >= rows.Count || !IsVisible(rows[index]))
            {
                return index < rows.Count ? 0 : LINE;
            }

            return Columns.Height(fit, advanced && rows[index].HasAdvanced);
        }

        void DrawHeader(Rect rect)
        {
            rect.xMin += list.draggable ? 14 : 0; rect.y -= fit == Fit.Stacked ? LINE + 2 : 0; var columns = new Columns(rect, fit); bool full = fit == Fit.Full;
            GUI.Label(fit == Fit.Stacked ? default : columns.name, "Name", Styles.headerLeft); GUI.Label(columns.type, "Type", Styles.header); GUI.Label(columns.value, "Default", Styles.header);
            GUI.Label(columns.saved, new GUIContent(full ? "Saved" : "Save", Text.L("Kept when the avatar is loaded again", "아바타를 다시 불러와도 값을 유지합니다")), Styles.header);
            GUI.Label(columns.synced, new GUIContent(full ? "Synced" : "Sync", Text.L("Sent to other players. Costs the number of bits on the right.", "다른 사람에게 전달합니다. 오른쪽에 적힌 비트만큼 용량을 씁니다")), Styles.header);
            GUI.Label(columns.bits, new GUIContent("Bits", Text.L("Fewer bits cost less and shrink the range (Int) or the precision (Float)", "줄이면 용량이 줄고, 대신 Int는 범위가, Float은 정밀도가 줄어듭니다")), Styles.header);
        }

        void DrawRowBackground(Rect rect, int index, bool active, bool focused)
        {
            if (Event.current.type == EventType.Repaint && rect.height > 1 && index >= 0)
            {
                EditorGUI.DrawRect(new Rect(rect.x + 1, rect.y, rect.width - 2, rect.height), active && list.selectedIndices.Count > 0 && list.IsSelected(index) ? Styles.selected : index % 2 == 0 ? Styles.stripe : Color.clear);
            }
        }

        void DrawRow(Rect rect, int index, bool active, bool focused)
        {
            if (index >= rows.Count || rect.height < 1)
            {
                return;
            }

            var row = rows[index]; var type = row.Type; var columns = new Columns(new Rect(rect.x, rect.y + 3, rect.width, LINE), fit); var current = Event.current;
            EditorGUI.DrawRect(new Rect(rect.x - 2, rect.y + 3, 3, rect.height - 6), COLORS[type]);

            if (current.type == EventType.MouseDown && rect.Contains(current.mousePosition) && (current.mousePosition.x > columns.picker.xMax || current.mousePosition.y > columns.name.yMax))
            {
                pressedRow = index;
            }

            DrawName(columns, row, index);

            EditorGUI.BeginChangeCheck(); var nextType = (ValueType)EditorGUI.EnumPopup(columns.type, type);
            if (EditorGUI.EndChangeCheck())
            {
                Edit(index, edited => edited.ChangeType(nextType));
            }

            DrawValue(columns.value, row, index); DrawToggle(columns.saved, index, edited => edited.saved); DrawToggle(columns.synced, index, edited => edited.synced); DrawBits(columns.bits, row, index);

            if (GUI.Button(columns.remove, new GUIContent("−", Text.L("Remove", "삭제")), Styles.center))
            {
                deferred = () => Remove(new[] { index }); GUIUtility.keyboardControl = 0;
            }

            if (advanced && row.HasAdvanced)
            {
                DrawAdvanced(columns, row, index);
            }

            if (current.type == EventType.ContextClick && rect.Contains(current.mousePosition))
            {
                ShowRowMenu(index); current.Use();
            }
        }

        void DrawName(Columns columns, Row row, int index)
        {
            var usage = row.usage; bool idle = usage == null || !usage.IsUsed; float text = EditorStyles.textField.CalcSize(new GUIContent(row.name.stringValue)).x;
            bool flagged = row.issue != null, sourced = usage?.source != null && text + (flagged ? 34 : 18) < columns.name.width;

            string control = "Hierarchy2.Parameter." + index; GUI.SetNextControlName(control); Styles.name.padding.right = EditorStyles.textField.padding.right + (flagged ? 16 : 0) + (sourced ? 16 : 0);
            EditorGUI.BeginChangeCheck(); string name = EditorGUI.TextField(columns.name, row.name.stringValue, Styles.name);
            if (EditorGUI.EndChangeCheck())
            {
                row.name.stringValue = name;
            }

            if (focusRow == index && Event.current.type == EventType.Repaint)
            {
                EditorGUI.FocusTextInControl(control); focusRow = -1; Repaint();
            }

            float right = columns.name.xMax - 3;

            void Badge(Texture icon, string tooltip)
            {
                right -= 16; GUI.Label(new Rect(right, columns.name.y + 1, 16, 16), new GUIContent(icon, tooltip), GUIStyle.none);
            }

            if (flagged)
            {
                Badge(Styles.IconOf(row.severity), row.issue);
            }

            if (sourced)
            {
                Badge(HierarchyEditor.IconOf(usage.source), Text.L($"Written by the {usage.sourceKind} on '{usage.source.name}'. It only has to be listed here to be synced or saved.", $"'{usage.source.name}'의 {usage.sourceKind}이(가) 값을 넣습니다. 동기화하거나 저장할 때만 여기에 넣으면 됩니다."));
            }

            if (avatars.Length > 0)
            {
                bool mismatch = usage?.animatorType != null && usage.animatorType.ToString() != row.Type.ToString();
                string hint = idle ? "unused" : usage.animatorType?.ToString() ?? "used", tooltip = idle ? Text.L("No animator on the avatar declares this parameter", "이 아바타의 어떤 애니메이터에도 없는 파라미터입니다") : usage.controllers.Count > 0 ? string.Join(", ", usage.controllers) : usage.openEnded ?? usage.builder;
                float width = Styles.hint.CalcSize(new GUIContent(hint)).x;

                if (columns.name.x + text + width < right)
                {
                    GUI.Label(new Rect(right - width, columns.name.y, width, LINE), new GUIContent(hint, mismatch ? tooltip + "\n" + Text.L("The type differs from the animator. VRChat converts it.", "애니메이터와 타입이 다릅니다. VRChat이 알아서 변환합니다.") : tooltip), mismatch ? Styles.mismatch : Styles.hint);
                }
            }

            if (EditorGUI.DropdownButton(columns.picker, new GUIContent("", Text.L("Pick a parameter from the avatar", "아바타에 있는 파라미터에서 고르기")), FocusType.Passive))
            {
                var taken = new HashSet<string>(rows.Select(other => other.name.stringValue));
                new ParameterPicker(this.usage.Entries.Where(entry => !taken.Contains(entry.name) && !BUILT_IN.Contains(entry.name)), entry => Modify("Pick Parameter", () =>
                {
                    rows[index].name.stringValue = entry.name;
                    if (Enum.TryParse(TypeOf(entry), out ValueType type) && type != rows[index].Type)
                    {
                        rows[index].ChangeType(type);
                    }
                })).Show(new Rect(columns.name.x, columns.name.y, columns.picker.xMax - columns.name.x, LINE));
            }
        }

        void DrawValue(Rect rect, Row row, int index)
        {
            EditorGUI.BeginChangeCheck(); float value = row.value.floatValue;
            float next = row.Type == ValueType.Bool ? EditorGUI.Popup(rect, value != 0 ? 1 : 0, BOOLS) : row.Type == ValueType.Int ? EditorGUI.DelayedIntField(rect, Mathf.RoundToInt(value)) : EditorGUI.DelayedFloatField(rect, value);
            if (EditorGUI.EndChangeCheck())
            {
                var type = row.Type; Edit(index, edited => edited.value.floatValue = edited.Type == type ? edited.Type == ValueType.Bool ? next : edited.Clamp(next) : edited.value.floatValue);
            }
        }

        void DrawToggle(Rect rect, int index, Func<Row, SerializedProperty> property)
        {
            EditorGUI.BeginChangeCheck(); bool next = EditorGUI.Toggle(new Rect(rect.x + (rect.width - 16) / 2, rect.y, 16, rect.height), property(rows[index]).boolValue);
            if (EditorGUI.EndChangeCheck())
            {
                Edit(index, edited => property(edited).boolValue = next);
            }
        }

        void DrawBits(Rect rect, Row row, int index)
        {
            string local = Text.L("Local parameters cost nothing", "동기화하지 않는 파라미터는 용량을 쓰지 않습니다");

            if (!row.HasAdvanced)
            {
                GUI.Label(rect, new GUIContent(row.synced.boolValue ? row.Bits.ToString() : "0", row.synced.boolValue ? "" : local), row.synced.boolValue ? Styles.center : Styles.centerDim);
                return;
            }

            var color = GUI.color; GUI.color = row.synced.boolValue ? color : new Color(1, 1, 1, 0.45f);
            EditorGUI.BeginChangeCheck(); int bits = EditorGUI.IntPopup(rect, row.Bits, WIDTH_NAMES, WIDTHS);
            if (EditorGUI.EndChangeCheck())
            {
                Edit(index, edited => edited.ChangeRange(bits, edited.Signed));
            }

            GUI.color = color; GUI.Label(rect, new GUIContent("", row.synced.boolValue ? RangeText(row) : local));
        }

        static string RangeText(Row row)
        {
            ParameterUsage.Range(row.Type, row.Bits, row.Signed, out float min, out float max);
            return Format(row.Type, min) + " ~ " + Format(row.Type, max) + (row.Type == ValueType.Float ? Text.L("  ·  step ", "  ·  간격 ") + ((max - min) / ((1 << row.Bits) - 2)).ToString("0.####") : "");
        }

        void DrawAdvanced(Columns columns, Row row, int index)
        {
            var suggestion = row.suggestion; bool whole = row.Type == ValueType.Int, wide = fit == Fit.Full && !whole;

            EditorGUI.BeginChangeCheck(); int signed = EditorGUI.Popup(columns.sign, row.Signed ? 1 : 0, SIGNS);
            if (EditorGUI.EndChangeCheck())
            {
                Edit(index, edited => edited.ChangeRange(edited.Bits, signed == 1));
            }

            var info = columns.range; info.width -= suggestion.HasValue && wide ? 82 : 0;
            if (info.width > 24)
            {
                string text = RangeText(row); GUI.Label(info, new GUIContent(Styles.info.CalcSize(new GUIContent(text)).x > info.width ? text.Split('·')[0] : text, text), Styles.info);
            }

            if (suggestion.HasValue)
            {
                float right = fit == Fit.Compact ? columns.remove.xMax : columns.bits.xMax; var chip = wide ? new Rect(columns.range.xMax - 78, columns.range.y + 1, 78, LINE - 2) : new Rect(columns.bits.x, columns.sign.y + 1, right - columns.bits.x, LINE - 2);
                if (GUI.Button(chip, new GUIContent(whole ? "→ " + suggestion.Value.bits : wide ? "→ Unsigned" : "→ 0~1", suggestion.Value.reason), Styles.chip))
                {
                    row.ChangeRange(suggestion.Value.bits, suggestion.Value.signed); analysisStale = true;
                }
            }

            EditorGUI.BeginChangeCheck(); int custom = EditorGUI.Popup(columns.lerp, row.customLerp.boolValue ? 1 : 0, columns.lerp.width < 94 ? LERPS_SHORT : LERPS);
            if (EditorGUI.EndChangeCheck())
            {
                Edit(index, edited => edited.customLerp.boolValue = custom == 1 && edited.Type != ValueType.Bool);
            }

            GUI.Label(columns.lerp, new GUIContent("", Text.L("Lerp Duration. Default: your own changes are instant, synced floats of others are smoothed briefly.\nCustom: the value moves to its target over this many seconds for everyone. 0 is instant.", "Lerp Duration\nDefault: 내 화면은 바로 바뀌고, 다른 사람 화면의 Float만 짧게 부드러워집니다.\nCustom: 모두의 화면에서 정한 시간(초) 동안 일정하게 움직입니다. 0이면 바로 바뀝니다.")));

            if (row.customLerp.boolValue)
            {
                EditorGUI.BeginChangeCheck(); float duration = EditorGUI.DelayedFloatField(columns.seconds, row.lerp.floatValue);
                if (EditorGUI.EndChangeCheck())
                {
                    Edit(index, edited => edited.lerp.floatValue = edited.Type == ValueType.Bool ? edited.lerp.floatValue : Mathf.Clamp(duration, 0, MAX_LERP));
                }

                GUI.Label(new Rect(columns.seconds.xMax + 2, columns.seconds.y, 24, LINE), "s", Styles.info);
            }
        }

        void DrawMerge()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var other = EditorGUILayout.ObjectField(new GUIContent("Merge Parameters", Text.L("Drop another asset here to add its parameters", "다른 에셋을 넣으면 그 파라미터를 추가합니다")), null, typeof(VRCExpressionParameters), false) as VRCExpressionParameters;
                if (other != null && other != target)
                {
                    Merge(other);
                }
            }

            GUILayout.Label("Hierarchy 2 for VRC " + HierarchyEditor.VERSION, Styles.hint);
        }

        void Merge(VRCExpressionParameters other)
        {
            using (var source = new SerializedObject(other))
            {
                var from = source.FindProperty("parameters"); var known = new HashSet<string>(rows.Select(row => row.name.stringValue)); int added = 0, skipped = 0;
                for (int i = 0; i < from.arraySize; ++i)
                {
                    var copied = new Row(from.GetArrayElementAtIndex(i)); string name = copied.name.stringValue;
                    if (string.IsNullOrEmpty(name) || !known.Add(name))
                    {
                        ++skipped;
                        continue;
                    }

                    var row = Add(name, copied.Type, copied.value.floatValue); row.saved.boolValue = copied.saved.boolValue; row.synced.boolValue = copied.synced.boolValue; ++added;
                    if (row.HasAdvanced)
                    {
                        row.ChangeRange(copied.Bits, copied.Signed); row.customLerp.boolValue = copied.customLerp.boolValue; row.lerp.floatValue = copied.lerp.floatValue; row.value.floatValue = copied.value.floatValue;
                    }
                }

                notice = Text.L($"Added {added} parameters, skipped {skipped} that already exist.", $"{added}개를 추가했고, 이름이 같은 {skipped}개는 건너뛰었습니다.");
            }
        }

        // ---------------------------------------------------------------- menus

        void ShowOptions()
        {
            var menu = new GenericMenu(); var known = new HashSet<string>(rows.Select(row => row.name.stringValue));
            menu.AddItem(new GUIContent("Add VRChat Defaults"), false, () => Modify("Add Default Parameters", () => AddMissing(new[] { ("VRCEmote", ValueType.Int, 0f), ("VRCFaceBlendH", ValueType.Float, 0f), ("VRCFaceBlendV", ValueType.Float, 0f) })));

            foreach (var pair in usage?.controllers ?? new List<KeyValuePair<string, AnimatorController>>())
            {
                var found = ParametersOf(pair.Value).ToList(); int missing = found.Select(item => item.Item1).Distinct().Count(name => !known.Contains(name) && !BUILT_IN.Contains(name));
                var label = new GUIContent($"Add From Controller/{pair.Key.Replace('/', '∕')}  ({missing})");

                if (missing > 0)
                {
                    menu.AddItem(label, false, () => Modify("Add Parameters", () => AddMissing(found)));
                }
                else
                {
                    menu.AddDisabledItem(label);
                }
            }

            var unused = Enumerable.Range(0, rows.Count).Where(i => rows[i].usage == null || !rows[i].usage.IsUsed).ToArray(); menu.AddSeparator("");

            if (unused.Length > 0 && avatars.Length > 0)
            {
                menu.AddItem(new GUIContent($"Remove Unused...  ({unused.Length})"), false, () => RemoveUnused(unused));
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Remove Unused..."));
            }

            menu.AddSeparator(""); menu.AddItem(new GUIContent("Documentation"), false, () => Application.OpenURL(DOCUMENTATION));
            menu.AddItem(new GUIContent("Use Previous Inspector"), false, () => ParameterInspectorInstaller.SetEnabled(false));
            menu.ShowAsContext();
        }

        void RemoveUnused(int[] unused)
        {
            string names = string.Join("\n", unused.Take(20).Select(i => "· " + rows[i].name.stringValue)) + (unused.Length > 20 ? "\n..." : "");
            if (EditorUtility.DisplayDialog("Hierarchy 2", Text.L($"No animator on the avatar declares these {unused.Length} parameters. Keep them if an OSC app needs them.\n\n{names}", $"아바타의 어떤 애니메이터에도 없는 파라미터 {unused.Length}개입니다. OSC 앱에서 쓰는 것이라면 남겨 두세요.\n\n{names}"), Text.L("Remove", "삭제"), Text.L("Cancel", "취소")))
            {
                Modify("Remove Unused Parameters", () => Remove(unused));
            }
        }

        void ShowRowMenu(int index)
        {
            var menu = new GenericMenu(); var row = rows[index]; string name = row.name.stringValue; var type = row.Type; float value = row.value.floatValue;
            menu.AddItem(new GUIContent("Copy Name"), false, () => EditorGUIUtility.systemCopyBuffer = name);
            menu.AddItem(new GUIContent("Duplicate"), false, () => Modify("Duplicate Parameter", () => Duplicate(index)));

            foreach (var pair in usage?.controllers ?? new List<KeyValuePair<string, AnimatorController>>())
            {
                var controller = pair.Value; var label = new GUIContent("Add To Controller/" + pair.Key.Replace('/', '∕'));
                if (string.IsNullOrEmpty(name) || controller.parameters.Any(parameter => parameter.name == name))
                {
                    menu.AddDisabledItem(label);
                }
                else
                {
                    menu.AddItem(label, false, () => AddToController(controller, name, type, value));
                }
            }

            menu.AddSeparator(""); menu.AddItem(new GUIContent("Remove"), false, () => Modify("Remove Parameter", () => Remove(list.IsSelected(index) && list.selectedIndices.Count > 1 ? list.selectedIndices.ToArray() : new[] { index })));
            menu.ShowAsContext();
        }

        void Duplicate(int index)
        {
            string name = ObjectNames.GetUniqueName(rows.Select(row => row.name.stringValue).ToArray(), rows[index].name.stringValue);
            parameters.InsertArrayElementAtIndex(index); rows.Clear(); BuildRows(); rows[index + 1].name.stringValue = name; list.index = index + 1;
        }

        void AddToController(AnimatorController controller, string name, ValueType type, float value)
        {
            Undo.RegisterCompleteObjectUndo(controller, "Add Parameter To Controller");
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = name, type = type == ValueType.Int ? AnimatorControllerParameterType.Int : type == ValueType.Float ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Bool,
                defaultInt = Mathf.RoundToInt(value), defaultFloat = value, defaultBool = value != 0
            });

            EditorUtility.SetDirty(controller); usageStale = true; nextScan = 0; Repaint();
        }
    }
}
