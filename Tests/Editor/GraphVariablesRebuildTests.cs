using System.Linq;
using CustomGraph;
using NUnit.Framework;
using UnityEngine;

namespace GraphHelpers.Tests
{
    /// <summary>A wrapper that claims another value type than its list: used to build incompatible serialized input.</summary>
    [StorableType(typeof(float))]
    public class MismatchedIntVariable : IntVariable { }

    [TestFixture]
    [Category(GraphHelpersTestGroups.Rebuild)]
    public class GraphVariablesRebuildTests
    {
        private static IntVariable Int(string guid, string name, int value)
        {
            return new IntVariable { GUID = guid, Name = name, Value = value };
        }

        // Audit: a duplicate GUID in the int list made the rebuild throw and keep a prefix of the indexes.
        [Test]
        public void Rebuild_WithDuplicateGuid_KeepsBothEntries_IndexesTheFirst_AndReportsTheEntry()
        {
            var store = new GraphVariables();
            var first = Int("dup", "First", 1);
            var second = Int("dup", "Second", 2);
            store.Ints.Add(first);
            store.Ints.Add(second);
            store.Bools.Add(new BoolVariable { GUID = "flag", Name = "Flag", Value = true });

            store.OnAfterDeserialize();

            Assert.That(store.Ints, Is.EqualTo(new[] { first, second }), "serialized entries must be preserved");
            Assert.That(second.GUID, Is.EqualTo("dup"), "the duplicate keeps its serialized GUID");
            Assert.That(second.Value, Is.EqualTo(2));
            Assert.That(store.GetContainerInstance("dup"), Is.SameAs(first));
            Assert.That(store.GetFromGUID("flag"), Is.EqualTo(true), "entries after the duplicate are still indexed");
            Assert.That(store.Count(), Is.EqualTo(2));
            Assert.That(store.GetGUIDsForType(typeof(int)), Is.EqualTo(new[] { "dup" }));
            Assert.That(store.Cast<VariableStorageRoot>().ToArray(), Is.EquivalentTo(new VariableStorageRoot[] { first, store.GetContainerInstance("flag") }));

            Assert.That(store.HasIntegrityIssues, Is.True);
            string issue = store.IntegrityIssues.Single();
            StringAssert.Contains("Ints[1]", issue);
            StringAssert.Contains("dup", issue);
            StringAssert.Contains("Second", issue);
            StringAssert.Contains("Ints[0]", issue);
            StringAssert.Contains(store.GUID, issue);
        }

        [Test]
        public void Rebuild_WithNullEntry_KeepsTheList_AndReportsTheEntry()
        {
            var store = new GraphVariables();
            store.Ints.Add(Int("a", "A", 1));
            store.Ints.Add(null);
            store.Ints.Add(Int("c", "C", 3));

            store.OnAfterDeserialize();

            Assert.That(store.Ints.Count, Is.EqualTo(3));
            Assert.That(store.Ints[1], Is.Null);
            Assert.That(store.getAllGuids(), Is.EquivalentTo(new[] { "a", "c" }));
            Assert.That(store.GetFromGUID("c"), Is.EqualTo(3));
            StringAssert.Contains("Ints[1]", store.IntegrityIssues.Single());
        }

        [Test]
        public void Rebuild_WithMissingGuid_KeepsTheEntryUnindexed_AndReportsIt()
        {
            var store = new GraphVariables();
            var blank = Int("", "NoGuid", 5);
            var nullGuid = Int(null, "NullGuid", 6);
            store.Ints.Add(blank);
            store.Ints.Add(nullGuid);
            store.Ints.Add(Int("ok", "Ok", 7));

            store.OnAfterDeserialize();

            Assert.That(store.Ints, Is.EqualTo(new[] { blank, nullGuid, store.GetContainerInstance("ok") }));
            Assert.That(blank.GUID, Is.EqualTo(""), "no replacement identity is generated");
            Assert.That(nullGuid.GUID, Is.Null, "no replacement identity is generated");
            Assert.That(store.Count(), Is.EqualTo(1));
            Assert.That(store.IntegrityIssues.Count, Is.EqualTo(2));
            StringAssert.Contains("NoGuid", store.IntegrityIssues[0]);
            StringAssert.Contains("NullGuid", store.IntegrityIssues[1]);
        }

