using System;
using System.Collections.Generic;
using CustomGraph;
using NUnit.Framework;

namespace GraphHelpers.Tests
{
    [TestFixture]
    [Category(GraphHelpersTestGroups.Mutation)]
    public class GraphVariablesMutationTests
    {
        private static void AssertRejected<TException>(GraphVariables store, TestDelegate operation, string description)
            where TException : Exception
        {
            var snapshot = StoreSnapshot.Capture(store);

            Assert.Catch<TException>(operation, description);

            snapshot.AssertUnchanged(store, "after rejected " + description);
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after rejected " + description);
        }

        #region Add(Type, name, guid)

        // Audit: a duplicate GUID threw but left three int entries and two in each index.
        [Test]
        public void AddType_WithDuplicateGuid_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            AssertRejected<ArgumentException>(store, () => store.Add(typeof(int), "Dup", "a"), "Add(int, duplicate GUID)");
            AssertRejected<ArgumentException>(store, () => store.Add(typeof(bool), "Dup", "b"), "Add(bool, GUID used by an int)");
        }

        // Audit: a null GUID threw ArgumentNullException after appending.
        [Test]
        public void AddType_WithNullOrBlankGuid_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            AssertRejected<ArgumentNullException>(store, () => store.Add(typeof(int), "Null", null), "Add(int, null GUID)");
            AssertRejected<ArgumentException>(store, () => store.Add(typeof(int), "Blank", "   "), "Add(int, blank GUID)");
        }

        // Audit: unsupported decimal threw KeyNotFoundException.
        [Test]
        public void AddType_WithUnsupportedOrNullType_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var exception = Assert.Throws<ArgumentException>(() => store.Add(typeof(decimal), "Decimal", "d"));
            StringAssert.Contains("System.Decimal", exception.Message);

            AssertRejected<ArgumentException>(store, () => store.Add(typeof(decimal), "Decimal", "d"), "Add(decimal)");
            AssertRejected<ArgumentNullException>(store, () => store.Add((Type)null, "Null", "n"), "Add(null type)");
        }

        [Test]
        public void AddType_WithEmptyGuid_GeneratesAUniqueGuid()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            string first = store.Add(typeof(int), "C");
            string second = store.Add(typeof(int), "D", "");

            Assert.That(string.IsNullOrWhiteSpace(first), Is.False);
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(store.GetName(first), Is.EqualTo("C"));
            Assert.That(store.GetName(second), Is.EqualTo("D"));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after Add(type)");
        }

        #endregion

        #region Add(wrapper, type)

        // Audit: a null int wrapper threw NullReferenceException after appending; BoolVariable in the int list threw.
        [Test]
        public void AddWrapper_WithNullOrIncompatibleWrapper_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            AssertRejected<ArgumentNullException>(store, () => store.Add(null, typeof(int)), "Add(null wrapper)");
            AssertRejected<ArgumentException>(store, () => store.Add(new BoolVariable { Name = "Bool" }, typeof(int)), "Add(BoolVariable as int)");
            AssertRejected<ArgumentException>(store, () => store.Add(new IntVariable { Name = "Int" }, typeof(decimal)), "Add(IntVariable as decimal)");
            AssertRejected<ArgumentNullException>(store, () => store.Add(new IntVariable { Name = "Int" }, null), "Add(IntVariable, null type)");
        }

        [Test]
        public void AddWrapper_WithDuplicateMissingOrReusedGuid_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            AssertRejected<ArgumentException>(store, () => store.Add(new IntVariable { GUID = "a", Name = "Dup" }, typeof(int)), "Add(wrapper with duplicate GUID)");
            AssertRejected<ArgumentException>(store, () => store.Add(new IntVariable { GUID = "", Name = "Empty" }, typeof(int)), "Add(wrapper with empty GUID)");
            AssertRejected<ArgumentNullException>(store, () => store.Add(new IntVariable { GUID = null, Name = "Null" }, typeof(int)), "Add(wrapper with null GUID)");

            var stored = store.GetContainerInstance("a");
            AssertRejected<ArgumentException>(store, () => store.Add(stored, typeof(int)), "Add(already stored wrapper)");
        }

        [Test]
        public void AddWrapper_Succeeds_AndNotifiesAfterCommit()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var wrapper = new IntVariable { GUID = "c", Name = "C", Value = 3 };
            bool observedCommitted = false;
            store.OnDataAddedOrRemoved += guid =>
            {
                observedCommitted = guid == "c"
                    && store.ContainsGuid("c")
                    && store.Ints.Contains(wrapper)
                    && store.GetFromGUID("c").Equals(3);
            };

            Assert.That(store.Add(wrapper, typeof(int)), Is.EqualTo("c"));

            Assert.That(observedCommitted, Is.True, "subscriber did not observe the committed variable");
            Assert.That(store.GetContainerInstance("c"), Is.SameAs(wrapper));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after Add(wrapper)");
        }

        [Test]
        public void AddWrapper_RejectsSharingAcrossStores_AndReleasesOwnershipOnRemoval()
        {
            var first = new GraphVariables();
            var second = GraphVariablesTestUtility.TwoInts();
            var wrapper = new IntVariable { GUID = "shared", Name = "Shared", Value = 7 };
            first.Add(wrapper, typeof(int));

            AssertRejected<ArgumentException>(second, () => second.Add(wrapper, typeof(int)), "Add(wrapper owned by another store)");
            second.CreateCopy(wrapper, "shared");
            wrapper.setGuid("first-only");

            Assert.That(first.GetContainerInstance("first-only"), Is.SameAs(wrapper));
            Assert.That(second.GetContainerInstance("shared"), Is.Not.SameAs(wrapper));
            Assert.That(second.GetFromGUID("shared"), Is.EqualTo(7));
            Assert.That(second.ContainsGuid("first-only"), Is.False);
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(first, "first store after a rekey through the wrapper");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(second, "independent store after the first store rekeyed");

            first.Remove("first-only");
            Assert.That(second.Add(wrapper, typeof(int)), Is.EqualTo("first-only"));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(second, "second store after a wrapper transfer");
        }

        [Test]
        public void WrapperRekey_WithAStaleGuid_CannotRekeyADifferentWrapper()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var first = store.GetContainerInstance("a");
            var second = store.GetContainerInstance("b");
            first.GUID = "b";
            second.GUID = "c";
            var prior = StoreSnapshot.Capture(store);

            Assert.Throws<InvalidOperationException>(() => first.setGuid("d"));
            Assert.Throws<InvalidOperationException>(() => store.SetGUID("b", "d"));

            prior.AssertUnchanged(store, "a stale index cannot rekey a different wrapper");
            Assert.That(second.GUID, Is.EqualTo("c"));
            Assert.That(store.ContainsGuid("d"), Is.False);
            store.RebuildIndexes();
            Assert.That(store.GetContainerInstance("b"), Is.SameAs(first));
            Assert.That(store.GetContainerInstance("c"), Is.SameAs(second));
        }

        #endregion

        #region Remove

        [Test]
        public void Remove_WithMissingOrNullGuid_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            bool destroyed = false;
            store.GetContainerInstance("a").OnRemoveInstance += () => destroyed = true;

            AssertRejected<KeyNotFoundException>(store, () => store.Remove("missing"), "Remove(missing)");
            AssertRejected<ArgumentNullException>(store, () => store.Remove(null), "Remove(null)");
            Assert.That(destroyed, Is.False, "an unrelated variable received OnRemoveInstance");
        }

        [Test]
        public void Remove_RemovesOnlyTheRequestedVariable()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            store.Add(typeof(bool), "Flag", "f");
            var removed = store.GetContainerInstance("b");
            bool readableDuringCallback = false;
            bool absentDuringEvent = false;
            removed.OnRemoveInstance += () => readableDuringCallback = store.TryGetContainerInstance("b", out var current) && current == removed;
            store.OnDataAddedOrRemoved += guid => absentDuringEvent = guid == "b" && !store.ContainsGuid("b") && !store.Ints.Contains((IntVariable)removed);

            store.Remove("b");

            Assert.That(readableDuringCallback, Is.True, "OnRemoveInstance should run while the variable is still stored");
            Assert.That(absentDuringEvent, Is.True, "OnDataAddedOrRemoved should run after the removal is committed");
            Assert.That(store.ContainsGuid("b"), Is.False);
            Assert.That(store.GetFromGUID("a"), Is.EqualTo(1));
            Assert.That(store.GetName("f"), Is.EqualTo("Flag"));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after Remove");
        }

        [Test]
        public void Remove_WhenOnRemoveInstanceThrows_LeavesStoreUnchanged()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            store.GetContainerInstance("b").OnRemoveInstance += () => throw new InvalidOperationException("subscriber failure");

            AssertRejected<InvalidOperationException>(store, () => store.Remove("b"), "Remove with a throwing wrapper subscriber");
        }

        [Test]
        public void Flush_ClearsEveryListAndIndex()
        {
            var store = new GraphVariables();
            GraphVariablesTestUtility.PopulateAllTypes(store, null);

            store.Flush();

            Assert.That(store.Count(), Is.EqualTo(0));
            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                Assert.That(GraphVariablesTestUtility.GetList(store, field.Key), Is.Empty, field.Key);
            }
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after Flush");
        }

        #endregion

        #region Rename

        // Audit: renaming an unknown GUID inserted a phantom name key and renamed the first wrapper.
        [Test]
        public void SetName_WithMissingOrNullGuid_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            AssertRejected<KeyNotFoundException>(store, () => store.SetName("missing", "Renamed"), "SetName(missing)");
            AssertRejected<ArgumentNullException>(store, () => store.SetName(null, "Renamed"), "SetName(null)");
        }

        [Test]
        public void SetName_RenamesOnlyTheRequestedVariable()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            store.SetName("b", "Renamed");

            Assert.That(store.GetContainerInstance("b").Name, Is.EqualTo("Renamed"));
            Assert.That(store.GetName("b"), Is.EqualTo("Renamed"));
            Assert.That(store.GetName("a"), Is.EqualTo("A"));
            Assert.That(store.GetContainerInstance("a").Name, Is.EqualTo("A"));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after SetName");
        }

        #endregion

        #region Values

        // Audit: a missing GUID could modify an unrelated variable.
        [Test]
        public void SetValue_WithMissingOrNullGuid_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            AssertRejected<KeyNotFoundException>(store, () => store.SetValue("missing", 99), "SetValue(missing)");
            AssertRejected<ArgumentNullException>(store, () => store.SetValue(null, 99), "SetValue(null GUID)");
        }

        [Test]
        public void SetValue_WithIncompatibleValue_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            AssertRejected<InvalidCastException>(store, () => store.SetValue("a", 1.5), "SetValue(int <- double)");
            AssertRejected<InvalidCastException>(store, () => store.SetValue("a", "text"), "SetValue(int <- string)");
            AssertRejected<ArgumentNullException>(store, () => store.SetValue("a", null), "SetValue(int <- null)");
        }

        [Test]
        public void SetValue_ChangesOnlyTheRequestedVariable()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            store.Add(typeof(string), "Text", "s");

            store.SetValue("b", 20);
            store.SetValue("s", null);

            Assert.That(store.GetFromGUID("b"), Is.EqualTo(20));
            Assert.That(store.GetFromGUID("a"), Is.EqualTo(1));
            Assert.That(store.GetFromGUID("s"), Is.Null);
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after SetValue");
        }

        // Audit: new-int upserts with null or a boxed double inserted a default entry before failing.
        [Test]
        public void Upserts_WithInvalidValue_DoNotInsertAnEntry()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            AssertRejected<ArgumentNullException>(store, () => store.Set<int>("New", null), "Set<int>(new name, null)");
            AssertRejected<InvalidCastException>(store, () => store.Set<int>("New", 1.5), "Set<int>(new name, double)");
            AssertRejected<ArgumentNullException>(store, () => store.SetWithGUID<int>("new", null), "SetWithGUID<int>(new GUID, null)");
            AssertRejected<InvalidCastException>(store, () => store.SetWithGUID<int>("new", 1.5), "SetWithGUID<int>(new GUID, double)");
            AssertRejected<ArgumentException>(store, () => store.SetWithGUID<decimal>("new", 1m), "SetWithGUID<decimal>");
            AssertRejected<ArgumentNullException>(store, () => store.SetWithGUID<int>(null, 1), "SetWithGUID<int>(null GUID)");
            AssertRejected<InvalidCastException>(store, () => store.Set<int>("A", 1.5), "Set<int>(existing name, double)");
        }

        [Test]
        public void Upserts_AddOrUpdateTheRequestedVariable()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            Assert.That(store.Set<int>("A", 10), Is.EqualTo("a"));
            string added = store.Set<double>("Ratio", 0.5);
            Assert.That(store.SetWithGUID<int>("b", 20), Is.EqualTo("b"));
            Assert.That(store.SetWithGUID<bool>("flag", true), Is.EqualTo("flag"));

            Assert.That(store.GetFromGUID("a"), Is.EqualTo(10));
            Assert.That(store.GetFromGUID("b"), Is.EqualTo(20));
            Assert.That(store.GetFromGUID(added), Is.EqualTo(0.5));
            Assert.That(store.GetName(added), Is.EqualTo("Ratio"));
            Assert.That(store.GetFromGUID("flag"), Is.EqualTo(true));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after upserts");
        }

        #endregion

        #region GUID replacement

        // Audit: a duplicate rekey threw after changing the wrapper and dropping the old mapping.
        [Test]
        public void SetGUID_WithInvalidSourceOrTarget_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            bool notified = false;
            store.GetContainerInstance("a").OnUpdateGUID += _ => notified = true;
            store.GetContainerInstance("b").OnUpdateGUID += _ => notified = true;

            AssertRejected<ArgumentException>(store, () => store.SetGUID("a", "b"), "SetGUID(to existing GUID)");
            AssertRejected<ArgumentNullException>(store, () => store.SetGUID("a", null), "SetGUID(to null)");
            AssertRejected<ArgumentException>(store, () => store.SetGUID("a", " "), "SetGUID(to blank)");
            AssertRejected<KeyNotFoundException>(store, () => store.SetGUID("missing", "c"), "SetGUID(from missing)");
            AssertRejected<ArgumentNullException>(store, () => store.SetGUID(null, "c"), "SetGUID(from null)");

            Assert.That(notified, Is.False, "a rejected GUID replacement notified a wrapper");
        }

        // Audit: inside the update callback the old GUID was readable and the new one absent.
        [Test]
        public void SetGUID_RekeysAtomically_AndNotifiesAfterCommit()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var wrapper = store.GetContainerInstance("b");
            string notifiedGuid = null;
            bool committedDuringCallback = false;
            wrapper.OnUpdateGUID += to =>
            {
                notifiedGuid = to;
                committedDuringCallback = wrapper.GUID == "c"
                    && store.ContainsGuid("c")
                    && !store.ContainsGuid("b")
                    && store.GetContainerInstance("c") == wrapper;
            };

            store.SetGUID("b", "c");

            Assert.That(notifiedGuid, Is.EqualTo("c"));
            Assert.That(committedDuringCallback, Is.True, "subscriber observed a partial GUID replacement");
            Assert.That(store.GetContainerInstance("c"), Is.SameAs(wrapper));
            Assert.That(store.GetFromGUID("c"), Is.EqualTo(2));
            Assert.That(store.GetName("c"), Is.EqualTo("B"));
            Assert.That(store.GetVariableType("c"), Is.EqualTo(typeof(int)));
            Assert.That(store.ContainsGuid("b"), Is.False);
            Assert.That(store.GetFromGUID("a"), Is.EqualTo(1));
            Assert.That(store.GetContainerInstance("a").GUID, Is.EqualTo("a"));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after SetGUID");
        }

        [Test]
        public void SetGUID_ToTheSameGuid_IsANoOp()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var snapshot = StoreSnapshot.Capture(store);

            store.SetGUID("a", "a");

            snapshot.AssertUnchanged(store, "after SetGUID(a, a)");
        }

        #endregion
    }
}
