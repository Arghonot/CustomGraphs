using System;
using System.Collections.Generic;
using System.Linq;
using CustomGraph;
using NUnit.Framework;
using UnityEngine;

namespace GraphHelpers.Tests
{
    /// <summary>
    /// Review finding F1: serialized records that share a GUID, or hold one without being indexed,
    /// must never let a mutation change which wrapper a GUID resolves to after a rebuild.
    /// </summary>
    [TestFixture]
    [Category(GraphHelpersTestGroups.Rebuild)]
    public class GraphVariablesDuplicateGuidTests
    {
        private IntVariable _first;
        private IntVariable _second;
        private BoolVariable _flag;

        // The duplicate fixture of the review: value 1 then value 2 under "dup" in Ints.
        private GraphVariables DuplicateStore()
        {
            var store = new GraphVariables();
            _first = new IntVariable { GUID = "dup", Name = "First", Value = 1 };
            _second = new IntVariable { GUID = "dup", Name = "Second", Value = 2 };
            _flag = new BoolVariable { GUID = "flag", Name = "Flag", Value = true };
            store.Ints.Add(_first);
            store.Ints.Add(_second);
            store.Bools.Add(_flag);
            store.OnAfterDeserialize();
            return store;
        }

        /// <summary>Every indexed GUID resolves to the same wrapper, name and type after a rebuild, and no GUID appears or disappears.</summary>
        public static void AssertSameResolutionAfterRebuild(GraphVariables store, string context)
        {
            var storages = new Dictionary<string, VariableStorageRoot>(store.GuidToStorage);
            var names = new Dictionary<string, string>(store.GuidToNames);
            var types = new Dictionary<string, Type>(store.GuidToType);

            store.RebuildIndexes();

            Assert.That(store.GuidToStorage.Keys, Is.EquivalentTo(storages.Keys), context + ": GUIDs changed by rebuild");
            foreach (var pair in storages)
            {
                Assert.That(store.GuidToStorage[pair.Key], Is.SameAs(pair.Value), context + ": rebuild resolves " + pair.Key + " to another wrapper");
            }
            Assert.That(store.GuidToNames, Is.EquivalentTo(names), context + ": names changed by rebuild");
            Assert.That(store.GuidToType, Is.EquivalentTo(types), context + ": types changed by rebuild");
        }

        private static void AssertRejected<TException>(GraphVariables store, TestDelegate operation, string description)
            where TException : Exception
        {
            var snapshot = StoreSnapshot.Capture(store);
            Assert.Catch<TException>(operation, description);
            snapshot.AssertUnchanged(store, "after rejected " + description);
            AssertSameResolutionAfterRebuild(store, "after rejected " + description);
        }

        [Test]
        public void Remove_OfAnAmbiguousGuid_IsRejected_AndTheRetainedRecordNeverTakesOver()
        {
            var store = DuplicateStore();

            var exception = Assert.Throws<InvalidOperationException>(() => store.Remove("dup"));
            StringAssert.Contains("Ints[0]", exception.Message);
            StringAssert.Contains("Ints[1]", exception.Message);

            AssertRejected<InvalidOperationException>(store, () => store.Remove("dup"), "Remove(ambiguous)");
            Assert.That(store.Ints, Is.EqualTo(new[] { _first, _second }));
            Assert.That(store.GetContainerInstance("dup"), Is.SameAs(_first));
        }

        // The review sequence: remove dup, then add a new int under dup, then rebuild.
        [Test]
        public void ReusingAnAmbiguousGuid_AfterAttemptedRemoval_IsRejected()
        {
            var store = DuplicateStore();

            Assert.Throws<InvalidOperationException>(() => store.Remove("dup"));
            AssertRejected<ArgumentException>(store, () => store.Add(typeof(int), "New", "dup"), "Add(int, dup)");
            AssertRejected<ArgumentException>(store, () => store.Add(new IntVariable { GUID = "dup", Name = "New", Value = 3 }, typeof(int)), "Add(wrapper dup)");
            AssertRejected<ArgumentException>(store, () => store.CreateCopy(_flag, "dup"), "CreateCopy(to dup)");

            store.RebuildIndexes();
            Assert.That(store.GetFromGUID("dup"), Is.EqualTo(1), "the first record still owns dup after rebuild");
        }

