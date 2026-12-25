using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using ControlType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType;
using DriverChange = VRC.SDKBase.VRC_AvatarParameterDriver.ChangeType;
using Object = UnityEngine.Object;
using ValueType = VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters.ValueType;

namespace Hierarchy2.VRChat
{
    /// <summary>What the avatars in the open scenes do with each parameter: who declares it, who writes it and which values occur.</summary>
    internal sealed class ParameterUsage
    {
        internal sealed class Entry
        {
            public readonly string name;
            public readonly List<string> controllers = new List<string>();
            public AnimatorControllerParameterType? animatorType;
            public Component source; // component that writes the parameter by itself
            public string sourceKind;
            public ValueType sourceType;
            public bool unbounded; // metres or speeds, which do not fit into a synced float
            public bool written; // a menu, driver or component sets it
            public bool ranged;
            public string openEnded; // who can write values nobody can predict from here
            public string builder; // Modular Avatar item whose animator only exists after the build
            public string menuItem; // control that sets the largest value
            public float min, max, writtenMin, writtenMax, menuMax = float.MinValue;

            public Entry(string name) => this.name = name;

            public void Include(float value)
            {
                min = ranged ? Mathf.Min(min, value) : value; max = ranged ? Mathf.Max(max, value) : value; ranged = true;
            }

            public bool IsUsed => controllers.Count > 0 || openEnded != null || builder != null;
        }

        internal struct Suggestion
        {
            public int bits;
            public bool signed;
            public string reason;
        }

        static readonly Type raycastType = typeof(VRCAvatarDescriptor).Assembly.GetType("VRC.SDK3.Avatars.Components.VRCRaycast");
        static readonly PropertyInfo raycastParameter = raycastType?.GetProperty("Parameter");
        static readonly FieldInfo contactAdvanced = typeof(ContactReceiver).GetField("advancedParameters");
        static readonly Type maMenuItem = ModularAvatar("MenuItem"), maParameters = ModularAvatar("Parameters");
        static readonly HashSet<Type> maReferences = new HashSet<Type> { ModularAvatar("MergeAnimator"), ModularAvatar("MergeBlendTree"), ModularAvatar("MenuInstaller") };
        static readonly string[] knownAssemblies = { "VRC.", "VRCSDK", "VRCCore", "UnityEngine", "Unity.", "nadena.dev.", "Hierarchy2.", "vrchat.blackstartx." };
        static readonly Dictionary<Type, bool> foreignTypes = new Dictionary<Type, bool>();

        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        readonly Dictionary<string, string> foreignText = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly HashSet<Object> visited = new HashSet<Object>();
        internal readonly List<KeyValuePair<string, AnimatorController>> controllers = new List<KeyValuePair<string, AnimatorController>>();

        internal IEnumerable<Entry> Entries => entries.Values;

        internal Entry Find(string name) => !string.IsNullOrEmpty(name) && entries.TryGetValue(name, out var entry) ? entry : null;

        internal ParameterUsage(IEnumerable<VRCAvatarDescriptor> avatars)
        {
            foreach (var avatar in avatars)
            {
                Scan(avatar);
            }

            // A string inside a third party component is the only trace such tools leave, so treat it as "may write anything".
            foreach (var entry in entries.Values)
            {
                if (entry.openEnded == null && foreignText.TryGetValue(entry.name, out string owner))
                {
                    entry.openEnded = owner;
                }
            }
        }

        /// <summary>Smallest settings that still hold every known value. Empty when a value may come from somewhere this scan cannot see.</summary>
        internal Suggestion? Suggest(string name, ValueType type, int bits, bool signed, float defaultValue)
        {
            var entry = Find(name);
            if (entry == null || !entry.written || !entry.ranged || entry.openEnded != null || entry.unbounded || type == ValueType.Bool)
            {
                return null;
            }

            float low = Mathf.Min(entry.min, defaultValue, 0), high = Mathf.Max(entry.max, defaultValue, 0);

            if (type == ValueType.Float)
            {
                bool halfUnused = signed && low >= 0 && high <= 1;
                return halfUnused ? new Suggestion { bits = bits, signed = false, reason = Text.L("Uses 0 to 1  ·  twice as precise", "쓰는 값 0 ~ 1  ·  정밀도 2배") } : (Suggestion?)null;
            }

            int needed = BitsFor(low, high);
            return needed < bits ? new Suggestion { bits = needed, signed = low < 0, reason = Text.L($"Uses {low:0} to {high:0}", $"쓰는 값 {low:0} ~ {high:0}") } : (Suggestion?)null;
        }

