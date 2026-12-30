// Coaxis.Core/SyntheticFrameSource.cs
// Purpose:
//   A simulated defocused star of an SCT, or field of stars of an RC, that behaves like a camera
//   (exposure, ISO, zoom, focus, seeing jitter). The mount moves the stars, and the screws change
//   their shape; used by the simulated camera mode, demos and tests (port of
//   SyntheticFrameSource.swift, which has only the SCT).
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using System.Collections.ObjectModel;
using System.Threading.Channels;

namespace Coaxis.Core;

/// <summary>
/// A simulated defocused star for demos and tests, or with <see cref="SceneSettings.Rc"/> the centre star and the field stars
/// of an RC. It responds to exposure, ISO, zoom and focus like a real camera would, and adds seeing jitter; the simulated
/// mount moves the stars. The screws move the shadow, and those of an RC also change the astigmatism of the field stars.
/// Thread-safe (a Swift actor).
/// </summary>
public sealed class SyntheticFrameSource : IFrameSource
{
    /// <summary>
    /// What the simulated camera sees. Swift's <c>SyntheticFrameSource.Scene</c>, renamed because C# cannot have a nested
    /// type and a property both named Scene. Swift's defaults; compares by value.
    /// </summary>
    public sealed record SceneSettings
    {
        /// <summary>The screw responses (a read-only copy).</summary>
        private readonly ReadOnlyDictionary<ScrewID, Point2> screwResponses = DefaultScrewResponses;

        /// <summary>
        /// Shadow movement per full turn of tightening each screw, pixels at zoom 1: three directions 120 degrees apart
        /// (from 100 degrees), 16 pixels each (1/8 turn is about 2 pixels).
        /// </summary>
        public static ReadOnlyDictionary<ScrewID, Point2> DefaultScrewResponses { get; } = MakeDefaultScrewResponses();

        /// <summary>Frame width, pixels; must be positive or the stream ends. Default 960.</summary>
        public int Width { get; init; } = 960;

        /// <summary>Frame height, pixels; must be positive or the stream ends. Default 540.</summary>
        public int Height { get; init; } = 540;

        /// <summary>Star center relative to the frame center, pixels at zoom 1. Default zero.</summary>
        public Point2 StarOffset { get; init; } = new(0, 0);

        /// <summary>Shadow offset at zoom 1, pixels. Zero = collimated. Default (6, -3).</summary>
        public Point2 ShadowOffset { get; init; } = new(6, -3);

        /// <summary>Outer radius at zoom 1, pixels. Default 70.</summary>
        public double OuterRadius { get; init; } = 70.0;

        /// <summary>Shadow radius at zoom 1, pixels. Default 25.</summary>
        public double InnerRadius { get; init; } = 25.0;

        /// <summary>
        /// How far the star is from focus: 1 for the radii above outside focus, -1 for the same size inside focus, 0 in
        /// focus. The ring grows with the distance. <see cref="ShadowOffset"/> comes from a tilted mirror, whose coma moves
        /// the shadow by the same amount in the same direction at any distance and on both sides. Default 1.
        /// </summary>
        public double Defocus { get; init; } = 1;

        /// <summary>RMS image motion from seeing, pixels. Default 0.6.</summary>
        public double SeeingJitter { get; init; } = 0.6;

        /// <summary>Read noise sigma at ISO 400, levels. Default 3.</summary>
        public double Noise { get; init; } = 3.0;

        /// <summary>Frame rate, frames per second; the frame interval is the longer of 1 / rate and the exposure. Default 10.</summary>
        public double FramesPerSecond { get; init; } = 10.0;

        /// <summary>
        /// The optics and the field stars of an RC telescope, whose centre star the other settings describe; null for an SCT.
        /// With it, <see cref="ShadowOffset"/> and <see cref="ScrewResponses"/> are not used. Default null.
        /// </summary>
        public RcTelescope? Rc { get; init; }

        /// <summary>An RC telescope with both mirrors out of alignment. The frame has the shape of a 4144 x 2822 sensor.</summary>
        public static SceneSettings DefaultRc { get; } = new() { Height = 654, OuterRadius = 60, InnerRadius = 27, Rc = new RcTelescope() };

