// Coaxis.Core/Texts.cs
// Purpose:
//   The texts of the analysis, guidance, mount and star guide; they are in Texts.resx.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>Gives the texts in this project's Texts.resx. Always pass the key as a literal: a test looks for it.</summary>
internal static class Texts
{
    /// <summary>Texts.resx.</summary>
    private static readonly TextResources Resources = new(typeof(Texts));

    /// <inheritdoc cref="TextResources.Get"/>
    internal static string Get(string key) => Resources.Get(key);

    /// <inheritdoc cref="TextResources.Format"/>
    internal static string Format(string key, params object?[] values) => Resources.Format(key, values);
}
