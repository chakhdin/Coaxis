// Coaxis.Core/AscomDevice.cs
// Purpose:
//   What the app needs from any ASCOM device: read a property, set one, call a method. AlpacaDevice does it over the
//   network and ComDevice through Windows' COM; both use the same member names. Tests use a fake.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>The kinds of failure of an ASCOM device that the app tells apart.</summary>
public enum AscomErrorKind
{
    /// <summary>The device refused, or failed for a reason of its own.</summary>
    Refused,

    /// <summary>The driver does not have this property or method.</summary>
    NotImplemented,

    /// <summary>The driver says that the device is not connected.</summary>
    NotConnected,

    /// <summary>The device is parked.</summary>
    Parked,

    /// <summary>The driver or the network cannot be reached.</summary>
    Unreachable,
}

/// <summary>A failure reported by an ASCOM device or on the way to it.</summary>
/// <param name="kind">The kind.</param>
/// <param name="message">What to tell the user; usually the driver's own words.</param>
public sealed class AscomException(AscomErrorKind kind, string message) : Exception(message)
{
    /// <summary>The kind.</summary>
    public AscomErrorKind Kind { get; } = kind;

    /// <summary>Whether the connection is gone, so that only connecting again can help.</summary>
    public bool IsLoss => Kind is AscomErrorKind.NotConnected or AscomErrorKind.Unreachable;

    /// <summary>Makes the error for an ASCOM error number.</summary>
    /// <param name="number">Alpaca's number, or a COM error code, whose last three hexadecimal digits are the same.</param>
    /// <param name="message">The driver's message; may be empty.</param>
    /// <returns>The error.</returns>
    public static AscomException FromNumber(int number, string? message)
    {
        AscomErrorKind kind = (number & 0xFFF) switch
        {
            0x400 or 0x40C => AscomErrorKind.NotImplemented,
            0x407 => AscomErrorKind.NotConnected,
            0x408 => AscomErrorKind.Parked,
            _ => AscomErrorKind.Refused,
        };
        return new(kind, string.IsNullOrWhiteSpace(message) ? Texts.Format("AscomErrorNumber", number.ToString("X")) : message.Trim());
    }
}

/// <summary>A range of speeds at which a driver can turn an axis; a single speed when both ends are equal.</summary>
/// <param name="Minimum">Degrees per second, 0 or more.</param>
/// <param name="Maximum">Degrees per second, at least <paramref name="Minimum"/>.</param>
public readonly record struct AxisRate(double Minimum, double Maximum);

/// <summary>
/// A connection to one ASCOM device. Members have their names from the ASCOM interfaces, such as <c>CanMoveAxis</c>. Safe
/// from any thread. Every method fails with <see cref="AscomException"/>, or <see cref="OperationCanceledException"/> when
/// cancelled; a request that was sent may still be carried out after it was cancelled.
/// </summary>
public interface IAscomDevice : IDisposable
{
    /// <summary>Reads a property, or calls a method that gives a value.</summary>
    /// <typeparam name="T">bool, int, double, string, an array of strings or of <see cref="AxisRate"/>, or an <see cref="AscomImage"/>.</typeparam>
    /// <param name="member">The member's name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="arguments">The parameters' names and values, in the order of the interface.</param>
    /// <returns>The value.</returns>
    Task<T> GetAsync<T>(string member, CancellationToken cancellationToken, params (string Name, object Value)[] arguments);

    /// <summary>Sets a property.</summary>
    /// <param name="property">The property's name.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the driver accepted it.</returns>
    Task SetAsync(string property, object value, CancellationToken cancellationToken);

    /// <summary>Calls a method without a result.</summary>
    /// <param name="method">The method's name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="arguments">The parameters' names and values, in the order of the interface.</param>
    /// <returns>A task that completes when the driver accepted it.</returns>
    Task CallAsync(string method, CancellationToken cancellationToken, params (string Name, object Value)[] arguments);
}
