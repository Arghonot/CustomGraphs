using System.Linq;
using NUnit.Framework;
using UnityEditor.TestTools.TestRunner.Api;

namespace GraphHelpers.Tests
{
    /// <summary>Checks the suite structure the validation entry points rely on.</summary>
    [TestFixture]
    [Category(GraphHelpersTestGroups.Validation)]
    public class GraphHelpersSuiteTests
    {
        private static string[] CategoriesOf(System.Type fixture)
        {
            return fixture.GetCustomAttributes(typeof(CategoryAttribute), true).Cast<CategoryAttribute>().Select(x => x.Name).ToArray();
        }

        [Test]
        public void EveryFixture_BelongsToExactlyOneKnownGroup_InTheGraphHelpersTestsNamespace()
        {
            var fixtures = typeof(GraphHelpersSuiteTests).Assembly.GetTypes()
                .Where(t => t.GetMethods().Any(m => m.GetCustomAttributes(typeof(TestAttribute), true).Any()))
                .ToList();

            Assert.That(fixtures, Is.Not.Empty);
            foreach (var fixture in fixtures)
            {
                Assert.That(fixture.Namespace, Is.EqualTo("GraphHelpers.Tests"), fixture.FullName);
                var categories = CategoriesOf(fixture);
                Assert.That(categories.Length, Is.EqualTo(1), fixture.FullName + " must declare exactly one group category");
                Assert.That(GraphHelpersTestGroups.All, Does.Contain(categories[0]), fixture.FullName);
            }
        }

        [Test]
        public void EveryGroup_HasTests_AndCanBeSelected()
        {
            var used = typeof(GraphHelpersSuiteTests).Assembly.GetTypes()
                .Where(t => t.GetMethods().Any(m => m.GetCustomAttributes(typeof(TestAttribute), true).Any()))
                .SelectMany(CategoriesOf)
                .Distinct()
                .ToArray();

            Assert.That(used, Is.EquivalentTo(GraphHelpersTestGroups.All));
            Assert.That(GraphHelpersValidation.Selections, Is.EqualTo(new[] { GraphHelpersValidation.CompleteSuite }.Concat(GraphHelpersTestGroups.All).ToArray()));
            Assert.That(typeof(GraphHelpersSuiteTests).Assembly.GetName().Name, Is.EqualTo(GraphHelpersValidation.TestAssemblyName));
        }

        [Test]
        public void Report_FailsWhenAMandatoryTestFails_OrNoTestRan()
        {
            var empty = new GraphHelpersValidationReport { Group = "All" };
            Assert.That(empty.Succeeded, Is.False, "a run without tests must fail");

            var report = new GraphHelpersValidationReport { Group = "All" };
            report.DiscoveredCases.Add("A.Passes");
            report.Results.Add(new GraphHelpersTestResult { FullName = "A.Passes", Status = UnityEditor.TestTools.TestRunner.Api.TestStatus.Passed });
            Assert.That(report.Succeeded, Is.True);

            report.DiscoveredCases.Add("A.Fails");
            report.Results.Add(new GraphHelpersTestResult { FullName = "A.Fails", Status = UnityEditor.TestTools.TestRunner.Api.TestStatus.Failed, Message = "expected 1 but was 2" });
            Assert.That(report.Succeeded, Is.False);
            StringAssert.Contains("A.Fails", report.Format());
            StringAssert.Contains("expected 1 but was 2", report.Format());
        }

        [Test]
        public void Run_RejectsUnknownGroups()
        {
            Assert.Throws<System.ArgumentException>(() => GraphHelpersValidation.Run("NoSuchGroup"));
        }

        // F4: these synthetic reports are supplementary; the batch probes exercise the real runner.
        private static GraphHelpersValidationReport OneCase(TestStatus status, bool optional)
        {
            var report = new GraphHelpersValidationReport { Group = "All" };
            report.DiscoveredCases.Add("A.Case");
            report.Results.Add(new GraphHelpersTestResult { FullName = "A.Case", MethodKey = "A.Case", Status = status, Optional = optional, OptionalReason = optional ? "needs project assets" : null, Message = "probe message" });
            return report;
        }

