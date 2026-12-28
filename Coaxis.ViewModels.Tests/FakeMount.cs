// Coaxis.ViewModels.Tests/FakeMount.cs
// Purpose:
//   A mount that records every command and can hang, so tests can see what reached the motors and when.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels.Tests;

/// <summary>A recording mount controller; safe from any thread.</summary>
internal sealed class FakeMount : IMountController
{
    /// <summary>The commands; also their lock.</summary>
    private readonly List<string> calls = new();

    /// <summary>Lines for the protocol log.</summary>
    public MountEventStream<MountLogEntry> Lines { get; } = new(5000);

    /// <summary>Raise a lost connection here.</summary>
    public MountEventStream<string> Lost { get; } = new(4);

    /// <summary>When set, connecting waits for it.</summary>
    public TaskCompletionSource<string>? ConnectGate { get; set; }

    /// <summary>When true, no stop or disconnect ever completes.</summary>
    public bool NeverAnswers { get; set; }

    /// <summary>How long a stop or disconnect takes to be answered.</summary>
    public TimeSpan AnswerDelay { get; set; }

    /// <summary>When true, no stop is confirmed and connecting fails, as when the cable is out.</summary>
    public bool LinkDown { get; set; }

    /// <summary>When true, the driver refuses every stop, so whatever moves goes on.</summary>
    public bool RefusesStops { get; set; }

    /// <summary>Whether gotos finish.</summary>
    public bool Arrives { get; set; } = true;

    /// <summary>Where the axes point, fractions of a turn; null makes reading fail.</summary>
    public (double Azimuth, double Altitude)? Axes { get; set; } = (0.25, 0.1);

    /// <summary>What the mount says about itself.</summary>
    public MountReading Reading { get; set; } = new(null, true);

    /// <summary>The speed of every move, arcseconds per second; null for the usual speeds, 0 for none.</summary>
    public double? OnlySpeed { get; set; }

    /// <summary>Does the moves as well, so that a star follows; null when nothing needs to.</summary>
    public SimulatedMount? Follower { get; set; }

    /// <summary>Where the last gotos sent the axes, fractions of a turn.</summary>
    public Dictionary<MountAxis, double> Targets { get; } = new();

    /// <summary>A copy of the commands so far.</summary>
    public IReadOnlyList<string> Calls
    {
        get { lock (calls) return calls.ToArray(); }
    }

    /// <inheritdoc/>
    public IAsyncEnumerable<MountLogEntry> Log => Lines;

    /// <inheritdoc/>
    public IAsyncEnumerable<string> ConnectionLost => Lost;

    /// <inheritdoc/>
    public bool CanPulseGuide { get; set; }

    /// <inheritdoc/>
    public bool UsesPulseGuiding { get; set; }

    /// <inheritdoc/>
    public double Speed(MountAxis axis, int rate) => UsesPulseGuiding ? 7.5 : OnlySpeed ?? SlewRate.Speed(rate);

    /// <inheritdoc/>
    public Task<string> ConnectAsync(CancellationToken cancellationToken)
    {
        Record("connect");
        if (LinkDown) return Task.FromException<string>(MountException.ConnectionFailed("no cable"));
        return ConnectGate?.Task ?? Task.FromResult("Fake mount");
    }

    /// <inheritdoc/>
    public Task DisconnectAsync()
    {
        Record("disconnect");
        ConnectGate?.TrySetException(MountException.ConnectionFailed("cancelled"));
        return Answer();
    }

    /// <inheritdoc/>
    public Task MoveAsync(MountAxis axis, MoveDirection direction, int rate, CancellationToken cancellationToken)
    {
        Record("move");
        return Follower?.MoveAsync(axis, direction, rate, cancellationToken) ?? Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(MountAxis axis, CancellationToken cancellationToken)
    {
        Record("stop");
        if (RefusesStops) return Task.FromException(MountException.Refused("busy"));
        return Follower?.StopAsync(axis, cancellationToken) ?? Answer();
    }

    /// <inheritdoc/>
    public async Task<bool> StopAllAsync()
    {
        Record("stop all");
        if (RefusesStops) return false;
        if (Follower is not null) await Follower.StopAllAsync().ConfigureAwait(false);
        await Answer().ConfigureAwait(false); // like the real mount, it must not need the UI thread
        return !LinkDown;
    }

    /// <inheritdoc/>
    public Task SetTrackingAsync(bool on, CancellationToken cancellationToken)
    {
        Record(on ? "start tracking" : "stop tracking");
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<MountReading> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Reading);

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<MountAxis, double>> PositionsAsync(CancellationToken cancellationToken) => Axes is { } a
        ? Task.FromResult<IReadOnlyDictionary<MountAxis, double>>(new Dictionary<MountAxis, double> { [MountAxis.Azimuth] = a.Azimuth, [MountAxis.Altitude] = a.Altitude })
        : Task.FromException<IReadOnlyDictionary<MountAxis, double>>(MountException.Timeout("positions"));

    /// <inheritdoc/>
    public Task GotoAsync(MountAxis axis, double position, CancellationToken cancellationToken)
    {
        lock (calls) Targets[axis] = position;
        Record("goto");
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<bool> IsSlewDoneAsync(MountAxis axis, CancellationToken cancellationToken) => Task.FromResult(Arrives);

    /// <inheritdoc/>
    public Task PingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Completes, unless the mount never answers.</summary>
    /// <returns>The answer.</returns>
    private Task Answer() => NeverAnswers ? new TaskCompletionSource().Task
        : AnswerDelay > TimeSpan.Zero ? Task.Delay(AnswerDelay) : Task.CompletedTask;

    /// <summary>Notes a command.</summary>
    /// <param name="call">The command.</param>
    private void Record(string call)
    {
        lock (calls) calls.Add(call);
    }
}
