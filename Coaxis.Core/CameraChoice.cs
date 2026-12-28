// Coaxis.Core/CameraChoice.cs
// Purpose:
//   The camera the user picked: an ASCOM driver on this PC or a camera of an Alpaca server.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>A camera that is used through its ASCOM or Alpaca driver.</summary>
/// <param name="Kind">How it is reached.</param>
/// <param name="Address">The ASCOM driver's ProgID, or the Alpaca server's root such as <c>http://192.168.1.89:11111</c>.</param>
/// <param name="Number">The device's number on the Alpaca server; 0 for ASCOM.</param>
/// <param name="Name">What the user sees.</param>
public sealed record CameraChoice(DriverKind Kind, string Address, int Number, string Name)
{
    /// <summary>Whether this is the same camera as another, whatever its name.</summary>
    /// <param name="other">The other, or null.</param>
    /// <returns>True when it is reached in the same way.</returns>
    public bool IsSameCamera(CameraChoice? other) => other is not null && Kind == other.Kind && Number == other.Number
        && string.Equals(Address, other.Address, StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens the driver.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The device, not yet connected to the camera.</returns>
    /// <exception cref="AscomException">When there is no such driver.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public Task<IAscomDevice> OpenAsync(CancellationToken cancellationToken) => AscomDriver.OpenAsync(Kind, Address, Number, "camera", cancellationToken);
}
