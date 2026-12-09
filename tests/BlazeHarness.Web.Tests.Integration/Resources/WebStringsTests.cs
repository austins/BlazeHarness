using Jeffijoe.MessageFormat.Formatting;
using Jeffijoe.MessageFormat.Parsing;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BlazeHarness.Web.Tests.Integration.Resources;

internal sealed partial class WebStringsTests
{
    [Test]
    public async Task EnglishResources_Entries_AreDocumentedAndReferenced()
    {
        // Arrange
        var project = WebProjectDirectory();
        var document = XDocument.Load(Path.Combine(project, "Resources", "Strings", "WebStrings.resx"));
        var entries = document.Root!.Elements("data").ToArray();
        var keys = entries.Select(entry => entry.Attribute("name")!.Value).ToHashSet(StringComparer.Ordinal);
        var sources = SourceFiles(project);
        var references = ReferencedKeys(sources, @"\bWebStrings\.(\w+)");
        var formatted = ReferencedKeys(sources, @"\bnameof\s*\(\s*WebStrings\.(\w+)\s*\)");

        // Act
        var unused = keys.Except(references).ToArray();
        var undocumented = entries
            .Where(entry => string.IsNullOrWhiteSpace(entry.Element("comment")?.Value))
            .Select(entry => entry.Attribute("name")!.Value)
            .ToArray();
        var indexed = keys.Where(key => IndexedKey().IsMatch(key)).ToArray();
        var boilerplate = entries
            .Where(entry => entry.Element("comment")?.Value.StartsWith("Visible text in", StringComparison.Ordinal) == true)
            .Select(entry => entry.Attribute("name")!.Value)
            .ToArray();
        var plainWithPlaceholders = entries
            .Where(entry => !formatted.Contains(entry.Attribute("name")!.Value) && entry.Element("value")!.Value.Contains('{', StringComparison.Ordinal))
            .Select(entry => entry.Attribute("name")!.Value)
            .ToArray();
        var quotedBraces = entries
            .Where(entry => formatted.Contains(entry.Attribute("name")!.Value) && ApostropheBesideBrace().IsMatch(entry.Element("value")!.Value))
            .Select(entry => entry.Attribute("name")!.Value)
            .ToArray();

        // Assert
        await Assert.That(unused).IsEmpty().Because("every English resource should be referenced by the web UI");
        await Assert.That(undocumented).IsEmpty().Because("translators need context for each resource");
        await Assert.That(indexed).IsEmpty().Because("resource keys should name the text, not number it");
        await Assert.That(boilerplate).IsEmpty().Because("comments should explain the text, not repeat it");
        await Assert.That(plainWithPlaceholders).IsEmpty().Because("text with placeholders must be read with ResourceMessageFormatter, not a plain property");
        await Assert.That(quotedBraces).IsEmpty().Because("an apostrophe next to a brace quotes it in MessageFormat; use typographic quotes around a placeholder");
        foreach (var value in entries.Where(entry => formatted.Contains(entry.Attribute("name")!.Value)).Select(entry => entry.Element("value")!.Value))
        {
            await Variables(value);
        }
    }

    [Test]
    public async Task TranslatedResources_Entries_UseKnownKeysAndPlaceholders()
    {
        // Arrange
        var project = WebProjectDirectory();
        var resources = Path.Combine(project, "Resources", "Strings");
        var english = Entries(Path.Combine(resources, "WebStrings.resx"));

        // Act
        foreach (var file in Directory.EnumerateFiles(resources, "WebStrings.*.resx"))
        {
            var translated = Entries(file);

            // Assert
            await Assert.That(translated.Keys.Except(english.Keys)).IsEmpty().Because($"{file} should not introduce resource keys");
            foreach (var (key, value) in translated.Where(entry => english.ContainsKey(entry.Key)))
            {
                await Assert.That(await Variables(value)).IsEquivalentTo(await Variables(english[key])).Because($"{file}: {key} should preserve its placeholders");
            }
        }
    }

    [Test]
    public async Task Variables_NestedPluralAndSelection_FindsEveryPlaceholder()
    {
        // Arrange
        const string pattern = "{count, plural, one {{name} has one} other {{name} has {count} for {owner, select, other {{recipient}}}}}";

        // Act
        var variables = await Variables(pattern);

        // Assert
        await Assert.That(variables).IsEquivalentTo(["count", "name", "owner", "recipient"]);
    }

    [Test]
    [Arguments("{count, plural, =1 {exact} one {one} other {other}}", true)]
    [Arguments("{count, plural, one {one} =1 {exact} other {other}}", false)]
    public async Task ExactCases_InPluralPattern_MustComeFirst(string pattern, bool expected)
    {
        // Arrange
        var request = new PatternParser().Parse(new StringBuilder(pattern)).Single();
        var blocks = new FormatterArgumentsReader().Read(request);

        // Act
        var result = ExactCasesComeFirst(blocks);

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [GeneratedRegex(@"_\d|^[A-Z][a-z]+_")]
    private static partial Regex IndexedKey();

    [GeneratedRegex("'[{}]|[{}]'")]
    private static partial Regex ApostropheBesideBrace();

    private static Dictionary<string, string> Entries(string path)
    {
        return XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value, StringComparer.Ordinal);
    }

    private static async Task<HashSet<string>> Variables(string pattern)
    {
        var variables = new HashSet<string>(StringComparer.Ordinal);
        await CollectVariables(pattern, variables);
        return variables;
    }

    private static async Task CollectVariables(string pattern, HashSet<string> variables)
    {
        var parser = new PatternParser();
        var arguments = new FormatterArgumentsReader();
        foreach (var request in parser.Parse(new StringBuilder(pattern)))
        {
            variables.Add(request.Variable);
            if (request.FormatterName is "plural" or "selectordinal" or "select")
            {
                var blocks = arguments.Read(request).ToArray();
                await Assert.That(blocks.Select(block => block.Key)).Contains("other").Because("every selection needs a fallback");
                if (request.FormatterName is "plural" or "selectordinal")
                {
                    await Assert.That(ExactCasesComeFirst(blocks)).IsTrue().Because("MessageFormat evaluates plural cases in order");
                }

                foreach (var block in blocks)
                {
                    await CollectVariables(block.BlockText, variables);
                }
            }
        }
    }

    private static bool ExactCasesComeFirst(IEnumerable<KeyedBlock> blocks)
    {
        return !blocks.SkipWhile(block => block.Key.StartsWith('=', StringComparison.Ordinal)).Any(block => block.Key.StartsWith('=', StringComparison.Ordinal));
    }

    private static string[] SourceFiles(string project)
    {
        return Directory.EnumerateFiles(project, "*", SearchOption.AllDirectories).Where(IsSourceFile).Select(File.ReadAllText).ToArray();
    }

    private static HashSet<string> ReferencedKeys(IEnumerable<string> sources, string pattern)
    {
        var reference = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return sources.SelectMany(source => reference.Matches(source).Select(match => match.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsSourceFile(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        return !path.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
            && !path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            && Path.GetExtension(path) is ".cs" or ".razor" or ".cshtml" or ".js";
    }

    private static string WebProjectDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BlazeHarness.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found."), "src", "BlazeHarness.Web");
    }

    private sealed class FormatterArgumentsReader : BaseFormatter
    {
        public IEnumerable<KeyedBlock> Read(FormatterRequest request)
        {
            return ParseArguments(request).KeyedBlocks;
        }
    }
}
