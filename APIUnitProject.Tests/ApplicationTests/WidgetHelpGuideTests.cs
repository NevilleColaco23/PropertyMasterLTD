using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// Keeps the Dashboard Help in step with the widgets: every widget in the seed script must be described in the
    /// help's WIDGET_GUIDE. (The help lists library widgets by itself, but without a guide entry a new widget would
    /// only get its one-line library description and no "how to use it".)
    /// </summary>
    public class WidgetHelpGuideTests
    {
        private const string SeedScript = "scripts/mongo/seed/Seed-WidgetLibrary.js";
        private const string HelpContent = "app/src/app/dashboard/dashboard-help/dashboard-help.content.ts";

        /// <summary>
        /// The repository root: found above the test output folder, or above this source file when the output has been
        /// built somewhere else.
        /// </summary>
        private static string RepoRoot([CallerFilePath] string thisFile = "")
        {
            foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(thisFile) ?? string.Empty })
            {
                for (var dir = start.Length == 0 ? null : new DirectoryInfo(start); dir != null; dir = dir.Parent)
                    if (File.Exists(Path.Combine(dir.FullName, "testAngularAPI.sln")))
                        return dir.FullName;
            }
            Assert.Fail("Could not find the repository root (testAngularAPI.sln) above the test output folder or the test source file.");
            return string.Empty;
        }

        private static string Read(string relativePath)
        {
            var path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), $"Expected {relativePath} to exist.");
            return File.ReadAllText(path);
        }

        /// <summary>The widget ids defined in the seed script (not the ones in its commented-out template).</summary>
        private static List<string> SeededWidgetIds(string script)
            => script.Split('\n')
                .Where(line => !line.TrimStart().StartsWith("//"))
                .Select(line => Regex.Match(line, "^\\s*WidgetId:\\s*\"([^\"]+)\""))
                .Where(m => m.Success)
                .Select(m => m.Groups[1].Value)
                .ToList();

        /// <summary>The ids documented in WIDGET_GUIDE (the part of the file between that array and the next constant).</summary>
        private static HashSet<string> GuideWidgetIds(string content)
        {
            var start = content.IndexOf("export const WIDGET_GUIDE", StringComparison.Ordinal);
            var end = content.IndexOf("const TYPE_GUIDE", StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "Could not find WIDGET_GUIDE in the help content file.");

            return Regex.Matches(content[start..end], "\\bid:\\s*'([^']+)'")
                .Select(m => m.Groups[1].Value)
                .ToHashSet();
        }

        [Fact]
        public void TheSeedScript_DefinesWidgets_SoThisCheckIsReal()
            => Assert.NotEmpty(SeededWidgetIds(Read(SeedScript)));

        [Fact]
        public void EveryWidgetInTheSeedScript_IsDescribedInTheDashboardHelp()
        {
            var seeded = SeededWidgetIds(Read(SeedScript));
            var documented = GuideWidgetIds(Read(HelpContent));

            var missing = seeded.Where(id => !documented.Contains(id)).ToList();

            Assert.True(missing.Count == 0,
                $"These widgets are in {SeedScript} but have no entry in WIDGET_GUIDE in {HelpContent}: " +
                $"{string.Join(", ", missing)}. Add one (name, category, icon, purpose, how to use it) so the Dashboard Help describes it.");
        }

        [Fact]
        public void TheCommentedOutTemplate_IsNotCountedAsAWidget()
        {
            var script = "    // {\n    //     WidgetId: \"my-widget\",\n    // },\n    {\n        WidgetId: \"real-one\",\n";
            Assert.Equal(new[] { "real-one" }, SeededWidgetIds(script));
        }
    }
}
