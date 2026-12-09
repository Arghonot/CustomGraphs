using System.Linq;
using NUnit.Framework;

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
            report.Results.Add(new GraphHelpersTestResult { FullName = "A.Passes", Status = UnityEditor.TestTools.TestRunner.Api.TestStatus.Passed });
            Assert.That(report.Succeeded, Is.True);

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
    }
}
