// Coaxis.Core/FieldExposureAssistant.cs
// Purpose:
//   Chooses exposure and gain so that as many field stars as possible can be measured.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>
/// Chooses the exposure for the field stars, picture by picture. They differ in brightness and are fainter than the centre star, which
/// may become saturated: the other steps measure that one, with an exposure of their own.
/// </summary>
public sealed class FieldExposureAssistant
{
    /// <summary>The longest exposure that is chosen, seconds, so that a new picture still comes every few seconds. It also evens out the seeing.</summary>
    public const double LongestExposure = 2;

    /// <summary>The brightness wanted for the brightest star that is to be used, 8-bit levels above the sky. Parts of a ring are brighter than its level.</summary>
    private const double WantedLevel = 180;

    /// <summary>The brightness from which on more light hardly makes a measurement better, 8-bit levels.</summary>
    private const double GoodLevel = 60;

    /// <summary>The least brightness that counts as measurable when an exposure is weighed, 8-bit levels.</summary>
    private const double LeastLevel = 18;

    /// <summary>The change that is not worth making.</summary>
    private const double Deadband = 0.2;

    /// <summary>How many times brighter or darker each step of a search is: less than the range in which a star can be measured.</summary>
    private const double SearchStep = 4;

    /// <summary>Changes in a row that are made for the best exposure, once there are enough stars.</summary>
    private const int MostChanges = 6;

    /// <summary>Pictures for which the exposure stays after a search or too many changes. Then the field may be another one.</summary>
    private const int Rest = 10;

    /// <summary>How exposure and gain are weighed.</summary>
    private static readonly ExposureAssistant.Configuration Weights = new() { MaxExposure = LongestExposure };

    /// <summary>Changes since the exposure was last right.</summary>
    private int changes;

    /// <summary>Pictures for which the exposure still stays.</summary>
    private int resting;

    /// <summary>The settings with the most field stars in the search under way, and their number; null without a search.</summary>
    private (CameraSettings Settings, int Stars)? best;

    /// <summary>Whether the search has turned to longer exposures.</summary>
    private bool searchesLonger;

    /// <summary>Starts over, for another field or telescope.</summary>
    public void Reset()
    {
        changes = resting = 0;
        EndSearch();
    }

    /// <summary>Suggests settings for the next picture.</summary>
    /// <param name="used">The settings of the last one.</param>
    /// <param name="caps">What the camera supports.</param>
    /// <param name="reading">The stars in the last one.</param>
    /// <returns>New settings, or null when they are right or nothing better can be found.</returns>
    public CameraSettings? Suggest(CameraSettings used, CameraCapabilities caps, FieldReading reading)
    {
        ArgumentNullException.ThrowIfNull(used);
        ArgumentNullException.ThrowIfNull(caps);
        ArgumentNullException.ThrowIfNull(reading);
        if (!caps.ManualExposure) return null;
        // The first picture has the exposure of the live star, and the user may have chosen a longer one before.
        if (used.ExposureDuration > LongestExposure && ExposureAssistant.Scaled(used, caps, 1, Weights) is var shorter && shorter != used) return shorter;
        if (resting > 0)
        {
            resting--;
            return null;
        }
        if (reading.FieldStars.Count < FieldReading.FewestStars) return Search(used, caps, reading);
        EndSearch();
        double factor = BestFactor(reading);
        CameraSettings next = Math.Abs(factor - 1) <= Deadband ? used : ExposureAssistant.Scaled(used, caps, factor, Weights);
        bool changesNow = next != used && changes < MostChanges;
        if (next != used && !changesNow) resting = Rest;
        changes = changesNow ? changes + 1 : 0;
        return changesNow ? next : null;
    }

    /// <summary>
    /// Looks for an exposure with enough field stars: shorter ones while stars are saturated, then longer ones up to the longest.
    /// Without success, the exposure that showed the most is used.
    /// </summary>
    /// <param name="used">The settings of the last picture.</param>
    /// <param name="caps">What the camera supports.</param>
    /// <param name="reading">The stars in it.</param>
    /// <returns>The next settings, or null when the search ends with those in use.</returns>
    private CameraSettings? Search(CameraSettings used, CameraCapabilities caps, FieldReading reading)
    {
        if (best is not { Stars: var most } || reading.FieldStars.Count > most) best = (used, reading.FieldStars.Count);
        searchesLonger |= !reading.All.Any(s => s.Problem == FieldStarProblem.Saturated && reading.IsFieldStar(s));
        CameraSettings next = searchesLonger ? used : ExposureAssistant.Scaled(used, caps, 1 / SearchStep, Weights);
        if (next == used)
        {
            searchesLonger = true;
            next = ExposureAssistant.Scaled(used, caps, SearchStep, Weights);
        }
        if (next != used) return next;
        next = best.Value.Settings;
        EndSearch();
        resting = Rest;
        return next == used ? null : next;
    }

    /// <summary>Forgets the search.</summary>
    private void EndSearch() => (best, searchesLonger) = (null, false);

    /// <summary>
    /// How many times brighter the next picture should be. With one star as the brightest that is used, those brighter than it
    /// are lost, and those too faint do not count.
    /// </summary>
    /// <param name="reading">The stars in the last one.</param>
    /// <returns>The factor.</returns>
    private static double BestFactor(FieldReading reading)
    {
        double[] levels = reading.All.Where(s => reading.IsFieldStar(s) && s.Problem is (FieldStarProblem.None or FieldStarProblem.Faint)).Select(s => Math.Max(s.Level, 1)).ToArray();
        double brightestUsed = levels.OrderDescending().MaxBy(brightest => levels.Where(l => l <= brightest).OrderDescending().Take(FieldReading.WantedStars)
            .Select(l => l * WantedLevel / brightest).Where(l => l >= LeastLevel).Sum(l => Math.Min(1, l / GoodLevel)));
        return Math.Clamp(WantedLevel / brightestUsed, 1 / SearchStep, SearchStep);
    }
}
