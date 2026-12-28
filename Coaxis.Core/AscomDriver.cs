// Coaxis.Core/AscomDriver.cs
// Purpose:
//   Opens the driver of a device the user picked, on this PC or on an Alpaca server.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>How a device is reached.</summary>
[JsonConverter(typeof(RawValueEnumConverter<DriverKind>))]
public enum DriverKind
{
    /// <summary>An ASCOM driver installed on this PC.</summary>
    Ascom,

    /// <summary>A device of an Alpaca server on the network.</summary>
    Alpaca,
}

/// <summary>Opens drivers.</summary>
public static class AscomDriver
{
    /// <summary>Opens a driver.</summary>
    /// <param name="kind">How the device is reached.</param>
    /// <param name="address">The ASCOM driver's ProgID, or the Alpaca server's root.</param>
    /// <param name="number">The device's number on the Alpaca server.</param>
    /// <param name="deviceType">Alpaca's name for the type of device, in lower case, such as <c>telescope</c>.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The driver, not yet connected to its device.</returns>
    /// <exception cref="AscomException">When there is no such driver.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public static Task<IAscomDevice> OpenAsync(DriverKind kind, string address, int number, string deviceType, CancellationToken cancellationToken)
    {
        if (kind == DriverKind.Ascom)
        {
            return OperatingSystem.IsWindows() ? ComDevice.OpenAsync(address, cancellationToken)
                : Task.FromException<IAscomDevice>(new AscomException(AscomErrorKind.Unreachable, Texts.Get("AscomMissing")));
        }
        return Uri.TryCreate(address, UriKind.Absolute, out Uri? server)
            ? Task.FromResult<IAscomDevice>(new AlpacaDevice(AlpacaDevice.SharedClient, server, deviceType, number))
            : Task.FromException<IAscomDevice>(new AscomException(AscomErrorKind.Unreachable, Texts.Get("AlpacaBadAddress")));
    }
}
