// Coaxis.Core/SimulatedFocuser.cs
// Purpose:
//   A simulated motor focuser that defocuses the simulated star, on both sides of focus.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>
/// A focuser for the simulated star. It moves at a steady speed; the star follows each time the focuser is read, which the
/// app does several times a second during a move. Thread-safe.
/// </summary>
/// <param name="star">The star it defocuses.</param>
/// <param name="clock">The time that moves take.</param>
/// <param name="limit">The highest position. Default 10,000.</param>
/// <param name="slack">Steps that are lost when the direction changes. Default 0.</param>
public sealed class SimulatedFocuser(SyntheticFrameSource star, IMountClock clock, int limit = SimulatedFocuser.DefaultLimit, int slack = 0) : IFocuser
{
    /// <summary>The highest position unless another is given.</summary>
    public const int DefaultLimit = 10_000;

    /// <summary>The position in which the star is sharp.</summary>
    public const int FocusPosition = 5_000;

    /// <summary>Steps from focus to the default size of the simulated star.</summary>
    private const double StepsPerDefocus = 700;

    /// <summary>Steps per second.</summary>
    private const double Speed = 1_000;

    /// <summary>Guards the fields below.</summary>
    private readonly object gate = new();

    /// <summary>Where the move began.</summary>
    private double from = FocusPosition + star.Scene.Defocus * StepsPerDefocus;

    /// <summary>Where the move ends.</summary>
    private double to = FocusPosition + star.Scene.Defocus * StepsPerDefocus;

    /// <summary>The position that the star shows; it lags behind by the slack.</summary>
    private double optical = FocusPosition + star.Scene.Defocus * StepsPerDefocus;

    /// <summary>When the move began, on the clock.</summary>
    private double began;

    /// <inheritdoc/>
    public Task<FocuserInfo> ConnectAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new FocuserInfo(Texts.Get("FocuserSimulated"), limit, limit, CanHalt: true));

    /// <inheritdoc/>
    public Task<FocuserReading> ReadAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            double now = Follow();
            return Task.FromResult(new FocuserReading((int)Math.Round(now), now != to));
        }
    }

    /// <inheritdoc/>
    public Task MoveAsync(int position, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            from = Follow();
            to = Math.Clamp(position, 0, limit);
            began = clock.Now;
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task HaltAsync()
    {
        lock (gate) from = to = Math.Round(Follow());
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task DisconnectAsync() => Task.CompletedTask;

    /// <summary>Brings the star to where the focuser is now. Call it with the lock held.</summary>
    /// <returns>The position.</returns>
    private double Follow()
    {
        double way = to - from, gone = (clock.Now - began) * Speed;
        double now = gone >= Math.Abs(way) ? to : from + Math.Sign(way) * gone;
        optical = Math.Clamp(optical, now - slack, now + slack);
        star.SetDefocus((optical - FocusPosition) / StepsPerDefocus);
        return now;
    }
}
