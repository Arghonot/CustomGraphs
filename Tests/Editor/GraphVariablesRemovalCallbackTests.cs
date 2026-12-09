using System;
using System.Linq;
using System.Text.RegularExpressions;
using CustomGraph;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using XNode;

namespace GraphHelpers.Tests
{
    /// <summary>
    /// Review finding F3: OnRemoveInstance subscribers run while the variable is still stored; the store
    /// rejects mutations during that notification, so a completed removal leaves no ghost entry.
    /// </summary>
    [TestFixture]
    [Category(GraphHelpersTestGroups.Mutation)]
    public class GraphVariablesRemovalCallbackTests
    {
        private static void AssertNoIndexReferences(GraphVariables store, VariableStorageRoot removed, string context)
        {
            Assert.That(store.GuidToStorage.Values.Any(x => ReferenceEquals(x, removed)), Is.False, context + ": an index still points at the removed wrapper");
            Assert.That(store.Ints.Any(x => ReferenceEquals(x, removed)), Is.False, context + ": the removed wrapper is still listed");
        }

        // The review reproduction: the subscriber rekeys the entry being removed from a to b.
        [Test]
        public void Remove_WhenASubscriberRekeysTheRemovedEntry_TheRekeyIsRejected_AndNoGhostRemains()
        {
            var store = new GraphVariables();
            store.Add(typeof(int), "A", "a");
            store.Add(typeof(int), "Other", "other");
            store.SetValue("a", 7);
            var wrapper = store.GetContainerInstance("a");
            Exception nested = null;
            wrapper.OnRemoveInstance += () =>
            {
                try { store.SetGUID("a", "b"); }
                catch (Exception e) { nested = e; }
            };

            store.Remove("a");

            Assert.That(nested, Is.InstanceOf<InvalidOperationException>(), "the nested rekey must be rejected");
            StringAssert.Contains("OnRemoveInstance", nested.Message);
            Assert.That(store.ContainsGuid("a"), Is.False);
            Assert.That(store.ContainsGuid("b"), Is.False);
            Assert.That(store.TryGetFromGUID("b", out _), Is.False, "GetFromGUID(b) must not read the removed value");
            Assert.That(wrapper.GUID, Is.EqualTo("a"));
            AssertNoIndexReferences(store, wrapper, "after Remove");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after Remove with a rekeying subscriber");
            Assert.That(store.GetFromGUID("other"), Is.EqualTo(0));
        }

        [Test]
        public void Remove_WhenANestedMutationEscapesTheSubscriber_IsAbortedWithoutChanges()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            store.GetContainerInstance("a").OnRemoveInstance += () => store.SetGUID("a", "c");
            var snapshot = StoreSnapshot.Capture(store);

            Assert.Throws<InvalidOperationException>(() => store.Remove("a"));

            snapshot.AssertUnchanged(store, "after an aborted Remove");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after an aborted Remove");

            // The guard is released: the store accepts mutations again.
            store.SetGUID("b", "c");
            Assert.That(store.GetFromGUID("c"), Is.EqualTo(2));
        }

        [Test]
        public void Remove_RejectsEveryMutationDuringTheNotification_ButAllowsReads()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var removed = store.GetContainerInstance("a");
            var other = store.GetContainerInstance("b");
            var rejected = new System.Collections.Generic.List<string>();
            object readDuringCallback = null;

            removed.OnRemoveInstance += () =>
            {
                readDuringCallback = store.GetFromGUID("a");
                void Expect(string name, Action action)
                {
                    try { action(); }
                    catch (InvalidOperationException) { rejected.Add(name); }
                }
                Expect("Add(type)", () => store.Add(typeof(int), "C", "c"));
                Expect("Add(wrapper)", () => store.Add(new IntVariable { GUID = "d" }, typeof(int)));
                Expect("CreateCopy", () => store.CreateCopy(other, "e"));
                Expect("Remove(other)", () => store.Remove("b"));
                Expect("Remove(self)", () => store.Remove("a"));
                Expect("SetGUID", () => store.SetGUID("b", "f"));
                Expect("SetName", () => store.SetName("b", "Renamed"));
                Expect("SetValue", () => store.SetValue("b", 99));
                Expect("Set", () => store.Set<int>("B", 98));
                Expect("SetWithGUID", () => store.SetWithGUID<int>("g", 97));
                Expect("Flush", () => store.Flush());
                Expect("RebuildIndexes", () => store.RebuildIndexes());
            };

            store.Remove("a");

