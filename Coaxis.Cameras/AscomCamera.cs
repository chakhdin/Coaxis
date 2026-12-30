// Coaxis.Cameras/AscomCamera.cs
// Purpose:
//   A connected ASCOM camera: what its driver reports, its gain, and taking one picture at a time.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text.RegularExpressions;
using Coaxis.Core;

namespace Coaxis.Cameras;

/// <summary>How long an ASCOM camera may take, in real time.</summary>
/// <param name="Connect">To connect; some drivers search for the camera.</param>
/// <param name="Request">To answer a question.</param>
/// <param name="Download">To hand over a picture.</param>
public sealed record AscomCameraLimits(TimeSpan Connect, TimeSpan Request, TimeSpan Download)
{
    /// <summary>The usual limits.</summary>
    public static AscomCameraLimits Default { get; } = new(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(1));
}

/// <summary>
/// A connection to a camera behind an ASCOM driver. Calls must not overlap. They fail with <see cref="AscomException"/>;
/// <see cref="IsLoss"/> tells whether the connection is gone.
/// </summary>
internal sealed partial class AscomCamera
{
    /// <summary>The longest exposure offered, in seconds; longer ones are no use for collimating.</summary>
    private const double LongestExposure = 5;

    /// <summary>The shortest exposure of a driver that does not tell it, in seconds.</summary>
    private const double UsualShortestExposure = 0.001;

    /// <summary>The sensitivity shown for a camera whose gain cannot be set.</summary>
    private const double FixedIso = 100;

    /// <summary>How long a camera may take from the end of an exposure until the picture is ready, in seconds. Large CCDs need 10 to 20.</summary>
    private const double ReadoutTime = 30;

    /// <summary>Seconds between questions whether the picture is ready.</summary>
    private const double PollInterval = 0.05;

    /// <summary>ASCOM's CameraState for an error.</summary>
    private const int ErrorState = 5;

    /// <summary>The driver.</summary>
    private readonly IAscomDevice device;

    /// <summary>Time for the exposures.</summary>
    private readonly IMountClock clock;

    /// <summary>How long the driver may take.</summary>
    private readonly AscomCameraLimits limits;

    /// <summary>The sensor.</summary>
    private AscomSensor sensor = new(1, 1, null);

    /// <summary>The value of a saturated pixel.</summary>
    private int white;

    /// <summary>The lowest and highest gain, or null when the gain is not a number to choose.</summary>
    private (int Lowest, int Highest)? gains;

    /// <summary>The ISO of each entry in the driver's list of gains, or null when it has no such list.</summary>
    private double[]? isos;

    /// <summary>Whether the driver can end an exposure early.</summary>
    private bool canAbort;

    /// <summary>The gain the driver has, or null when unknown.</summary>
    private int? gainInUse;

    /// <summary>The part of the sensor that the driver reads, or null when unknown.</summary>
    private ZwoRegion? regionInUse;

    /// <summary>False once the driver refused to read only a part of the sensor.</summary>
    private bool readsParts = true;

    /// <summary>True from the start of an exposure until its picture is here.</summary>
    private bool isExposing;

    /// <summary>True once the connection is gone.</summary>
    private bool isLost;

    /// <summary>Wraps a driver.</summary>
    /// <param name="device">The driver.</param>
    /// <param name="clock">Time for the exposures.</param>
    /// <param name="limits">How long the driver may take.</param>
    private AscomCamera(IAscomDevice device, IMountClock clock, AscomCameraLimits limits)
    {
        this.device = device;
        this.clock = clock;
        this.limits = limits;
        Capabilities = new CameraCapabilities(new[] { CameraLens.Wide }, new ClosedRange(1, 1), new ClosedRange(FixedIso, FixedIso), new ClosedRange(1, 1), false);
    }

    /// <summary>What the camera offers.</summary>
    public CameraCapabilities Capabilities { get; private set; }

    /// <summary>Whether an error means that the connection is gone.</summary>
    /// <param name="error">The error.</param>
    /// <returns>True when only connecting again can help.</returns>
    public static bool IsLoss(AscomException error) => error.IsLoss;

