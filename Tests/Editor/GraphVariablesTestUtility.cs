using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using CustomGraph;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AI;

namespace GraphHelpers.Tests
{
    /// <summary>
    /// NUnit categories used as test groups. The validation window and the batch entry point both
    /// run a group through these category names, or the whole test assembly.
    /// </summary>
    public static class GraphHelpersTestGroups
    {
        public const string Lookup = "GraphHelpers.Variables.Lookup";
        public const string Mutation = "GraphHelpers.Variables.Mutation";
        public const string Copy = "GraphHelpers.Variables.Copy";
        public const string Rebuild = "GraphHelpers.Variables.Rebuild";
        public const string Types = "GraphHelpers.Variables.Types";
        public const string Compatibility = "GraphHelpers.Variables.Compatibility";
        public const string Validation = "GraphHelpers.Validation";

        public static readonly string[] All =
        {
            Lookup,
            Mutation,
            Copy,
            Rebuild,
            Types,
            Compatibility,
            Validation
        };
    }

    /// <summary>Shared fixtures and assertions for the GraphVariables regression tests.</summary>
    public static class GraphVariablesTestUtility
    {
        /// <summary>The serialized list fields of GraphVariables and the value type each one stores. Names are part of the serialized format.</summary>
        public static readonly KeyValuePair<string, Type>[] Fields =
        {
            new KeyValuePair<string, Type>("Floats", typeof(float)),
            new KeyValuePair<string, Type>("Longs", typeof(long)),
            new KeyValuePair<string, Type>("Bools", typeof(bool)),
            new KeyValuePair<string, Type>("Ints", typeof(int)),
            new KeyValuePair<string, Type>("Doubles", typeof(double)),
            new KeyValuePair<string, Type>("Strings", typeof(string)),
            new KeyValuePair<string, Type>("AnimationCurves", typeof(AnimationCurve)),
            new KeyValuePair<string, Type>("Transforms", typeof(Transform)),
            new KeyValuePair<string, Type>("NavmeshAgents", typeof(NavMeshAgent)),
            new KeyValuePair<string, Type>("GameOjbects", typeof(GameObject)),
            new KeyValuePair<string, Type>("Vector3s", typeof(Vector3)),
            new KeyValuePair<string, Type>("Quaternions", typeof(Quaternion)),
        };

        public static Type[] AllValueTypes => Fields.Select(x => x.Value).ToArray();

        public static IList GetList(GraphVariables store, string field)
        {
            return (IList)typeof(GraphVariables).GetField(field).GetValue(store);
        }

        public static string FieldFor(Type valueType)
        {
            return Fields.First(x => x.Value == valueType).Key;
        }

        public static string GuidFor(Type valueType)
        {
            return "gh-test-" + valueType.Name.ToLowerInvariant();
        }

        /// <summary>A store with int variables A (1) and B (2) under GUIDs "a" and "b".</summary>
        public static GraphVariables TwoInts()
        {
            var store = new GraphVariables();
            store.Add(typeof(int), "A", "a");
            store.Add(typeof(int), "B", "b");
            store.SetValue("a", 1);
            store.SetValue("b", 2);
            return store;
        }

        /// <summary>Unity objects referenced by the object-typed sample values.</summary>
        public sealed class SampleObjects
        {
            public GameObject GameObject;
            public Transform Transform;
            public NavMeshAgent Agent;
        }

        /// <summary>Creates an inactive scene object carrying a NavMeshAgent (inactive so the agent never initializes).</summary>
        public static SampleObjects CreateSceneObjects(string name)
        {
            var root = new GameObject(name);
            root.SetActive(false);
            var child = new GameObject(name + "_Child");
            child.transform.SetParent(root.transform, false);
            var agent = root.AddComponent<NavMeshAgent>();

            return new SampleObjects { GameObject = root, Transform = child.transform, Agent = agent };
        }

