// Coaxis.Core/Focuser.cs
// Purpose:
//   What the app needs from a motor focuser, and the focuser the user picked.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>What a connected focuser says about itself.</summary>
/// <param name="Name">Its name; may be empty.</param>
/// <param name="Limit">The highest position the driver allows; the lowest is 0. Null when the focuser does not know its position.</param>
/// <param name="LargestMove">The most steps in one move; 1 or more.</param>
/// <param name="CanHalt">Whether the driver can stop a move.</param>
public sealed record FocuserInfo(string Name, int? Limit, int LargestMove, bool CanHalt);

/// <summary>Where a focuser is.</summary>
/// <param name="Position">Steps; higher is further out. Counted by the app from 0 when the focuser does not know its position.</param>
/// <param name="IsMoving">Whether it moves.</param>
public readonly record struct FocuserReading(int Position, bool IsMoving);

/// <summary>
/// A motor focuser. Every method but <see cref="DisconnectAsync"/> fails with <see cref="AscomException"/>, or
/// <see cref="OperationCanceledException"/> when cancelled. Safe from any thread.
/// </summary>
public interface IFocuser
{
    /// <summary>Connects.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>What the focuser says about itself.</returns>
    Task<FocuserInfo> ConnectAsync(CancellationToken cancellationToken);

    /// <summary>Reads where the focuser is.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The reading.</returns>
    Task<FocuserReading> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Starts a move.</summary>
    /// <param name="position">Where to, within the limits.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the driver accepted it; some drivers accept it only when the move is over.</returns>
    Task MoveAsync(int position, CancellationToken cancellationToken);

    /// <summary>Stops a move at once. A driver that accepts a move only when it is over may answer no sooner than that.</summary>
    /// <returns>A task that completes when the driver accepted it.</returns>
    Task HaltAsync();

    /// <summary>Disconnects. Does not stop a move. Never fails.</summary>
    /// <returns>A task that completes when the driver was let go.</returns>
    Task DisconnectAsync();
}

/// <summary>A focuser that can be connected.</summary>
/// <param name="Kind">How it is reached.</param>
/// <param name="Address">The ASCOM driver's ProgID, or the Alpaca server's root such as <c>http://192.168.1.89:11111</c>.</param>
/// <param name="Number">The device's number on the Alpaca server; 0 for ASCOM.</param>
/// <param name="Name">What the user sees.</param>
public sealed record FocuserChoice(DriverKind Kind, string Address, int Number, string Name)
{
    /// <summary>Whether this is the same focuser as another, whatever its name.</summary>
    /// <param name="other">The other, or null.</param>
    /// <returns>True when it is reached in the same way.</returns>
    public bool IsSameFocuser(FocuserChoice? other) => other is not null && Kind == other.Kind && Number == other.Number
        && string.Equals(Address, other.Address, StringComparison.OrdinalIgnoreCase);

    /// <summary>Makes the focuser; it connects later.</summary>
    /// <returns>The focuser.</returns>
    public IFocuser CreateFocuser() => new AscomFocuser(token => AscomDriver.OpenAsync(Kind, Address, Number, "focuser", token));
}