    /// <summary>Opens a driver, connects it to its camera and asks what the camera can do.</summary>
    /// <param name="open">Opens the driver.</param>
    /// <param name="clock">Time for the exposures.</param>
    /// <param name="limits">How long the driver may take.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The camera.</returns>
    /// <exception cref="AscomException">When that fails; the driver is let go again.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public static async Task<AscomCamera> ConnectAsync(
        Func<CancellationToken, Task<IAscomDevice>> open, IMountClock clock, AscomCameraLimits limits, CancellationToken cancellationToken)
    {
        AscomCamera camera = new(await AscomDriver.AnswerAsync(open, limits.Connect, Texts.Get("AscomNoAnswer"), cancellationToken).ConfigureAwait(false), clock, limits);
        try
        {
            await camera.InTimeAsync(token => camera.device.SetAsync("Connected", true, token), limits.Connect, cancellationToken).ConfigureAwait(false);
            if (!await camera.GetAsync<bool>("Connected", cancellationToken).ConfigureAwait(false))
                throw new AscomException(AscomErrorKind.NotConnected, Texts.Get("AscomCameraNotFound"));
            await camera.LearnAsync(cancellationToken).ConfigureAwait(false);
            return camera;
        }
        catch
        {
            await camera.CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The nearest settings that the camera has.</summary>
    /// <param name="wanted">The settings asked for.</param>
    /// <returns>The settings to use.</returns>
    public CameraSettings Fit(CameraSettings wanted)
    {
        CameraSettings s = Capabilities.Clamped(wanted);
        if (sensor.ZoomRange.Upper > 1) s = s with { Zoom = ZwoRegion.SnappedZoom(s.Zoom) };
        return isos is null ? s : s with { Iso = isos[NearestIso(s.Iso)] };
    }

    /// <summary>
    /// Sets the gain for the first picture. A driver that refuses it counts as one without gain control, so that the camera
    /// still works, with the gain it has.
    /// </summary>
    /// <param name="wanted">The settings asked for.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The nearest settings that the camera has.</returns>
    public async Task<CameraSettings> PrepareAsync(CameraSettings wanted, CancellationToken cancellationToken)
    {
        try { await UseGainAsync(Fit(wanted), cancellationToken).ConfigureAwait(false); }
        catch (AscomException e) when (!IsLoss(e))
        {
            gains = null;
            isos = null;
            Offer(Capabilities.ExposureRange);
        }
        return Fit(wanted);
    }

    /// <summary>Sets the gain, unless the camera has it already or has none to set.</summary>
    /// <param name="settings">Settings from <see cref="Fit"/>.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    public async Task UseGainAsync(CameraSettings settings, CancellationToken cancellationToken)
    {
        int gain;
        if (isos is not null) gain = NearestIso(settings.Iso);
        else if (gains is { } range) gain = Math.Clamp(ZWOGain.Gain(settings.Iso), range.Lowest, range.Highest);
        else return;
        if (gain == gainInUse) return;
        gainInUse = null; // unknown until the driver has taken it
        await SetAsync("Gain", gain, cancellationToken).ConfigureAwait(false);
        gainInUse = gain;
    }

    /// <summary>Takes a picture.</summary>
    /// <param name="settings">Settings from <see cref="Fit"/>; the gain is not looked at.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The picture, with the time at which its exposure ended.</returns>
    public Task<CapturedFrame> TakeAsync(CameraSettings settings, CancellationToken cancellationToken) =>
        TakeAsync(settings, sensor.Region(settings.Zoom), false, cancellationToken);

    /// <summary>Takes a picture of the whole field.</summary>
    /// <param name="settings">Settings from <see cref="Fit"/> with a zoom of 1; the gain is not looked at.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The picture.</returns>
    public async Task<LumaImage> TakeFieldAsync(CameraSettings settings, CancellationToken cancellationToken) =>
        (await TakeAsync(settings, sensor.Field, true, cancellationToken).ConfigureAwait(false)).Image;

    /// <summary>Takes a picture of a part of the sensor.</summary>
    /// <param name="settings">Its exposure and zoom.</param>
    /// <param name="wanted">The part.</param>
    /// <param name="marksSaturation">See <see cref="AscomFrameConverter.Luma"/>.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The picture, with the time at which its exposure ended.</returns>
    private async Task<CapturedFrame> TakeAsync(CameraSettings settings, ZwoRegion wanted, bool marksSaturation, CancellationToken cancellationToken)
    {
        double start;
        try { start = await ExposeAsync(readsParts ? wanted : sensor.Region(1), settings.ExposureDuration, cancellationToken).ConfigureAwait(false); }
        catch (AscomException e) when (!IsLoss(e) && readsParts && wanted.Width < sensor.Width)
        {
            readsParts = false; // some drivers only read the whole sensor; the middle is then cut out below
            start = await ExposeAsync(sensor.Region(1), settings.ExposureDuration, cancellationToken).ConfigureAwait(false);
        }
        double end = start + settings.ExposureDuration;
        await clock.SleepAsync(end - clock.Now, cancellationToken).ConfigureAwait(false);
        while (!await GetAsync<bool>("ImageReady", cancellationToken).ConfigureAwait(false))
        {
            if (await OptionalAsync<int>("CameraState", cancellationToken).ConfigureAwait(false) == ErrorState)
                throw new AscomException(AscomErrorKind.Refused, Texts.Get("AscomExposureFailed"));
            if (clock.Now > end + ReadoutTime) throw new AscomException(AscomErrorKind.Unreachable, Texts.Get("AscomPictureLate"));
            await clock.SleepAsync(PollInterval, cancellationToken).ConfigureAwait(false);
        }
        AscomImage image = await InTimeAsync(token => device.GetAsync<AscomImage>("ImageArray", token), limits.Download, cancellationToken).ConfigureAwait(false);
        isExposing = false;
        if (image.Width < wanted.Downscale || image.Height < wanted.Downscale)
            throw new AscomException(AscomErrorKind.Refused, Texts.Format("AscomPictureSize", image.Width, image.Height));
        // The middle is cut out here when the driver gave the whole sensor, asked for or not.
        bool cuts = wanted.Width < sensor.Width && (!readsParts || (image.Width == sensor.Width && image.Height == sensor.Height));
        ZwoRegion part = cuts ? ZwoRegion.Centered(image.Width, image.Height, settings.Zoom) with { Downscale = wanted.Downscale }
            : new ZwoRegion(0, 0, image.Width, image.Height, wanted.Downscale);
        return new CapturedFrame(AscomFrameConverter.Luma(image, part, white, marksSaturation), end);
    }

    /// <summary>Gets the camera ready for another exposure after one failed.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task. Fails when the connection turns out to be gone.</returns>
    public async Task RecoverAsync(CancellationToken cancellationToken)
    {
        if (!await GetAsync<bool>("Connected", cancellationToken).ConfigureAwait(false))
            throw new AscomException(AscomErrorKind.NotConnected, Texts.Get("AscomCameraNotFound"));
        regionInUse = null;
        await AbortAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends an exposure, disconnects and lets the driver go. Never faults.</summary>
    /// <returns>A task.</returns>
    public async Task CloseAsync()
    {
        try
        {
            if (!isLost) await AbortAsync(CancellationToken.None).ConfigureAwait(false);
            if (!isLost) await SetAsync("Connected", false, CancellationToken.None).ConfigureAwait(false);
        }
        catch (AscomException) { } // it is let go below all the same
        finally { device.Dispose(); }
    }

    /// <summary>Asks what the camera can do.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    private async Task LearnAsync(CancellationToken cancellationToken)
    {
        // Another program may have left the camera binning.
        foreach (string binning in new[] { "BinX", "BinY" })
            if (await OptionalAsync<int>(binning, cancellationToken).ConfigureAwait(false) is not (null or 1)) await SetAsync(binning, 1, cancellationToken).ConfigureAwait(false);
        int width = await GetAsync<int>("CameraXSize", cancellationToken).ConfigureAwait(false);
        int height = await GetAsync<int>("CameraYSize", cancellationToken).ConfigureAwait(false);
        if (width < 16 || height < 16) throw new AscomException(AscomErrorKind.Refused, Texts.Format("AscomSensorSize", width, height));
        sensor = new AscomSensor(width, height, await OptionalAsync<int>("SensorType", cancellationToken).ConfigureAwait(false));
        white = await OptionalAsync<int>("MaxADU", cancellationToken).ConfigureAwait(false) is > 0 and { } most ? most : ushort.MaxValue;
        canAbort = await OptionalAsync<bool>("CanAbortExposure", cancellationToken).ConfigureAwait(false) ?? false;
        await LearnGainAsync(cancellationToken).ConfigureAwait(false);

        double longest = await OptionalAsync<double>("ExposureMax", cancellationToken).ConfigureAwait(false) is > 0 and { } max ? Math.Min(max, LongestExposure) : LongestExposure;
        double shortest = await OptionalAsync<double>("ExposureMin", cancellationToken).ConfigureAwait(false) is > 0 and { } min ? min : UsualShortestExposure;
        Offer(new ClosedRange(Math.Min(shortest, longest), longest));
    }

    /// <summary>Works out <see cref="Capabilities"/> from the gain and the sensor.</summary>
    /// <param name="exposures">The exposures, seconds.</param>
    private void Offer(ClosedRange exposures)
    {
        ClosedRange sensitivity = isos is not null ? new ClosedRange(isos.Min(), isos.Max())
            : gains is { } g ? new ClosedRange(ZWOGain.IsoEquivalent(g.Lowest), ZWOGain.IsoEquivalent(g.Highest))
            : new ClosedRange(FixedIso, FixedIso);
        Capabilities = new CameraCapabilities(new[] { CameraLens.Wide }, exposures, sensitivity, sensor.ZoomRange, supportsFocusLock: false,
            isos is not null ? Sensitivity.Iso : Sensitivity.Gain, isoSteps: isos?.Order().ToArray(), onlyWholeZoom: true);
    }

    /// <summary>
    /// Finds out how the gain is set: as a number in a range, or as an entry of a list such as "ISO 200", "ISO 1600". A
    /// list without numbers does not say which entry is brighter, so the gain then stays as set in the driver.
    /// </summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    private async Task LearnGainAsync(CancellationToken cancellationToken)
    {
        if (await OptionalAsync<int>("Gain", cancellationToken).ConfigureAwait(false) is not { } now) return;
        if (await OptionalAsync<int>("GainMin", cancellationToken).ConfigureAwait(false) is { } lowest
            && await OptionalAsync<int>("GainMax", cancellationToken).ConfigureAwait(false) is { } highest)
        {
            if (lowest <= highest) gains = (lowest, highest);
        }
        else if (await OptionalListAsync("Gains", cancellationToken).ConfigureAwait(false) is { Length: > 0 } names)
        {
            double[] numbers = names.Select(n => double.TryParse(LastNumber().Match(n).Value, NumberStyles.None, CultureInfo.InvariantCulture, out double iso) ? iso : 0).ToArray();
            if (numbers.All(n => n > 0) && numbers.Distinct().Count() == numbers.Length) isos = numbers;
        }
        gainInUse = now;
    }

    /// <summary>The entry of the driver's list that is nearest to an ISO.</summary>
    /// <param name="iso">The ISO, more than 0.</param>
    /// <returns>Its index.</returns>
    private int NearestIso(double iso) => Enumerable.Range(0, isos!.Length).MinBy(i => Math.Abs(Math.Log(isos[i] / iso)));

    /// <summary>Chooses the part of the sensor and starts an exposure.</summary>
    /// <param name="region">The part.</param>
    /// <param name="seconds">The exposure.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>When the exposure was asked for. Some drivers answer only when it is over.</returns>
    private async Task<double> ExposeAsync(ZwoRegion region, double seconds, CancellationToken cancellationToken)
    {
        if (region != regionInUse)
        {
            regionInUse = null;
            // From the corner, so that the part is inside the sensor after every step.
            await SetAsync("StartX", 0, cancellationToken).ConfigureAwait(false);
            await SetAsync("StartY", 0, cancellationToken).ConfigureAwait(false);
            await SetAsync("NumX", region.Width, cancellationToken).ConfigureAwait(false);
            await SetAsync("NumY", region.Height, cancellationToken).ConfigureAwait(false);
            if (region.X != 0) await SetAsync("StartX", region.X, cancellationToken).ConfigureAwait(false);
            if (region.Y != 0) await SetAsync("StartY", region.Y, cancellationToken).ConfigureAwait(false);
            regionInUse = region;
        }
        isExposing = true; // also when the request is cancelled: it may have been carried out
        double start = clock.Now;
        await InTimeAsync(token => device.CallAsync("StartExposure", token, ("Duration", seconds), ("Light", true)), limits.Request + TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
        return start;
    }

    /// <summary>Ends an exposure early, if there is one and the driver can.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task. Fails only when the connection is gone.</returns>
    private async Task AbortAsync(CancellationToken cancellationToken)
    {
        if (!isExposing || !canAbort) return;
        isExposing = false;
        try { await InTimeAsync(token => device.CallAsync("AbortExposure", token), limits.Request, cancellationToken).ConfigureAwait(false); }
        catch (AscomException e) when (!IsLoss(e)) { } // nothing was being exposed any more
    }

    /// <summary>Reads a property.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="property">Its name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The value.</returns>
    private Task<T> GetAsync<T>(string property, CancellationToken cancellationToken) =>
        InTimeAsync(token => device.GetAsync<T>(property, token), limits.Request, cancellationToken);

    /// <summary>Reads a property that a driver may not have.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="property">Its name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The value, or null when the driver does not give it.</returns>
    private async Task<T?> OptionalAsync<T>(string property, CancellationToken cancellationToken) where T : struct
    {
        try { return await GetAsync<T>(property, cancellationToken).ConfigureAwait(false); }
        catch (AscomException e) when (!IsLoss(e)) { return null; }
    }

    /// <summary>Reads a list of names that a driver may not have.</summary>
    /// <param name="property">Its name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The names, or null when the driver does not give them.</returns>
    private async Task<string[]?> OptionalListAsync(string property, CancellationToken cancellationToken)
    {
        try { return await GetAsync<string[]>(property, cancellationToken).ConfigureAwait(false); }
        catch (AscomException e) when (!IsLoss(e)) { return null; }
    }

    /// <summary>Sets a property.</summary>
    /// <param name="property">Its name.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    private Task SetAsync(string property, object value, CancellationToken cancellationToken) =>
        InTimeAsync(token => device.SetAsync(property, value, token), limits.Request, cancellationToken);

    /// <summary>Makes a request without a result, and notes when the connection is gone.</summary>
    /// <param name="request">The request.</param>
    /// <param name="limit">How long it may take.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task.</returns>
    private Task InTimeAsync(Func<CancellationToken, Task> request, TimeSpan limit, CancellationToken cancellationToken) => InTimeAsync(async token =>
    {
        await request(token).ConfigureAwait(false);
        return true;
    }, limit, cancellationToken);

    /// <summary>Makes a request, and notes when the connection is gone.</summary>
    /// <typeparam name="T">The type of its result.</typeparam>
    /// <param name="request">The request.</param>
    /// <param name="limit">How long it may take.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Its result.</returns>
    private async Task<T> InTimeAsync<T>(Func<CancellationToken, Task<T>> request, TimeSpan limit, CancellationToken cancellationToken)
    {
        try { return await AscomDriver.AnswerAsync(request, limit, Texts.Get("AscomNoAnswer"), cancellationToken).ConfigureAwait(false); }
        catch (AscomException e) when (IsLoss(e))
        {
            isLost = true;
            throw;
        }
    }

    /// <summary>The last number in the name of a gain.</summary>
    /// <returns>The expression.</returns>
    [GeneratedRegex(@"[0-9]+(?=[^0-9]*$)")]
    private static partial Regex LastNumber();
}
