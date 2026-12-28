// Coaxis.Core/BrightStars.cs
// Purpose:
//   The bright single stars used for collimating (port of BrightStars.swift): CatalogStar and the
//   catalogue. The table was copied mechanically from the Swift file (same rows, order and values; the
//   commit message records how) and the sky parity test checks every row against Swift. Positions and
//   magnitudes are those of the Hipparcos Catalogue (ESA, 1997, SP-1200; VizieR I/239), as the Swift file
//   explains. The app credits it in its About box.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>A catalogue star: J2000 position (degrees) and visual magnitude.</summary>
public sealed record CatalogStar
{
    /// <summary>Creates a star from sexagesimal coordinates, as the Swift initialiser does.</summary>
    /// <param name="name">Star name; unique in the catalogue.</param>
    /// <param name="constellation">Constellation name.</param>
    /// <param name="raHours">Right ascension hours, 0 to 24.</param>
    /// <param name="raMinutes">Right ascension minutes, 0 to 60.</param>
    /// <param name="raSeconds">Right ascension seconds, 0 to 60.</param>
    /// <param name="decSign">+1 for north, -1 for south.</param>
    /// <param name="decDegrees">Declination degrees, 0 to 90.</param>
    /// <param name="decMinutes">Declination arcminutes, 0 to 60.</param>
    /// <param name="decSeconds">Declination arcseconds, 0 to 60.</param>
    /// <param name="mag">Visual magnitude.</param>
    /// <param name="note">Shown with the suggestion; null for none.</param>
    internal CatalogStar(string name, string constellation, double raHours, double raMinutes, double raSeconds,
        double decSign, double decDegrees, double decMinutes, double decSeconds, double mag, string? note = null)
    {
        Name = name;
        Constellation = constellation;
        Ra = (raHours + raMinutes / 60 + raSeconds / 3600) * 15;
        Dec = decSign * (decDegrees + decMinutes / 60 + decSeconds / 3600);
        Magnitude = mag;
        Note = note;
    }

    /// <summary>Star name.</summary>
    public string Name { get; }

    /// <summary>Constellation name.</summary>
    public string Constellation { get; }

    /// <summary>J2000 right ascension, degrees, 0 to 360.</summary>
    public double Ra { get; }

    /// <summary>J2000 declination, degrees, -90 to 90.</summary>
    public double Dec { get; }

    /// <summary>Visual magnitude.</summary>
    public double Magnitude { get; }

    /// <summary>Shown with the suggestion; null for none.</summary>
    public string? Note { get; }

    /// <summary>Identity: the name.</summary>
    [JsonIgnore]
    public string Id => Name;
}

