using System;
using System.Collections.Generic;
using CustomGraph;
using NUnit.Framework;

namespace GraphHelpers.Tests
{
    [TestFixture]
    [Category(GraphHelpersTestGroups.Lookup)]
    public class GraphVariablesLookupTests
    {
        // Audit: looking up "missing" in a two-entry store logged an error and returned the first variable.
        [Test]
        public void StrictLookups_WithMissingGuid_ThrowAndNeverReturnAnotherVariable()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var snapshot = StoreSnapshot.Capture(store);

            Assert.Throws<KeyNotFoundException>(() => store.GetContainerInstance("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetFromGUID("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetName("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetVariableType("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetContainedType("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetContainerType("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetVariableStorage<IntVariable>("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetValue<int>("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.getContainerFromListFromID("missing"));

            snapshot.AssertUnchanged(store, "after missing-GUID lookups");
        }

        [Test]
        public void StrictLookup_MessageNamesTheMissingGuidAndStore()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            var exception = Assert.Throws<KeyNotFoundException>(() => store.GetContainerInstance("missing-guid"));

            StringAssert.Contains("missing-guid", exception.Message);
            StringAssert.Contains(store.GUID, exception.Message);
        }

        // Audit: in an empty store the fallback threw InvalidOperationException from First().
        [Test]
        public void StrictLookup_InEmptyStore_ThrowsKeyNotFound()
        {
            var store = new GraphVariables();

            Assert.Throws<KeyNotFoundException>(() => store.GetContainerInstance("missing"));
            Assert.Throws<KeyNotFoundException>(() => store.GetFromGUID("missing"));
        }

        [Test]
        public void StrictLookups_WithNullGuid_ThrowArgumentNull()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            Assert.Throws<ArgumentNullException>(() => store.GetContainerInstance(null));
            Assert.Throws<ArgumentNullException>(() => store.GetFromGUID(null));
            Assert.Throws<ArgumentNullException>(() => store.GetName(null));
            Assert.Throws<ArgumentNullException>(() => store.GetVariableType(null));
            Assert.That(store.ContainsGuid(null), Is.False);
            Assert.That(store.ContainsGuid(""), Is.False);
        }

        [Test]
        public void TryLookups_WithMissingOrNullGuid_ReturnFalse()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var snapshot = StoreSnapshot.Capture(store);

            foreach (var guid in new[] { "missing", null, "" })
            {
                Assert.That(store.TryGetContainerInstance(guid, out VariableStorageRoot container), Is.False, $"TryGetContainerInstance({guid})");
                Assert.That(container, Is.Null);
                Assert.That(store.TryGetVariableStorage(guid, out IntVariable typed), Is.False, $"TryGetVariableStorage({guid})");
                Assert.That(typed, Is.Null);
                Assert.That(store.TryGetFromGUID(guid, out object value), Is.False, $"TryGetFromGUID({guid})");
                Assert.That(value, Is.Null);
                Assert.That(store.TryGetValue(guid, out int intValue), Is.False, $"TryGetValue({guid})");
                Assert.That(intValue, Is.EqualTo(0));
                Assert.That(store.TryGetName(guid, out string name), Is.False, $"TryGetName({guid})");
                Assert.That(name, Is.Null);
                Assert.That(store.TryGetVariableType(guid, out Type type), Is.False, $"TryGetVariableType({guid})");
                Assert.That(type, Is.Null);
            }

            snapshot.AssertUnchanged(store, "after Try lookups");
        }

        [Test]
        public void Lookups_WithExistingGuid_ReturnThatVariable()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            Assert.That(store.GetContainerInstance("b").Name, Is.EqualTo("B"));
            Assert.That(store.GetFromGUID("b"), Is.EqualTo(2));
            Assert.That(store.GetValue<int>("b"), Is.EqualTo(2));
            Assert.That(store.GetName("b"), Is.EqualTo("B"));
            Assert.That(store.GetVariableType("b"), Is.EqualTo(typeof(int)));
            Assert.That(store.GetContainedType("b"), Is.EqualTo(typeof(int)));
            Assert.That(store.GetContainerType("b"), Is.EqualTo(typeof(IntVariable)));
            Assert.That(store.GetVariableStorage<IntVariable>("b").Value, Is.EqualTo(2));
            Assert.That(store.getContainerFromListFromID("b"), Is.SameAs(store.GetContainerInstance("b")));

