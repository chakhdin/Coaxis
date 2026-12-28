// Coaxis.Core.Tests/TextsTests.cs
// Purpose:
//   Tests that every text the code uses is in its project's Texts.resx and every text there is used.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Coaxis.Core.Tests;

/// <summary>Tests for TextResources.cs and the Texts.resx of every project, read from the source code.</summary>
public partial class TextsTests
{
    /// <summary>The attributes of XAML elements that show a text or give it to a screen reader.</summary>
    private static readonly string[] TextAttributes =
    {
        "Text", "Show.Text", "Content", "Header", "Label", "Title", "PlaceholderText", "Description", "OnContent", "OffContent", "Format",
        "AutomationProperties.Name", "AutomationProperties.HelpText", "ToolTipService.ToolTip",
    };

    /// <summary>The folder of the solution.</summary>
    private static string Root { get; } = FindRoot();

    /// <summary>The projects with texts.</summary>
    public static TheoryData<string> Projects => new() { "Coaxis.Core", "Coaxis.Cameras", "Coaxis.ViewModels", "Coaxis.App" };

    /// <summary>A key without a text would show the key; a text without a use would be translated for nothing.</summary>
    /// <param name="project">The project.</param>
    [Theory]
    [MemberData(nameof(Projects))]
    public void EveryKeyHasATextAndEveryTextIsUsed(string project)
    {
        string[] keys = Entries(project).Select(e => e.Key).ToArray();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var unclear = new List<string>();
        foreach (string file in Sources(project, "*.cs").Where(f => Path.GetFileName(f) is not ("Texts.cs" or "ResourceText.cs")))
        {
            foreach (Match call in TextCall().Matches(File.ReadAllText(file)))
            {
                if (call.Groups["key"].Success) used.Add(call.Groups["key"].Value);
                else unclear.Add($"{Path.GetFileName(file)}: {call.Value}");
            }
        }
        foreach (string file in Sources(project, "*.xaml"))
            foreach (Match text in XamlText().Matches(File.ReadAllText(file))) used.Add(text.Groups["key"].Value);

        Assert.NotEmpty(used);
        Assert.Empty(unclear); // a key that is not a literal cannot be checked
        Assert.Equal(keys.Distinct(StringComparer.Ordinal), keys);
        Assert.Empty(used.Except(keys)); // missing in Texts.resx
        Assert.Empty(keys.Except(used)); // unused
    }

    /// <summary>Views take their texts from Texts.resx or a view model.</summary>
    [Fact]
    public void XamlHasNoTextsOfItsOwn()
    {
        XName setter = XName.Get("Setter", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
        string[] files = Sources("Coaxis.App", "*.xaml").ToArray();
        Assert.NotEmpty(files);
        var literals = files.SelectMany(file => XDocument.Load(file).Descendants().SelectMany(element =>
            element.Attributes().Where(a => TextAttributes.Contains(a.Name.LocalName) && !a.Value.StartsWith('{')).Select(a => a.Value)
                .Concat(element.Nodes().OfType<XText>().Select(t => t.Value).Where(t => !string.IsNullOrWhiteSpace(t)))
                .Concat(element.Name == setter && TextAttributes.Contains((string?)element.Attribute("Property"))
                    ? new[] { (string?)element.Attribute("Value") ?? "" } : Array.Empty<string>())
                .Select(text => $"{Path.GetFileName(file)}: {text}")));
        Assert.Empty(literals);
    }

    /// <summary>The compiled resources are found, and give what the file says.</summary>
    [Fact]
    public void TextsComeFromTheFile()
    {
        foreach ((string key, string value) in Entries("Coaxis.Core")) Assert.Equal(value, Texts.Get(key));
    }

    /// <summary>A mistake in a key shows the key instead of stopping the app.</summary>
    [Fact]
    public void AMissingTextShowsItsKey() => Assert.Equal("NoSuchKey", new TextResources(typeof(Texts)).Get("NoSuchKey"));

    /// <summary>Numbers in texts do not depend on the PC's language.</summary>
    [Fact]
    public void NumbersLookTheSameInEveryLanguage()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("azimuth 1.5 arcmin", Texts.Format("BacklashAmount", "azimuth", 1.5));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>A use of a text in C#: its key, or the start of anything that is not a literal.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("""\bTexts\.(?:Get|Format)\b\s*(?:\(\s*(?:"(?<key>\w+)"\s*[,)]|.{0,30})|(?!\())""")]
    private static partial Regex TextCall();

    /// <summary>A use of a text in XAML.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"ResourceText\s+Key=(?<key>\w+)")]
    private static partial Regex XamlText();

    /// <summary>The texts of a project.</summary>
    /// <param name="project">The project.</param>
    /// <returns>Their keys and values, in the order of the file.</returns>
    private static IEnumerable<KeyValuePair<string, string>> Entries(string project) =>
        XDocument.Load(Path.Combine(Root, project, "Texts.resx")).Root!.Elements("data")
            .Select(e => KeyValuePair.Create((string)e.Attribute("name")!, (string)e.Element("value")!));

    /// <summary>The source files of a project.</summary>
    /// <param name="project">The project.</param>
    /// <param name="pattern">Which files.</param>
    /// <returns>Their paths, without what the build made.</returns>
    private static IEnumerable<string> Sources(string project, string pattern)
    {
        string folder = Path.Combine(Root, project);
        return Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories)
            .Where(f => Path.GetRelativePath(folder, f).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"));
    }

    /// <summary>Finds the solution above the test's folder.</summary>
    /// <returns>Its folder.</returns>
    private static string FindRoot()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Coaxis.sln"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The tests must run inside the repo.");
    }
}