        /// <summary>Width that holds every whole number in the range, or 9 when no width does.</summary>
        internal static int BitsFor(float low, float high)
        {
            for (int bits = 2; bits <= 8; ++bits)
            {
                Range(ValueType.Int, bits, low < 0, out float min, out float max);
                if (low >= min && high <= max)
                {
                    return bits;
                }
            }

            return 9;
        }

        internal static void Range(ValueType type, int bits, bool signed, out float min, out float max)
        {
            bool whole = type == ValueType.Int;
            min = !signed ? 0 : whole ? -(1 << (bits - 1)) : -1; max = !whole ? 1 : signed ? (1 << (bits - 1)) - 1 : (1 << bits) - 1;
        }

        static Type ModularAvatar(string name) => Type.GetType("nadena.dev.modular_avatar.core.ModularAvatar" + name + ", nadena.dev.modular-avatar.core") ?? typeof(ParameterUsage);

        static bool IsForeign(Type type)
        {
            if (!foreignTypes.TryGetValue(type, out bool foreign))
            {
                string assembly = type.Assembly.GetName().Name;
                foreignTypes[type] = foreign = !knownAssemblies.Any(prefix => assembly.StartsWith(prefix, StringComparison.Ordinal));
            }

            return foreign;
        }

        Entry Get(string name)
        {
            if (!entries.TryGetValue(name, out var entry))
            {
                entries[name] = entry = new Entry(name);
            }

            return entry;
        }

        void Write(string name, params float[] values)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            var entry = Get(name);
            foreach (float value in values)
            {
                entry.Include(value); entry.writtenMin = entry.written ? Mathf.Min(entry.writtenMin, value) : value; entry.writtenMax = entry.written ? Mathf.Max(entry.writtenMax, value) : value; entry.written = true;
            }
        }

        void Read(string name, float value)
        {
            if (!string.IsNullOrEmpty(name))
            {
                Get(name).Include(value);
            }
        }

