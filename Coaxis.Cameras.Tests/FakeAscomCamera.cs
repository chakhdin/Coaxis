// Coaxis.Cameras.Tests/FakeAscomCamera.cs
// Purpose:
//   An ASCOM camera driver without a camera: properties in a table, pictures at once, failures on request.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Globalization;
using Coaxis.Core;

namespace Coaxis.Cameras.Tests;

/// <summary>A driver for tests. Safe from any thread.</summary>
internal sealed class FakeAscomCamera : IAscomDevice
{
    /// <summary>Guards everything.</summary>
    private readonly object gate = new();

    /// <summary>The properties by name; a missing one is not implemented.</summary>
    private readonly Dictionary<string, object> values = new()
    {
        ["Connected"] = false, ["CameraXSize"] = 1920, ["CameraYSize"] = 1200, ["SensorType"] = 0, ["MaxADU"] = 4000, ["BinX"] = 1, ["BinY"] = 1,
        ["Gain"] = 50, ["GainMin"] = 0, ["GainMax"] = 300, ["ExposureMin"] = 0.0001, ["ExposureMax"] = 3600.0,
        ["CanAbortExposure"] = true, ["CameraState"] = 0, ["ImageReady"] = true, ["StartX"] = 0, ["StartY"] = 0,
    };

    /// <summary>The members that fail; one that maps to null never answers.</summary>
    private readonly Dictionary<string, Exception?> failures = new();

    /// <summary>What was set and called, in order.</summary>
    private readonly List<string> sent = new();

    /// <summary>Requests under way.</summary>
    private int busy;

    /// <summary>What each exposure gives, from its width, height and gain; null for an even grey.</summary>
    public Func<int, int, int, AscomImage>? Picture { get; set; }

    /// <summary>Told about each exposure before it starts; may throw.</summary>
    public Action<FakeAscomCamera>? OnExposure { get; set; }

    /// <summary>Told about each property before it is set; may throw.</summary>
    public Action<string>? OnSet { get; set; }

    /// <summary>Told about each download before the picture is given.</summary>
    public Func<Task>? OnDownload { get; set; }

    /// <summary>Whether two requests ever ran at once.</summary>
    public bool Overlapped { get; private set; }

    /// <summary>How often the app let the driver go.</summary>
    public int Disposals { get; private set; }

    /// <summary>What was set and called, in order, such as <c>Gain = 60</c> and <c>StartExposure 0.5 True</c>.</summary>
    public IReadOnlyList<string> Sent
    {
        get { lock (gate) return sent.ToArray(); }
    }

    /// <summary>How many exposures were asked for.</summary>
    public int Exposures => Sent.Count(s => s.StartsWith("StartExposure", StringComparison.Ordinal));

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

    /// <summary>The value of a property.</summary>
    /// <param name="member">Its name.</param>
    /// <returns>The value.</returns>
    public object ValueOf(string member)
    {
        lock (gate) return values[member];
    }

    /// <inheritdoc/>
    public Task<T> GetAsync<T>(string member, CancellationToken cancellationToken, params (string Name, object Value)[] arguments) => Call(async () =>
    {
        await FailAsync(member, cancellationToken);
        if (member == "ImageArray")
        {
            if (OnDownload is { } wait) await wait().WaitAsync(cancellationToken);
            int width = (int)ValueOf("NumX"), height = (int)ValueOf("NumY");
            int gain = values.TryGetValue("Gain", out object? g) ? (int)g : 0;
            return (T)(object)(Picture ?? Grey)(width, height, gain);
        }
        lock (gate) return values.TryGetValue(member, out object? value) ? (T)value : throw AscomException.FromNumber(0x400, "");
    });

    /// <inheritdoc/>
    public Task SetAsync(string property, object value, CancellationToken cancellationToken) => Call(async () =>
    {
        lock (gate) sent.Add($"{property} = {value}");
        await FailAsync(property, cancellationToken);
        OnSet?.Invoke(property);
        lock (gate) values[property] = value;
        return true;
    });

    /// <inheritdoc/>
    public Task CallAsync(string method, CancellationToken cancellationToken, params (string Name, object Value)[] arguments) => Call(async () =>
    {
        lock (gate) sent.Add(string.Join(' ', arguments.Select(a => Convert.ToString(a.Value, CultureInfo.InvariantCulture)).Prepend(method)));
        await FailAsync(method, cancellationToken);
        if (method == "StartExposure") OnExposure?.Invoke(this);
        return true;
    });

    /// <inheritdoc/>
    public void Dispose() => Disposals++;

    /// <summary>An evenly lit picture of half the full scale.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="gain">Unused.</param>
    /// <returns>The picture.</returns>
    private static AscomImage Grey(int width, int height, int gain)
    {
        var pixels = new int[width * height];
        Array.Fill(pixels, 2000);
        return new AscomImage(width, height, 1, pixels);
    }

    /// <summary>Runs a request, noting whether another one was still running.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="request">The request.</param>
    /// <returns>Its result.</returns>
    private async Task<T> Call<T>(Func<Task<T>> request)
    {
        if (Interlocked.Increment(ref busy) > 1) Overlapped = true;
        try { return await request(); }
        finally { Interlocked.Decrement(ref busy); }
    }

    /// <summary>Fails or never answers when the member was told to.</summary>
    /// <param name="member">Its name.</param>
    /// <param name="cancellationToken">Ends a request that is never answered.</param>
    /// <returns>A task.</returns>
    private async Task FailAsync(string member, CancellationToken cancellationToken)
    {
        bool fails;
        Exception? error;
        lock (gate) fails = failures.TryGetValue(member, out error);
        if (!fails) return;
        if (error is not null) throw error;
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }
}
