using System;
using CustomGraph;
using NUnit.Framework;
using UnityEngine;

namespace GraphHelpers.Tests
{
    [TestFixture]
    [Category(GraphHelpersTestGroups.Types)]
    public class GraphVariablesTypeTests
    {
        private GraphVariablesTestUtility.SampleObjects _objects;

        [SetUp]
        public void SetUp()
        {
            _objects = GraphVariablesTestUtility.CreateSceneObjects("GraphHelpersTypeTests");
        }

        [TearDown]
        public void TearDown()
        {
            if (_objects != null && _objects.GameObject != null) UnityEngine.Object.DestroyImmediate(_objects.GameObject);
            _objects = null;
        }

        [Test]
        public void Registry_SupportsExactlyTheTwelveCurrentTypes()
        {
            Assert.That(GraphVariables.GetSupportedTypes(), Is.EquivalentTo(GraphVariablesTestUtility.AllValueTypes));
            Assert.That(GraphVariables.RegistryIssues, Is.Empty);

            foreach (var type in GraphVariablesTestUtility.AllValueTypes)
            {
                Assert.That(GraphVariables.IsSupportedType(type), Is.True, type.Name);
            }

            Assert.That(GraphVariables.IsSupportedType(typeof(decimal)), Is.False);
            Assert.That(GraphVariables.IsSupportedType(null), Is.False);
        }

        [Test]
        public void PossibleTypes_StillListEveryCurrentType()
        {
            Assert.That(GraphVariables.getPossibleTypes(), Is.EquivalentTo(GraphVariablesTestUtility.AllValueTypes));
        }

        [Test]
        [GraphHelpersExpectedCases(12)]
        public void EverySupportedType_CanBeAddedSetReadAndListed([ValueSource(nameof(ValueTypes))] Type valueType)
        {
            var store = new GraphVariables();
            string guid = store.Add(valueType, "Variable", "v");
            object sample = GraphVariablesTestUtility.SampleValue(valueType, _objects);

            store.SetValue(guid, sample);

            Assert.That(store.GetVariableType(guid), Is.EqualTo(valueType));
            Assert.That(store.GetContainedType(guid), Is.EqualTo(valueType));
            Assert.That(store.GetGUIDsForType(valueType), Is.EqualTo(new[] { guid }));
            Assert.That(GraphVariablesTestUtility.GetList(store, GraphVariablesTestUtility.FieldFor(valueType)).Count, Is.EqualTo(1));
            GraphVariablesTestUtility.AssertValueEquals(valueType, sample, store.GetFromGUID(guid), valueType.Name);
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, valueType.Name);
        }

        [Test]
        [GraphHelpersExpectedCases(12)]
        public void EverySupportedType_RejectsAValueOfAnotherType([ValueSource(nameof(ValueTypes))] Type valueType)
        {
            var store = new GraphVariables();
            string guid = store.Add(valueType, "Variable", "v");
            store.SetValue(guid, GraphVariablesTestUtility.SampleValue(valueType, _objects));
            var snapshot = StoreSnapshot.Capture(store);
            object wrong = valueType == typeof(int) ? (object)1L : 7;

            Assert.Throws<InvalidCastException>(() => store.SetValue(guid, wrong));

            snapshot.AssertUnchanged(store, valueType.Name);
        }

        [Test]
        [GraphHelpersExpectedCases(12)]
        public void ReferenceTypes_AcceptNull_AndValueTypes_RejectIt([ValueSource(nameof(ValueTypes))] Type valueType)
        {
            var store = new GraphVariables();
            string guid = store.Add(valueType, "Variable", "v");
            store.SetValue(guid, GraphVariablesTestUtility.SampleValue(valueType, _objects));

            if (valueType.IsValueType)
            {
                var snapshot = StoreSnapshot.Capture(store);
                Assert.Throws<ArgumentNullException>(() => store.SetValue(guid, null));
                snapshot.AssertUnchanged(store, valueType.Name);
            }
            else
            {
                store.SetValue(guid, null);
                Assert.That(store.GetFromGUID(guid), Is.Null);
            }
        }

        private static Type[] ValueTypes()
        {
            return GraphVariablesTestUtility.AllValueTypes;
        }
    }
}
