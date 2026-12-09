using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CustomGraph;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using XNode;

namespace GraphHelpers.Tests
{
    /// <summary>
    /// Serialized-format compatibility. Project graph assets are only loaded, never saved: their
    /// stores are round-tripped through disposable IntGraph assets (ignored by graph save hooks such
    /// as XNoise's shader generation) in a temporary folder deleted after each test.
    /// </summary>
    [TestFixture]
    [Category(GraphHelpersTestGroups.Compatibility)]
    public class GraphVariablesAssetCompatibilityTests
    {
        private const string TempFolderPrefix = "GraphHelpersTestTemp_";

        // Disposable fixtures from validation runs are not reference assets.
        private static readonly string[] ExcludedPathFragments = { "/UnityHarnessScratch/", "/" + TempFolderPrefix };
        private static readonly FieldInfo ConnectionRecords = typeof(NodePort).GetField("connections", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Type ConnectionRecordType = typeof(NodePort).GetNestedType("PortConnection", BindingFlags.NonPublic);
        private static readonly FieldInfo ConnectionNode = ConnectionRecordType?.GetField("node");
        private static readonly FieldInfo ConnectionFieldName = ConnectionRecordType?.GetField("fieldName");

        private string _folder;

        [SetUp]
        public void SetUp()
        {
            string name = TempFolderPrefix + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", name);
            _folder = "Assets/" + name;
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(_folder) && AssetDatabase.IsValidFolder(_folder))
            {
                AssetDatabase.DeleteAsset(_folder);
            }
            _folder = null;
        }

        #region Serialized text reader

        /// <summary>Entries of one serialized store as written in the asset text, independent of GraphVariables.</summary>
        private sealed class SerializedStore
        {
            public string Guid;
            public readonly Dictionary<string, List<KeyValuePair<string, string>>> Lists = new Dictionary<string, List<KeyValuePair<string, string>>>();
        }

        private static string Unquote(string value)
        {
            value = value.Trim();
            if (value.Length >= 2 && value[0] == '\'' && value[value.Length - 1] == '\'')
                return value.Substring(1, value.Length - 2).Replace("''", "'");
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                return value.Substring(1, value.Length - 2);
            return value;
        }

        /// <summary>Reads the first "  {storeField}:" block of a text-serialized asset.</summary>
        private static SerializedStore ReadSerializedStore(string text, string storeField)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            int start = Array.FindIndex(lines, x => x.TrimEnd() == "  " + storeField + ":");
            if (start < 0) return null;

            var store = new SerializedStore();
            List<KeyValuePair<string, string>> currentList = null;
            int currentEntry = -1;

            for (int i = start + 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Trim().Length == 0) continue;
                if (!line.StartsWith("    ")) break;

                if (line.StartsWith("    - GUID:"))
                {
                    if (currentList == null) continue;
                    currentList.Add(new KeyValuePair<string, string>(Unquote(line.Substring("    - GUID:".Length)), null));
                    currentEntry = currentList.Count - 1;
                    continue;
                }

                if (line.StartsWith("      Name:") && currentList != null && currentEntry >= 0)
                {
                    var entry = currentList[currentEntry];
                    if (entry.Value == null)
                        currentList[currentEntry] = new KeyValuePair<string, string>(entry.Key, Unquote(line.Substring("      Name:".Length)));
                    continue;
                }

                if (line.Length > 4 && line[4] != ' ' && line[4] != '-')
                {
                    int colon = line.IndexOf(':');
                    if (colon < 0) continue;
                    string key = line.Substring(4, colon - 4);
                    string rest = line.Substring(colon + 1).Trim();

                    currentEntry = -1;
                    if (key == "GUID")
                    {
                        store.Guid = Unquote(rest);
                        currentList = null;
                        continue;
                    }

                    currentList = new List<KeyValuePair<string, string>>();
                    store.Lists[key] = currentList;
                }
            }

