using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace GraphHelpers.Tests
{
    /// <summary>Result of one test case.</summary>
    public sealed class GraphHelpersTestResult
    {
        public string FullName;
        public string Name;
        public TestStatus Status;
        public double Duration;
        public string Message;
        public string StackTrace;
    }

    /// <summary>Results of one validation run (a test group or the complete suite).</summary>
    public sealed class GraphHelpersValidationReport
    {
        public string Group;
        public readonly List<GraphHelpersTestResult> Results = new List<GraphHelpersTestResult>();

        public int Passed => Results.Count(x => x.Status == TestStatus.Passed);
        public int Failed => Results.Count(x => x.Status == TestStatus.Failed);
        public int Skipped => Results.Count(x => x.Status == TestStatus.Skipped);
        public int Inconclusive => Results.Count(x => x.Status == TestStatus.Inconclusive);

        /// <summary>Every test is mandatory: the run succeeds only when tests ran and none failed.</summary>
        public bool Succeeded => Results.Count > 0 && Failed == 0;

        public string Format()
        {
            var builder = new StringBuilder();
            builder.AppendLine($"GraphHelpers validation [{Group}]: {(Succeeded ? "PASSED" : "FAILED")} - {Results.Count} tests, {Passed} passed, {Failed} failed, {Skipped} skipped, {Inconclusive} inconclusive.");

            foreach (var result in Results)
            {
                builder.AppendLine($"  {result.Status,-12} {result.Duration * 1000.0,9:F1} ms  {result.FullName}");
                if (result.Status != TestStatus.Passed && !string.IsNullOrEmpty(result.Message))
                {
                    foreach (var line in result.Message.Trim().Split('\n'))
                        builder.AppendLine("      " + line.TrimEnd());
                }
                if (result.Status == TestStatus.Failed && !string.IsNullOrEmpty(result.StackTrace))
                {
                    foreach (var line in result.StackTrace.Trim().Split('\n').Take(8))
                        builder.AppendLine("        at " + line.Trim());
                }
            }

            if (Results.Count == 0)
            {
                builder.AppendLine("  No test was discovered: check that the GraphHelpers.Editor.Tests assembly compiled.");
            }

            return builder.ToString();
        }
    }

    /// <summary>
    /// Runs the GraphHelpers regression suite through the Unity Test Runner. The validation window
    /// and the batch entry point both call <see cref="Run"/>, so they run the same tests.
    /// </summary>
    public static class GraphHelpersValidation
    {
        public const string TestAssemblyName = "GraphHelpers.Editor.Tests";
        public const string CompleteSuite = "All";

        /// <summary>CompleteSuite followed by every test group.</summary>
        public static string[] Selections => new[] { CompleteSuite }.Concat(GraphHelpersTestGroups.All).ToArray();

        private sealed class Collector : ICallbacks
        {
            private readonly GraphHelpersValidationReport _report;

            public Collector(GraphHelpersValidationReport report)
            {
                _report = report;
            }

            public void RunStarted(ITestAdaptor testsToRun) { }

            public void RunFinished(ITestResultAdaptor result) { }

            public void TestStarted(ITestAdaptor test) { }

            public void TestFinished(ITestResultAdaptor result)
            {
                if (result.HasChildren || result.Test == null || result.Test.IsSuite) return;

                _report.Results.Add(new GraphHelpersTestResult
                {
                    FullName = result.FullName,
                    Name = result.Name,
                    Status = result.TestStatus,
                    Duration = result.Duration,
                    Message = result.Message,
                    StackTrace = result.StackTrace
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
            var collector = new Collector(report);
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();

            api.RegisterCallbacks(collector);
            try
            {
                api.Execute(new ExecutionSettings(filter) { runSynchronously = true });
            }
            finally
            {
                api.UnregisterCallbacks(collector);
                UnityEngine.Object.DestroyImmediate(api);
            }

            return report;
        }

        /// <summary>
        /// Batch entry point. Options: -agentGroup &lt;group&gt; (default: complete suite) and
        /// -agentReport &lt;file&gt;. Throws when no test ran or a test failed, so batch validation fails.
        /// </summary>
        public static void RunFromCommandLine()
        {
            string group = GetArgument("-agentGroup") ?? CompleteSuite;
            var report = Run(group);
            string text = report.Format();

            Debug.Log(text);

            string reportPath = GetArgument("-agentReport");
            if (!string.IsNullOrEmpty(reportPath))
            {
                File.WriteAllText(reportPath, text);
            }

            if (!report.Succeeded)
            {
                throw new InvalidOperationException(report.Results.Count == 0
                    ? $"GraphHelpers validation [{group}] discovered no test."
                    : $"GraphHelpers validation [{group}] failed: {report.Failed} of {report.Results.Count} tests failed.\n{text}");
            }
        }

        private static string GetArgument(string name)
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
