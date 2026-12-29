// Coaxis.Core/AscomFocuser.cs
// Purpose:
//   A motor focuser behind an ASCOM or Alpaca driver.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>A focuser behind an ASCOM driver.</summary>
/// <param name="open">Opens the driver, for each connection anew. Fails with <see cref="AscomException"/>.</param>
/// <param name="requestTimeout">How long the driver may take to answer; null for 5 seconds.</param>
/// <param name="longTimeout">How long it may take to connect, or to accept a move; null for 2 minutes, because older drivers
/// accept a move only when it is over.</param>
public sealed class AscomFocuser(Func<CancellationToken, Task<IAscomDevice>> open, TimeSpan? requestTimeout = null, TimeSpan? longTimeout = null) : IFocuser
{
    /// <summary>How long the driver may take to answer.</summary>
    private readonly TimeSpan requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(5);

    /// <summary>How long it may take to connect, or to accept a move.</summary>
    private readonly TimeSpan longTimeout = longTimeout ?? TimeSpan.FromMinutes(2);

    /// <summary>The driver, or null when not connected.</summary>
    private volatile IAscomDevice? device;

    /// <summary>Whether the focuser knows its position.</summary>
    private volatile bool isAbsolute;

    /// <summary>Whether to turn the driver's temperature compensation on again when disconnecting.</summary>
    private volatile bool restoresCompensation;

    /// <summary>The position counted by the app, for a focuser that does not know its own.</summary>
    private volatile int counted;

    /// <inheritdoc/>
    /// <remarks>
    /// Turns the driver's temperature compensation off until the disconnect: it would move the star while it is measured,
    /// and some drivers refuse moves with it. When connecting fails, the driver is let go again.
    /// </remarks>
    public async Task<FocuserInfo> ConnectAsync(CancellationToken cancellationToken)
    {
        await DisconnectAsync().ConfigureAwait(false);
        IAscomDevice d = await AscomDriver.AnswerAsync(open, longTimeout, Texts.Get("FocuserNoAnswer"), cancellationToken).ConfigureAwait(false);
        device = d;
        try
        {
            await InTimeAsync(token => d.SetAsync("Connected", true, token), longTimeout, cancellationToken).ConfigureAwait(false);
            if (!await GetAsync<bool>(d, "Connected", cancellationToken).ConfigureAwait(false))
                throw new AscomException(AscomErrorKind.NotConnected, Texts.Get("FocuserNotFound"));
            isAbsolute = await GetAsync<bool>(d, "Absolute", cancellationToken).ConfigureAwait(false);
            counted = 0;
            int largest = await GetAsync<int>(d, "MaxIncrement", cancellationToken).ConfigureAwait(false);
            int? limit = isAbsolute ? await GetAsync<int>(d, "MaxStep", cancellationToken).ConfigureAwait(false) : null;
            if (largest < 1 || limit < 1) throw new AscomException(AscomErrorKind.Refused, Texts.Get("AlpacaUnclear"));
            if (await OptionalAsync(d, "TempComp", false, cancellationToken).ConfigureAwait(false))
            {
                await InTimeAsync(token => d.SetAsync("TempComp", false, token), requestTimeout, cancellationToken).ConfigureAwait(false);
                restoresCompensation = true;
            }
            // ASCOM has no property for this, and advises to try it while the focuser stands still.
            bool canHalt = true;
            try { await HaltAsync().ConfigureAwait(false); }
            catch (AscomException e) when (!e.IsLoss) { canHalt = false; }
            return new FocuserInfo((await OptionalAsync(d, "Name", "", cancellationToken).ConfigureAwait(false)).Trim(), limit, largest, canHalt);
        }
        catch
        {
            await DisconnectAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<FocuserReading> ReadAsync(CancellationToken cancellationToken)
    {
        IAscomDevice d = Current();
        // First whether it moves: a position read before that could be from before the end of the move.
        bool moves = await GetAsync<bool>(d, "IsMoving", cancellationToken).ConfigureAwait(false);
        return new FocuserReading(isAbsolute ? await GetAsync<int>(d, "Position", cancellationToken).ConfigureAwait(false) : counted, moves);
    }

    /// <inheritdoc/>
    public async Task MoveAsync(int position, CancellationToken cancellationToken)
    {
        IAscomDevice d = Current();
        // A focuser that does not know its position is told how far to go.
        int value = isAbsolute ? position : position - counted;
        counted = position;
        await InTimeAsync(token => d.CallAsync("Move", token, ("Position", value)), longTimeout, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task HaltAsync()
    {
        IAscomDevice d = Current();
        return InTimeAsync(token => d.CallAsync("Halt", token), requestTimeout, CancellationToken.None);
    }

    /// <inheritdoc/>
    public async Task DisconnectAsync()
    {
        if (Interlocked.Exchange(ref device, null) is not { } d) return;
        try
        {
            if (restoresCompensation)
            {
                try { await InTimeAsync(token => d.SetAsync("TempComp", true, token), requestTimeout, CancellationToken.None).ConfigureAwait(false); }
                catch (AscomException e) when (!e.IsLoss) { } // refused, perhaps because it still moves; disconnect all the same
            }
            await InTimeAsync(token => d.SetAsync("Connected", false, token), requestTimeout, CancellationToken.None).ConfigureAwait(false);
        }
        catch (AscomException) { } // it is let go below all the same
        finally
        {
            restoresCompensation = false;
            d.Dispose();
        }
    }

    /// <summary>The driver.</summary>
    /// <returns>The driver.</returns>
    /// <exception cref="AscomException">When not connected.</exception>
    private IAscomDevice Current() => device ?? throw new AscomException(AscomErrorKind.NotConnected, Texts.Get("FocuserNotConnected"));

    /// <summary>Reads a property.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="d">The driver.</param>
    /// <param name="property">Its name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The value.</returns>
    private Task<T> GetAsync<T>(IAscomDevice d, string property, CancellationToken cancellationToken) =>
        AscomDriver.AnswerAsync(token => d.GetAsync<T>(property, token), requestTimeout, Texts.Get("FocuserNoAnswer"), cancellationToken);

    /// <summary>Reads a property that a driver may not have.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="d">The driver.</param>
    /// <param name="property">Its name.</param>
    /// <param name="missing">What to give when the driver does not have it.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The value.</returns>
    private async Task<T> OptionalAsync<T>(IAscomDevice d, string property, T missing, CancellationToken cancellationToken)
    {
        try { return await GetAsync<T>(d, property, cancellationToken).ConfigureAwait(false); }
        catch (AscomException e) when (!e.IsLoss) { return missing; }
    }

    /// <summary>Makes a request without a result.</summary>
    /// <param name="request">The request.</param>
    /// <param name="limit">How long it may take.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    private static Task InTimeAsync(Func<CancellationToken, Task> request, TimeSpan limit, CancellationToken cancellationToken) => AscomDriver.AnswerAsync(async token =>
    {
        await request(token).ConfigureAwait(false);
        return true;
    }, limit, Texts.Get("FocuserNoAnswer"), cancellationToken);
}
