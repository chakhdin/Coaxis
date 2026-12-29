// Coaxis.Core/AscomDriver.cs
// Purpose:
//   Opens the driver of a device the user picked, on this PC or on an Alpaca server, and limits the wait for its answers.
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

/// <summary>Opens drivers, and waits for their answers.</summary>
public static class AscomDriver
{
    /// <summary>Makes a request that must be answered in time.</summary>
    /// <typeparam name="T">The type of its result.</typeparam>
    /// <param name="request">The request.</param>
    /// <param name="limit">How long it may take.</param>
    /// <param name="late">What to tell the user when there was no answer in time.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Its result.</returns>
    /// <exception cref="AscomException">Also when there was no answer in time, which counts as a lost connection.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public static async Task<T> AnswerAsync<T>(Func<CancellationToken, Task<T>> request, TimeSpan limit, string late, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var time = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        time.CancelAfter(limit);
        try { return await request(time.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AscomException(AscomErrorKind.Unreachable, late);
        }
    }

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
