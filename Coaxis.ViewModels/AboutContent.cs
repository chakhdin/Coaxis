// Coaxis.ViewModels/AboutContent.cs
// Purpose:
//   The texts and links of the About box.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

namespace Coaxis.ViewModels;

/// <summary>A web page that the About box points to.</summary>
/// <param name="Title">What the page is, as shown.</param>
/// <param name="Url">Its address.</param>
public sealed record AboutLink(string Title, Uri Url);

/// <summary>Credit for software or data that somebody else made.</summary>
/// <param name="Name">The name of the software or data.</param>
/// <param name="Use">What the app uses it for.</param>
/// <param name="Notice">The copyright notice, or the source to cite.</param>
/// <param name="Website">The maker's page about it.</param>
/// <param name="License">The name and text of its license, or null when there is none to show.</param>
public sealed record AboutCredit(string Name, string Use, string Notice, Uri Website, AboutLink? License);

/// <summary>What the About box says.</summary>
public static class AboutContent
{
    /// <summary>The root of the project on GitHub.</summary>
    public static Uri Repository { get; } = new("https://github.com/chakhdin/Coaxis");

    /// <summary>What the app is for.</summary>
    public static string Purpose => Texts.Get("AboutPurpose");

    /// <summary>That the project is open source.</summary>
    public static string OpenSource => Texts.Get("AboutOpenSource");

    /// <summary>Whose work the app is.</summary>
    public static string Copyright => Texts.Get("AboutCopyright");

    /// <summary>What to know before opening a link at night.</summary>
    public static string NightNote => Texts.Get("AboutNightNote");

    /// <summary>The app's documents and source code.</summary>
    public static IReadOnlyList<AboutLink> Links { get; } = new AboutLink[]
    {
        new(Texts.Get("AboutReadMe"), ProjectFile("README.md")),
        new(Texts.Get("AboutPrivacyPolicy"), ProjectFile("PRIVACY.md")),
        new(Texts.Get("AboutSourceCode"), Repository),
        new(Texts.Get("AboutLicense"), ProjectFile("LICENSE")),
    };

    /// <summary>Software in the Windows app that others made.</summary>
    public static IReadOnlyList<AboutCredit> Software { get; } = new AboutCredit[]
    {
        new(Texts.Get("AboutBuddyName"), Texts.Get("AboutBuddyUse"), Texts.Get("AboutBuddyNotice"),
            new("https://github.com/dewmercer/CollimationBuddy"),
            new(Texts.Get("AboutMitLicense"), new("https://github.com/dewmercer/CollimationBuddy/blob/main/LICENSE"))),
        new(Texts.Get("AboutDotNetName"), Texts.Get("AboutDotNetUse"), Texts.Get("AboutDotNetNotice"),
            new("https://github.com/dotnet/runtime"),
            new(Texts.Get("AboutMitLicense"), new("https://github.com/dotnet/runtime/blob/main/LICENSE.TXT"))),
        new(Texts.Get("AboutToolkitName"), Texts.Get("AboutToolkitUse"),
            Texts.Get("AboutDotNetNotice"),
            new("https://github.com/CommunityToolkit/dotnet"),
            new(Texts.Get("AboutMitLicense"), new("https://github.com/CommunityToolkit/dotnet/blob/main/License.md"))),
        new(Texts.Get("AboutWindowsAppSdkName"), Texts.Get("AboutWindowsAppSdkUse"), Texts.Get("AboutWindowsAppSdkNotice"),
            new("https://github.com/microsoft/WindowsAppSDK"),
            new(Texts.Get("AboutMicrosoftLicense"), new("https://www.nuget.org/packages/Microsoft.WindowsAppSDK/1.8.260921001/License"))),
        new(Texts.Get("AboutZwoName"), Texts.Get("AboutZwoUse"),
            Texts.Get("AboutZwoNotice"), new("https://www.zwoastro.com"),
            new(Texts.Get("AboutMitLicense"), ProjectFile("Vendor/ZWO/LICENSE.txt"))),
    };

    /// <summary>Data that others made.</summary>
    public static IReadOnlyList<AboutCredit> Data { get; } = new AboutCredit[]
    {
        new(Texts.Get("AboutHipparcosName"),
            Texts.Get("AboutHipparcosUse"),
            Texts.Get("AboutHipparcosNotice"), new("https://www.cosmos.esa.int/web/hipparcos"), null),
    };

    /// <summary>The page of a file in the project.</summary>
    /// <param name="path">The file's path from the root of the project, with no spaces.</param>
    /// <returns>The address of its newest version on GitHub.</returns>
    private static Uri ProjectFile(string path) => new($"{Repository}/blob/main/{path}");
}
