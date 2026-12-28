// Coaxis.Core.Tests/FakeAscomDevice.cs
// Purpose:
//   An ASCOM telescope driver without a telescope: properties in a table, and axes that "move" when told to.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Globalization;
using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>A driver for tests. Safe from any thread.</summary>
internal sealed class FakeAscomDevice : IAscomDevice
{
    /// <summary>Guards everything.</summary>
    private readonly object gate = new();

    /// <summary>The properties by name; a missing one is not implemented.</summary>
    private readonly Dictionary<string, object> values = new()
    {
        ["Connected"] = false, ["Name"] = "Fake mount", ["CanMoveAxis"] = true, ["AxisRates"] = new[] { new AxisRate(0, 4) },
        ["CanPulseGuide"] = false, ["Tracking"] = true, ["CanSetTracking"] = true, ["TrackingRate"] = 0,
        ["Declination"] = 20.0, ["RightAscension"] = 6.0, ["SideOfPier"] = 0, ["Slewing"] = false, ["IsPulseGuiding"] = false,
    };

    /// <summary>The members that fail, and how; one that maps to null never answers.</summary>
    private readonly Dictionary<string, Exception?> failures = new();

    /// <summary>The members that answer only once a task has ended.</summary>
    private readonly Dictionary<string, Task> holds = new();

    /// <summary>The speed of each axis, degrees per second.</summary>
    private readonly double[] speeds = new double[2];

    /// <summary>What was set and called, in order.</summary>
    private readonly List<string> sent = new();

    /// <summary>When true, a stop accepted by the driver leaves the axes moving, until AbortSlew.</summary>
    public bool IgnoresStops { get; set; }

    /// <summary>When true, the driver ends every move with its tracking off.</summary>
    public bool DropsTracking { get; set; }

    /// <summary>Whether the app let the driver go.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>What was set and called, in order, such as <c>MoveAxis 0 0.5</c>.</summary>
    public IReadOnlyList<string> Sent
    {
        get { lock (gate) return sent.ToArray(); }
    }

    /// <summary>Whether an axis moves.</summary>
    public bool IsMoving
    {
        get { lock (gate) return speeds.Any(s => s != 0); }
    }

    /// <summary>Gives a property a value, or removes it.</summary>
    /// <param name="member">Its name.</param>
    /// <param name="value">The value; null for one that is not implemented.</param>
    public void Has(string member, object? value)
    {
        lock (gate)
        {
            if (value is null) values.Remove(member);
            else values[member] = value;
        }
    }

    /// <summary>Makes a member fail from now on.</summary>
    /// <param name="member">Its name.</param>
    /// <param name="error">The error; null for never answering.</param>
    public void Fails(string member, Exception? error)
    {
        lock (gate) failures[member] = error;
    }

    /// <summary>Makes a member work again.</summary>
    /// <param name="member">Its name.</param>
    public void Works(string member)
    {
        lock (gate) failures.Remove(member);
    }

    /// <summary>Makes a member answer only once a task has ended, whatever the time limit.</summary>
    /// <param name="member">Its name.</param>
    /// <param name="until">The task.</param>
    public void Holds(string member, Task until)
    {
        lock (gate) holds[member] = until;
    }

    /// <inheritdoc/>
    public async Task<T> GetAsync<T>(string member, CancellationToken cancellationToken, params (string Name, object Value)[] arguments)
    {
        await FailAsync(member, cancellationToken);
        lock (gate)
        {
            if (member == "Slewing" && speeds.Any(s => s != 0)) return (T)(object)true;
            return values.TryGetValue(member, out object? value) ? (T)value : throw AscomException.FromNumber(0x400, "");
        }
    }

    /// <inheritdoc/>
    public async Task SetAsync(string property, object value, CancellationToken cancellationToken)
    {
        lock (gate) sent.Add($"{property} = {value}");
        await FailAsync(property, cancellationToken);
        lock (gate) values[property] = value;
    }

    /// <inheritdoc/>
    public async Task CallAsync(string method, CancellationToken cancellationToken, params (string Name, object Value)[] arguments)
    {
        lock (gate)
            sent.Add(string.Join(' ', arguments.Select(a => string.Create(CultureInfo.InvariantCulture, $"{a.Value:0.####}")).Prepend(method)));
        await FailAsync(method, cancellationToken);
        lock (gate)
        {
            if (method == "AbortSlew") Array.Clear(speeds);
            if (method != "MoveAxis") return;
            double rate = (double)arguments[1].Value;
            if (rate == 0 && IgnoresStops) return;
            speeds[(int)arguments[0].Value] = rate;
            if (rate == 0 && DropsTracking) values["Tracking"] = false;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => IsDisposed = true;

    /// <summary>Waits or fails when the member was told to.</summary>
    /// <param name="member">Its name.</param>
    /// <param name="cancellationToken">Ends a request that is never answered.</param>
    /// <returns>A task.</returns>
    private async Task FailAsync(string member, CancellationToken cancellationToken)
    {
        bool fails;
        Exception? error;
        Task? until;
        lock (gate)
        {
            fails = failures.TryGetValue(member, out error);
            holds.TryGetValue(member, out until);
        }
        if (until is not null) await until;
        if (!fails) return;
        if (error is not null) throw error;
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }
}