            Assert.That(store.TryGetContainerInstance("b", out VariableStorageRoot container), Is.True);
            Assert.That(container.GUID, Is.EqualTo("b"));
            Assert.That(store.TryGetVariableStorage("b", out IntVariable typed), Is.True);
            Assert.That(typed, Is.SameAs(container));
            Assert.That(store.TryGetValue("b", out int value), Is.True);
            Assert.That(value, Is.EqualTo(2));
            Assert.That(store.TryGetName("b", out string name), Is.True);
            Assert.That(name, Is.EqualTo("B"));
            Assert.That(store.TryGetVariableType("b", out Type type), Is.True);
            Assert.That(type, Is.EqualTo(typeof(int)));
        }

        [Test]
        public void TypedLookups_WithWrongWrapperOrValueType_FailWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var snapshot = StoreSnapshot.Capture(store);

            Assert.Throws<InvalidCastException>(() => store.GetVariableStorage<BoolVariable>("a"));
            Assert.That(store.TryGetVariableStorage("a", out BoolVariable wrongWrapper), Is.False);
            Assert.That(wrongWrapper, Is.Null);
            Assert.That(store.TryGetValue("a", out double wrongValue), Is.False);
            Assert.That(wrongValue, Is.EqualTo(0d));

            snapshot.AssertUnchanged(store, "after typed lookups of the wrong type");
        }

        [Test]
        public void TryGetValue_ForNullReferenceValue_ReturnsTrueWithNull()
        {
            var store = new GraphVariables();
            store.Add(typeof(string), "Text", "s");

            Assert.That(store.TryGetValue("s", out string text), Is.True);
            Assert.That(text, Is.Null);
        }

        // Audit: after remove and re-add the typed dropdown paired a=A, c=D, d=RenamedC because
        // GetNames returned dictionary order instead of the requested GUID order.
        [Test]
        public void GetNames_AfterRemoveAndReAdd_KeepsRequestedGuidOrder()
        {
            var store = new GraphVariables();
            store.Add(typeof(int), "A", "a");
            store.Add(typeof(int), "B", "b");
            store.Add(typeof(int), "C", "c");
            store.Remove("b");
            store.Add(typeof(int), "D", "d");
            store.SetName("c", "RenamedC");

            string[] guids = store.GetGUIDsForType(typeof(int));
            string[] names = store.GetNames(guids);

            Assert.That(guids, Is.EqualTo(new[] { "a", "c", "d" }));
            Assert.That(names, Is.EqualTo(new[] { "A", "RenamedC", "D" }));
            Assert.That(store.GetNames(new[] { "d", "missing", null, "a" }), Is.EqualTo(new[] { "D", "A" }));
            Assert.That(store.GetNames(null), Is.Empty);
        }

        [Test]
        public void GetGUIDsForType_WithUnsupportedOrNullType_ReturnsEmpty()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            Assert.That(store.GetGUIDsForType(typeof(decimal)), Is.Empty);
            Assert.That(store.GetGUIDsForType(null), Is.Empty);
            Assert.That(store.GetGUIDsForType(typeof(bool)), Is.Empty);
        }

        [Test]
        public void NameLookups_ReturnFirstMatchAndNullForMissingName()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            Assert.That(store.GetGUIDFromName("B"), Is.EqualTo("b"));
            Assert.That(store.GetGUIDFromName("missing"), Is.Null);
            Assert.That(store.TryGet("missing"), Is.Null);
            Assert.That(store.TryGet("A"), Is.EqualTo(1));
            Assert.That(store.Get<int>("B"), Is.EqualTo(2));
            Assert.That(store.ContainsName("A"), Is.True);
            Assert.That(store.ContainName("missing"), Is.False);
        }
    }
}
