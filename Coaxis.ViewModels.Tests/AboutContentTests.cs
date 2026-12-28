// Coaxis.ViewModels.Tests/AboutContentTests.cs
// Purpose:
//   Tests that the About box credits what the app ships and that its links lead somewhere.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Coaxis.ViewModels;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of <see cref="AboutContent"/>.</summary>
public class AboutContentTests
{
    /// <summary>Where the project's files are on GitHub.</summary>
    private static readonly string FilePrefix = $"{AboutContent.Repository}/blob/main/";

    /// <summary>Every address in the About box.</summary>
    private static IEnumerable<Uri> Urls => AboutContent.Links.Select(l => l.Url)
        .Concat(AboutContent.Software.Concat(AboutContent.Data).SelectMany(c => new[] { c.Website, c.License?.Url }).OfType<Uri>());

    /// <summary>The read-me, the privacy policy and the root of the project are linked.</summary>
    [Fact]
    public void TheProjectIsLinked() => Assert.Equal(
        new[] { FilePrefix + "README.md", FilePrefix + "PRIVACY.md", "https://github.com/chakhdin/Coaxis", FilePrefix + "LICENSE" },
        AboutContent.Links.Select(l => l.Url.ToString()));

    /// <summary>Links are secure, and those to the project's own files name files that exist.</summary>
    [Fact]
    public void LinksLeadSomewhere() => Assert.All(Urls, url =>
    {
        Assert.Equal("https", url.Scheme);
        if (url.ToString().StartsWith(FilePrefix, StringComparison.Ordinal))
            Assert.True(File.Exists(Path.Combine(Root(), url.ToString()[FilePrefix.Length..])), $"{url} is not in the project");
    });

    /// <summary>Every package the app itself uses is credited, and the Windows App SDK's license is that of the version used.</summary>
    [Fact]
    public void PackagesAreCredited()
    {
        string[] apps = { "App", "Cameras", "Core", "ViewModels" };
        var packages = apps.Select(a => File.ReadAllText(Path.Combine(Root(), $"Coaxis.{a}", $"Coaxis.{a}.csproj")))
            .SelectMany(text => Regex.Matches(text, "PackageReference Include=\"([^\"]+)\" Version=\"([^\"]+)\""))
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.Equal(new[] { "CommunityToolkit.Mvvm", "Microsoft.WindowsAppSDK" }, packages.Keys.Order());
        Assert.Contains(AboutContent.Software, c => c.Use.Contains("CommunityToolkit.Mvvm", StringComparison.Ordinal));
        AboutCredit sdk = Assert.Single(AboutContent.Software, c => c.Name == "Windows App SDK");
        Assert.Contains($"/{packages["Microsoft.WindowsAppSDK"]}/", sdk.License!.Url.ToString());
    }

    /// <summary>The app that Coaxis is based on is credited, and the license keeps its notice.</summary>
    [Fact]
    public void TheBaseIsCredited()
    {
        AboutCredit credit = Assert.Single(AboutContent.Software, c => c.Name == "Collimation Buddy");
        Assert.Contains("David Mercer", credit.Notice);
        Assert.Equal("https://github.com/dewmercer/CollimationBuddy", credit.Website.ToString());
        Assert.Contains("Copyright (c) 2026 Dave\n", File.ReadAllText(Path.Combine(Root(), "LICENSE")).ReplaceLineEndings("\n"));
    }

    /// <summary>The root of the project, found from where this file was compiled.</summary>
    /// <param name="here">This file; the compiler fills it in.</param>
    /// <returns>The folder.</returns>
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, ".."));
}
