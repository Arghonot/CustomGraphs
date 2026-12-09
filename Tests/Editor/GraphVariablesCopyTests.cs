using System;
using CustomGraph;
using NUnit.Framework;
using UnityEngine;

namespace GraphHelpers.Tests
{
    [TestFixture]
    [Category(GraphHelpersTestGroups.Copy)]
    public class GraphVariablesCopyTests
    {
        private GraphVariablesTestUtility.SampleObjects _objects;

        [SetUp]
        public void SetUp()
        {
            _objects = GraphVariablesTestUtility.CreateSceneObjects("GraphHelpersCopyTests");
        }

        [TearDown]
        public void TearDown()
        {
            if (_objects != null && _objects.GameObject != null) UnityEngine.Object.DestroyImmediate(_objects.GameObject);
            _objects = null;
        }

        // Audit: CreateCopy indexed the name and type but not the storage entry, so direct GUID reads threw.
        [Test]
        public void CreateCopy_IndexesTheCopyCompletely_ForEverySupportedType()
        {
            var source = new GraphVariables();
            GraphVariablesTestUtility.PopulateAllTypes(source, _objects);
            var target = new GraphVariables();

            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                Type valueType = field.Value;
                var original = source.GetContainerInstance(GraphVariablesTestUtility.GuidFor(valueType));
                string notified = null;
                bool readableWhenNotified = false;
                Action<string> handler = guid =>
                {
                    notified = guid;
                    readableWhenNotified = target.TryGetContainerInstance(guid, out _) && target.TryGetFromGUID(guid, out _);
                };
                target.OnDataAddedOrRemoved += handler;

                string copyGuid = target.CreateCopy(original);

                target.OnDataAddedOrRemoved -= handler;
                string context = "copy of " + valueType.Name;
                Assert.That(notified, Is.EqualTo(copyGuid), context + ": notification");
                Assert.That(readableWhenNotified, Is.True, context + ": not readable when notified");
                Assert.That(copyGuid, Is.Not.EqualTo(original.GUID), context + ": a copy without explicit GUID gets a new GUID");

                var copy = target.GetContainerInstance(copyGuid);
                Assert.That(copy, Is.Not.SameAs(original), context + ": wrapper instance");
                Assert.That(copy.GetType(), Is.EqualTo(original.GetType()), context + ": wrapper type");
                Assert.That(target.GetName(copyGuid), Is.EqualTo(original.Name), context + ": name");
                Assert.That(target.GetVariableType(copyGuid), Is.EqualTo(valueType), context + ": type");
                GraphVariablesTestUtility.AssertValueEquals(valueType, original.GetValue(), target.GetFromGUID(copyGuid), context + ": value");
            }

            GraphVariablesTestUtility.AssertConsistentAndRebuildable(target, "after CreateCopy");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(source, "copy source");
        }

        [Test]
        public void CreateCopy_WithOptionalGuid_StoresTheCopyUnderThatGuid()
        {
            var store = GraphVariablesTestUtility.TwoInts();

            string guid = store.CreateCopy(store.GetContainerInstance("b"), "copy");

            Assert.That(guid, Is.EqualTo("copy"));
            Assert.That(store.GetFromGUID("copy"), Is.EqualTo(2));
            Assert.That(store.GetName("copy"), Is.EqualTo("B"));
            Assert.That(store.GetContainerInstance("copy").GUID, Is.EqualTo("copy"));
            Assert.That(store.GetContainerInstance("b").GUID, Is.EqualTo("b"));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after CreateCopy(optional GUID)");
        }

        [Test]
        public void CreateCopy_WithInvalidInput_IsRejectedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var source = store.GetContainerInstance("a");
            var snapshot = StoreSnapshot.Capture(store);
            bool notified = false;
            store.OnDataAddedOrRemoved += _ => notified = true;

            Assert.Catch<ArgumentException>(() => store.CreateCopy(source, "b"), "duplicate target GUID");
            Assert.Catch<ArgumentException>(() => store.CreateCopy(source, "a"), "source GUID as target GUID");
            Assert.Catch<ArgumentException>(() => store.CreateCopy(source, "  "), "blank target GUID");
            Assert.Throws<ArgumentNullException>(() => store.CreateCopy(source, null), "null target GUID");
            Assert.Throws<ArgumentNullException>(() => store.CreateCopy(null), "null source");
            Assert.Throws<ArgumentException>(() => store.CreateCopy("not a wrapper"), "non-wrapper source");

            Assert.That(notified, Is.False, "a rejected copy notified subscribers");
            snapshot.AssertUnchanged(store, "after rejected copies");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after rejected copies");
        }

        // Existing single-variable copy policy (SetAsCopy): name and value are copied, reference values are shared.
        [Test]
        public void CreateCopy_PreservesTheExistingShallowCopyPolicy()
        {
            var store = new GraphVariables();
            store.Add(typeof(AnimationCurve), "Curve", "curve");
            var curve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f));
            store.SetValue("curve", curve);

            string copyGuid = store.CreateCopy(store.GetContainerInstance("curve"));

            Assert.That(store.GetFromGUID(copyGuid), Is.SameAs(curve));
        }

        [Test]
        public void CreateDeepCopy_PreservesGuidsNamesTypesAndValues_ForEverySupportedType()
        {
            var source = new GraphVariables();
            GraphVariablesTestUtility.PopulateAllTypes(source, _objects);

            var copy = source.CreateDeepCopy();

            Assert.That(copy.GUID, Is.Not.EqualTo(source.GUID), "the store GUID is regenerated");
            Assert.That(copy.Count(), Is.EqualTo(12));
            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                Type valueType = field.Value;
                string guid = GraphVariablesTestUtility.GuidFor(valueType);
                string context = "deep copy of " + valueType.Name;

                Assert.That(copy.GetContainerInstance(guid), Is.Not.SameAs(source.GetContainerInstance(guid)), context + ": wrapper instance");
                Assert.That(copy.GetName(guid), Is.EqualTo(source.GetName(guid)), context + ": name");
                Assert.That(copy.GetVariableType(guid), Is.EqualTo(valueType), context + ": type");
                GraphVariablesTestUtility.AssertValueEquals(valueType, source.GetFromGUID(guid), copy.GetFromGUID(guid), context + ": value");
            }

            GraphVariablesTestUtility.AssertConsistentAndRebuildable(copy, "deep copy");
        }

        [Test]
        public void CreateDeepCopy_IsolatesPrimitiveValues()
        {
            var source = GraphVariablesTestUtility.TwoInts();
            var copy = source.CreateDeepCopy();

            copy.SetValue("a", 100);

            Assert.That(source.GetFromGUID("a"), Is.EqualTo(1));
            Assert.That(copy.GetFromGUID("a"), Is.EqualTo(100));
        }
    }
}
