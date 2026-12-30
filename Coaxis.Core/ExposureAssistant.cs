// Coaxis.Core/ExposureAssistant.cs
// Purpose:
//   Chooses exposure and ISO so the ring is bright but not clipped (port of ExposureAssistant.swift).
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>Adjusts exposure and ISO so the ring is bright but not clipped.</summary>
public static class ExposureAssistant
{
    /// <summary>Tuning values for <see cref="Suggest"/>.</summary>
    public sealed record Configuration
    {
        /// <summary>Desired brightest-ring level (8-bit, 0 to 255). Default 200.</summary>
        public double TargetPeak { get; init; } = 200;

        /// <summary>Relative band around the target inside which nothing changes. Default 0.15.</summary>
        public double Deadband { get; init; } = 0.15;

        /// <summary>Longest exposure the assistant will choose, seconds (keeps the view responsive). Default 0.25.</summary>
        public double MaxExposure { get; init; } = 0.25;

        /// <summary>ISO the assistant falls back to before shortening exposure. Default 200.</summary>
        public double PreferredIso { get; init; } = 200;
    }

    /// <summary>Suggests new settings.</summary>
    /// <param name="current">The settings in use.</param>
    /// <param name="caps">What the camera supports.</param>
    /// <param name="result">The latest analysis.</param>
    /// <param name="configuration">Tuning values; null for the defaults.</param>
    /// <returns>New settings, or null when the current exposure is fine.</returns>
    public static CameraSettings? Suggest(
        CameraSettings current, CameraCapabilities caps, AnalysisResult result, Configuration? configuration = null)
    {
        var cfg = configuration ?? new Configuration();
        double factor;
        if (result.Quality.HasFlag(AnalysisQuality.NoStar))
        {
            factor = 1.5; // Star may be too faint to detect; brighten gradually.
        }
        else if (result.Quality.HasFlag(AnalysisQuality.Saturated) || result.Peak >= 250)
        {
            factor = 0.6;
        }
        else
        {
            double signal = Math.Max(result.Peak - result.Background, 1);
            double raw = (cfg.TargetPeak - result.Background) / signal;
            if (!(Math.Abs(raw - 1) > cfg.Deadband)) return null;
            factor = new ClosedRange(0.5, 2).Clamp(raw);
        }
        var s = Scaled(current, caps, factor, cfg);
        return s == current ? null : s;
    }

    /// <summary>Makes the picture brighter or darker.</summary>
    /// <param name="current">The settings in use.</param>
    /// <param name="caps">What the camera supports.</param>
    /// <param name="factor">How many times brighter; positive.</param>
    /// <param name="cfg">Tuning values.</param>
    /// <returns>The settings that come nearest to it.</returns>
    internal static CameraSettings Scaled(CameraSettings current, CameraCapabilities caps, double factor, Configuration cfg)
    {
        var s = current;
        double maxExp = Math.Min(cfg.MaxExposure, caps.ExposureRange.Upper);
        double preferredIso = Math.Max(cfg.PreferredIso, caps.IsoRange.Lower);
        if (factor > 1)
        {
            // Longer exposure first (less noise), then ISO.
            double exp = Math.Min(s.ExposureDuration * factor, maxExp);
            double remaining = factor / (exp / s.ExposureDuration);
            s = s with { ExposureDuration = exp, Iso = caps.IsoRange.Clamp(s.Iso * remaining) };
        }
        else
        {
            // Lower ISO first, down to the preferred value, then shorter exposure.
            double iso = Math.Max(s.Iso * factor, Math.Min(preferredIso, s.Iso));
            double remaining = factor / (iso / s.Iso);
            // Swift builds the range lower...maxExp and would trap if maxExp < lower; clamp defensively instead.
            double exp = Math.Min(Math.Max(s.ExposureDuration * remaining, caps.ExposureRange.Lower), maxExp);
            s = s with { Iso = iso, ExposureDuration = exp };
        }
        s = caps.Clamped(s);
        if (caps.IsoSteps is { Count: > 0 } steps) s = OnStep(s, steps, new ClosedRange(Math.Min(caps.ExposureRange.Lower, maxExp), maxExp));
        return s;
    }

    /// <summary>
    /// Chooses an ISO that the camera has, and an exposure that gives the same brightness with it. Without that, steps that
    /// are far apart would make the picture too bright and too dark in turn.
    /// </summary>
    /// <param name="wanted">The settings, with any ISO.</param>
    /// <param name="steps">The camera's ISOs, lowest first; at least one.</param>
    /// <param name="exposures">The exposures allowed, seconds.</param>
    /// <returns>Settings with one of the ISOs.</returns>
    private static CameraSettings OnStep(CameraSettings wanted, IReadOnlyList<double> steps, ClosedRange exposures)
    {
        if (steps.Contains(wanted.Iso)) return wanted;
        double light = wanted.ExposureDuration * wanted.Iso;
        // The next ISO up, because the exposure may already be the longest; a lower one when that needs too short an exposure.
        int i = 0;
        while (i < steps.Count - 1 && steps[i] < wanted.Iso) i++;
        while (i > 0 && light / steps[i] < exposures.Lower) i--;
        return wanted with { Iso = steps[i], ExposureDuration = exposures.Clamp(light / steps[i]) };
    }
}
