// Coaxis.App/Views/ResourceText.cs
// Purpose:
//   Shows a text from Texts.resx in XAML.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Microsoft.UI.Xaml.Markup;

namespace Coaxis.App.Views;

/// <summary>A text from this project's Texts.resx: <c>Text="{local:ResourceText Key=MountConnect}"</c>. Also works inside a DataTemplate.</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed class ResourceText : MarkupExtension
{
    /// <summary>The key of the text.</summary>
    public string Key { get; set; } = "";

    /// <inheritdoc/>
    protected override object ProvideValue() => Texts.Get(Key);
}