        /// <summary>
        /// Shadow movement per full turn of tightening each screw, pixels at zoom 1. A screw missing here does
        /// nothing. The setter keeps its own copy (Swift dictionaries are values).
        /// </summary>
        /// <exception cref="ArgumentNullException">When set to null.</exception>
        public IReadOnlyDictionary<ScrewID, Point2> ScrewResponses
        {
            get => screwResponses;
            init => screwResponses = new ReadOnlyDictionary<ScrewID, Point2>(
                new Dictionary<ScrewID, Point2>(value ?? throw new ArgumentNullException(nameof(ScrewResponses))));
        }

        /// <summary>Value equality, comparing the screw responses by content like Swift's Equatable.</summary>
        /// <param name="other">The other scene.</param>
        /// <returns>True when every field is equal.</returns>
        public bool Equals(SceneSettings? other) =>
            other is not null && Width == other.Width && Height == other.Height && StarOffset.Equals(other.StarOffset)
            && ShadowOffset.Equals(other.ShadowOffset) && OuterRadius.Equals(other.OuterRadius)
            && InnerRadius.Equals(other.InnerRadius) && Defocus.Equals(other.Defocus) && SeeingJitter.Equals(other.SeeingJitter) && Noise.Equals(other.Noise)
            && FramesPerSecond.Equals(other.FramesPerSecond) && Equals(Rc, other.Rc) && screwResponses.Count == other.screwResponses.Count
            && screwResponses.All(kv => other.screwResponses.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value));

        /// <summary>Hash consistent with <see cref="Equals(SceneSettings?)"/> (responses in screw order).</summary>
        /// <returns>The hash code.</returns>
        public override int GetHashCode()
        {
            var h = new HashCode();
            h.Add(Width); h.Add(Height); h.Add(StarOffset); h.Add(ShadowOffset); h.Add(OuterRadius); h.Add(InnerRadius); h.Add(Defocus);
            h.Add(SeeingJitter); h.Add(Noise); h.Add(FramesPerSecond); h.Add(Rc);
            foreach (var kv in screwResponses.OrderBy(kv => kv.Key)) { h.Add(kv.Key); h.Add(kv.Value); }
            return h.ToHashCode();
        }