        // Audit: a null int list made the rebuild throw with empty indexes.
        [Test]
        public void Rebuild_WithNullList_IndexesEveryOtherList_AndReportsTheField()
        {
            var store = new GraphVariables();
            store.Doubles.Add(new DoubleVariable { GUID = "d", Name = "D", Value = 0.5 });
            store.Strings.Add(new StringVariable { GUID = "s", Name = "S", Value = "text" });
            store.Ints = null;

            store.OnAfterDeserialize();

            Assert.That(store.Ints, Is.Null, "the rebuild does not rewrite serialized fields");
            Assert.That(store.GetFromGUID("d"), Is.EqualTo(0.5));
            Assert.That(store.GetFromGUID("s"), Is.EqualTo("text"));
            Assert.That(store.GetGUIDsForType(typeof(int)), Is.Empty);
            StringAssert.Contains("'Ints'", store.IntegrityIssues.Single());

            string added = store.Add(typeof(int), "Recovered");
            Assert.That(store.Ints, Is.Not.Null, "adding to a missing list recreates it");
            Assert.That(store.GetContainerInstance(added), Is.SameAs(store.Ints.Single()));
        }

        [Test]
        public void Rebuild_WithIncompatibleWrapper_KeepsTheEntryUnindexed_AndReportsIt()
        {
            var store = new GraphVariables();
            var mismatched = new MismatchedIntVariable { GUID = "m", Name = "Mismatched", Value = 3 };
            store.Ints.Add(mismatched);

            store.OnAfterDeserialize();

            Assert.That(store.Ints.Single(), Is.SameAs(mismatched));
            Assert.That(store.ContainsGuid("m"), Is.False);
            string issue = store.IntegrityIssues.Single();
            StringAssert.Contains("Ints[0]", issue);
            StringAssert.Contains("Mismatched", issue);
        }

        [Test]
        public void Add_ThroughTheStore_RejectsAWrapperThatClaimsAnotherType()
        {
            var store = GraphVariablesTestUtility.TwoInts();
            var snapshot = StoreSnapshot.Capture(store);

            Assert.Catch<System.ArgumentException>(() => store.Add(new MismatchedIntVariable { GUID = "m", Name = "M" }, typeof(int)));

            snapshot.AssertUnchanged(store, "after adding an incompatible wrapper");
        }

        [Test]
        public void DeepCopy_OfMalformedStore_CopiesOnlyIndexedEntries()
        {
            var store = new GraphVariables();
            store.Ints.Add(Int("dup", "First", 1));
            store.Ints.Add(Int("dup", "Second", 2));
            store.Ints.Add(null);
            store.OnAfterDeserialize();

            var copy = store.CreateDeepCopy();

            Assert.That(copy.Count(), Is.EqualTo(1));
            Assert.That(copy.GetName("dup"), Is.EqualTo("First"));
            Assert.That(copy.IntegrityIssues, Is.Empty);
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(copy, "copy of a malformed store");
        }

        [Test]
        public void Rebuild_AfterOperations_MatchesTheIncrementalIndexes()
        {
            var store = new GraphVariables();
            GraphVariablesTestUtility.PopulateAllTypes(store, null);
            store.Remove(GraphVariablesTestUtility.GuidFor(typeof(bool)));
            store.SetGUID(GraphVariablesTestUtility.GuidFor(typeof(int)), "rekeyed-int");
            store.SetName("rekeyed-int", "Renamed");
            store.CreateCopy(store.GetContainerInstance("rekeyed-int"), "copied-int");
            store.Add(typeof(bool), "Flag again", "flag-again");

            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "after a sequence of operations");
        }