            return store;
        }

        private static void AssertStoreMatchesText(GraphVariables store, SerializedStore serialized, string context)
        {
            Assert.That(serialized, Is.Not.Null, context + ": no serialized store found in the asset text");
            Assert.That(store.GUID, Is.EqualTo(serialized.Guid), context + ": store GUID");

            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                var actual = GraphVariablesTestUtility.GetList(store, field.Key).Cast<VariableStorageRoot>()
                    .Select(x => new KeyValuePair<string, string>(x.GUID, x.Name ?? "")).ToList();

                if (!serialized.Lists.TryGetValue(field.Key, out var expected))
                {
                    Assert.That(actual, Is.Empty, $"{context}: {field.Key} is not serialized but has entries");
                    continue;
                }

                var expectedPairs = expected.Select(x => new KeyValuePair<string, string>(x.Key, x.Value ?? "")).ToList();
                Assert.That(actual, Is.EqualTo(expectedPairs), $"{context}: {field.Key} GUIDs and names");

                foreach (var pair in expectedPairs)
                {
                    Assert.That(store.GetVariableType(pair.Key), Is.EqualTo(field.Value), $"{context}: type of {pair.Key}");
                }
            }
        }

        #endregion

        private static List<string> ProjectGraphPaths()
        {
            return AssetDatabase.GetAllAssetPaths()
                .Where(p => p.StartsWith("Assets/") && p.EndsWith(".asset"))
                .Where(p => !ExcludedPathFragments.Any(fragment => p.Contains(fragment)))
                .Where(p =>
                {
                    Type type = AssetDatabase.GetMainAssetTypeAtPath(p);
                    return type != null && typeof(GraphBase).IsAssignableFrom(type);
                })
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }

        // Unique per test run: disposable graphs never share an asset name or path with another asset.
        private string UniquePath(string name)
        {
            return $"{_folder}/{Path.GetFileName(_folder)}_{name}.asset";
        }

        // Saves only the disposable graph (scoped save): unrelated dirty assets are neither written nor
        // passed to save processors such as graph shader generation hooks.
        internal static IntGraph SaveAndReload(IntGraph graph, string path)
        {
            AssetDatabase.CreateAsset(graph, path);
            EditorUtility.SetDirty(graph);
            AssetDatabase.SaveAssetIfDirty(graph);
            Resources.UnloadAsset(graph);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var reloaded = AssetDatabase.LoadAssetAtPath<IntGraph>(path);
            Assert.That(reloaded, Is.Not.Null, "could not reload " + path);
            return reloaded;
        }

        [Test]
        public void AllTwelveTypes_SurviveSaveAndReload_WithGuidsNamesValuesAndObjectReferences()
        {
            var sceneObjects = GraphVariablesTestUtility.CreateSceneObjects("GraphHelpersCompatObjects");
            string prefabPath = _folder + "/Objects.prefab";
            PrefabUtility.SaveAsPrefabAsset(sceneObjects.GameObject, prefabPath);
            UnityEngine.Object.DestroyImmediate(sceneObjects.GameObject);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var objects = new GraphVariablesTestUtility.SampleObjects
            {
                GameObject = prefab,
                Transform = prefab.transform.GetChild(0),
                Agent = prefab.GetComponent<NavMeshAgent>()
            };

            var graph = ScriptableObject.CreateInstance<IntGraph>();
            GraphVariablesTestUtility.PopulateAllTypes(graph.originalStorage, objects);
            string storeGuid = graph.originalStorage.GUID;
            string path = UniquePath("AllTypes");

            var reloaded = SaveAndReload(graph, path);
            var store = reloaded.originalStorage;

            var serialized = ReadSerializedStore(File.ReadAllText(path), "originalStorage");
            AssertStoreMatchesText(store, serialized, "all-types fixture");
            Assert.That(store.GUID, Is.EqualTo(storeGuid));
            Assert.That(store.IntegrityIssues, Is.Empty);

            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            objects = new GraphVariablesTestUtility.SampleObjects
            {
                GameObject = prefab,
                Transform = prefab.transform.GetChild(0),
                Agent = prefab.GetComponent<NavMeshAgent>()
            };

            foreach (var field in GraphVariablesTestUtility.Fields)
            {
                string guid = GraphVariablesTestUtility.GuidFor(field.Value);
                Assert.That(serialized.Lists[field.Key].Select(x => x.Key), Is.EqualTo(new[] { guid }), field.Key + " serialized GUID");
                Assert.That(store.GetName(guid), Is.EqualTo(field.Value.Name + " variable"), field.Key);
                GraphVariablesTestUtility.AssertValueEquals(field.Value, GraphVariablesTestUtility.SampleValue(field.Value, objects), store.GetFromGUID(guid), field.Key + " value after reload");
            }

            GraphVariablesTestUtility.AssertConsistentAndRebuildable(store, "all-types fixture after reload");
        }

        private const string NeedsProjectGraphs = "Needs GraphBase assets in the host project; skipped in a project without graphs.";

        [Test]
        [GraphHelpersOptional(NeedsProjectGraphs)]
        public void ProjectGraphAssets_DeserializeAsTheirSerializedText()
        {
            var paths = ProjectGraphPaths();
            if (paths.Count == 0) Assert.Ignore("No GraphBase assets in this project.");

            foreach (string path in paths)
            {
                var graph = AssetDatabase.LoadAssetAtPath<GraphBase>(path);
                Assert.That(graph, Is.Not.Null, path);
                var store = graph.originalStorage;
                var serialized = ReadSerializedStore(File.ReadAllText(path), "originalStorage");

                AssertStoreMatchesText(store, serialized, path);
                Assert.That(store.IntegrityIssues, Is.Empty, path + ": " + string.Join("\n", store.IntegrityIssues));
                GraphVariablesTestUtility.AssertConsistent(store, path);

                var copy = store.CreateDeepCopy();
                foreach (string guid in store.getAllGuids())
                {
                    Type type = store.GetVariableType(guid);
                    Assert.That(copy.GetName(guid), Is.EqualTo(store.GetName(guid)), $"{path}: copied name of {guid}");
                    GraphVariablesTestUtility.AssertValueEquals(type, store.GetFromGUID(guid), copy.GetFromGUID(guid), $"{path}: copied value of {guid}");
                }

                var legacyFields = serialized.Lists.Keys.Where(k => GraphVariablesTestUtility.Fields.All(f => f.Key != k)).ToList();
                TestContext.WriteLine($"{path}: {store.Count()} variables" +
                    (legacyFields.Count > 0 ? $", unknown serialized lists: {string.Join(", ", legacyFields.Select(k => $"{k}({serialized.Lists[k].Count})"))}" : ""));
            }
        }

        // XNode's public connection getter prunes broken records. Inspect the stored records directly
        // in these Editor-only checks so validation is safe to run on live, dirty graphs.
        public static IEnumerable<(Node node, string fieldName)> ReadStoredConnections(NodePort port)
        {
            if (ConnectionRecords == null || ConnectionNode == null || ConnectionFieldName == null)
                throw new InvalidOperationException("The pinned XNode connection layout changed. Update the read-only validation adapter.");

            if (!(ConnectionRecords.GetValue(port) is IList records)) yield break;
            foreach (object record in records)
            {
                yield return record == null ? (null, null) :
                    ((Node)ConnectionNode.GetValue(record), (string)ConnectionFieldName.GetValue(record));
            }
        }

        private static int InspectConnections(GraphBase graph, Node node, string path, List<string> problems)
        {
            int count = 0;
            foreach (NodePort port in node.Ports)
            {
                foreach (var (target, fieldName) in ReadStoredConnections(port))
                {
                    count++;
                    if (target == null || !graph.nodes.Contains(target))
                    {
                        problems.Add($"{path}: {node.name}.{port.fieldName} has a missing or external connection target for '{fieldName}'");
                        continue;
                    }

                    NodePort other = string.IsNullOrEmpty(fieldName) ? null : target.GetPort(fieldName);
                    if (other == null)
                        problems.Add($"{path}: {node.name}.{port.fieldName} has a missing target port '{target.name}.{fieldName}'");
                    else if (!ReadStoredConnections(other).Any(link => link.node == node && link.fieldName == port.fieldName))
                        problems.Add($"{path}: {node.name}.{port.fieldName} -> {target.name}.{fieldName} is not reciprocal");
                }
            }

            return count;
        }

        [Test]
        public void ConnectionInspection_ReportsABrokenLinkWithoutPruningIt()
        {
            var graph = ScriptableObject.CreateInstance<IntGraph>();
            try
            {
                var source = graph.AddNode(typeof(IntNode));
                var target = graph.AddNode(typeof(IntNode));
                var output = source.AddDynamicOutput(typeof(int), fieldName: "validationOutput");
                output.Connect(target.AddDynamicInput(typeof(int), fieldName: "brokenInput"));
                output.Connect(target.AddDynamicInput(typeof(int), fieldName: "validInput"));

                var originalRecords = (IList)ConnectionRecords.GetValue(output);
                object brokenRecord = originalRecords[0];
                ConnectionFieldName.SetValue(brokenRecord, "missingInput");
                var problems = new List<string>();

                Assert.That(InspectConnections(graph, source, "disposable graph", problems), Is.EqualTo(2));
                Assert.That(problems.Count, Is.EqualTo(1));
                StringAssert.Contains("missingInput", problems[0]);
                Assert.That(originalRecords.Count, Is.EqualTo(2));
                Assert.That(originalRecords[0], Is.SameAs(brokenRecord));
                Assert.That(ConnectionFieldName.GetValue(brokenRecord), Is.EqualTo("missingInput"));
            }
            finally
            {
                foreach (Node node in graph.nodes.ToArray()) UnityEngine.Object.DestroyImmediate(node);
                UnityEngine.Object.DestroyImmediate(graph);
            }
        }

        [Test]
        [GraphHelpersOptional(NeedsProjectGraphs)]
        public void ProjectGraphAssets_NodeConnectionsAndVariableBindingsResolve()
        {
            var paths = ProjectGraphPaths();
            if (paths.Count == 0) Assert.Ignore("No GraphBase assets in this project.");

            var problems = new List<string>();
            int bindings = 0;
            int connections = 0;

            foreach (string path in paths)
            {
                var graph = AssetDatabase.LoadAssetAtPath<GraphBase>(path);
                foreach (Node node in graph.nodes)
                {
                    // Null node entries are an XNode graph concern, outside variable storage.
                    if (node == null)
                    {
                        TestContext.WriteLine($"{path}: null node entry skipped");
                        continue;
                    }

                    connections += InspectConnections(graph, node, path, problems);

                    if (node is BlackBoardVariable variable && !string.IsNullOrEmpty(variable.guid))
                    {
                        bindings++;
                        if (!graph.originalStorage.TryGetVariableType(variable.guid, out Type type))
                        {
                            problems.Add($"{path}: blackboard variable node '{variable.name}' ('{variable.variableName}') is bound to missing GUID {variable.guid}");
                            continue;
                        }

                        NodePort output = variable.GetOutputPort("Output");
                        if (output != null && output.ValueType != type)
                            problems.Add($"{path}: blackboard variable node '{variable.name}' outputs {output.ValueType} but {variable.guid} stores {type}");
                    }
                }
            }

            TestContext.WriteLine($"{paths.Count} graphs, {connections} port connections, {bindings} variable bindings checked.");
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        [GraphHelpersOptional(NeedsProjectGraphs)]
        public void ProjectGraphStores_SurviveSaveAndReload_WithTheirGuidsNamesAndValues()
        {
            var paths = ProjectGraphPaths();
            if (paths.Count == 0) Assert.Ignore("No GraphBase assets in this project.");

            for (int i = 0; i < paths.Count; i++)
            {
                string path = paths[i];
                var source = AssetDatabase.LoadAssetAtPath<GraphBase>(path).originalStorage;
                var sourceText = ReadSerializedStore(File.ReadAllText(path), "originalStorage");

                var holder = ScriptableObject.CreateInstance<IntGraph>();
                holder.originalStorage = source.CreateDeepCopy();
                holder.originalStorage.GUID = source.GUID;
                string copyPath = UniquePath("Store_" + i);

                var reloaded = SaveAndReload(holder, copyPath).originalStorage;

                var copyText = ReadSerializedStore(File.ReadAllText(copyPath), "originalStorage");
                foreach (var field in GraphVariablesTestUtility.Fields)
                {
                    sourceText.Lists.TryGetValue(field.Key, out var expected);
                    Assert.That(copyText.Lists[field.Key], Is.EqualTo(expected ?? new List<KeyValuePair<string, string>>()), $"{path}: re-serialized {field.Key}");
                }

                AssertStoreMatchesText(reloaded, sourceText, path + " after save and reload");
                foreach (string guid in source.getAllGuids())
                {
                    GraphVariablesTestUtility.AssertValueEquals(source.GetVariableType(guid), source.GetFromGUID(guid), reloaded.GetFromGUID(guid), $"{path}: value of {guid} after save and reload");
                }
                GraphVariablesTestUtility.AssertConsistentAndRebuildable(reloaded, path + " after save and reload");
            }
        }

        // Review finding F2: the compatibility save path must not persist an unrelated dirty asset.
        [Test]
        public void FixtureSaves_LeaveAnUnrelatedDirtyAssetDirty_AndItsFileUnchanged()
        {
            var unrelated = ScriptableObject.CreateInstance<IntGraph>();
            unrelated.originalStorage.Add(typeof(int), "Unrelated", "unrelated-int");
            unrelated.originalStorage.SetValue("unrelated-int", 1);
            string unrelatedPath = UniquePath("UnrelatedSaved");
            AssetDatabase.CreateAsset(unrelated, unrelatedPath);
            AssetDatabase.SaveAssetIfDirty(unrelated);
            byte[] savedBytes = File.ReadAllBytes(unrelatedPath);

            // An in-progress, unsaved edit of the unrelated asset.
            unrelated.originalStorage.SetValue("unrelated-int", 2);
            EditorUtility.SetDirty(unrelated);
            Assert.That(EditorUtility.IsDirty(unrelated), Is.True, "precondition: the unrelated asset is dirty");

            // The compatibility validation save path.
            var fixture = ScriptableObject.CreateInstance<IntGraph>();
            GraphVariablesTestUtility.PopulateAllTypes(fixture.originalStorage, null);
            var reloaded = SaveAndReload(fixture, UniquePath("ScopedSave"));
            Assert.That(reloaded.originalStorage.Count(), Is.EqualTo(12));

            Assert.That(EditorUtility.IsDirty(unrelated), Is.True, "the unrelated asset must stay dirty");
            Assert.That(File.ReadAllBytes(unrelatedPath), Is.EqualTo(savedBytes), "the unrelated asset file must not be rewritten");
            Assert.That(unrelated.originalStorage.GetFromGUID("unrelated-int"), Is.EqualTo(2), "the unsaved edit stays in memory");
        }

        // Malformed serialized input on disk: duplicate and incompatible records survive a save and a
        // reimport unchanged, keep the resolution policy and are reported.
        [Test]
        public void MalformedRecords_SurviveAssetSaveAndReimport_AndKeepTheResolutionPolicy()
        {
            var graph = ScriptableObject.CreateInstance<IntGraph>();
            var store = graph.originalStorage;
            store.Ints.Add(new IntVariable { GUID = "dup", Name = "First", Value = 1 });
            store.Ints.Add(new IntVariable { GUID = "dup", Name = "Second", Value = 2 });
            store.Ints.Add(new IntVariable { GUID = "", Name = "NoGuid", Value = 3 });
            store.Ints.Add(new IntVariable { GUID = "ok", Name = "Ok", Value = 4 });
            store.RebuildIndexes();
            string path = UniquePath("Malformed");

            var reloaded = SaveAndReload(graph, path).originalStorage;

            var text = ReadSerializedStore(File.ReadAllText(path), "originalStorage");
            Assert.That(text.Lists["Ints"].Select(x => x.Key), Is.EqualTo(new[] { "dup", "dup", "", "ok" }), "serialized identities are preserved");
            Assert.That(reloaded.Ints.Select(x => x.Value), Is.EqualTo(new[] { 1, 2, 3, 4 }));
            Assert.That(reloaded.GetFromGUID("dup"), Is.EqualTo(1));
            Assert.That(reloaded.GetFromGUID("ok"), Is.EqualTo(4));
            Assert.That(reloaded.IntegrityIssues.Count, Is.EqualTo(2), string.Join("\n", reloaded.IntegrityIssues));
            Assert.That(reloaded.IntegrityIssues.Any(x => x.Contains("Ints[1]") && x.Contains("dup")), Is.True);
            Assert.That(reloaded.IntegrityIssues.Any(x => x.Contains("Ints[2]") && x.Contains("NoGuid")), Is.True);

            Assert.Throws<InvalidOperationException>(() => reloaded.Remove("dup"));
            Assert.Throws<ArgumentException>(() => reloaded.Add(typeof(int), "Again", "dup"));
            Assert.That(reloaded.Ints.Count, Is.EqualTo(4));
            GraphVariablesDuplicateGuidTests.AssertSameResolutionAfterRebuild(reloaded, "reloaded malformed asset");
        }
    }
}