        [Test]
        public void SetGUID_FromAnAmbiguousGuid_IsRejected_AndTheOldKeyStaysResolvable()
        {
            var store = DuplicateStore();
            bool notified = false;
            _first.OnUpdateGUID += _ => notified = true;

            AssertRejected<InvalidOperationException>(store, () => store.SetGUID("dup", "moved"), "SetGUID(ambiguous, new)");

            Assert.That(notified, Is.False);
            Assert.That(store.ContainsGuid("dup"), Is.True, "the key must not disappear until a rebuild");
            Assert.That(store.ContainsGuid("moved"), Is.False);
            Assert.That(_first.GUID, Is.EqualTo("dup"));
        }

        [Test]
        public void SetGUID_ToAGuidHeldOnlyByARetainedRecord_IsRejected()
        {
            var store = new GraphVariables();
            var retained = new MismatchedIntVariable { GUID = "retained", Name = "Retained", Value = 9 };
            store.Ints.Add(retained);
            store.Ints.Add(new IntVariable { GUID = "a", Name = "A", Value = 1 });
            store.OnAfterDeserialize();
            Assert.That(store.ContainsGuid("retained"), Is.False, "precondition: the incompatible record is not indexed");

            var exception = Assert.Throws<ArgumentException>(() => store.SetGUID("a", "retained"));
            StringAssert.Contains("Ints[0]", exception.Message);

            AssertRejected<ArgumentException>(store, () => store.SetGUID("a", "retained"), "SetGUID(to retained)");
            AssertRejected<ArgumentException>(store, () => store.Add(typeof(int), "X", "retained"), "Add(int, retained)");
            AssertRejected<ArgumentException>(store, () => store.Add(typeof(bool), "X", "retained"), "Add(bool, retained)");
            AssertRejected<ArgumentException>(store, () => store.SetWithGUID<int>("retained", 3), "SetWithGUID(retained)");
            AssertRejected<ArgumentException>(store, () => store.CreateCopy(store.GetContainerInstance("a"), "retained"), "CreateCopy(to retained)");
            Assert.That(retained.Value, Is.EqualTo(9));
        }

        [Test]
        public void Add_OfARetainedWrapperInstance_IsRejected()
        {
            var store = DuplicateStore();

            AssertRejected<ArgumentException>(store, () => store.Add(_second, typeof(int)), "Add(the retained duplicate instance)");
        }

        [Test]
        public void NameAndValueWrites_OnAnAmbiguousGuid_AreRejectedWithoutMutation()
        {
            var store = DuplicateStore();

            AssertRejected<InvalidOperationException>(store, () => store.SetValue("dup", 5), "SetValue(dup)");
            AssertRejected<InvalidOperationException>(store, () => store.SetWithGUID<int>("dup", 5), "SetWithGUID(dup)");
            AssertRejected<InvalidOperationException>(store, () => store.SetName("dup", "Renamed"), "SetName(dup)");
            AssertSameResolutionAfterRebuild(store, "rejected writes to dup");
            Assert.That(_first.Name, Is.EqualTo("First"));
            Assert.That(_first.Value, Is.EqualTo(1));
            Assert.That(_second.Name, Is.EqualTo("Second"));
            Assert.That(_second.Value, Is.EqualTo(2));
        }

        [Test]
        public void ListLookup_UsesTheIndexedWrapperWhenAnEarlierRecordWasRejected()
        {
            var store = new GraphVariables();
            var retained = new MismatchedIntVariable { GUID = "shared", Name = "Retained", Value = 9 };
            var indexed = new IntVariable { GUID = "shared", Name = "Indexed", Value = 1 };
            store.Ints.Add(retained);
            store.Ints.Add(indexed);
            store.RebuildIndexes();

            Assert.That(store.GetContainerInstance("shared"), Is.SameAs(indexed));
            Assert.That(store.getContainerFromListFromID("shared"), Is.SameAs(indexed));
            Assert.That(store.Ints, Is.EqualTo(new IntVariable[] { retained, indexed }));
        }