        // The JSON form uses the same field rules as Unity's serializer: it checks the serialized
        // field names and that deserialization rebuilds the indexes.
        [Test]
        public void SerializedForm_KeepsFieldNames_AndRebuildsOnDeserialize()
        {
            var store = new GraphVariables();
            GraphVariablesTestUtility.PopulateAllTypes(store, null);

            string json = JsonUtility.ToJson(store);

            StringAssert.Contains($"\"GUID\":\"{store.GUID}\"", json);
            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                StringAssert.Contains($"\"{field.Key}\":[", json, "serialized list name " + field.Key);
            }
            StringAssert.Contains("\"Name\":", json);
            StringAssert.Contains("\"Value\":", json);
            StringAssert.DoesNotContain("GuidToNames", json);
            StringAssert.DoesNotContain("integrityIssues", json);

            var restored = new GraphVariables();
            JsonUtility.FromJsonOverwrite(json, restored);

            Assert.That(restored.GUID, Is.EqualTo(store.GUID));
            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                if (typeof(Object).IsAssignableFrom(field.Value)) continue; // JsonUtility does not keep object references

                string guid = GraphVariablesTestUtility.GuidFor(field.Value);
                Assert.That(restored.GetName(guid), Is.EqualTo(store.GetName(guid)), field.Key);
                GraphVariablesTestUtility.AssertValueEquals(field.Value, store.GetFromGUID(guid), restored.GetFromGUID(guid), field.Key);
            }
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(restored, "after JSON round trip");
        }

        // Legacy shape of a checked-in XNoise graph store (Perlin.asset at GraphHelpers e9fa2d5).
        [Test]
        public void LegacyPerlinStore_DeserializesWithItsGuidsNamesAndValues()
        {
            const string json = "{\"GUID\":\"b8b646eb-52af-4d49-ac88-4ef02373b932\",\"Floats\":[],\"Longs\":[],\"Bools\":[]," +
                "\"Ints\":[{\"GUID\":\"fff7ea78-7c72-4728-8367-4af992a5134c\",\"Name\":\"Octaves\",\"Value\":6}," +
                "{\"GUID\":\"a90db123-950e-4077-934c-ce3d203865c5\",\"Name\":\"Seed\",\"Value\":0}]," +
                "\"Doubles\":[{\"GUID\":\"3e67e11b-55a9-43ad-a28f-4a665e7b9f3a\",\"Name\":\"Frequency\",\"Value\":3.0}," +
                "{\"GUID\":\"4b4a3dea-ffc6-4ea0-99c0-920a5e0947a3\",\"Name\":\"Lacunarity\",\"Value\":2.0}," +
                "{\"GUID\":\"cf13c21d-d78f-42b0-b0e8-6417ecc3e295\",\"Name\":\"Persistence\",\"Value\":0.5}]," +
                "\"QualityModes\":[]}";

            var store = new GraphVariables();
            JsonUtility.FromJsonOverwrite(json, store);

            Assert.That(store.GUID, Is.EqualTo("b8b646eb-52af-4d49-ac88-4ef02373b932"));
            Assert.That(store.IntegrityIssues, Is.Empty);
            Assert.That(store.GetName("fff7ea78-7c72-4728-8367-4af992a5134c"), Is.EqualTo("Octaves"));
            Assert.That(store.GetFromGUID("fff7ea78-7c72-4728-8367-4af992a5134c"), Is.EqualTo(6));
            Assert.That(store.GetFromGUID("a90db123-950e-4077-934c-ce3d203865c5"), Is.EqualTo(0));
            Assert.That(store.GetFromGUID("3e67e11b-55a9-43ad-a28f-4a665e7b9f3a"), Is.EqualTo(3.0));
            Assert.That(store.GetFromGUID("4b4a3dea-ffc6-4ea0-99c0-920a5e0947a3"), Is.EqualTo(2.0));
            Assert.That(store.GetFromGUID("cf13c21d-d78f-42b0-b0e8-6417ecc3e295"), Is.EqualTo(0.5));
            Assert.That(store.GetVariableType("cf13c21d-d78f-42b0-b0e8-6417ecc3e295"), Is.EqualTo(typeof(double)));
            Assert.That(store.GetGUIDsForType(typeof(int)), Is.EqualTo(new[] { "fff7ea78-7c72-4728-8367-4af992a5134c", "a90db123-950e-4077-934c-ce3d203865c5" }));
            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "legacy Perlin store");
        }
    }
}