        void Scan(VRCAvatarDescriptor avatar)
        {
            ScanMenu(avatar.expressionsMenu); ScanFaceTracking(avatar);

            if (avatar.customizeAnimationLayers)
            {
                foreach (var layer in avatar.baseAnimationLayers.Concat(avatar.specialAnimationLayers))
                {
                    ScanController(layer.isDefault ? null : layer.animatorController, layer.type.ToString());
                }
            }

            foreach (var behaviour in avatar.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null)
                {
                    continue;
                }

                var type = behaviour.GetType();

                if (behaviour is ContactReceiver contact)
                {
                    ScanContact(contact);
                }
                else if (behaviour is VRCPhysBoneBase bone)
                {
                    AddSource(bone, "PhysBone", bone.parameter, "_IsGrabbed", ValueType.Bool); AddSource(bone, "PhysBone", bone.parameter, "_IsPosed", ValueType.Bool);
                    AddSource(bone, "PhysBone", bone.parameter, "_Angle", ValueType.Float); AddSource(bone, "PhysBone", bone.parameter, "_Stretch", ValueType.Float); AddSource(bone, "PhysBone", bone.parameter, "_Squish", ValueType.Float);
                }
                else if (type == raycastType)
                {
                    string parameter = raycastParameter?.GetValue(behaviour) as string;
                    AddSource(behaviour, "Raycast", parameter, "_Hit", ValueType.Bool); AddSource(behaviour, "Raycast", parameter, "_Ratio", ValueType.Float); AddSource(behaviour, "Raycast", parameter, "_Distance", ValueType.Float, true);
                }
                else if (type == maMenuItem)
                {
                    ScanMenuItem(behaviour);
                }
                else if (type == maParameters)
                {
                    ScanRenames(behaviour);
                }
                else if (maReferences.Contains(type))
                {
                    ScanReferences(behaviour, "MA · " + behaviour.name, false);
                }
                else if (IsForeign(type))
                {
                    ScanReferences(behaviour, type.Name, true);
                }
            }
        }

        void AddSource(Component source, string kind, string parameter, string suffix, ValueType type, bool unbounded = false, float max = 1)
        {
            if (string.IsNullOrEmpty(parameter))
            {
                return;
            }

            Write(parameter + suffix, 0, max);
            var entry = Get(parameter + suffix); entry.source = source; entry.sourceKind = kind; entry.sourceType = type; entry.unbounded |= unbounded;
        }

        void ScanContact(ContactReceiver contact)
        {
            const string kind = "Contact"; string parameter = contact.parameter;
            AddSource(contact, kind, parameter, "", contact.receiverType == ContactReceiver.ReceiverType.Proximity ? ValueType.Float : ValueType.Bool);

            int flags = contactAdvanced == null ? 0 : Convert.ToInt32(contactAdvanced.GetValue(contact));
            if (flags == 0)
            {
                return;
            }

            if ((flags & 1) != 0)
            {
                AddSource(contact, kind, parameter, "_SenderType", ValueType.Int, false, 4);
            }

            foreach (var (flag, suffix) in new[] { (2, "_SenderLocalPosition"), (4, "_SenderLossyScale"), (8, "_SenderVelocity") })
            {
                foreach (string axis in (flags & flag) != 0 ? new[] { "X", "Y", "Z" } : Array.Empty<string>())
                {
                    AddSource(contact, kind, parameter, suffix + axis, ValueType.Float, true);
                }
            }

            foreach (var (flag, suffix) in new[] { (8, "_SenderVelocityMagnitude"), (16, "_PointSeparation"), (32, "_ProximitySpeed") })
            {
                if ((flags & flag) != 0)
                {
                    AddSource(contact, kind, parameter, suffix, ValueType.Float, true);
                }
            }

            foreach (string tag in flags < 0 ? contact.collisionTags : new List<string>())
            {
                AddSource(contact, kind, parameter, "_CollisionTag_" + tag, ValueType.Bool);
            }
        }

        void ScanFaceTracking(VRCAvatarDescriptor avatar)
        {
            using (var serialized = new SerializedObject(avatar))
            {
                var enabled = serialized.FindProperty("enableFaceTracking"); var behaviors = serialized.FindProperty("faceTrackingParameterBehaviors");
                if (enabled == null || behaviors == null || !enabled.boolValue)
                {
                    return;
                }

                for (int i = 0; i < behaviors.arraySize; ++i)
                {
                    var behavior = behaviors.GetArrayElementAtIndex(i); string output = behavior.FindPropertyRelative("outputParameterName").stringValue;
                    if (behavior.FindPropertyRelative("targetMode").intValue != 0 || string.IsNullOrEmpty(output))
                    {
                        continue; // only "Forward to Animator" writes a parameter
                    }

                    AddSource(avatar, "Face Tracking", output, "", ValueType.Float);
                    if (behavior.FindPropertyRelative("combineMode").intValue == 4)
                    {
                        Write(output, -1); // a custom expression may go negative, the other modes stay within 0 to 1
                    }
                }
            }
        }

        void ScanMenu(VRCExpressionsMenu menu)
        {
            if (menu == null || !visited.Add(menu))
            {
                return;
            }

            foreach (var control in menu.controls)
            {
                ScanControl(control.name, control.type, control.parameter?.name, control.value, control.subParameters?.Select(sub => sub?.name)); ScanMenu(control.subMenu);
            }
        }

        void ScanControl(string label, ControlType type, string parameter, float value, IEnumerable<string> subParameters)
        {
            Write(parameter, 0, value);
            if (!string.IsNullOrEmpty(parameter) && value > Get(parameter).menuMax)
            {
                Get(parameter).menuMax = value; Get(parameter).menuItem = label;
            }

            foreach (string sub in type == ControlType.RadialPuppet || type == ControlType.TwoAxisPuppet || type == ControlType.FourAxisPuppet ? subParameters ?? Array.Empty<string>() : Array.Empty<string>())
            {
                Write(sub, type == ControlType.TwoAxisPuppet ? -1 : 0, 1);
            }
        }

        void ScanMenuItem(Component item)
        {
            using (var serialized = new SerializedObject(item))
            {
                var control = serialized.FindProperty("Control");
                if (control == null)
                {
                    return;
                }

                var subs = control.FindPropertyRelative("subParameters"); string parameter = control.FindPropertyRelative("parameter.name").stringValue;
                ScanControl(item.name, (ControlType)control.FindPropertyRelative("type").intValue, parameter, control.FindPropertyRelative("value").floatValue,
                    Enumerable.Range(0, subs.arraySize).Select(i => subs.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue).ToArray());
                ScanMenu(control.FindPropertyRelative("subMenu").objectReferenceValue as VRCExpressionsMenu);

                if (string.IsNullOrEmpty(parameter))
                {
                    return;
                }

                var entry = Get(parameter); var automatic = serialized.FindProperty("automaticValue"); entry.builder = "MA Menu Item · " + item.name;
                if (automatic != null && automatic.boolValue)
                {
                    entry.openEnded = entry.builder; // the value is picked during the build
                }
            }
        }

        // A renamed Modular Avatar parameter carries values that only show up under its old name.
        void ScanRenames(Component component)
        {
            using (var serialized = new SerializedObject(component))
            {
                var parameters = serialized.FindProperty("parameters");
                for (int i = 0; parameters != null && i < parameters.arraySize; ++i)
                {
                    string renamed = parameters.GetArrayElementAtIndex(i).FindPropertyRelative("remapTo")?.stringValue;
                    if (!string.IsNullOrEmpty(renamed))
                    {
                        Get(renamed).openEnded = "MA Parameters · " + component.name;
                    }
                }
            }
        }

        void ScanReferences(Component component, string label, bool foreign)
        {
            using (var serialized = new SerializedObject(component))
            {
                var property = serialized.GetIterator(); bool enter = true;
                for (int budget = 20000; budget > 0 && property.Next(enter); --budget)
                {
                    var type = property.propertyType; enter = type == SerializedPropertyType.Generic || type == SerializedPropertyType.ManagedReference;

                    if (type == SerializedPropertyType.String && foreign && property.stringValue.Length > 0)
                    {
                        foreignText[property.stringValue] = label;
                    }
                    else if (type == SerializedPropertyType.ObjectReference && property.name != "m_GameObject")
                    {
                        var value = property.objectReferenceValue;
                        ScanController(value as RuntimeAnimatorController, label); ScanMenu(value as VRCExpressionsMenu); ScanMotion(value as BlendTree);
                    }
                }
            }
        }

        void ScanController(RuntimeAnimatorController runtime, string label)
        {
            while (runtime is AnimatorOverrideController overrides)
            {
                runtime = overrides.runtimeAnimatorController;
            }

            if (!(runtime is AnimatorController controller) || !visited.Add(controller))
            {
                return;
            }

            controllers.Add(new KeyValuePair<string, AnimatorController>(label, controller));

            foreach (var parameter in controller.parameters)
            {
                var entry = Get(parameter.name); entry.animatorType = entry.animatorType ?? parameter.type;
                if (!entry.controllers.Contains(label))
                {
                    entry.controllers.Add(label);
                }
            }

            foreach (var layer in controller.layers)
            {
                ScanStates(layer.stateMachine);
            }
        }

        void ScanStates(AnimatorStateMachine machine)
        {
            if (machine == null || !visited.Add(machine))
            {
                return;
            }

            ScanConditions(machine.anyStateTransitions); ScanConditions(machine.entryTransitions); ScanDrivers(machine.behaviours);

            foreach (var child in machine.states)
            {
                ScanConditions(child.state.transitions); ScanDrivers(child.state.behaviours); ScanMotion(child.state.motion);
            }

            foreach (var child in machine.stateMachines)
            {
                ScanConditions(machine.GetStateMachineTransitions(child.stateMachine)); ScanStates(child.stateMachine);
            }
        }

        void ScanConditions(IEnumerable<AnimatorTransitionBase> transitions)
        {
            foreach (var condition in transitions.Where(transition => transition != null).SelectMany(transition => transition.conditions))
            {
                if (condition.mode == AnimatorConditionMode.If || condition.mode == AnimatorConditionMode.IfNot)
                {
                    continue;
                }

                // "Greater 3" on an int only becomes true at 4.
                int step = Find(condition.parameter)?.animatorType == AnimatorControllerParameterType.Int ? 1 : 0;
                Read(condition.parameter, condition.threshold + (condition.mode == AnimatorConditionMode.Greater ? step : condition.mode == AnimatorConditionMode.Less ? -step : 0));
            }
        }

        void ScanDrivers(IEnumerable<StateMachineBehaviour> behaviours)
        {
            foreach (var change in behaviours.OfType<VRCAvatarParameterDriver>().SelectMany(driver => driver.parameters))
            {
                if (string.IsNullOrEmpty(change.name))
                {
                    continue;
                }

                if (change.type == DriverChange.Set)
                {
                    Write(change.name, change.value);
                }
                else if (change.type == DriverChange.Random)
                {
                    Write(change.name, change.valueMin, change.valueMax);
                }
                else if (change.type == DriverChange.Copy && change.convertRange)
                {
                    Write(change.name, change.destMin, change.destMax);
                }
                else
                {
                    Get(change.name).openEnded = "Parameter Driver · " + change.type;
                }
            }
        }

        void ScanMotion(Motion motion)
        {
            if (!(motion is BlendTree tree) || !visited.Add(tree))
            {
                return;
            }

            foreach (var child in tree.children)
            {
                if (tree.blendType == BlendTreeType.Direct)
                {
                    Read(child.directBlendParameter, 0); Read(child.directBlendParameter, 1);
                }
                else if (tree.blendType == BlendTreeType.Simple1D)
                {
                    Read(tree.blendParameter, child.threshold);
                }
                else
                {
                    Read(tree.blendParameter, child.position.x); Read(tree.blendParameterY, child.position.y);
                }

                ScanMotion(child.motion);
            }
        }
    }
}