            Assert.That(rejected, Is.EqualTo(new[] { "Add(type)", "Add(wrapper)", "CreateCopy", "Remove(other)", "Remove(self)", "SetGUID", "SetName", "SetValue", "Set", "SetWithGUID", "Flush", "RebuildIndexes" }));
            Assert.That(readDuringCallback, Is.EqualTo(1));
            Assert.That(store.getAllGuids(), Is.EqualTo(new[] { "b" }));
            Assert.That(other.Name, Is.EqualTo("B"));
            Assert.That(store.GetFromGUID("b"), Is.EqualTo(2));
            AssertNoIndexReferences(store, removed, "after Remove");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after Remove with rejected nested mutations");
        }

        // A direct field write bypasses the store but cannot leave an index with the wrong key.
        [Test]
        public void Remove_WhenASubscriberChangesTheWrapperGuidDirectly_LeavesNoIndexEntry()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var removed = store.GetContainerInstance("a");
            removed.OnRemoveInstance += () => removed.GUID = "rekeyed-directly";

            store.Remove("a");

            Assert.That(store.ContainsGuid("a"), Is.False);
            Assert.That(store.ContainsGuid("rekeyed-directly"), Is.False);
            AssertNoIndexReferences(store, removed, "after Remove");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after Remove with a direct wrapper rekey");
        }

        [Test]
        public void Remove_WhenADirectWrapperRekeyIsFollowedByAnException_RestoresTheIndexedIdentity()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var wrapper = store.GetContainerInstance("a");
            var original = StoreSnapshot.Capture(store);
            wrapper.OnRemoveInstance += () =>
            {
                wrapper.GUID = "direct-rekey";
                throw new InvalidOperationException("abort removal");
            };

            Assert.Throws<InvalidOperationException>(() => store.Remove("a"));

            original.AssertUnchanged(store, "after aborted direct rekey");
            Assert.That(store.GetContainerInstance("a"), Is.SameAs(wrapper));
            Assert.That(store.ContainsGuid("direct-rekey"), Is.False);
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after aborted direct rekey");
        }

        [Test]
        public void Remove_WhenASubscriberEditsThePublicListAndValuesThenThrows_RestoresStorage()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var removed = (IntVariable)store.GetContainerInstance("a");
            var other = (IntVariable)store.GetContainerInstance("b");
            var original = StoreSnapshot.Capture(store);
            removed.OnRemoveInstance += () =>
            {
                store.Ints.Remove(removed);
                other.Value = 900;
                store.GuidToStorage.Clear();
                throw new InvalidOperationException("abort removal");
            };

            Assert.Throws<InvalidOperationException>(() => store.Remove("a"));

            original.AssertUnchanged(store, "a rejected removal preserves the public lists, indexes and values");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after a callback edited raw storage then threw");
        }

        [Test]
        public void Remove_WhenASubscriberEditsThePublicListWithoutThrowing_RemovesOnlyTheRequestedRecord()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var removed = (IntVariable)store.GetContainerInstance("a");
            removed.OnRemoveInstance += () => store.Ints.Clear();

            store.Remove("a");

            Assert.That(store.GetFromGUID("b"), Is.EqualTo(2));
            AssertNoIndexReferences(store, removed, "after removing a variable with a raw-list observer");
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "a removal observer cannot clear an unrelated record");
        }

        [Test]
        public void SetGuid_WhenAnEarlierObserverThrows_StillUpdatesTheBoundBlackboardNode()
        {
            var graph = ScriptableObject.CreateInstance<IntGraph>();
            try
            {
                graph.CreateBlackboard();
                graph.blackboard.InitializeBlackboard();
                graph.runtimeStorage = new GraphVariables();
                var store = graph.originalStorage;
                store.Add(typeof(int), "A", "a");
                store.SetValue("a", 7);
                var wrapper = store.GetContainerInstance("a");
                wrapper.OnUpdateGUID += _ => throw new InvalidOperationException("earlier observer failed");
                var node = (BlackBoardVariable)graph.AddNode(typeof(BlackBoardVariable));
                node.SetVariable("A", "a", 0);

                LogAssert.Expect(LogType.Warning, new Regex("SetGUID committed for GUID 'b'.*earlier observer failed"));
                store.SetGUID("a", "b");

                Assert.That(node.guid, Is.EqualTo("b"));
                Assert.That(node.Run(), Is.EqualTo(7));
                Assert.That(store.ContainsGuid("a"), Is.False);
                Assert.That(store.GetContainerInstance("b"), Is.SameAs(wrapper));
                GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after committing a rekey and reporting an observer failure");
            }
            finally
            {
                foreach (Node node in graph.nodes.ToList())
                    if (node != null) UnityEngine.Object.DestroyImmediate(node);
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        [Test]
        public void SetGuid_WhenAnObserverEditsRawStorage_LaterObserversSeeTheCommittedState()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var wrapper = store.GetContainerInstance("a");
            bool observed = false;
            wrapper.OnUpdateGUID += _ =>
            {
                wrapper.GUID = "a";
                store.Ints.Clear();
                store.GuidToNames.Clear();
            };
            wrapper.OnUpdateGUID += guid => observed = wrapper.GUID == guid && store.Ints.Count == 2 && store.GetName(guid) == "A";

            store.SetGUID("a", "c");

            Assert.That(observed, Is.True);
            Assert.That(store.GetContainerInstance("c"), Is.SameAs(wrapper));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "raw GUID observer cannot undo the rekey");
        }

        [Test]
        public void Remove_WhenALaterObserverAbortsRemoval_TheBlackboardNodeStaysSubscribed()
        {
            var graph = ScriptableObject.CreateInstance<IntGraph>();
            try
            {
                graph.CreateBlackboard();
                graph.blackboard.InitializeBlackboard();
                graph.runtimeStorage = new GraphVariables();
                var store = graph.originalStorage;
                store.Add(typeof(int), "A", "a");
                store.SetValue("a", 7);
                var node = (BlackBoardVariable)graph.AddNode(typeof(BlackBoardVariable));
                var wrapper = store.GetContainerInstance("a");
                wrapper.OnRemoveInstance += () => throw new InvalidOperationException("later observer aborted removal");

                Assert.Throws<InvalidOperationException>(() => store.Remove("a"));
                store.SetGUID("a", "b");

                Assert.That(node.guid, Is.EqualTo("b"));
                Assert.That(node.Run(), Is.EqualTo(7));
            }
            finally
            {
                foreach (Node node in graph.nodes.ToList())
                    if (node != null) UnityEngine.Object.DestroyImmediate(node);
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        [Test]
        public void SetVariable_WhenTheGuidIsMissing_PreservesTheExistingBindingAndConnection()
        {
            var graph = ScriptableObject.CreateInstance<IntGraph>();
            try
            {
                graph.CreateBlackboard();
                graph.blackboard.InitializeBlackboard();
                graph.originalStorage.Add(typeof(int), "A", "a");
                var node = (BlackBoardVariable)graph.AddNode(typeof(BlackBoardVariable));
                var destination = graph.AddNode(typeof(IntNode));
                var input = destination.AddDynamicInput(typeof(int), fieldName: "ValidationInput");
                var output = node.GetOutputPort("Output");
                output.Connect(input);
                Assert.That(output.IsConnectedTo(input), Is.True);

                Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => node.SetVariable("Missing", "missing", 99));

                Assert.That(node.guid, Is.EqualTo("a"));
                Assert.That(node.GetOutputPort("Output"), Is.SameAs(output));
                Assert.That(output.IsConnectedTo(input), Is.True);
                Assert.That(input.IsConnectedTo(output), Is.True);
            }
            finally
            {
                foreach (Node node in graph.nodes.ToList())
                    if (node != null) UnityEngine.Object.DestroyImmediate(node);
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        // The production subscriber: a BlackBoardVariable node bound to the removed variable.
        [Test]
        public void Remove_OfAVariableBoundToABlackboardNode_UnsubscribesTheNode_AndKeepsTheStoreConsistent()
        {
            var graph = ScriptableObject.CreateInstance<IntGraph>();
            try
            {
                graph.CreateBlackboard();
                graph.blackboard.InitializeBlackboard();
                var store = graph.originalStorage;
                store.Add(typeof(int), "A", "a");
                store.Add(typeof(int), "B", "b");
                store.SetValue("b", 5);

                var node = (BlackBoardVariable)graph.AddNode(typeof(BlackBoardVariable));
                node.SetVariable("B", "b", 1);
                var wrapper = store.GetContainerInstance("b");
                Assert.That(wrapper.OnRemoveInstance, Is.Not.Null, "precondition: the node subscribes to the bound wrapper");
                Assert.That(wrapper.OnRemoveInstance.GetInvocationList().Any(x => ReferenceEquals(x.Target, node)), Is.True);

                Exception nested = null;
                wrapper.OnRemoveInstance += () =>
                {
                    try { store.SetGUID("b", "c"); }
                    catch (Exception e) { nested = e; }
                };

                store.Remove("b");

                Assert.That(nested, Is.InstanceOf<InvalidOperationException>());
                Assert.That(wrapper.OnRemoveInstance.GetInvocationList().Any(x => ReferenceEquals(x.Target, node)), Is.False, "the node unsubscribed while the variable was readable");
                Assert.That(wrapper.OnUpdateGUID == null || wrapper.OnUpdateGUID.GetInvocationList().All(x => !ReferenceEquals(x.Target, node)), Is.True);
                Assert.That(store.ContainsGuid("b"), Is.False);
                Assert.That(store.ContainsGuid("c"), Is.False);
                AssertNoIndexReferences(store, wrapper, "after removing a bound variable");
                GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after removing a bound variable");
            }
            finally
            {
                foreach (Node node in graph.nodes.ToList())
                {
                    if (node != null) UnityEngine.Object.DestroyImmediate(node);
                }
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }
    }
}
