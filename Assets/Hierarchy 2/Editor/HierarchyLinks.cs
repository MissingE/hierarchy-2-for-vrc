using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Hierarchy2
{
    /// <summary>
    /// Knows which VRChat components act on an object from somewhere else in the hierarchy.
    /// The SDK is only reached through reflection, so the package also compiles without it and with older versions.
    /// </summary>
    internal sealed class HierarchyLinks
    {
        internal struct Link
        {
            public Component source;
            public string icon;
        }

        sealed class PhysBone
        {
            public Component component;
            public Transform root;
            public string multiChildType;
            public bool ignoreOthers;
            public List<Transform> ignored;
        }

        internal const string PHYS_BONE = "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone";

        static readonly Type physBoneType = Type.GetType(PHYS_BONE + ", VRC.SDK3.Dynamics.PhysBone");
        static readonly Type colliderType = Type.GetType(PHYS_BONE + "Collider, VRC.SDK3.Dynamics.PhysBone");
        static readonly Type constraintType = Type.GetType("VRC.Dynamics.VRCConstraintBase, VRC.Dynamics");
        static readonly Type raycastType = Type.GetType("VRC.SDK3.Avatars.Components.VRCRaycast, VRCSDK3A");
        static readonly Type headChopType = Type.GetType("VRC.SDK3.Avatars.Components.VRCHeadChop, VRCSDK3A");

        static readonly FieldInfo boneRoot = physBoneType?.GetField("rootTransform"), boneIgnored = physBoneType?.GetField("ignoreTransforms");
        static readonly FieldInfo boneIgnoreOthers = physBoneType?.GetField("ignoreOtherPhysBones"), boneMultiChild = physBoneType?.GetField("multiChildType"), boneColliders = physBoneType?.GetField("colliders");
        static readonly FieldInfo colliderGlobal = colliderType?.GetField("globalCollision");
        static readonly FieldInfo constraintTarget = constraintType?.GetField("TargetTransform"), constraintActive = constraintType?.GetField("IsActive");
        static readonly PropertyInfo rayRoot = raycastType?.GetProperty("RootTransform"), rayResult = raycastType?.GetProperty("ResultTransform");
        static readonly FieldInfo chopBones = headChopType?.GetField("targetBones"), chopTransform = chopBones?.FieldType.GetElementType()?.GetField("transform");

        static readonly Dictionary<Type, PropertyInfo> enabledProperties = new Dictionary<Type, PropertyInfo>();

        readonly Dictionary<Transform, List<PhysBone>> chains = new Dictionary<Transform, List<PhysBone>>();
        readonly Dictionary<Transform, List<Link>> links = new Dictionary<Transform, List<Link>>();
        readonly Dictionary<int, int> signatures = new Dictionary<int, int>();
        bool dirty = true;

        internal void SetDirty() => dirty = true;

        /// <summary>Name under which the package looks for an icon of its own. Colliders that touch every PhysBone get a separate one.</summary>
        internal static string IconName(Object target)
        {
            if (target == null)
            {
                return "";
            }

            bool global = colliderGlobal != null && colliderType.IsInstanceOfType(target) && Convert.ToInt32(colliderGlobal.GetValue(target)) != 0;
            return target.GetType() + (global ? " Global" : "");
        }

        /// <summary>False when the enabled box is off, or when a constraint is switched off with its own IsActive flag.</summary>
        internal static bool IsEnabled(Object target)
        {
            if (target == null)
            {
                return true;
            }

            if (constraintActive != null && constraintType.IsInstanceOfType(target) && !(bool)constraintActive.GetValue(target))
            {
                return false;
            }

            var type = target.GetType();
            if (!enabledProperties.TryGetValue(type, out var property))
            {
                enabledProperties[type] = property = type.GetProperty("enabled", typeof(bool));
            }

            return property == null || (bool)property.GetValue(target);
        }

        internal static IEnumerable CollidersOf(Component component)
        {
            return boneColliders != null && physBoneType.IsInstanceOfType(component) && boneColliders.GetValue(component) is IEnumerable colliders ? colliders : Array.Empty<Component>();
        }

        /// <summary>Adds everything that acts on the object, nearest PhysBone chain first.</summary>
        internal void Collect(Transform transform, List<Link> result)
        {
            if (dirty)
            {
                Rebuild();
            }

            if (chains.TryGetValue(transform, out var rooted))
            {
                foreach (var bone in rooted)
                {
                    result.Add(new Link { source = bone.component, icon = PHYS_BONE + " Root" });
                }
            }

            for (var root = chains.Count == 0 ? null : transform; root != null; root = root.parent)
            {
                if (!chains.TryGetValue(root, out var bones))
                {
                    continue;
                }

                foreach (var bone in bones)
                {
                    string icon = Reaches(bone, transform) ? ChainIcon(bone, transform) : null;
                    if (icon != null)
                    {
                        result.Add(new Link { source = bone.component, icon = icon });
                    }
                }
            }

            if (links.TryGetValue(transform, out var found))
            {
                result.AddRange(found);
            }

            result.RemoveAll(link => link.source == null); // destroyed since the last rebuild
        }

        /// <summary>
        /// True when an edit moved, added or removed a link. Dragging a stiffness slider reports a change as well,
        /// and rebuilding every row for that would make the inspector stutter in large scenes.
        /// </summary>
        internal bool IsStale(Component component)
        {
            if (dirty || component == null || !IsTracked(component.GetType()))
            {
                return false;
            }

            return !signatures.TryGetValue(component.GetInstanceID(), out int known) || known != Signature(component);
        }

        void Rebuild()
        {
            dirty = false; chains.Clear(); links.Clear(); signatures.Clear();

            foreach (var component in InScenes(physBoneType))
            {
                var bone = new PhysBone
                {
                    component = component, root = RootOf(component), multiChildType = boneMultiChild?.GetValue(component).ToString(),
                    ignoreOthers = boneIgnoreOthers != null && (bool)boneIgnoreOthers.GetValue(component), ignored = boneIgnored?.GetValue(component) as List<Transform> ?? new List<Transform>()
                };

                if (!chains.TryGetValue(bone.root, out var bones))
                {
                    chains[bone.root] = bones = new List<PhysBone>();
                }

                bones.Add(bone);
            }

            foreach (var component in InScenes(raycastType))
            {
                Add(rayRoot?.GetValue(component) as Transform, component, " Root"); Add(rayResult?.GetValue(component) as Transform, component, " Result");
            }

            foreach (var component in InScenes(constraintType))
            {
                Add(constraintTarget?.GetValue(component) as Transform, component, " Target");
            }

            foreach (var component in InScenes(headChopType))
            {
                foreach (var bone in ChoppedBones(component))
                {
                    Add(bone, component, " Target");
                }
            }
        }

        void Add(Transform target, Component source, string suffix)
        {
            if (target == null || target == source.transform)
            {
                return;
            }

            if (!links.TryGetValue(target, out var list))
            {
                links[target] = list = new List<Link>();
            }

            list.Add(new Link { source = source, icon = source.GetType() + suffix });
        }

        // FindObjectsOfTypeAll also covers additively loaded scenes and the open prefab stage, which FindObjectsOfType misses.
        IEnumerable<Component> InScenes(Type type)
        {
            if (type == null)
            {
                yield break;
            }

            foreach (var found in Resources.FindObjectsOfTypeAll(type))
            {
                if (found is Component component && component.gameObject.scene.IsValid())
                {
                    signatures[component.GetInstanceID()] = Signature(component);
                    yield return component;
                }
            }
        }

        bool Reaches(PhysBone bone, Transform transform)
        {
            for (var current = transform; current != null && current != bone.root; current = current.parent)
            {
                if (IsExcluded(bone, current))
                {
                    return false;
                }
            }

            return true;
        }

        bool IsExcluded(PhysBone bone, Transform transform) => bone.ignored.Contains(transform) || bone.ignoreOthers && chains.ContainsKey(transform);

        string ChainIcon(PhysBone bone, Transform transform)
        {
            if (transform == bone.root)
            {
                return bone.multiChildType == "Ignore" ? null : PHYS_BONE + " Partial";
            }

            if (bone.multiChildType != "Average")
            {
                return PHYS_BONE + " Partial";
            }

            int siblings = 0;
            foreach (Transform sibling in transform.parent)
            {
                siblings += IsExcluded(bone, sibling) ? 0 : 1;
            }

            return PHYS_BONE + (siblings == 1 ? " Partial" : " PartialAverage");
        }

        static Transform RootOf(Component physBone)
        {
            var root = boneRoot?.GetValue(physBone) as Transform;
            return root != null ? root : physBone.transform;
        }

        static IEnumerable<Transform> ChoppedBones(Component headChop)
        {
            if (chopTransform == null || !(chopBones.GetValue(headChop) is IEnumerable bones))
            {
                yield break;
            }

            foreach (var bone in bones)
            {
                yield return bone == null ? null : chopTransform.GetValue(bone) as Transform;
            }
        }

        static bool IsTracked(Type type) => Is(type, physBoneType) || Is(type, raycastType) || Is(type, constraintType) || Is(type, headChopType);

        static bool Is(Type type, Type expected) => expected != null && expected.IsAssignableFrom(type);

        static int Signature(Component component)
        {
            int hash = 17; var type = component.GetType();

            void Mix(object value)
            {
                hash = unchecked(hash * 31 + (value is Object reference ? reference != null ? reference.GetInstanceID() : 0 : value?.GetHashCode() ?? 0));
            }

            void MixAll(IEnumerable values)
            {
                foreach (var value in values ?? Array.Empty<Component>())
                {
                    Mix(value);
                }
            }

            if (Is(type, physBoneType))
            {
                Mix(boneRoot?.GetValue(component)); Mix(boneMultiChild?.GetValue(component)); Mix(boneIgnoreOthers?.GetValue(component));
                MixAll(boneIgnored?.GetValue(component) as IEnumerable); Mix("|"); MixAll(boneColliders?.GetValue(component) as IEnumerable);
            }
            else if (Is(type, raycastType))
            {
                Mix(rayRoot?.GetValue(component)); Mix(rayResult?.GetValue(component));
            }
            else if (Is(type, constraintType))
            {
                Mix(constraintTarget?.GetValue(component));
            }
            else
            {
                MixAll(ChoppedBones(component));
            }

            return hash;
        }
    }
}