        /// <summary>Builds <see cref="DefaultScrewResponses"/> with Swift's operations.</summary>
        /// <returns>One response per screw.</returns>
        private static ReadOnlyDictionary<ScrewID, Point2> MakeDefaultScrewResponses()
        {
            // How far a full turn moves the pattern, in pixels.
            const double magnitude = 16.0; // 1/8 turn is about 2 px
            // Direction of the first screw's response, in radians.
            const double baseAngle = 100.0 * Math.PI / 180;
            var r = new Dictionary<ScrewID, Point2>();
            for (int k = 0; k < ScrewIDs.AllCases.Count; k++)
            {
                double a = baseAngle + (double)k * 2 * Math.PI / 3;
                r[ScrewIDs.AllCases[k]] = new Point2(Math.Cos(a), Math.Sin(a)) * magnitude;
            }
            return new ReadOnlyDictionary<ScrewID, Point2>(r);
        }
    }

    /// <summary>The radius of the star in focus at zoom 1, pixels: the seeing keeps it from becoming a point.</summary>
    private const double FocusedRadius = 3;

    /// <summary>How much the seeing changes a star's shape, compared with how much it moves the star.</summary>
    private const double ShapeSeeing = 0.3;

    /// <summary>How many times finer the picture of the whole field is than a frame at zoom 1.</summary>
    private const int FieldScale = 2;

    /// <summary>Longest wait between frames, seconds; longer (or infinite) intervals are cut to this. Swift has no limit.</summary>
    private const double MaxIntervalSeconds = 3600;

    /// <summary>Frame interval used when both the frame rate and the exposure give none (NaN or not positive), seconds.</summary>
    private const double FallbackIntervalSeconds = 0.1;

    /// <summary>The seed unless another is given, the same as in Swift.</summary>
    private const ulong DefaultSeed = 42;

    /// <summary>Guards every field below; frames are rendered and published while holding it, like a Swift actor.</summary>
    private readonly object gate = new();

    /// <summary>Seeing and noise-seed generator; never reset.</summary>
    private readonly SplitMix64 rng;

    /// <summary>The current scene.</summary>
    private SceneSettings scene;

    /// <summary>The applied (clamped) camera settings.</summary>
    private CameraSettings settings = new();

    /// <summary>The current stream; null when stopped.</summary>
    private Channel<CapturedFrame>? channel;

    /// <summary>Cancels the current frame loop; null when stopped.</summary>
    private CancellationTokenSource? loopCancel;

    /// <summary>The current frame loop; null when stopped.</summary>
    private Task? loop;

    /// <summary>Frames rendered since creation (never reset); timestamps are this over the frame rate.</summary>
    private ulong frameIndex;

    /// <summary>Creates a source with the default scene.</summary>
    public SyntheticFrameSource()
        : this(new SceneSettings())
    {
    }

    /// <summary>Creates a source.</summary>
    /// <param name="scene">The starting scene.</param>
    /// <param name="seed">The seed of the seeing and the noise: the same seed gives the same pictures.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="scene"/> is null.</exception>
    public SyntheticFrameSource(SceneSettings scene, ulong seed = DefaultSeed)
    {
        ArgumentNullException.ThrowIfNull(scene);
        rng = new SplitMix64(seed);
        this.scene = scene;
    }

    /// <summary>What the simulated camera supports: both lenses, 1 ms to 1 s, ISO 50 to 3200, zoom 1 to 5, focus lock.</summary>
    public CameraCapabilities Capabilities { get; } = new(
        Array.AsReadOnly(new[] { CameraLens.Wide, CameraLens.Telephoto }),
        new ClosedRange(0.001, 1), new ClosedRange(50, 3200), new ClosedRange(1, 5), supportsFocusLock: true);

    /// <summary>The current scene (read-only; change it with the methods below).</summary>
    public SceneSettings Scene
    {
        get { lock (gate) return scene; }
    }

    /// <summary>Replaces the scene.</summary>
    /// <param name="scene">The new scene.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="scene"/> is null.</exception>
    public void SetScene(SceneSettings scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        lock (gate) this.scene = scene;
    }

    /// <summary>Moves the star in the field (used by the simulated mount).</summary>
    /// <param name="delta">Movement at zoom 1, pixels.</param>
    public void MoveStar(Point2 delta)
    {
        lock (gate) scene = scene with { StarOffset = scene.StarOffset + delta };
    }

    /// <summary>Moves the shadow of a simulated SCT directly.</summary>
    /// <param name="delta">Movement at zoom 1, pixels.</param>
    public void MoveShadow(Point2 delta)
    {
        lock (gate) scene = scene with { ShadowOffset = scene.ShadowOffset + delta };
    }

    /// <summary>Sets how far the primary's screws of a simulated RC move the stars; ignored for an SCT.</summary>
    /// <param name="shift">See <see cref="RcTelescope.StarShift"/>.</param>
    public void SetStarShift(double shift)
    {
        lock (gate) if (scene.Rc is { } rc) scene = scene with { Rc = rc with { StarShift = shift } };
    }

    /// <summary>Focuses the telescope (used by the simulated focuser).</summary>
    /// <param name="defocus">The distance from focus; see <see cref="SceneSettings.Defocus"/>.</param>
    public void SetDefocus(double defocus)
    {
        lock (gate) scene = scene with { Defocus = defocus };
    }

    /// <summary>Simulates turning a screw; does nothing for a screw with no response.</summary>
    /// <param name="screw">The screw.</param>
    /// <param name="turns">Turns; positive tightens.</param>
    /// <param name="mirror">The mirror of an RC that the screw tilts. An SCT has only one set of screws, which is turned in any case.</param>
    public void TurnScrew(ScrewID screw, double turns, Mirror mirror = Mirror.Secondary)
    {
        lock (gate)
        {
            if (scene.Rc is { } rc)
            {
                RcTelescope turned = rc.Turned(mirror, screw, turns);
                scene = scene with { Rc = turned, StarOffset = scene.StarOffset + (turned.Primary.Tilt - rc.Primary.Tilt) * rc.StarShift };
                return;
            }
            if (!scene.ScrewResponses.TryGetValue(screw, out var r)) return;
            scene = scene with { ShadowOffset = scene.ShadowOffset + r * turns };
        }
    }

    /// <summary>
    /// Starts rendering frames: the first at once, then one per frame interval. Ends any previous stream. The stream keeps
    /// only the newest unread frame. It also ends when the scene cannot be rendered (a size that is not positive), where
    /// Swift would trap.
    /// </summary>
    /// <param name="settings">Requested settings; clamped to <see cref="Capabilities"/>.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The stream, the capabilities and the clamped settings.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="settings"/> is null.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is already cancelled.</exception>
    public async Task<FrameStreamStart> StartAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();
        Task? previous;
        FrameStreamStart start;
        lock (gate)
        {
            previous = StopLoop();
            var ch = Channel.CreateBounded<CapturedFrame>(new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleWriter = true,
            });
            channel = ch;
            this.settings = Capabilities.Clamped(settings);
            var cts = new CancellationTokenSource();
            loopCancel = cts;
            loop = Task.Run(() => RunLoop(ch, cts.Token), CancellationToken.None);
            start = new FrameStreamStart(ch.Reader.ReadAllAsync(CancellationToken.None), Capabilities, this.settings);
        }
        if (previous is not null) await previous.ConfigureAwait(false);
        return start;
    }

    /// <summary>Applies new settings (also while stopped); the next frame uses them.</summary>
    /// <param name="settings">Requested settings; clamped to <see cref="Capabilities"/>.</param>
    /// <param name="cancellationToken">Not used; the call completes at once.</param>
    /// <returns>The clamped settings and the (unchanged) capabilities.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="settings"/> is null.</exception>
    public Task<(CameraSettings Settings, CameraCapabilities Capabilities)> ApplyAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (gate)
        {
            this.settings = Capabilities.Clamped(settings);
            return Task.FromResult((this.settings, Capabilities));
        }
    }

    /// <inheritdoc/>
    /// <remarks>True for an RC: an SCT has only the centre star.</remarks>
    public bool HasField
    {
        get { lock (gate) return scene.Rc is not null; }
    }

    /// <inheritdoc/>
    /// <remarks>The frames go on meanwhile, because nothing is moved for the picture.</remarks>
    public async Task<FieldPicture> CaptureFieldAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        CameraSettings used = Capabilities.Clamped(settings) with { Zoom = 1, Lens = CameraLens.Wide };
        await Task.Delay(TimeSpan.FromSeconds(used.ExposureDuration), cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => new FieldPicture(RenderField(used), used), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Draws the whole field of an RC as it is now.</summary>
    /// <param name="used">Settings within <see cref="Capabilities"/>.</param>
    /// <returns>The picture.</returns>
    /// <exception cref="NotSupportedException">When the scene is an SCT.</exception>
    internal LumaImage RenderField(CameraSettings used)
    {
        SceneSettings s;
        List<FieldRenderer.Star> stars;
        ulong seed;
        double edgeWidth = EdgeWidth(used) * FieldScale;
        lock (gate)
        {
            s = scene;
            if (s.Rc is not { } rc) throw new NotSupportedException();
            stars = RcStars(rc, s.Width * FieldScale, s.Height * FieldScale, FieldScale, Brightness(used), s.SeeingJitter * FieldScale);
            seed = rng.Next();
        }
        // Drawn without the lock, so that the frames do not wait. Each pixel averages a quarter as much of the sensor, so it has twice the noise.
        return FieldRenderer.Render(s.Width * FieldScale, s.Height * FieldScale, stars, Background, edgeWidth, Noise(s, used) * FieldScale, seed);
    }

    /// <summary>Stops rendering and ends the stream (a frame already sent can still be read). Harmless when stopped.</summary>
    /// <returns>A task that completes when the frame loop has finished.</returns>
    public async Task StopAsync()
    {
        Task? previous;
        lock (gate) previous = StopLoop();
        if (previous is not null) await previous.ConfigureAwait(false);
    }

    /// <summary>Cancels the frame loop and ends the stream. Call with <see cref="gate"/> held.</summary>
    /// <returns>The loop that was running, to wait for outside the lock; null when none was.</returns>
    private Task? StopLoop()
    {
        var previous = loop;
        loopCancel?.Cancel();
        loopCancel?.Dispose();
        loopCancel = null;
        loop = null;
        channel?.Writer.TryComplete();
        channel = null;
        return previous;
    }

    /// <summary>Renders frames until cancelled, waiting the frame interval between them.</summary>
    /// <param name="ch">The stream to write to.</param>
    /// <param name="token">Cancels the loop.</param>
    /// <returns>A task that completes when the loop ends; it never faults.</returns>
    private async Task RunLoop(Channel<CapturedFrame> ch, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            double interval;
            try
            {
                if (EmitFrame(ch, token) is not { } next) return;
                interval = next;
            }
            catch (Exception)
            {
                // The scene cannot be rendered (an ArgumentOutOfRangeException for a bad size, where Swift traps):
                // end the stream rather than fault a loop nobody awaits.
                ch.Writer.TryComplete();
                return;
            }
            try
            {
                await Task.Delay(Delay(interval), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>The wait for a frame interval: NaN or not positive is no wait (RenderFrame never returns one), and the wait is at most <see cref="MaxIntervalSeconds"/>.</summary>
    /// <param name="seconds">The interval; any value.</param>
    /// <returns>A delay Task.Delay accepts.</returns>
    private static TimeSpan Delay(double seconds) =>
        !(seconds > 0) ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Min(seconds, MaxIntervalSeconds));

    /// <summary>Renders and publishes one frame (see <see cref="RenderFrame(CancellationToken)"/>), holding the lock throughout.</summary>
    /// <param name="ch">The stream to write to.</param>
    /// <param name="token">The loop's token; nothing is drawn or sent once it is cancelled.</param>
    /// <returns>The delay until the next frame, seconds (Swift's <c>max(1 / fps, exposure)</c>); null when cancelled.</returns>
    /// <exception cref="ArgumentOutOfRangeException">When the scene size is not positive or too large.</exception>
    private double? EmitFrame(Channel<CapturedFrame> ch, CancellationToken token)
    {
        // Render and publish under the lock, like Swift's actor: a change to the scene or settings waits for the frame
        // being rendered, so once it returns at most one frame from before it (the one in the buffer) can still be read.
        lock (gate)
        {
            if (RenderFrame(token) is not { } rendered) return null;
            ch.Writer.TryWrite(rendered.Frame);
            return rendered.Interval;
        }
    }

    /// <summary>
    /// Renders the next frame from the current scene and settings without publishing it, drawing the seeing jitter and
    /// noise seed and advancing the frame count exactly as Swift's <c>emitFrame</c> does. The frame loop uses it; tests
    /// call it to step the source without depending on timing.
    /// </summary>
    /// <param name="token">Nothing is drawn when it is cancelled. Default: none.</param>
    /// <returns>
    /// The frame and the delay until the next one, seconds: Swift's <c>max(1 / fps, exposure)</c>, or when that is NaN or
    /// not positive the exposure, or <see cref="FallbackIntervalSeconds"/> when the exposure is NaN or not positive too.
    /// Null when <paramref name="token"/> is cancelled.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">When the scene size is not positive or too large.</exception>
    internal (CapturedFrame Frame, double Interval)? RenderFrame(CancellationToken token = default)
    {
        lock (gate)
        {
            if (token.IsCancellationRequested) return null;
            var s = settings;
            double lensScale = s.Lens == CameraLens.Telephoto ? 2.0 : 1.0;
            double zoom = s.Zoom * lensScale;
            // The same light spread over a larger disk when zoomed in.
            double brightness = Brightness(s) / (zoom * zoom);
            double edgeWidth = EdgeWidth(s);
            double noise = Noise(scene, s);
            var image = scene.Rc is { } rc
                ? FieldRenderer.Render(scene.Width, scene.Height, RcStars(rc, scene.Width, scene.Height, zoom, brightness, scene.SeeingJitter), Background, edgeWidth, noise, rng.Next())
                : RenderSct(zoom, brightness, edgeWidth, noise);
            frameIndex = unchecked(frameIndex + 1);
            double timestamp = (double)frameIndex / scene.FramesPerSecond;
            double interval = SwiftMath.Max(1 / scene.FramesPerSecond, s.ExposureDuration);
            // A NaN or zero interval (a NaN or infinite frame rate) would make the loop spin; Swift sleeps NaN seconds or traps.
            if (!(interval > 0)) interval = s.ExposureDuration > 0 ? s.ExposureDuration : FallbackIntervalSeconds;
            return (new CapturedFrame(image, timestamp), interval);
        }
    }

    /// <summary>The sky's level.</summary>
    private static double Background => new StarRenderer.Defocused().Background;

    /// <summary>The brightness of the centre star's ring at zoom 1 and a <see cref="SceneSettings.Defocus"/> of 1.</summary>
    /// <param name="s">The camera's settings.</param>
    /// <returns>The brightness, levels.</returns>
    private static double Brightness(CameraSettings s) => 170 * (s.ExposureDuration * s.Iso) / (400.0 / 30);

    /// <summary>How soft the camera's own focus makes the edges.</summary>
    /// <param name="s">The camera's settings.</param>
    /// <returns>The softness, pixels.</returns>
    private static double EdgeWidth(CameraSettings s) => 1.5 + 25 * Math.Abs(1 - s.LensPosition);

    /// <summary>The read noise of a frame.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="s">The camera's settings.</param>
    /// <returns>Its sigma, levels.</returns>
    private static double Noise(SceneSettings scene, CameraSettings s) => scene.Noise * Math.Sqrt(s.Iso / 400);

    /// <summary>Draws the star of an SCT. Call with <see cref="gate"/> held.</summary>
    /// <param name="zoom">The scale of the picture.</param>
    /// <param name="brightness">The ring's brightness at a <see cref="SceneSettings.Defocus"/> of 1, levels.</param>
    /// <param name="edgeWidth">Edge softness, pixels.</param>
    /// <param name="noise">Read noise sigma, levels.</param>
    /// <returns>The picture.</returns>
    private LumaImage RenderSct(double zoom, double brightness, double edgeWidth, double noise)
    {
        double jx = rng.NextGaussian();
        double jy = rng.NextGaussian();
        var jitter = new Point2(jx, jy) * scene.SeeingJitter;
        var center = new Point2((double)(scene.Width - 1) / 2, (double)(scene.Height - 1) / 2)
                     + scene.StarOffset * zoom + jitter;
        double size = Math.Max(Math.Abs(scene.Defocus), FocusedRadius / scene.OuterRadius);
        double sx = rng.NextGaussian();
        double sy = rng.NextGaussian();
        var shadowOffset = scene.ShadowOffset * zoom + new Point2(sx, sy) * (scene.SeeingJitter * ShapeSeeing);
        ulong seed = rng.Next();
        return StarRenderer.Render(new StarRenderer.Defocused
        {
            Width = scene.Width,
            Height = scene.Height,
            Center = center,
            OuterRadius = scene.OuterRadius * size * zoom,
            InnerRadius = scene.InnerRadius * Math.Abs(scene.Defocus) * zoom,
            ShadowOffset = shadowOffset,
            Brightness = brightness / (size * size), // the same light on a larger disk further from focus
            EdgeWidth = edgeWidth,
            Noise = noise,
            Seed = seed,
        });
    }

    /// <summary>
    /// Places the centre star and the field stars of an RC. The seeing moves and deforms each star by itself, because their light
    /// comes through different air. Call with <see cref="gate"/> held.
    /// </summary>
    /// <param name="rc">The telescope.</param>
    /// <param name="width">The picture's width, pixels.</param>
    /// <param name="height">The picture's height, pixels.</param>
    /// <param name="zoom">The scale of the picture.</param>
    /// <param name="brightness">The centre star's brightness at a <see cref="SceneSettings.Defocus"/> of 1, levels.</param>
    /// <param name="seeing">RMS movement of a star, pixels of the picture.</param>
    /// <returns>The stars.</returns>
    private List<FieldRenderer.Star> RcStars(RcTelescope rc, int width, int height, double zoom, double brightness, double seeing)
    {
        var middle = new Point2((double)(width - 1) / 2, (double)(height - 1) / 2);
        double halfDiagonal = new Point2(scene.Width, scene.Height).Length / 2;
        Point2 shadowOffset = (rc.Coma + rc.SecondaryOffset * scene.Defocus) * zoom;
        var stars = new List<FieldRenderer.Star>();
        foreach (RcFieldStar star in rc.FieldStars.Prepend(new RcFieldStar(Point2.Zero, 1)))
        {
            Point2 place = scene.StarOffset + star.Position * halfDiagonal;
            stars.Add(new FieldRenderer.Star(
                middle + place * zoom + Seeing(1),
                scene.OuterRadius * scene.Defocus * zoom,
                scene.InnerRadius / scene.OuterRadius * (scene.Defocus < 0 ? 1 - rc.ShadowGrowth : 1 + rc.ShadowGrowth),
                shadowOffset + Seeing(ShapeSeeing),
                rc.AstigmatismAt(place / halfDiagonal) * zoom + Seeing(ShapeSeeing),
                brightness * star.Brightness,
                scene.OuterRadius * zoom,
                FocusedRadius * zoom));
        }
        return stars;

        // A random vector. Param share: its size compared with the star's movement. Returns: the vector, pixels.
        Point2 Seeing(double share)
        {
            double x = rng.NextGaussian();
            double y = rng.NextGaussian();
            return new Point2(x, y) * (seeing * share);
        }
    }
}
