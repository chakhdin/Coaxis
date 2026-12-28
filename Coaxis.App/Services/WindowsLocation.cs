// Coaxis.App/Services/WindowsLocation.cs
// Purpose:
//   Asks Windows where the PC is, for the star positions.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Windows.Devices.Geolocation;

namespace Coaxis.App.Services;

/// <summary>The PC's location from Windows.</summary>
internal sealed class WindowsLocation : ILocationProvider
{
    /// <summary>Shown when Windows does not allow it.</summary>
    private static string Refused => Texts.Get("LocationRefused");

    /// <summary>Shown when Windows does not know.</summary>
    private static string Unknown => Texts.Get("LocationUnknown");

    /// <inheritdoc/>
    public async Task<(GeoLocation? Location, string? Problem)> RequestAsync(CancellationToken cancellationToken)
    {
        if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed) return (null, Refused);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var locator = new Geolocator { DesiredAccuracyInMeters = 1000 };
            Geoposition found = await locator.GetGeopositionAsync(TimeSpan.FromHours(1), TimeSpan.FromSeconds(20)).AsTask(cancellationToken);
            BasicGeoposition at = found.Coordinate.Point.Position;
            return (new GeoLocation(at.Latitude, at.Longitude), null);
        }
        catch (UnauthorizedAccessException) { return (null, Refused); }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException)) { return (null, Unknown); }
    }
}