        public static object SampleValue(Type valueType, SampleObjects objects)
        {
            if (valueType == typeof(float)) return 1.25f;
            if (valueType == typeof(long)) return 5000000000L;
            if (valueType == typeof(bool)) return true;
            if (valueType == typeof(int)) return 42;
            if (valueType == typeof(double)) return 0.125;
            if (valueType == typeof(string)) return "sample text";
            if (valueType == typeof(AnimationCurve)) return new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.5f, 2f), new Keyframe(1f, -1f));
            if (valueType == typeof(Transform)) return objects == null ? null : objects.Transform;
            if (valueType == typeof(NavMeshAgent)) return objects == null ? null : objects.Agent;
            if (valueType == typeof(GameObject)) return objects == null ? null : objects.GameObject;
            if (valueType == typeof(Vector3)) return new Vector3(1f, -2.5f, 3.75f);
            if (valueType == typeof(Quaternion)) return Quaternion.Euler(10f, 20f, 30f);
            throw new ArgumentException("No sample value for " + valueType);
        }

        /// <summary>Adds one variable of each of the 12 supported types, with a fixed GUID, name and sample value.</summary>
        public static void PopulateAllTypes(GraphVariables store, SampleObjects objects)
        {
            foreach (var field in Fields)
            {
                Type valueType = field.Value;
                string guid = store.Add(valueType, valueType.Name + " variable", GuidFor(valueType));
                store.SetValue(guid, SampleValue(valueType, objects));
            }
        }

        /// <summary>Compares two values of a supported type: content for curves and approximate for vectors and rotations.</summary>
        public static void AssertValueEquals(Type valueType, object expected, object actual, string context)
        {
            if (valueType == typeof(AnimationCurve))
            {
                var expectedCurve = (AnimationCurve)expected;
                var actualCurve = (AnimationCurve)actual;
                Assert.That(actualCurve, Is.Not.Null, context + ": curve is null");
                Assert.That(actualCurve.length, Is.EqualTo(expectedCurve.length), context + ": curve key count");
                for (int i = 0; i < expectedCurve.length; i++)
                {
                    Assert.That(actualCurve.keys[i].time, Is.EqualTo(expectedCurve.keys[i].time).Within(1e-5f), context + $": key {i} time");
                    Assert.That(actualCurve.keys[i].value, Is.EqualTo(expectedCurve.keys[i].value).Within(1e-5f), context + $": key {i} value");
                }
                return;
            }

            if (valueType == typeof(Vector3))
            {
                Assert.That(Vector3.Distance((Vector3)expected, (Vector3)actual), Is.LessThan(1e-4f), context);
                return;
            }

            if (valueType == typeof(Quaternion))
            {
                Assert.That(Quaternion.Angle((Quaternion)expected, (Quaternion)actual), Is.LessThan(1e-3f), context);
                return;
            }

            if (typeof(UnityEngine.Object).IsAssignableFrom(valueType))
            {
                Assert.That(actual, Is.SameAs(expected), context + ": object reference");
                return;
            }

            Assert.That(actual, Is.EqualTo(expected), context);
        }

        /// <summary>
        /// Asserts that every serialized entry is valid and indexed exactly once, and that the three
        /// indexes hold exactly the serialized entries with their names and types.
        /// </summary>
        public static void AssertConsistent(GraphVariables store, string context)
        {
            var seen = new HashSet<string>();

            foreach (var field in Fields)
            {
                IList list = GetList(store, field.Key);
                Assert.That(list, Is.Not.Null, $"{context}: list {field.Key} is null");

                for (int i = 0; i < list.Count; i++)
                {
                    var entry = list[i] as VariableStorageRoot;
                    string where = $"{context}: {field.Key}[{i}]";

                    Assert.That(entry, Is.Not.Null, where + " is null");
                    Assert.That(string.IsNullOrWhiteSpace(entry.GUID), Is.False, where + " has no GUID");
                    Assert.That(seen.Add(entry.GUID), Is.True, $"{where} duplicates GUID {entry.GUID}");
                    Assert.That(store.GuidToStorage.TryGetValue(entry.GUID, out VariableStorageRoot indexed), Is.True, where + " is not indexed");
                    Assert.That(indexed, Is.SameAs(entry), where + " indexes another wrapper");
                    Assert.That(store.GuidToNames.TryGetValue(entry.GUID, out string name), Is.True, where + " has no name index");
                    Assert.That(name, Is.EqualTo(entry.Name), where + " name index differs from the wrapper");
                    Assert.That(store.GuidToType.TryGetValue(entry.GUID, out Type type), Is.True, where + " has no type index");
                    Assert.That(type, Is.EqualTo(field.Value), where + " type index differs from its list");
                }
            }

            Assert.That(store.GuidToStorage.Count, Is.EqualTo(seen.Count), context + ": storage index has extra keys");
            Assert.That(store.GuidToNames.Count, Is.EqualTo(seen.Count), context + ": name index has extra keys");
            Assert.That(store.GuidToType.Count, Is.EqualTo(seen.Count), context + ": type index has extra keys");
            Assert.That(store.Count(), Is.EqualTo(seen.Count), context + ": Count()");
            Assert.That(store.getAllGuids(), Is.EquivalentTo(seen), context + ": getAllGuids()");
            Assert.That(store.Cast<VariableStorageRoot>().Select(x => x.GUID), Is.EquivalentTo(seen), context + ": enumeration");
        }

        /// <summary>AssertConsistent, then checks a rebuild from the lists produces the same indexes.</summary>
        public static void AssertConsistentAndRebuildable(GraphVariables store, string context)
        {
            AssertConsistent(store, context);

            var names = new Dictionary<string, string>(store.GuidToNames);
            var types = new Dictionary<string, Type>(store.GuidToType);
            var storages = new Dictionary<string, VariableStorageRoot>(store.GuidToStorage);

            store.RebuildIndexes();

            Assert.That(store.IntegrityIssues, Is.Empty, context + ": rebuild reported issues");
            AssertConsistent(store, context + " after rebuild");
            Assert.That(store.GuidToNames, Is.EquivalentTo(names), context + ": names changed by rebuild");
            Assert.That(store.GuidToType, Is.EquivalentTo(types), context + ": types changed by rebuild");
            Assert.That(store.GuidToStorage.Keys, Is.EquivalentTo(storages.Keys), context + ": GUIDs changed by rebuild");
            foreach (var pair in storages)
            {
                Assert.That(store.GuidToStorage[pair.Key], Is.SameAs(pair.Value), context + ": wrapper changed by rebuild for " + pair.Key);
            }
        }
    }

    /// <summary>
    /// Full observable state of a store: list contents (wrapper references, GUIDs, names, values) and
    /// the three indexes, including their key order.
    /// </summary>
    public sealed class StoreSnapshot
    {
        private struct EntryState
        {
            public object Reference;
            public string Guid;
            public string Name;
            public object Value;
        }

        private readonly string _storeGuid;
        private readonly Dictionary<string, List<EntryState>> _lists = new Dictionary<string, List<EntryState>>();
        private readonly List<KeyValuePair<string, string>> _names;
        private readonly List<KeyValuePair<string, Type>> _types;
        private readonly List<KeyValuePair<string, VariableStorageRoot>> _storages;

        private StoreSnapshot(GraphVariables store)
        {
            _storeGuid = store.GUID;

            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                IList list = GraphVariablesTestUtility.GetList(store, field.Key);
                if (list == null)
                {
                    _lists.Add(field.Key, null);
                    continue;
                }

                var entries = new List<EntryState>();
                foreach (var item in list)
                {
                    var entry = item as VariableStorageRoot;
                    entries.Add(new EntryState
                    {
                        Reference = item,
                        Guid = entry == null ? null : entry.GUID,
                        Name = entry == null ? null : entry.Name,
                        Value = entry == null ? null : entry.GetValue()
                    });
                }
                _lists.Add(field.Key, entries);
            }

            _names = store.GuidToNames.ToList();
            _types = store.GuidToType.ToList();
            _storages = store.GuidToStorage.ToList();
        }

        public static StoreSnapshot Capture(GraphVariables store)
        {
            return new StoreSnapshot(store);
        }

        public void AssertUnchanged(GraphVariables store, string context)
        {
            Assert.That(store.GUID, Is.EqualTo(_storeGuid), context + ": store GUID");

            foreach (var pair in _lists)
            {
                IList list = GraphVariablesTestUtility.GetList(store, pair.Key);
                if (pair.Value == null)
                {
                    Assert.That(list, Is.Null, $"{context}: list {pair.Key}");
                    continue;
                }

                Assert.That(list, Is.Not.Null, $"{context}: list {pair.Key}");
                Assert.That(list.Count, Is.EqualTo(pair.Value.Count), $"{context}: {pair.Key} count");

                for (int i = 0; i < list.Count; i++)
                {
                    var before = pair.Value[i];
                    var entry = list[i] as VariableStorageRoot;
                    string where = $"{context}: {pair.Key}[{i}]";

                    Assert.That(list[i], Is.SameAs(before.Reference), where + " wrapper");
                    if (entry == null) continue;
                    Assert.That(entry.GUID, Is.EqualTo(before.Guid), where + " GUID");
                    Assert.That(entry.Name, Is.EqualTo(before.Name), where + " name");
                    Assert.That(entry.GetValue(), Is.EqualTo(before.Value), where + " value");
                }
            }

            Assert.That(store.GuidToNames.ToList(), Is.EqualTo(_names), context + ": name index");
            Assert.That(store.GuidToType.ToList(), Is.EqualTo(_types), context + ": type index");

            var storages = store.GuidToStorage.ToList();
            Assert.That(storages.Select(x => x.Key), Is.EqualTo(_storages.Select(x => x.Key)), context + ": storage index keys");
            for (int i = 0; i < storages.Count; i++)
            {
                Assert.That(storages[i].Value, Is.SameAs(_storages[i].Value), context + ": storage index wrapper for " + storages[i].Key);
            }
        }
    }
}
