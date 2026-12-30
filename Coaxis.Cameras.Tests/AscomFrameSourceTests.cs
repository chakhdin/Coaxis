// Coaxis.Cameras.Tests/AscomFrameSourceTests.cs
// Purpose:
//   Starting, changing, failing and stopping an ASCOM or Alpaca camera, with a fake driver and virtual time.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.Cameras.Tests;

/// <summary>Tests of <see cref="AscomFrameSource"/>.</summary>
public class AscomFrameSourceTests
{
    /// <summary>The longest any wait may take before the test fails.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    /// <summary>A refusal by the driver.</summary>
    private static readonly AscomException Refusal = new(AscomErrorKind.Refused, "Sensor too hot.");

    /// <summary>Makes a source.</summary>
    /// <param name="camera">Its camera.</param>
    /// <param name="request">How long the driver may take to answer.</param>
    /// <returns>The source.</returns>
    private static AscomFrameSource Source(FakeAscomCamera camera, TimeSpan? request = null) =>
        new(_ => Task.FromResult<IAscomDevice>(camera), new VirtualMountClock(), new AscomCameraLimits(Limit, request ?? Limit, Limit));

    /// <summary>The start connects, learns the camera's limits and gives frames; the stop ends the exposure and disconnects.</summary>
    [Fact]
    public async Task StartsAndStops()
    {
        var camera = new FakeAscomCamera();
        camera.Has("BinX", 2);
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default);
        Assert.Equal(new CameraCapabilities(new[] { CameraLens.Wide }, new ClosedRange(0.0001, 5),
            new ClosedRange(100, ZWOGain.IsoEquivalent(300)), new ClosedRange(1, 2), false, Sensitivity.Gain, onlyWholeZoom: true), start.Capabilities);
        Assert.Equal(CameraSettings.Default, start.Settings);
        await using var frames = Read(start);
        CapturedFrame first = await Next(frames), second = await Next(frames);
        Assert.Equal((960, 600, 127), (first.Image.Width, first.Image.Height, first.Image.Pixels[0]));
        Assert.True(second.Timestamp > first.Timestamp);
        Assert.Null(source.LastError);
        await source.StopAsync();
        Assert.False(camera.Overlapped);
        Assert.Equal(new[] { "Connected = True", "BinX = 1", "Gain = 120" }, camera.Sent.Take(3));
        Assert.Contains("StartExposure 0.03333333333333333 True", camera.Sent);
        Assert.Equal(("Connected = False", 1), (camera.Sent[^1], camera.Disposals));
        Assert.Null(source.LastError);
    }

    /// <summary>Settings beyond the driver's limits are brought inside, at the start and later.</summary>
    [Fact]
    public async Task SettingsAreLimited()
    {
        var camera = new FakeAscomCamera();
        camera.Has("ExposureMin", 0.01);
        camera.Has("ExposureMax", 2.0);
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(new CameraSettings { ExposureDuration = 60, Iso = 1e9, Zoom = 9 });
        Assert.Equal((2, ZWOGain.IsoEquivalent(300), 2), (start.Settings.ExposureDuration, start.Settings.Iso, start.Settings.Zoom));
        Assert.Contains("Gain = 300", camera.Sent);
        CameraSettings low = (await source.ApplyAsync(new CameraSettings { ExposureDuration = 0, Iso = 1, Zoom = 0 })).Settings;
        Assert.Equal((0.01, 100, 1), (low.ExposureDuration, low.Iso, low.Zoom));
        Assert.Equal(0, camera.ValueOf("Gain"));
        await using (var frames = Read(start)) await Next(frames);
        await source.StopAsync();
        Assert.All(camera.Sent.Where(s => s.StartsWith("StartExposure")), s => Assert.Contains(s, new[] { "StartExposure 2 True", "StartExposure 0.01 True" }));
    }

    /// <summary>A camera without gain control works, and shows one sensitivity.</summary>
    /// <param name="hasGains">Whether it has a list of gains that cannot be ordered.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutGainControl(bool hasGains)
    {
        var camera = new FakeAscomCamera();
        foreach (string member in new[] { "GainMin", "GainMax" }) camera.Has(member, null);
        if (hasGains) camera.Has("Gains", new[] { "Low", "High" });
        else camera.Has("Gain", null);
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default);
        Assert.Equal(new ClosedRange(100, 100), start.Capabilities.IsoRange);
        Assert.True(start.Capabilities.ManualExposure);
        await using (var frames = Read(start)) await Next(frames);
        Assert.Equal(100, (await source.ApplyAsync(CameraSettings.Default with { Iso = 3000 })).Settings.Iso);
        await source.StopAsync();
        Assert.DoesNotContain(camera.Sent, s => s.StartsWith("Gain"));
    }

    /// <summary>A camera with a list of ISO values is set to the nearest entry.</summary>
    [Fact]
    public async Task ListOfGains()
    {
        var camera = new FakeAscomCamera();
        foreach (string member in new[] { "GainMin", "GainMax" }) camera.Has(member, null);
        camera.Has("Gains", new[] { "ISO 200", "ISO 400", "ISO 1600" });
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default with { Iso = 1000 });
        Assert.Equal((Sensitivity.Iso, new ClosedRange(200, 1600)), (start.Capabilities.Sensitivity, start.Capabilities.IsoRange));
        Assert.Equal(new double[] { 200, 400, 1600 }, start.Capabilities.IsoSteps);
        Assert.Equal((1600, 2), (start.Settings.Iso, (int)camera.ValueOf("Gain")));
        Assert.Equal(200, (await source.ApplyAsync(CameraSettings.Default with { Iso = 210 })).Settings.Iso);
        Assert.Equal(0, camera.ValueOf("Gain"));
        await source.StopAsync();
    }

    /// <summary>A driver that tells its gain but refuses to set it still gives a picture, with the gain it has.</summary>
    [Fact]
    public async Task AGainThatCannotBeSet()
    {
        var camera = new FakeAscomCamera { OnSet = property => { if (property == "Gain") throw Refusal; } };
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default);
        Assert.Equal((new ClosedRange(100, 100), 100), (start.Capabilities.IsoRange, start.Settings.Iso));
        await using (var frames = Read(start)) await Next(frames);
        await source.ApplyAsync(CameraSettings.Default with { Iso = 3000 });
        await source.StopAsync();
        Assert.Equal(1, camera.Sent.Count(s => s.StartsWith("Gain")));
    }

    /// <summary>A driver that answers only when the exposure is over is not waited for a second time.</summary>
    [Fact]
    public async Task ADriverThatWaitsForTheExposure()
    {
        var clock = new VirtualMountClock();
        int taken = 0;
        var camera = new FakeAscomCamera
        {
            OnExposure = _ => clock.Advance(1),
            OnDownload = () => ++taken == 1 ? Task.CompletedTask : Task.Delay(Timeout.Infinite), // only the first picture comes
        };
        var source = new AscomFrameSource(_ => Task.FromResult<IAscomDevice>(camera), clock);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default with { ExposureDuration = 1 }));
        Assert.Equal(1, (await Next(frames)).Timestamp, 6);
        await source.StopAsync();
    }

    /// <summary>One failed exposure is made up for by the next.</summary>
    /// <param name="refuses">Whether the driver refuses to start it, or reports an error state during it.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedExposureIsRepeated(bool refuses)
    {
        int count = 0;
        var camera = new FakeAscomCamera
        {
            OnExposure = c =>
            {
                bool fails = ++count == 2;
                if (fails && refuses) throw Refusal;
                c.Has("ImageReady", !fails);
                c.Has("CameraState", fails ? 5 : 0);
            },
        };
        AscomFrameSource source = Source(camera);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default));
        await Next(frames, () => camera.Exposures >= 4);
        await Next(frames);
        Assert.Null(source.LastError);
        Assert.Contains("AbortExposure", camera.Sent);
        await source.StopAsync();
    }

    /// <summary>A camera that keeps failing ends the frames with the driver's reason.</summary>
    [Fact]
    public async Task RepeatedFailuresEndTheFrames()
    {
        var camera = new FakeAscomCamera();
        camera.Fails("ImageArray", Refusal);
        AscomFrameSource source = Source(camera);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default));
        Assert.False(await frames.MoveNextAsync().AsTask().WaitAsync(Limit));
        Assert.Equal("The camera could not take a picture. Sensor too hot.", source.LastError!.Message);
        Assert.IsNotType<CameraMissingException>(source.LastError);
        Assert.Equal(3, camera.Exposures);
        await source.StopAsync();
        Assert.Equal((1, null), (camera.Disposals, source.LastError));
    }

    /// <summary>A lost connection ends the frames with the error that makes the session connect again.</summary>
    /// <param name="how">What goes wrong.</param>
    /// <param name="reason">What the message says.</param>
    [Theory]
    [InlineData("error", "The connection to the camera was lost. USB gone.")]
    [InlineData("silence", "The connection to the camera was lost. The camera's driver did not answer in time.")]
    [InlineData("late", "The connection to the camera was lost. The camera did not finish its picture in time.")]
    [InlineData("off", "The connection to the camera was lost. The driver is not connected to the camera. Is it plugged in and switched on?")]
    public async Task ALostConnection(string how, string reason)
    {
        var camera = new FakeAscomCamera();
        AscomFrameSource source = Source(camera, how == "silence" ? TimeSpan.FromMilliseconds(200) : null);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default);
        await using var frames = Read(start);
        await Next(frames);
        if (how == "error") camera.Fails("ImageReady", new AscomException(AscomErrorKind.NotConnected, "USB gone."));
        else if (how == "silence") camera.Fails("ImageReady", null);
        else if (how == "late") camera.Has("ImageReady", false);
        else
        {
            camera.Has("Connected", false);
            camera.Fails("StartExposure", Refusal);
        }
        while (await frames.MoveNextAsync().AsTask().WaitAsync(Limit)) { }
        Assert.Equal(reason, Assert.IsType<CameraMissingException>(source.LastError).Message);
        await Assert.ThrowsAsync<CameraMissingException>(() => source.ApplyAsync(CameraSettings.Default));
        await source.StopAsync();
        Assert.Equal(1, camera.Disposals);
    }

    /// <summary>A driver that cannot be opened or has no camera says so, is let go, and is tried again by the session.</summary>
    [Fact]
    public async Task CannotConnect()
    {
        var missing = new AscomFrameSource(_ => Task.FromException<IAscomDevice>(new AscomException(AscomErrorKind.Unreachable, "No driver.")));
        Assert.Equal("Could not connect to the camera. No driver.",
            (await Assert.ThrowsAsync<CameraMissingException>(() => missing.StartAsync(CameraSettings.Default))).Message);
        await missing.StopAsync();

        var camera = new FakeAscomCamera();
        camera.Fails("Connected", Refusal);
        AscomFrameSource source = Source(camera);
        await Assert.ThrowsAsync<CameraMissingException>(() => source.StartAsync(CameraSettings.Default));
        Assert.Equal(1, camera.Disposals);
        await Assert.ThrowsAsync<CameraMissingException>(() => source.ApplyAsync(CameraSettings.Default));
    }

    /// <summary>A refused gain is reported to whoever asked; the camera goes on with the old one.</summary>
    [Fact]
    public async Task ARefusedGain()
    {
        var camera = new FakeAscomCamera();
        AscomFrameSource source = Source(camera);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default));
        camera.Fails("Gain", Refusal);
        Assert.Same(Refusal, await Assert.ThrowsAsync<AscomException>(() => source.ApplyAsync(CameraSettings.Default with { Iso = 1000 })));
        await Next(frames);
        await Next(frames);
        await source.StopAsync();
    }

    /// <summary>Zoom reads the middle of the sensor at twice the scale; the picture keeps its size.</summary>
    /// <param name="readsParts">Whether the driver can read a part of the sensor.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Zoom(bool readsParts)
    {
        var camera = new FakeAscomCamera
        {
            // A bright spot 40 pixels right of the middle and 20 above it.
            Picture = (w, h, _) =>
            {
                var pixels = new int[w * h];
                for (int x = 0; x < 4; x++) for (int y = 0; y < 4; y++) pixels[(w / 2 + 40 + x) * h + h / 2 - 20 + y] = 4000;
                return new AscomImage(w, h, 1, pixels);
            },
            OnExposure = c => { if (!readsParts && (int)c.ValueOf("NumX") < 1920) throw Refusal; },
        };
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default);
        await using var frames = Read(start);
        LumaImage whole = (await Next(frames)).Image;
        Assert.Equal((960, 600, 255), (whole.Width, whole.Height, whole[500, 290]));
        Assert.Equal(2, (await source.ApplyAsync(CameraSettings.Default with { Zoom = 1.8 })).Settings.Zoom);
        LumaImage middle = (await Next(frames)).Image; // no frame with the old zoom comes after the change
        Assert.Equal((960, 600, 255, 0), (middle.Width, middle.Height, middle[520, 280], middle[500, 290]));
        if (readsParts) Assert.Equal((480, 300, 960, 600), (camera.ValueOf("StartX"), camera.ValueOf("StartY"), camera.ValueOf("NumX"), camera.ValueOf("NumY")));
        await source.StopAsync();
        Assert.Null(source.LastError);
    }

    /// <summary>
    /// The frame that a slow camera was still taking when the settings changed never comes out, so that auto exposure
    /// does not judge it by the new settings.
    /// </summary>
    [Fact]
    public async Task FramesWithOldSettingsAreDropped()
    {
        var download = new TaskCompletionSource();
        var downloading = new SemaphoreSlim(0);
        var camera = new FakeAscomCamera
        {
            Picture = (w, h, gain) => new AscomImage(w, h, 1, Enumerable.Repeat(gain * 10, w * h).ToArray()),
            OnDownload = () => { downloading.Release(); return download.Task; },
        };
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default with { Iso = 100 }); // gain 0, a black picture
        await using var frames = Read(start);
        Assert.True(await downloading.WaitAsync(Limit));
        Task<(CameraSettings Settings, CameraCapabilities)> change = source.ApplyAsync(CameraSettings.Default with { Iso = ZWOGain.IsoEquivalent(200) });
        Assert.False(change.IsCompleted);
        download.SetResult();
        await change.WaitAsync(Limit);
        Assert.Equal(127, (await Next(frames)).Image.Pixels[0]);
        await source.StopAsync();
    }

    /// <summary>A reader that falls behind gets the newest frame, not the ones in between.</summary>
    [Fact]
    public async Task OnlyTheNewestFrameCounts()
    {
        int taken = 0;
        var seventh = new TaskCompletionSource();
        var camera = new FakeAscomCamera
        {
            Picture = (w, h, _) => new AscomImage(w, h, 1, Enumerable.Repeat(taken * 400, w * h).ToArray()),
            OnDownload = () =>
            {
                if (++taken < 7) return Task.CompletedTask;
                seventh.TrySetResult();
                return Task.Delay(Timeout.Infinite);
            },
        };
        AscomFrameSource source = Source(camera);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default));
        await seventh.Task.WaitAsync(Limit);
        Assert.Equal(153, (await Next(frames)).Image.Pixels[0]); // the sixth
        await source.StopAsync().WaitAsync(Limit);
    }

    /// <summary>Stopping ends a long exposure, the frames and a change of settings still on its way.</summary>
    [Fact]
    public async Task StoppingInterruptsAnExposure()
    {
        var downloading = new SemaphoreSlim(0);
        var camera = new FakeAscomCamera { OnDownload = () => { downloading.Release(); return Task.Delay(Timeout.Infinite); } };
        AscomFrameSource source = Source(camera);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default));
        Assert.True(await downloading.WaitAsync(Limit));
        Task change = source.ApplyAsync(CameraSettings.Default with { Iso = 1000 });
        await source.StopAsync().WaitAsync(Limit);
        Assert.False(await frames.MoveNextAsync());
        await Assert.ThrowsAsync<CameraMissingException>(() => change);
        Assert.Equal(new[] { "AbortExposure", "Connected = False" }, camera.Sent.TakeLast(2));
        await source.StopAsync(); // again does nothing
        Assert.Equal(1, camera.Disposals);
    }

    /// <summary>Starting again lets the driver go before it is opened anew.</summary>
    [Fact]
    public async Task Restart()
    {
        var cameras = new List<FakeAscomCamera>();
        var source = new AscomFrameSource(_ =>
        {
            Assert.All(cameras, c => Assert.Equal(1, c.Disposals));
            cameras.Add(new FakeAscomCamera());
            return Task.FromResult<IAscomDevice>(cameras[^1]);
        }, new VirtualMountClock());
        FrameStreamStart first = await source.StartAsync(CameraSettings.Default), second = await source.StartAsync(CameraSettings.Default);
        int old = 0;
        await foreach (CapturedFrame _ in first.Frames) old++;
        Assert.InRange(old, 0, 1);
        await using (var frames = Read(second)) await Next(frames);
        await source.StopAsync();
        Assert.Equal(new[] { 1, 1 }, cameras.Select(c => c.Disposals));
    }

    /// <summary>A colour sensor gives an even picture of an evenly lit field, whatever its pattern, at each zoom it offers.</summary>
    /// <param name="type">ASCOM's SensorType, or null when the driver does not tell.</param>
    /// <param name="side">The side of the pattern.</param>
    /// <param name="width">The sensor's width.</param>
    /// <param name="hasZoom">Whether it can zoom without showing the pattern.</param>
    [Theory]
    [InlineData(2, 2, 4144, true)]
    [InlineData(null, 2, 4144, true)]
    [InlineData(2, 2, 6248, true)]
    [InlineData(2, 2, 1920, false)]
    [InlineData(3, 2, 640, false)]
    [InlineData(5, 4, 4144, false)]
    public async Task FilterPatternsAverageOut(int? type, int side, int width, bool hasZoom)
    {
        var camera = new FakeAscomCamera
        {
            Picture = (w, h, _) =>
            {
                var pixels = new int[w * h];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = 4000 * (i / h % side * side + i % h % side) / (side * side - 1);
                return new AscomImage(w, h, 1, pixels);
            },
        };
        camera.Has("SensorType", type);
        camera.Has("CameraXSize", width);
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default);
        Assert.Equal(hasZoom ? 2 : 1, start.Capabilities.ZoomRange.Upper);
        await using var frames = Read(start);
        Assert.All((await Next(frames)).Image.Pixels.Distinct(), p => Assert.InRange(p, 126, 128));
        await source.ApplyAsync(CameraSettings.Default with { Zoom = 2 });
        Assert.All((await Next(frames)).Image.Pixels.Distinct(), p => Assert.InRange(p, 126, 128));
        await source.StopAsync();
    }

    /// <summary>A sensor with all colours in every pixel gives their average.</summary>
    [Fact]
    public async Task FullColour()
    {
        var camera = new FakeAscomCamera
        {
            Picture = (w, h, _) => new AscomImage(w, h, 3, Enumerable.Range(0, w * h * 3).Select(i => i % 3 * 2000).ToArray()),
        };
        camera.Has("SensorType", 1);
        AscomFrameSource source = Source(camera);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default));
        LumaImage image = (await Next(frames)).Image;
        Assert.Equal((960, 600, 127), (image.Width, image.Height, Assert.Single(image.Pixels.Distinct())));
        await source.StopAsync();
    }

    /// <summary>
    /// The app's own exposure assistant brings a star that is too faint or too bright to the right level, through the
    /// driver's exposure and gain, as with a native ZWO camera.
    /// </summary>
    /// <param name="light">How bright the star is.</param>
    /// <param name="hasList">Whether the driver has a list of ISO values instead of a range of gains.</param>
    [Theory]
    [InlineData(1000, false)]
    [InlineData(20_000, false)]
    [InlineData(2_000_000, false)]
    [InlineData(1000, true)]
    [InlineData(4200, true)]
    [InlineData(20_000, true)]
    [InlineData(2_000_000, true)]
    public async Task AutoExposureConverges(double light, bool hasList)
    {
        double[] isos = { 100, 200, 400, 1600, 6400 };
        var camera = new FakeAscomCamera();
        if (hasList)
        {
            foreach (string member in new[] { "GainMin", "GainMax" }) camera.Has(member, null);
            camera.Has("Gains", isos.Select(i => $"ISO {i}").ToArray());
            camera.Has("Gain", 0);
        }
        camera.Has("CameraXSize", 640);
        camera.Has("CameraYSize", 480);
        LumaImage star = StarRenderer.Render(new StarRenderer.Defocused
        {
            Width = 640, Height = 480, Center = new Point2(320, 240), OuterRadius = 80, InnerRadius = 30, Background = 0, Noise = 0,
        });
        double peak = star.Pixels.Max(), seconds = 0;
        camera.OnExposure = c => seconds = double.Parse(c.Sent[^1].Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
        camera.Picture = (w, h, gain) =>
        {
            double scale = light * seconds * (hasList ? isos[gain] / 100 : Math.Pow(10, gain / 200.0)) / peak;
            var pixels = new int[w * h];
            for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) pixels[x * h + y] = (int)Math.Min(4000, 100 + star[x, y] * scale);
            return new AscomImage(w, h, 1, pixels);
        };
        AscomFrameSource source = Source(camera);
        FrameStreamStart start = await source.StartAsync(CameraSettings.Default);
        await using var frames = Read(start);
        CameraSettings settings = start.Settings;
        AnalysisResult result = RingAnalyzer.Analyze((await Next(frames)).Image, AnalysisMode.Coarse);
        for (int i = 0; i < 40 && ExposureAssistant.Suggest(settings, start.Capabilities, result) is { } next; i++)
        {
            settings = (await source.ApplyAsync(next)).Settings;
            result = RingAnalyzer.Analyze((await Next(frames)).Image, AnalysisMode.Coarse);
        }
        Assert.Null(ExposureAssistant.Suggest(settings, start.Capabilities, result));
        Assert.InRange(result.Peak, 160, 240);
        await source.StopAsync();
    }

    /// <summary>
    /// A picture of the field shows the whole sensor with its own exposure and gain, also at 2x, with saturated colours marked. The
    /// frames then go on as before.
    /// </summary>
    [Fact]
    public async Task Field()
    {
        var camera = new FakeAscomCamera();
        camera.Has("CameraXSize", 4144);
        camera.Has("CameraYSize", 2822);
        camera.Has("SensorType", 2);
        var gains = new List<(int Width, int Gain)>();
        camera.Picture = (w, h, gain) =>
        {
            lock (gains) gains.Add((w, gain));
            var pixels = new int[w * h];
            if (w == 4144) pixels[0] = 4000;
            return new AscomImage(w, h, 1, pixels);
        };
        AscomFrameSource source = Source(camera);
        await Assert.ThrowsAsync<CameraMissingException>(() => source.CaptureFieldAsync(CameraSettings.Default));
        await using var frames = Read(await source.StartAsync(CameraSettings.Default with { Zoom = 2, Iso = 1000 }));
        Assert.True(source.HasField);
        await Next(frames);
        FieldPicture field = await source.CaptureFieldAsync(CameraSettings.Default with { ExposureDuration = 9, Iso = 100, Zoom = 2 }).WaitAsync(Limit);
        Assert.Equal((2072, 1411), (field.Image.Width, field.Image.Height));
        Assert.Equal(new byte[] { 255, 0 }, field.Image.Pixels.Take(2));
        Assert.Equal(CameraSettings.Default with { ExposureDuration = 5, Iso = 100 }, field.Settings);
        Assert.Contains("StartExposure 5 True", camera.Sent);
        await Next(frames, () => { lock (gains) return gains[^1].Width == 2072; });
        Assert.Equal((1036, 705), ((await Next(frames)).Image.Width, frames.Current.Image.Height));
        lock (gains)
        {
            Assert.Equal((4144, 0), Assert.Single(gains, g => g.Width == 4144));
            Assert.All(gains.Where(g => g.Width != 4144), g => Assert.Equal((2072, 200), g));
        }
        await source.StopAsync();
        Assert.False(camera.Overlapped);
        await Assert.ThrowsAsync<CameraMissingException>(() => source.CaptureFieldAsync(CameraSettings.Default));
    }

    /// <summary>When a picture of the field fails, whoever asked for it is told, and the frames go on with their own gain.</summary>
    [Fact]
    public async Task AFailedFieldPictureDoesNotEndTheFrames()
    {
        var camera = new FakeAscomCamera();
        camera.OnExposure = c => { if ((int)c.ValueOf("Gain") == 0) throw Refusal; };
        AscomFrameSource source = Source(camera);
        await using var frames = Read(await source.StartAsync(CameraSettings.Default with { Iso = 1000 }));
        AscomException error = await Assert.ThrowsAsync<AscomException>(() => source.CaptureFieldAsync(CameraSettings.Default with { Iso = 100 }).WaitAsync(Limit));
        Assert.Equal(Refusal.Message, error.Message);
        await Next(frames);
        await Next(frames);
        Assert.Equal(200, camera.ValueOf("Gain"));
        Assert.Null(source.LastError);
        await source.StopAsync();
    }

    /// <summary>Reads a stream.</summary>
    /// <param name="start">The started camera.</param>
    /// <returns>Its frames.</returns>
    private static IAsyncEnumerator<CapturedFrame> Read(FrameStreamStart start) => start.Frames.GetAsyncEnumerator();

    /// <summary>The next frame for which a condition holds.</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="condition">The condition, or null.</param>
    /// <returns>The frame.</returns>
    private static async Task<CapturedFrame> Next(IAsyncEnumerator<CapturedFrame> frames, Func<bool>? condition = null)
    {
        do Assert.True(await frames.MoveNextAsync().AsTask().WaitAsync(Limit), "the stream ended early");
        while (condition?.Invoke() == false);
        return frames.Current;
    }
}