/// <summary>
/// Bright single stars for collimating, all over the sky. Close doubles (Castor, Mizar, Albireo...)
/// and strongly variable stars (Algol, Mira...) are left out: their rings would overlap or fade.
/// J2000 positions; the app precesses them to today.
/// </summary>
public static class BrightStars
{
    /// <summary>Every catalogue star, brightest-first order not implied: north to south by declination, as in Swift. Read-only.</summary>
    public static IReadOnlyList<CatalogStar> All { get; } = new List<CatalogStar>
    {
        new(Texts.Get("StarPolaris"), Texts.Get("ConstellationUrsaMinor"), 2, 31, 49.1, 1, 89, 15, 51, mag: 2.0, note: Texts.Get("StarNotePolaris")),
        new(Texts.Get("StarKochab"), Texts.Get("ConstellationUrsaMinor"), 14, 50, 42.3, 1, 74, 9, 20, mag: 2.1),
        new(Texts.Get("StarDubhe"), Texts.Get("ConstellationUrsaMajor"), 11, 3, 43.7, 1, 61, 45, 4, mag: 1.8),
        new(Texts.Get("StarMerak"), Texts.Get("ConstellationUrsaMajor"), 11, 1, 50.5, 1, 56, 22, 57, mag: 2.3),
        new(Texts.Get("StarAlioth"), Texts.Get("ConstellationUrsaMajor"), 12, 54, 1.7, 1, 55, 57, 35, mag: 1.8),
        new(Texts.Get("StarAlkaid"), Texts.Get("ConstellationUrsaMajor"), 13, 47, 32.4, 1, 49, 18, 48, mag: 1.9),
        new(Texts.Get("StarSchedar"), Texts.Get("ConstellationCassiopeia"), 0, 40, 30.4, 1, 56, 32, 14, mag: 2.2),
        new(Texts.Get("StarCaph"), Texts.Get("ConstellationCassiopeia"), 0, 9, 10.7, 1, 59, 8, 59, mag: 2.3),
        new(Texts.Get("StarAlderamin"), Texts.Get("ConstellationCepheus"), 21, 18, 34.8, 1, 62, 35, 8, mag: 2.5),
        new(Texts.Get("StarEltanin"), Texts.Get("ConstellationDraco"), 17, 56, 36.4, 1, 51, 29, 20, mag: 2.2),
        new(Texts.Get("StarMirfak"), Texts.Get("ConstellationPerseus"), 3, 24, 19.4, 1, 49, 51, 40, mag: 1.8),
        new(Texts.Get("StarCapella"), Texts.Get("ConstellationAuriga"), 5, 16, 41.4, 1, 45, 59, 53, mag: 0.1),
        new(Texts.Get("StarMenkalinan"), Texts.Get("ConstellationAuriga"), 5, 59, 31.7, 1, 44, 56, 51, mag: 1.9),
        new(Texts.Get("StarDeneb"), Texts.Get("ConstellationCygnus"), 20, 41, 25.9, 1, 45, 16, 49, mag: 1.3),
        new(Texts.Get("StarSadr"), Texts.Get("ConstellationCygnus"), 20, 22, 13.7, 1, 40, 15, 24, mag: 2.2),
        new(Texts.Get("StarVega"), Texts.Get("ConstellationLyra"), 18, 36, 56.3, 1, 38, 47, 1, mag: 0.0),
        new(Texts.Get("StarMirach"), Texts.Get("ConstellationAndromeda"), 1, 9, 43.9, 1, 35, 37, 14, mag: 2.1),
        new(Texts.Get("StarAlpheratz"), Texts.Get("ConstellationAndromeda"), 0, 8, 23.3, 1, 29, 5, 26, mag: 2.1),
        new(Texts.Get("StarPollux"), Texts.Get("ConstellationGemini"), 7, 45, 19.0, 1, 28, 1, 34, mag: 1.2),
        new(Texts.Get("StarElnath"), Texts.Get("ConstellationTaurus"), 5, 26, 17.5, 1, 28, 36, 27, mag: 1.7),
        new(Texts.Get("StarScheat"), Texts.Get("ConstellationPegasus"), 23, 3, 46.5, 1, 28, 4, 58, mag: 2.4),
        new(Texts.Get("StarAlphecca"), Texts.Get("ConstellationCoronaBorealis"), 15, 34, 41.3, 1, 26, 42, 53, mag: 2.2),
        new(Texts.Get("StarHamal"), Texts.Get("ConstellationAries"), 2, 7, 10.4, 1, 23, 27, 45, mag: 2.0),
        new(Texts.Get("StarKornephoros"), Texts.Get("ConstellationHercules"), 16, 30, 13.2, 1, 21, 29, 23, mag: 2.8),
        new(Texts.Get("StarArcturus"), Texts.Get("ConstellationBootes"), 14, 15, 39.7, 1, 19, 10, 57, mag: -0.1),
        new(Texts.Get("StarMuphrid"), Texts.Get("ConstellationBootes"), 13, 54, 41.1, 1, 18, 23, 52, mag: 2.7),
        new(Texts.Get("StarAldebaran"), Texts.Get("ConstellationTaurus"), 4, 35, 55.2, 1, 16, 30, 33, mag: 0.9),
        new(Texts.Get("StarMarkab"), Texts.Get("ConstellationPegasus"), 23, 4, 45.7, 1, 15, 12, 19, mag: 2.5),
        new(Texts.Get("StarDenebola"), Texts.Get("ConstellationLeo"), 11, 49, 3.6, 1, 14, 34, 19, mag: 2.1),
        new(Texts.Get("StarRasalhague"), Texts.Get("ConstellationOphiuchus"), 17, 34, 56.1, 1, 12, 33, 36, mag: 2.1),
        new(Texts.Get("StarRegulus"), Texts.Get("ConstellationLeo"), 10, 8, 22.3, 1, 11, 58, 2, mag: 1.4),
        new(Texts.Get("StarVindemiatrix"), Texts.Get("ConstellationVirgo"), 13, 2, 10.6, 1, 10, 57, 33, mag: 2.8),
        new(Texts.Get("StarEnif"), Texts.Get("ConstellationPegasus"), 21, 44, 11.2, 1, 9, 52, 30, mag: 2.4),
        new(Texts.Get("StarAltair"), Texts.Get("ConstellationAquila"), 19, 50, 47.0, 1, 8, 52, 6, mag: 0.8),
        new(Texts.Get("StarBetelgeuse"), Texts.Get("ConstellationOrion"), 5, 55, 10.3, 1, 7, 24, 25, mag: 0.5),
        new(Texts.Get("StarUnukalhai"), Texts.Get("ConstellationSerpens"), 15, 44, 16.1, 1, 6, 25, 32, mag: 2.6),
        new(Texts.Get("StarBellatrix"), Texts.Get("ConstellationOrion"), 5, 25, 7.9, 1, 6, 20, 59, mag: 1.6),
        new(Texts.Get("StarProcyon"), Texts.Get("ConstellationCanisMinor"), 7, 39, 18.1, 1, 5, 13, 30, mag: 0.4),
        new(Texts.Get("StarMenkar"), Texts.Get("ConstellationCetus"), 3, 2, 16.8, 1, 4, 5, 23, mag: 2.5),
        new(Texts.Get("StarAlnilam"), Texts.Get("ConstellationOrion"), 5, 36, 12.8, -1, 1, 12, 7, mag: 1.7),
        new(Texts.Get("StarRigel"), Texts.Get("ConstellationOrion"), 5, 14, 32.3, -1, 8, 12, 6, mag: 0.2),
        new(Texts.Get("StarAlphard"), Texts.Get("ConstellationHydra"), 9, 27, 35.2, -1, 8, 39, 31, mag: 2.0),
        new(Texts.Get("StarZubeneschamali"), Texts.Get("ConstellationLibra"), 15, 17, 0.4, -1, 9, 22, 59, mag: 2.6),
        new(Texts.Get("StarSpica"), Texts.Get("ConstellationVirgo"), 13, 25, 11.6, -1, 11, 9, 41, mag: 1.0),
        new(Texts.Get("StarSabik"), Texts.Get("ConstellationOphiuchus"), 17, 10, 22.7, -1, 15, 43, 30, mag: 2.4),
        new(Texts.Get("StarSirius"), Texts.Get("ConstellationCanisMajor"), 6, 45, 8.9, -1, 16, 42, 58, mag: -1.4),
        new(Texts.Get("StarDiphda"), Texts.Get("ConstellationCetus"), 0, 43, 35.4, -1, 17, 59, 12, mag: 2.0),
        new(Texts.Get("StarAntares"), Texts.Get("ConstellationScorpius"), 16, 29, 24.5, -1, 26, 25, 55, mag: 1.1),
        new(Texts.Get("StarNunki"), Texts.Get("ConstellationSagittarius"), 18, 55, 15.9, -1, 26, 17, 48, mag: 2.1),
        new(Texts.Get("StarFomalhaut"), Texts.Get("ConstellationPiscisAustrinus"), 22, 57, 39.0, -1, 29, 37, 20, mag: 1.2),
        new(Texts.Get("StarShaula"), Texts.Get("ConstellationScorpius"), 17, 33, 36.5, -1, 37, 6, 14, mag: 1.6),
        new(Texts.Get("StarAlnair"), Texts.Get("ConstellationGrus"), 22, 8, 14.0, -1, 46, 57, 40, mag: 1.7),
        new(Texts.Get("StarCanopus"), Texts.Get("ConstellationCarina"), 6, 23, 57.1, -1, 52, 41, 44, mag: -0.6),
        new(Texts.Get("StarPeacock"), Texts.Get("ConstellationPavo"), 20, 25, 38.9, -1, 56, 44, 6, mag: 1.9),
        new(Texts.Get("StarAchernar"), Texts.Get("ConstellationEridanus"), 1, 37, 42.8, -1, 57, 14, 12, mag: 0.5),
        new(Texts.Get("StarMimosa"), Texts.Get("ConstellationCrux"), 12, 47, 43.3, -1, 59, 41, 20, mag: 1.3),
        new(Texts.Get("StarHadar"), Texts.Get("ConstellationCentaurus"), 14, 3, 49.4, -1, 60, 22, 23, mag: 0.6),
    }.AsReadOnly();

    /// <summary>Finds a star by name.</summary>
    /// <param name="name">The exact name, for example "Vega".</param>
    /// <returns>The first star with that name, or null when there is none (or <paramref name="name"/> is null).</returns>
    public static CatalogStar? Named(string name) => All.FirstOrDefault(s => s.Name == name);
}
