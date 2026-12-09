using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace GraphHelpers.Tests
{
    /// <summary>
    /// Classifies a test as optional: it may be skipped (Assert.Ignore) without failing validation.
    /// Every test without this attribute is mandatory and must execute and pass.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class GraphHelpersOptionalAttribute : Attribute
    {
        public readonly string Reason;

        public GraphHelpersOptionalAttribute(string reason)
        {
            Reason = reason;
        }
    }

    /// <summary>Independent expected leaf count for a test with data supplied by a parameter source.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class GraphHelpersExpectedCasesAttribute : Attribute
    {
        public int Count { get; }

        public GraphHelpersExpectedCasesAttribute(int count)
        {
            if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
            Count = count;
        }
    }

    /// <summary>Result of one test case.</summary>
    public sealed class GraphHelpersTestResult
    {
        public string FullName;
        public string Name;
        /// <summary>"Namespace.Fixture.Method" of the test method (shared by its parameterized cases).</summary>
        public string MethodKey;
        public TestStatus Status;
        public double Duration;
        public string Message;
        public string StackTrace;
        public bool Optional;
        public string OptionalReason;

        /// <summary>Mandatory cases must pass; optional cases may pass or be skipped.</summary>
        public bool Accepted => Status == TestStatus.Passed || (Optional && Status == TestStatus.Skipped);
    }

    /// <summary>
    /// Results of one validation run (a test group or the complete suite). <see cref="Succeeded"/> is
    /// the single success criterion used by the validation window and the batch entry point.
    /// </summary>
    public sealed class GraphHelpersValidationReport
    {
        public string Group;
        /// <summary>Executed test cases (leaf results).</summary>
        public readonly List<GraphHelpersTestResult> Results = new List<GraphHelpersTestResult>();
        /// <summary>Test methods the selection must contain, found by reflection over the test assembly.</summary>
        public readonly List<string> ExpectedMethods = new List<string>();
        public readonly Dictionary<string, int> ExpectedCaseCounts = new Dictionary<string, int>();
        /// <summary>Test cases of the selection discovered by the test runner (full names).</summary>
        public readonly List<string> DiscoveredCases = new List<string>();
        /// <summary>Expected methods without a discovered case, and discovered cases that did not execute.</summary>
        public readonly List<string> MissingCases = new List<string>();
        /// <summary>Failures outside individual cases: exceptions, fixture set-up errors, unfinished runs.</summary>
        public readonly List<string> RunnerErrors = new List<string>();

        public int Discovered => DiscoveredCases.Count;
        public int Executed => Results.Count;
        public int Passed => Results.Count(x => x.Status == TestStatus.Passed);
        public int Failed => Results.Count(x => x.Status == TestStatus.Failed);
        public int Skipped => Results.Count(x => x.Status == TestStatus.Skipped);
        public int Inconclusive => Results.Count(x => x.Status == TestStatus.Inconclusive);
        public int OptionalSkipped => Results.Count(x => x.Optional && x.Status == TestStatus.Skipped);

        /// <summary>Cases whose outcome is not acceptable: any non-passing mandatory case, or an optional case that failed or was inconclusive.</summary>
        public IEnumerable<GraphHelpersTestResult> Rejected => Results.Where(x => !x.Accepted);

        /// <summary>Reasons why the run did not succeed (empty when it succeeded).</summary>
        public List<string> FailureReasons
        {
            get
            {
                var reasons = new List<string>();
                if (RunnerErrors.Count > 0) reasons.Add($"{RunnerErrors.Count} runner-level error(s)");
                if (Discovered == 0) reasons.Add("no test case was discovered");
                if (Executed == 0) reasons.Add("no test case was executed");
                if (MissingCases.Count > 0) reasons.Add($"{MissingCases.Count} expected case(s) missing or not executed");

                var rejected = Rejected.ToList();
                int mandatoryFailed = rejected.Count(x => !x.Optional && x.Status == TestStatus.Failed);
                int mandatorySkipped = rejected.Count(x => !x.Optional && x.Status == TestStatus.Skipped);
                int mandatoryInconclusive = rejected.Count(x => !x.Optional && x.Status == TestStatus.Inconclusive);
                int optionalRejected = rejected.Count(x => x.Optional);
                if (mandatoryFailed > 0) reasons.Add($"{mandatoryFailed} mandatory case(s) failed");
                if (mandatorySkipped > 0) reasons.Add($"{mandatorySkipped} mandatory case(s) skipped");
                if (mandatoryInconclusive > 0) reasons.Add($"{mandatoryInconclusive} mandatory case(s) inconclusive");
                if (optionalRejected > 0) reasons.Add($"{optionalRejected} optional case(s) failed or inconclusive");
                return reasons;
            }
        }

        /// <summary>True only when cases were discovered and executed, none is missing, no runner error occurred and every case is accepted.</summary>
        public bool Succeeded => FailureReasons.Count == 0;

        public string Summary =>
            $"GraphHelpers validation [{Group}]: {(Succeeded ? "PASSED" : "FAILED")} - {Discovered} discovered, {Executed} executed, {Passed} passed, {Failed} failed, {Skipped} skipped ({OptionalSkipped} optional), {Inconclusive} inconclusive, {MissingCases.Count} missing, {RunnerErrors.Count} runner errors.";

        public string Format()
        {
            var builder = new StringBuilder();
            builder.AppendLine(Summary);
            foreach (var reason in FailureReasons)
                builder.AppendLine("  FAILURE: " + reason);

            foreach (var error in RunnerErrors)
                builder.AppendLine("  RUNNER ERROR: " + error.Trim().Replace("\n", "\n      "));

            foreach (var missing in MissingCases)
                builder.AppendLine("  MISSING: " + missing);

            foreach (var result in Results)
            {
                string kind = result.Optional ? "optional" : "mandatory";
                builder.AppendLine($"  {result.Status,-12} {result.Duration * 1000.0,9:F1} ms  {kind,-9}  {result.FullName}");
                if (result.Status != TestStatus.Passed && !string.IsNullOrEmpty(result.Message))
                {
                    foreach (var line in result.Message.Trim().Split('\n'))
                        builder.AppendLine("      " + line.TrimEnd());
                }
                if (result.Optional && result.Status == TestStatus.Skipped && !string.IsNullOrEmpty(result.OptionalReason))
                {
                    builder.AppendLine("      optional: " + result.OptionalReason);
                }
                if (result.Status == TestStatus.Failed && !string.IsNullOrEmpty(result.StackTrace))
                {
                    foreach (var line in result.StackTrace.Trim().Split('\n').Take(8))
                        builder.AppendLine("        at " + line.Trim());
                }
            }

            if (Discovered == 0)
            {
                builder.AppendLine("  No test was discovered: check that the GraphHelpers.Editor.Tests assembly compiled and that the group has tests.");
            }

            return builder.ToString();
        }
    }

    /// <summary>
    /// Runs the GraphHelpers regression suite through the Unity Test Runner. The validation window
    /// and the batch entry point both call <see cref="Run"/> and judge the result with
    /// <see cref="GraphHelpersValidationReport.Succeeded"/>, so they run the same tests with the same criteria.
    /// </summary>
    public static class GraphHelpersValidation
    {
        public const string TestAssemblyName = "GraphHelpers.Editor.Tests";
        public const string CompleteSuite = "All";
        /// <summary>Batch-only selection: the complete suite, then every group in its own run.</summary>
        public const string EachSelection = "Each";

        /// <summary>CompleteSuite followed by every test group.</summary>
        public static string[] Selections => new[] { CompleteSuite }.Concat(GraphHelpersTestGroups.All).ToArray();

        #region Expected inventory

        private static bool IsTestMethod(MethodInfo method)
        {
            return method.GetCustomAttributes(typeof(TestAttribute), true).Any()
                || method.GetCustomAttributes(typeof(TestCaseAttribute), true).Any()
                || method.GetCustomAttributes(typeof(TestCaseSourceAttribute), true).Any();
        }

        private static string[] FixtureCategories(Type fixture)
        {
            return fixture.GetCustomAttributes(typeof(CategoryAttribute), true).Cast<CategoryAttribute>().Select(x => x.Name).ToArray();
        }

        public static string MethodKey(Type fixture, string method)
        {
            return fixture.FullName + "." + method;
        }

        private static IEnumerable<(string key, MethodInfo method)> SelectedMethods(string group)
        {
            return typeof(GraphHelpersValidation).Assembly.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract)
                .Where(t => group == CompleteSuite || FixtureCategories(t).Contains(group))
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public)
                    .Where(IsTestMethod)
                    .Select(m => (MethodKey(t, m.Name), m)));
        }

        /// <summary>Test methods of the selection, by reflection over the test assembly ("Namespace.Fixture.Method").</summary>
        public static List<string> ExpectedMethods(string group)
        {
            return SelectedMethods(group).Select(x => x.key).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        private static int ExpectedCaseCount(MethodInfo method)
        {
            var expected = method.GetCustomAttribute<GraphHelpersExpectedCasesAttribute>();
            if (expected != null) return expected.Count;

            int literalCases = method.GetCustomAttributes(typeof(TestCaseAttribute), true).Length;
            bool usesCaseSource = method.IsDefined(typeof(TestCaseSourceAttribute), true);
            if (usesCaseSource || (method.GetParameters().Length != 0 && literalCases == 0))
                throw new InvalidOperationException($"{method.DeclaringType.FullName}.{method.Name} needs an explicit GraphHelpersExpectedCases count.");

            return Math.Max(1, literalCases);
        }

        private static MethodInfo MethodOf(ITestAdaptor test)
        {
            try
            {
                return test?.Method?.MethodInfo;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string MethodKeyOf(ITestAdaptor test)
        {
            MethodInfo method = MethodOf(test);
            if (method == null) return null;
            Type fixture = test.TypeInfo?.Type ?? method.ReflectedType ?? method.DeclaringType;
            return MethodKey(fixture, method.Name);
        }

        #endregion

        private sealed class Collector : ICallbacks
        {
            private readonly GraphHelpersValidationReport _report;
            private readonly HashSet<string> _expected;
            public bool Finished;
            public readonly Dictionary<string, string> DiscoveredMethodKeys = new Dictionary<string, string>();

            public Collector(GraphHelpersValidationReport report)
            {
                _report = report;
                _expected = new HashSet<string>(report.ExpectedMethods);
            }

            public void RunStarted(ITestAdaptor testsToRun)
            {
                CollectLeaves(testsToRun);
            }

            private void CollectLeaves(ITestAdaptor test)
            {
                if (test == null) return;
                if (test.HasChildren && test.Children != null)
                {
                    foreach (var child in test.Children) CollectLeaves(child);
                    return;
                }

                if (test.IsSuite) return;
                string key = MethodKeyOf(test);
                if (key == null || !_expected.Contains(key)) return;
                if (DiscoveredMethodKeys.ContainsKey(test.FullName)) return;

                DiscoveredMethodKeys.Add(test.FullName, key);
                _report.DiscoveredCases.Add(test.FullName);
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                Finished = true;
            }

            public void TestStarted(ITestAdaptor test) { }

            public void TestFinished(ITestResultAdaptor result)
            {
                if (result == null || result.Test == null) return;

                if (result.HasChildren || result.Test.IsSuite)
                {
                    // Fixture or assembly level failures (OneTimeSetUp, set-up errors) that are not
                    // only the aggregation of failing children.
                    string state = result.ResultState ?? "";
                    bool childAggregate = state.EndsWith(":Child", StringComparison.Ordinal) || state.IndexOf("Child", StringComparison.OrdinalIgnoreCase) >= 0;
                    if ((result.TestStatus == TestStatus.Failed || result.TestStatus == TestStatus.Inconclusive) && !childAggregate)
                    {
                        _report.RunnerErrors.Add($"{result.FullName}: {result.ResultState}: {result.Message}");
                    }
                    return;
                }

                string key = MethodKeyOf(result.Test);
                if (key == null || !_expected.Contains(key)) return;

                MethodInfo method = MethodOf(result.Test);
                var optional = method == null ? null : (GraphHelpersOptionalAttribute)method.GetCustomAttributes(typeof(GraphHelpersOptionalAttribute), true).FirstOrDefault();

                _report.Results.Add(new GraphHelpersTestResult
                {
                    FullName = result.FullName,
                    Name = result.Name,
                    MethodKey = key,
                    Status = result.TestStatus,
                    Duration = result.Duration,
                    Message = result.Message,
                    StackTrace = result.StackTrace,
                    Optional = optional != null,
                    OptionalReason = optional?.Reason
                });
            }
        }

        /// <summary>Runs a test group (an NUnit category) or the complete suite synchronously in Edit Mode.</summary>
        public static GraphHelpersValidationReport Run(string group)
        {
            if (string.IsNullOrEmpty(group)) group = CompleteSuite;
            if (!Selections.Contains(group))
            {
                throw new ArgumentException($"Unknown GraphHelpers test group '{group}'. Known groups: {string.Join(", ", Selections)}.", nameof(group));
            }

            var filter = new Filter
            {
                testMode = TestMode.EditMode,
                assemblyNames = new[] { TestAssemblyName }
            };
            if (group != CompleteSuite) filter.categoryNames = new[] { group };

            var report = new GraphHelpersValidationReport { Group = group };
            try
            {
                foreach (var (key, method) in SelectedMethods(group).OrderBy(x => x.key, StringComparer.Ordinal))
                {
                    report.ExpectedCaseCounts.Add(key, ExpectedCaseCount(method));
                    report.ExpectedMethods.Add(key);
                }
            }
            catch (Exception e)
            {
                report.RunnerErrors.Add($"Cannot establish the expected test inventory: {e.Message}");
                return report;
            }

            var collector = new Collector(report);
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();

            api.RegisterCallbacks(collector);
            try
            {
                api.Execute(new ExecutionSettings(filter) { runSynchronously = true });
            }
            catch (Exception e)
            {
                report.RunnerErrors.Add($"The test runner threw {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                api.UnregisterCallbacks(collector);
                UnityEngine.Object.DestroyImmediate(api);
            }

            if (!collector.Finished)
            {
                report.RunnerErrors.Add("The test run did not finish synchronously (RunFinished was not reported).");
            }

            CompleteInventory(report, collector.DiscoveredMethodKeys);
            return report;
        }

        /// <summary>Compares independently expected leaf counts with discovery, then checks each leaf executed.</summary>
        internal static void CompleteInventory(GraphHelpersValidationReport report, IDictionary<string, string> discoveredMethodKeys)
        {
            var counts = discoveredMethodKeys.Values.GroupBy(key => key).ToDictionary(group => group.Key, group => group.Count());
            foreach (var expected in report.ExpectedMethods)
            {
                int required = report.ExpectedCaseCounts.TryGetValue(expected, out int count) ? count : 1;
                counts.TryGetValue(expected, out int discovered);
                if (discovered < required)
                    report.MissingCases.Add($"{expected}: discovered {discovered} of {required} expected test cases");
            }

            var executed = new HashSet<string>(report.Results.Select(x => x.FullName));
            foreach (var discovered in report.DiscoveredCases)
            {
                if (!executed.Contains(discovered))
                    report.MissingCases.Add($"{discovered}: discovered but not executed");
            }
        }

        /// <summary>
        /// Batch entry point. Options: -agentGroup &lt;group&gt; (default: complete suite; "Each" runs the
        /// complete suite and then every group separately) and -agentReport &lt;file&gt;. Throws when any
        /// selected run does not succeed, so batch validation fails.
        /// </summary>
        public static void RunFromCommandLine()
        {
            string group = GetArgument("-agentGroup") ?? CompleteSuite;
            string[] selections = group == EachSelection ? Selections : new[] { group };

            var text = new StringBuilder();
            var failed = new List<string>();
            foreach (var selection in selections)
            {
                var report = Run(selection);
                string formatted = report.Format();
                Debug.Log(formatted);
                text.AppendLine(formatted);
                if (!report.Succeeded) failed.Add($"[{selection}] {string.Join("; ", report.FailureReasons)}");
            }

            text.AppendLine(failed.Count == 0
                ? $"GraphHelpers batch validation PASSED for {string.Join(", ", selections)}."
                : $"GraphHelpers batch validation FAILED: {string.Join(" | ", failed)}");

            string reportPath = GetArgument("-agentReport");
            if (!string.IsNullOrEmpty(reportPath))
            {
                File.WriteAllText(reportPath, text.ToString());
            }

            if (failed.Count > 0)
            {
                throw new InvalidOperationException($"GraphHelpers validation failed: {string.Join(" | ", failed)}\n{text}");
            }
        }

        internal static string GetArgument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }

            return null;
        }
    }
}
