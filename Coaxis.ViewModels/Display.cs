// Coaxis.ViewModels/Display.cs
// Purpose:
//   Numbers and log lines as the panels show them.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Globalization;
using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <summary>Formats values for the screen: numbers the same everywhere, and a dash for one that is not a number.</summary>
public static class Display
{
    /// <summary>Shown for a value that is not a finite number.</summary>
    public const string None = "–";

    /// <summary>An error as a percentage, "3.4%".</summary>
    /// <param name="error">A fraction.</param>
    /// <returns>The text.</returns>
    public static string Percent(double error) => Number(error * 100, 1, Texts.Get("Percent"));

    /// <summary>The measurement as the readout shows it: a percentage in Coarse, a plain number in Fine.</summary>
    /// <param name="mode">The mode it was measured in.</param>
    /// <param name="error">The error.</param>
    /// <returns>The text.</returns>
    public static string Reading(AnalysisMode mode, double error) => mode == AnalysisMode.Coarse ? Percent(error) : Number(error, 3);

    /// <summary>A value and how far it can be from the truth.</summary>
    /// <param name="value">The value, as text.</param>
    /// <param name="uncertainty">Its uncertainty, as text; null when it is not known.</param>
    /// <returns>"3.4% ± 0.5%", or the value alone.</returns>
    public static string WithUncertainty(string value, string? uncertainty) =>
        uncertainty is null ? value : Texts.Format("ReadingWithUncertainty", value, uncertainty);

    /// <summary>An exposure time, "0.5 s" or "1/30 s".</summary>
    /// <param name="seconds">The time.</param>
    /// <returns>The text.</returns>
    public static string Exposure(double seconds)
    {
        if (!(seconds > 0) || !double.IsFinite(1 / seconds)) return None;
        return seconds >= 0.3 ? Number(seconds, 1, Texts.Get("ExposureSeconds"))
            : Number(Math.Round(1 / seconds, MidpointRounding.AwayFromZero), 0, Texts.Get("ExposureFraction"));
    }

    /// <summary>A length of time in whole minutes, at least one.</summary>
    /// <param name="seconds">The time.</param>
    /// <returns>"12 min".</returns>
    public static string Minutes(double seconds) =>
        double.IsFinite(seconds) ? Number(Math.Max(1, Math.Round(seconds / 60, MidpointRounding.AwayFromZero)), 0, Texts.Get("Minutes")) : None;

    /// <summary>A line of the mount's protocol log, with its local time.</summary>
    /// <param name="entry">The line.</param>
    /// <returns>"21:05:09 → text".</returns>
    public static string LogLine(MountLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string mark = entry.Kind switch
        {
            MountLogEntry.LineKind.Sent => "→",
            MountLogEntry.LineKind.Received => "←",
            MountLogEntry.LineKind.Echo => "↺",
            MountLogEntry.LineKind.Error => "!",
            _ => "•",
        };
        return $"{entry.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {mark} {entry.Text}";
    }

    /// <summary>A number with a fixed count of decimals.</summary>
    /// <param name="value">The number.</param>
    /// <param name="decimals">Decimals.</param>
    /// <param name="format">The text around it, with {0} for the number; null for the number alone.</param>
    /// <returns>The text; a dash alone when the value is not finite.</returns>
    internal static string Number(double value, int decimals, string? format = null) =>
        double.IsFinite(value) ? string.Format(CultureInfo.InvariantCulture, format ?? "{0}", value.ToString("F" + decimals, CultureInfo.InvariantCulture)) : None;
}
