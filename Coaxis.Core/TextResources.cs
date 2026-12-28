// Coaxis.Core/TextResources.cs
// Purpose:
//   Reads the texts that the user sees from a project's Texts.resx.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Resources;

namespace Coaxis.Core;

/// <summary>The texts of one project. Each project has a <c>Texts</c> class that holds one.</summary>
/// <param name="owner">The project's <c>Texts</c> class; Texts.resx is beside it.</param>
public sealed class TextResources(Type owner)
{
    /// <summary>Texts.resx, in the language of the thread's UI culture, or in English when that is not there.</summary>
    private readonly ResourceManager resources = new(owner);

    /// <summary>A text as it is.</summary>
    /// <param name="key">Its key.</param>
    /// <returns>The text; the key itself when there is none, so that a mistake never stops the app.</returns>
    public string Get(string key) => resources.GetString(key) ?? key;

    /// <summary>A text with its placeholders filled in. Numbers look the same in every language.</summary>
    /// <param name="key">Its key.</param>
    /// <param name="values">What replaces {0}, {1} and so on.</param>
    /// <returns>The text.</returns>
    public string Format(string key, params object?[] values) => string.Format(CultureInfo.InvariantCulture, Get(key), values);
}
