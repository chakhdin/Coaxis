// Coaxis.Core/MountChoice.cs
// Purpose:
//   The mount the user picked: an ASCOM driver on this PC or a telescope of an Alpaca server.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Coaxis.Core;

/// <summary>How a mount is reached.</summary>
[JsonConverter(typeof(RawValueEnumConverter<MountDriverKind>))]
public enum MountDriverKind
{
    /// <summary>An ASCOM driver installed on this PC.</summary>
    Ascom,

    /// <summary>A telescope of an Alpaca server on the network.</summary>
    Alpaca,
}

/// <summary>A mount that can be connected.</summary>
/// <param name="Kind">How it is reached.</param>
/// <param name="Address">The ASCOM driver's ProgID, or the Alpaca server's root such as <c>http://192.168.1.89:11111</c>.</param>
/// <param name="Number">The device's number on the Alpaca server; 0 for ASCOM.</param>
/// <param name="Name">What the user sees.</param>
/// <param name="UsesPulseGuiding">The user chose pulse guiding for it.</param>
public sealed record MountChoice(MountDriverKind Kind, string Address, int Number, string Name, bool UsesPulseGuiding = false)
{
    /// <summary>Whether this is the same mount as another, whatever was chosen for it.</summary>
    /// <param name="other">The other, or null.</param>
    /// <returns>True when it is reached in the same way.</returns>
    public bool IsSameMount(MountChoice? other) => other is not null && Kind == other.Kind && Number == other.Number
        && string.Equals(Address, other.Address, StringComparison.OrdinalIgnoreCase);

    /// <summary>Makes the controller for the mount; it connects later.</summary>
    /// <returns>The controller.</returns>
    public IMountController CreateController() => new AscomMount(OpenAsync);

    /// <summary>Opens the driver.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The device, not yet connected to the mount.</returns>
    /// <exception cref="AscomException">When there is no such driver.</exception>
    private Task<IAscomDevice> OpenAsync(CancellationToken cancellationToken)
    {
        if (Kind == MountDriverKind.Ascom)
        {
            return OperatingSystem.IsWindows() ? ComDevice.OpenAsync(Address, cancellationToken)
                : Task.FromException<IAscomDevice>(new AscomException(AscomErrorKind.Unreachable, Texts.Get("AscomMissing")));
        }
        return Uri.TryCreate(Address, UriKind.Absolute, out Uri? server)
            ? Task.FromResult<IAscomDevice>(new AlpacaDevice(AlpacaDevice.SharedClient, server, "telescope", Number))
            : Task.FromException<IAscomDevice>(new AscomException(AscomErrorKind.Unreachable, Texts.Get("AlpacaBadAddress")));
    }
}