        [Test]
        public void SuccessfulMutations_OnAMalformedStore_ResolveTheSameWrappersAfterRebuild()
        {
            var store = DuplicateStore();

            store.SetValue("flag", false);
            AssertSameResolutionAfterRebuild(store, "SetValue(flag)");
            Assert.That(_flag.Value, Is.False);

            store.SetName("flag", "Renamed");
            AssertSameResolutionAfterRebuild(store, "SetName(flag)");
            Assert.That(_flag.Name, Is.EqualTo("Renamed"));

            string added = store.Add(typeof(int), "New", "new");
            AssertSameResolutionAfterRebuild(store, "Add(new)");

            store.SetGUID("flag", "flag2");
            AssertSameResolutionAfterRebuild(store, "SetGUID(flag, flag2)");

            store.CreateCopy(_first, "copy");
            AssertSameResolutionAfterRebuild(store, "CreateCopy(first, copy)");
            Assert.That(store.GetFromGUID("copy"), Is.EqualTo(1));

            store.Remove(added);
            AssertSameResolutionAfterRebuild(store, "Remove(new)");

            Assert.That(store.Ints.Where(x => x.GUID == "dup"), Is.EqualTo(new[] { _first, _second }), "both serialized records are kept");
            Assert.That(store.IntegrityIssues.Count, Is.EqualTo(1));
            StringAssert.Contains("Ints[1]", store.IntegrityIssues[0]);
        }

        [Test]
        public void DuplicateRecords_SurviveSerialization_AndKeepTheResolutionPolicy()
        {
            var store = DuplicateStore();
            string json = JsonUtility.ToJson(store);

            var restored = new GraphVariables();
            JsonUtility.FromJsonOverwrite(json, restored);

            Assert.That(restored.Ints.Select(x => x.GUID), Is.EqualTo(new[] { "dup", "dup" }), "duplicate GUIDs are serialized as they are");
            Assert.That(restored.Ints.Select(x => x.Value), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(restored.GetFromGUID("dup"), Is.EqualTo(1), "the first record is indexed");
            Assert.That(restored.IntegrityIssues.Single(), Does.Contain("Ints[1]"));

            AssertRejected<InvalidOperationException>(restored, () => restored.Remove("dup"), "Remove(ambiguous) after deserialization");
            AssertRejected<InvalidOperationException>(restored, () => restored.SetGUID("dup", "x"), "SetGUID(ambiguous) after deserialization");
            AssertRejected<ArgumentException>(restored, () => restored.Add(typeof(int), "Again", "dup"), "Add(dup) after deserialization");
        }

        [Test]
        public void DuplicateAcrossLists_IsAmbiguous_AndResolvesToTheFirstRegisteredList()
        {
            var store = new GraphVariables();
            var asInt = new IntVariable { GUID = "shared", Name = "AsInt", Value = 1 };
            var asBool = new BoolVariable { GUID = "shared", Name = "AsBool", Value = true };
            store.Ints.Add(asInt);
            store.Bools.Add(asBool);
            store.OnAfterDeserialize();

            VariableStorageRoot indexed = store.GetContainerInstance("shared");
            Assert.That(indexed, Is.SameAs(asInt).Or.SameAs(asBool));

            AssertRejected<InvalidOperationException>(store, () => store.Remove("shared"), "Remove(shared across lists)");
            AssertRejected<InvalidOperationException>(store, () => store.SetGUID("shared", "x"), "SetGUID(shared across lists)");

            for (int i = 0; i < 3; i++)
            {
                store.RebuildIndexes();
                Assert.That(store.GetContainerInstance("shared"), Is.SameAs(indexed), "the rebuild order is deterministic");
            }
        }
    }
}