        [TestCase(TestStatus.Failed)]
        [TestCase(TestStatus.Skipped)]
        [TestCase(TestStatus.Inconclusive)]
        public void Report_FailsWhenAMandatoryCaseDoesNotPass(TestStatus status)
        {
            var report = OneCase(status, false);

            Assert.That(report.Succeeded, Is.False, status + " mandatory case must fail validation");
            Assert.That(report.FailureReasons, Has.Some.Contains("mandatory"));
            StringAssert.Contains("FAILED", report.Summary);
            StringAssert.Contains("probe message", report.Format());
        }

        [Test]
        public void Report_AcceptsOnlyPassingOrSkippedOptionalCases()
        {
            Assert.That(OneCase(TestStatus.Passed, true).Succeeded, Is.True);
            Assert.That(OneCase(TestStatus.Skipped, true).Succeeded, Is.True, "an explicitly optional case may be skipped");
            StringAssert.Contains("needs project assets", OneCase(TestStatus.Skipped, true).Format());
            Assert.That(OneCase(TestStatus.Failed, true).Succeeded, Is.False);
            Assert.That(OneCase(TestStatus.Inconclusive, true).Succeeded, Is.False);
        }

        [Test]
        public void Report_FailsOnMissingCasesAndRunnerErrors()
        {
            var missing = OneCase(TestStatus.Passed, false);
            missing.DiscoveredCases.Add("A.NotExecuted");
            GraphHelpersValidation.CompleteInventory(missing, new System.Collections.Generic.Dictionary<string, string> { { "A.Case", "A.Case" }, { "A.NotExecuted", "A.NotExecuted" } });
            Assert.That(missing.Succeeded, Is.False);
            Assert.That(missing.MissingCases, Has.Some.Contains("A.NotExecuted"));

            var undiscovered = OneCase(TestStatus.Passed, false);
            undiscovered.ExpectedMethods.Add("A.Case");
            undiscovered.ExpectedMethods.Add("A.NeverDiscovered");
            GraphHelpersValidation.CompleteInventory(undiscovered, new System.Collections.Generic.Dictionary<string, string> { { "A.Case", "A.Case" } });
            Assert.That(undiscovered.Succeeded, Is.False);
            Assert.That(undiscovered.MissingCases, Has.Some.Contains("A.NeverDiscovered"));

            var runner = OneCase(TestStatus.Passed, false);
            runner.RunnerErrors.Add("Fixture: OneTimeSetUp failed");
            Assert.That(runner.Succeeded, Is.False);
            StringAssert.Contains("OneTimeSetUp failed", runner.Format());
        }

        [Test]
        public void Report_FailsWhenAParameterizedMethodIsOnlyPartlyDiscovered()
        {
            var report = OneCase(TestStatus.Passed, false);
            report.ExpectedMethods.Add("A.Case");
            report.ExpectedCaseCounts.Add("A.Case", 3);

            GraphHelpersValidation.CompleteInventory(report,
                new System.Collections.Generic.Dictionary<string, string> { { "A.Case", "A.Case" } });

            Assert.That(report.Succeeded, Is.False);
            Assert.That(report.MissingCases, Has.Some.Contains("discovered 1 of 3"));
        }

        [Test]
        public void ExpectedInventory_ListsEveryTestMethodOfTheSelection()
        {
            var all = GraphHelpersValidation.ExpectedMethods(GraphHelpersValidation.CompleteSuite);
            Assert.That(all, Does.Contain(typeof(GraphHelpersSuiteTests).FullName + "." + nameof(ExpectedInventory_ListsEveryTestMethodOfTheSelection)));

            int sum = 0;
            foreach (var group in GraphHelpersTestGroups.All)
            {
                var methods = GraphHelpersValidation.ExpectedMethods(group);
                Assert.That(methods, Is.Not.Empty, group);
                Assert.That(all, Is.SupersetOf(methods), group);
                sum += methods.Count;
            }
            Assert.That(sum, Is.EqualTo(all.Count), "every test method belongs to exactly one group");
        }
    }
}
