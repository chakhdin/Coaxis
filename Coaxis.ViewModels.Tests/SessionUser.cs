// Coaxis.ViewModels.Tests/SessionUser.cs
// Purpose:
//   A user at a simulated telescope who knows nothing but what the app says.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>
/// A telescope with a simulated star, an SCT or an RC, and a user who follows the panels and the large display. The app sees it as a real
/// camera; the user turns the screws by hand, not quite as far as told, and every turn moves the star.
/// </summary>
internal sealed class SessionUser : IDisposable
{
    /// <summary>Seconds between two turns of the user, to find the next screw.</summary>
    private const double SecondsPerTurn = 4;

    /// <summary>Frames after which a session counts as endless: 10 minutes.</summary>
    private const int FrameLimit = 6000;

    /// <summary>Runs a test with a fixture on the UI thread, where nobody has named the side of focus.</summary>
    /// <param name="body">The test.</param>
    /// <returns>The running test.</returns>
    public static Task Run(Func<SessionFixture, Task> body) => PanelTests.Run(f =>
    {
        f.Side = null;
        return body(f);
    });

    /// <summary>A star seen through seeing and noise.</summary>
    /// <param name="x">The shadow's offset, pixels of a ring with a radius of 70.</param>
    /// <param name="y">The vertical offset.</param>
    /// <param name="angle">How the camera is turned, degrees: the screws move the shadow in directions turned by this.</param>
    /// <returns>The star.</returns>
    public static SyntheticFrameSource StarWith(double x, double y, double angle = 0) => new(new SyntheticFrameSource.SceneSettings
    {
        Width = 400, Height = 320, ShadowOffset = new Point2(x, y),
        ScrewResponses = SyntheticFrameSource.SceneSettings.DefaultScrewResponses.ToDictionary(r => r.Key, r => Rotated(r.Value, angle)),
    });

    /// <summary>Turns a vector.</summary>
    /// <param name="v">The vector.</param>
    /// <param name="degrees">By how much.</param>
    /// <returns>The turned vector.</returns>
    public static Point2 Rotated(Point2 v, double degrees)
    {
        double a = degrees * Math.PI / 180;
        return new Point2(v.X * Math.Cos(a) - v.Y * Math.Sin(a), v.X * Math.Sin(a) + v.Y * Math.Cos(a));
    }

    /// <summary>
    /// From an empty profile, without a camera at first, with the star out of sight and near focus: following the app leads to
    /// "collimated", and the telescope is. The history has the pictures before and after.
    /// </summary>
    /// <param name="x">The shadow's offset at the start, pixels.</param>
    /// <param name="y">The vertical offset.</param>
    /// <param name="angle">How the camera is turned, degrees.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <param name="hasFocuser">Whether there is a motor focuser.</param>
    public static Task Collimates(double x, double y, double angle, bool hasMount, bool hasFocuser) => Run(async f =>
    {
        SyntheticFrameSource star = StarWith(x, y, angle);
        star.SetScene(star.Scene with { StarOffset = new Point2(700, 100), Defocus = -0.15 });
        using var user = new SessionUser(f, star);
        f.Camera.StartError = new CameraMissingException("No camera found.");
        await user.Open(hasMount, hasFocuser);
        await WaitFor(() => user.Session.StatusMessage is not null, "the missing camera");
        Assert.Equal(GuidancePanel.Camera, user.Panel.Panel);
        f.Camera.StartError = null; // it is plugged in
        await WaitFor(() =>
        {
            f.Time.Advance(TimeSpan.FromSeconds(1));
            return user.Session.CameraCapabilities is not null;
        }, "the camera");

        await user.Follow(() => user.Panel.Panel == GuidancePanel.Collimated);
        Assert.True(star.Scene.ShadowOffset.Length / star.Scene.OuterRadius < 0.015, $"left with {star.Scene.ShadowOffset}");
        Assert.True(user.SmallRounds <= 1, $"{user.SmallRounds} times round the screws: {user.Made}");
        Assert.Contains("collimated with sound", f.Feedback);
        Assert.DoesNotContain(GuidancePanel.Doubtful, user.Seen);
        GuidancePanel[] steps = user.Seen.Where(p => p is not (GuidancePanel.Paused or GuidancePanel.Star)).Distinct().ToArray();
        Assert.Equal(new[] { GuidancePanel.Focus, GuidancePanel.MountCalibration, GuidancePanel.Uncalibrated, GuidancePanel.Calibrating, GuidancePanel.Instructions, GuidancePanel.Collimated }
            .Where(p => hasMount || p != GuidancePanel.MountCalibration), steps);
        Assert.True(user.Seen.Contains(GuidancePanel.Star), string.Join(", ", user.Seen));
        if (hasMount) Assert.Equal(0, user.Recentered);
        Assert.True(star.Scene.StarOffset.Length < 80, $"the star is at {star.Scene.StarOffset}");

        await user.Session.FlushAsync();
        SessionLogEntry entry = Assert.Single(await user.Session.HistoryAsync(user.Session.ActiveProfileId));
        Assert.True(entry is { HasBeforePicture: true, HasAfterPicture: true });
        Assert.True(entry.After!.Error < entry.After.Uncertainty);
        user.Session.Stop();
    });

    /// <summary>
    /// From an empty RC profile, following the app removes the coma from the star in the centre with the primary's screws, and
    /// leaves alone what the secondary's place does to the shadow. The app says so only after both sides of focus were compared.
    /// </summary>
    /// <param name="tilt">The primary's tilt at the start, pixels of shadow movement.</param>
    /// <param name="offset">How far the secondary's place moves the shadow outside focus, pixels.</param>
    /// <param name="starShift">How far the screws move the star, compared with the shadow.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <param name="hasFocuser">Whether there is a motor focuser.</param>
    /// <returns>The running test.</returns>
    public static Task RemovesComa(Point2 tilt, Point2 offset, double starShift, bool hasMount, bool hasFocuser) => Run(async f =>
    {
        var rc = new RcTelescope { Primary = RcMirror.DefaultPrimary with { Tilt = tilt }, SecondaryOffset = offset, StarShift = starShift };
        SyntheticFrameSource star = RcStar(rc);
        using var user = new SessionUser(f, star);
        await user.Open(hasMount, hasFocuser);
        user.Session.CreateProfile("RC10", new Telescope(TelescopeType.Rc, rc.StarShift > 0 ? Answer.Yes : Answer.No, Answer.No));
        await WaitFor(() => user.Session.CameraCapabilities is not null, "the camera");
        await user.Follow(() => user.Panel.Panel == GuidancePanel.StepDone);

        var left = new Rest(star.Scene.Rc!.Coma.Length / (star.Scene.OuterRadius * Math.Abs(star.Scene.Defocus)), user.Session.Uncertainty!.Value);
        Assert.True(left.Coma < Math.Min(0.02, 1.5 * left.Uncertainty), $"left with {left} after {user.Turns} turns");
        Assert.True(user.SmallRounds <= 1, $"{user.SmallRounds} times round the screws: {user.Made}");
        Assert.Equal(rc.Secondary, star.Scene.Rc.Secondary);
        Assert.DoesNotContain(GuidancePanel.Doubtful, user.Seen);
        GuidancePanel[] steps = user.Seen.Where(p => p is not (GuidancePanel.Paused or GuidancePanel.Focus or GuidancePanel.Camera)).Distinct().ToArray();
        Assert.Equal(new[] { GuidancePanel.MountCalibration, GuidancePanel.Uncalibrated, GuidancePanel.Calibrating, GuidancePanel.Comparison, GuidancePanel.Instructions, GuidancePanel.StepDone }
            .Where(p => hasMount || p != GuidancePanel.MountCalibration), steps);
        user.Session.Stop();
    });

    /// <summary>
    /// With an RC whose coma is removed, following the app calibrates the screws of the secondary and balances the astigmatism of the field stars. The
    /// astigmatism that is the same everywhere stays, and does not keep the app from ending.
    /// </summary>
    /// <param name="tilt">The secondary's tilt at the start, pixels of shadow movement. The primary makes up for its coma.</param>
    /// <param name="everywhere">The astigmatism that is the same over the whole field, pixels at zoom 1.</param>
    /// <param name="mostTurns">The most turns that this may take.</param>
    /// <param name="hasMount">Whether there is a mount.</param>
    /// <returns>The running test.</returns>
    public static Task BalancesTheField(Point2 tilt, Point2 everywhere, int mostTurns, bool hasMount = false) => Run(async f =>
    {
        RcTelescope rc = Balanceable(tilt) with { ConstantAstigmatism = everywhere };
        SyntheticFrameSource star = FieldStar(rc);
        using var user = new SessionUser(f, star);
        await user.OpenSecondaryStep(hasMount);
        await user.Follow(() => user.Panel.Panel == GuidancePanel.StepDone);

        double left = OffBalance(star), uncertainty = user.Session.Uncertainty!.Value;
        Assert.True(left < 0.015, $"left with {left} ± {uncertainty} after {user.Turns} turns"); // the limit of 0.9 %, and what a measurement can be off
        Assert.True(user.Turns <= mostTurns, $"{user.Turns} turns");
        Assert.Equal(rc.Primary, star.Scene.Rc!.Primary);
        Assert.DoesNotContain(GuidancePanel.Doubtful, user.Seen);
        await user.Session.FlushAsync();
        ScrewCalibration made = Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations);
        Assert.Equal((Mirror.Secondary, AnalysisMode.Field), (made.Mirror, made.Mode));
        int turns = user.Turns, frames = user.Frames;
        while (user.Frames < frames + 100) await user.Frame(); // the verdict holds for 50 seconds
        Assert.Equal((turns, GuidancePanel.StepDone), (user.Turns, user.Panel.Panel));
        user.Session.Stop();
    });

    /// <summary>A telescope whose secondary is tilted, with the primary tilted against it so that there is no coma.</summary>
    /// <param name="tilt">The secondary's tilt, pixels of shadow movement.</param>
    /// <returns>The telescope.</returns>
    public static RcTelescope Balanceable(Point2 tilt) => new()
    {
        Primary = RcMirror.DefaultPrimary with { Tilt = tilt * -1 }, Secondary = RcMirror.DefaultSecondary with { Tilt = tilt },
    };

    /// <summary>An RC with its field stars, seen through seeing and noise.</summary>
    /// <param name="rc">The telescope.</param>
    /// <returns>The star.</returns>
    public static SyntheticFrameSource FieldStar(RcTelescope rc) => new(SyntheticFrameSource.SceneSettings.DefaultRc with
    {
        Width = 480, Height = 327, OuterRadius = 30, InnerRadius = 13.5, Rc = rc,
    });

    /// <summary>How far the astigmatism of a simulated RC really is from balance, as a share of the stars' radius.</summary>
    /// <param name="star">The star.</param>
    /// <returns>The error that the app should show.</returns>
    public static double OffBalance(SyntheticFrameSource star) =>
        2 * star.Scene.Rc!.AstigmatismCenter.Length * star.Scene.Rc.DesignAstigmatism / star.Scene.OuterRadius;

    /// <summary>Opens the app with an RC whose centre star is done, and goes to the secondary step.</summary>
    /// <param name="hasMount">Whether a mount is connected.</param>
    /// <returns>A task that completes in the secondary step.</returns>
    public async Task OpenSecondaryStep(bool hasMount = false)
    {
        await OpenRc(new Telescope(TelescopeType.Rc, Answer.No, Answer.No, Answer.No), hasMount);
        Session.SetFocusSide(FocusSide.Outside);
        Session.SetSecondaryStep(true);
        Assert.True(Session.IsSecondaryStep);
    }

    /// <summary>Opens the app with an RC and a camera that gives pictures of the field.</summary>
    /// <param name="telescope">What the user says about a new RC; not used when the profile is one already.</param>
    /// <param name="hasMount">Whether a mount is connected.</param>
    /// <param name="hasFocuser">Whether a motor focuser is connected.</param>
    /// <returns>A task that completes when the camera sends frames.</returns>
    public async Task OpenRc(Telescope telescope, bool hasMount = false, bool hasFocuser = false)
    {
        f.Camera.Field = settings =>
        {
            Task<LumaImage> picture = Task.Run(() => Star.RenderField(settings));
            fieldPicture = picture;
            return picture;
        };
        await Open(hasMount, hasFocuser);
        if (Session.Telescope.Type != TelescopeType.Rc) Session.CreateProfile("RC10", telescope);
        await WaitFor(() => Session.CameraCapabilities is not null, "the camera");
    }

    /// <summary>What is left at the end, as shares of the ring's radius.</summary>
    /// <param name="Coma">The real coma.</param>
    /// <param name="Uncertainty">What the app says can be measured.</param>
    private readonly record struct Rest(double Coma, double Uncertainty);

    /// <summary>An RC with only its centre star, seen through seeing and noise.</summary>
    /// <param name="rc">The telescope.</param>
    /// <returns>The star.</returns>
    public static SyntheticFrameSource RcStar(RcTelescope rc) => new(SyntheticFrameSource.SceneSettings.DefaultRc with
    {
        Width = 400, Height = 320, Rc = rc with { FieldStars = Array.Empty<RcFieldStar>() },
    });

    /// <summary>How far a turn moves the star of an SCT, compared with the shadow.</summary>
    private const double StarShift = 5;

    /// <summary>The fixture.</summary>
    private readonly SessionFixture f;

    /// <summary>How exactly the user turns.</summary>
    private readonly SplitMix64 hand = new(5);

    /// <summary>The turns made since the last screw calibration, for turning back.</summary>
    private readonly Stack<(ScrewID Screw, double Turns)> made = new();

    /// <summary>
    /// The small part of the sensor around the centre star that the live pictures show, as with a real camera; null when they show the whole
    /// scene. Drawing the field stars only in the pictures of the field saves most of a long session's time.
    /// </summary>
    private SyntheticFrameSource? live;

    /// <summary>Has the live pictures show only the centre star.</summary>
    /// <returns>This user.</returns>
    public SessionUser WithSmallLivePicture()
    {
        live = new SyntheticFrameSource(Star.Scene);
        return this;
    }

    /// <summary>The way the user turns the focuser by hand: 1 is out.</summary>
    private int travel = -1;

    /// <summary>Whether the user is taking the star through focus by hand, as the comparison asks.</summary>
    private bool isCrossing;

    /// <summary>The picture of the field that was asked for last.</summary>
    private volatile Task fieldPicture = Task.CompletedTask;

    /// <summary>Frames until the user makes the next turn.</summary>
    private int rest;

    /// <summary>Creates a user at a telescope.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="star">The star.</param>
    public SessionUser(SessionFixture f, SyntheticFrameSource star)
    {
        this.f = f;
        Star = star;
        f.Camera.Capabilities = star.Capabilities;
    }

    /// <summary>The star.</summary>
    public SyntheticFrameSource Star { get; }

    /// <summary>The session.</summary>
    public ScopeSession Session { get; private set; } = null!;

    /// <summary>The guidance panel.</summary>
    public GuidanceViewModel Panel { get; private set; } = null!;

    /// <summary>The large display.</summary>
    public LargeDisplayViewModel Display { get; private set; } = null!;

    /// <summary>The panels seen, each time another one came.</summary>
    public List<GuidancePanel> Seen { get; } = new();

    /// <summary>The turns made for an instruction.</summary>
    public int Turns { get; private set; }

    /// <summary>
    /// How often the user has gone round all three screws with turns of 1/16 or less since the last screw calibration.
    /// </summary>
    public int SmallRounds
    {
        get
        {
            var round = new HashSet<ScrewID>();
            int rounds = 0;
            foreach ((ScrewID screw, double turns) in made.Reverse())
            {
                if (Math.Abs(turns) > 1.0 / 16) continue;
                round.Add(screw);
                if (round.Count < ScrewIDs.AllCases.Count) continue;
                rounds++;
                round.Clear();
            }
            return rounds;
        }
    }

    /// <summary>The turns made since the last screw calibration, in 64ths of a turn, for the message of a failed test.</summary>
    public string Made => string.Join(" ", made.Reverse().Select(t => $"{t.Screw}{t.Turns * 64:+0;-0}"));

    /// <summary>How often the user brought the star back by hand during guidance.</summary>
    public int Recentered { get; private set; }

    /// <summary>How often the app asked for the star to be recentered before a turn.</summary>
    public int RoomMissed { get; private set; }

    /// <summary>Whether the user brings the star back only when the app asks, instead of whenever it is far from the middle.</summary>
    public bool IsPatient { get; init; }

    /// <summary>What tightening the locking screws does to the primary: the change of its tilt, for the number of times that they were tightened before.</summary>
    public Func<int, Point2>? Locking { get; init; }

    /// <summary>How often the user has tightened the locking screws.</summary>
    public int Locked { get; private set; }

    /// <summary>Called when the user goes from one step of an RC to the other.</summary>
    public Action? StepChanged { get; init; }

    /// <summary>Whether the locking screws of the primary are tight.</summary>
    private bool isLocked = true;

    /// <summary>The frames sent.</summary>
    public int Frames { get; private set; }

    /// <summary>Opens the app.</summary>
    /// <param name="hasMount">Whether a mount is connected.</param>
    /// <param name="hasFocuser">Whether a motor focuser is connected.</param>
    /// <returns>A task that completes when the devices are connected.</returns>
    public async Task Open(bool hasMount = false, bool hasFocuser = false)
    {
        f.Mount = () => new SimulatedMount(delta =>
        {
            Star.MoveStar(delta);
            return Task.CompletedTask;
        }, live is null ? 0.25 : 0.06, clock: f.MountClock); // its calibration must keep the star in the picture
        f.Focuser = () => new SimulatedFocuser(Star, f.MountClock);
        Session = await f.CreateAsync();
        Session.SetObservingMode(ObservingMode.Night);
        Panel = new GuidanceViewModel(Session);
        Display = new LargeDisplayViewModel(Session);
        Session.Activate();
        if (hasMount)
        {
            Session.ChooseMount(SessionFixture.SomeMount);
            Session.ConnectMount();
            await WaitFor(() => Session.Mount.Connection.IsConnected, "the mount");
        }
        if (!hasFocuser) return;
        Session.ChooseFocuser(SessionFixture.SomeFocuser);
        Session.ConnectFocuser();
        await WaitFor(() => Session.Focuser.IsConnected, "the focuser");
    }

    /// <summary>Seconds from frame to frame. In the secondary step the live star matters little, and a slow camera saves the test drawing it.</summary>
    private double FrameSeconds => Session.IsSecondaryStep ? 0.5 : 0.1;

    /// <summary>Lets a frame pass.</summary>
    /// <returns>A task that completes when the app has handled it.</returns>
    public async Task Frame()
    {
        f.Time.Advance(TimeSpan.FromSeconds(FrameSeconds));
        await fieldPicture; // drawing one takes longer than a frame
        SyntheticFrameSource shown = live ?? Star;
        if (live is not null)
        {
            SyntheticFrameSource.SceneSettings scene = Star.Scene;
            live.SetScene(scene with { Width = 240, Height = 180, Rc = scene.Rc! with { FieldStars = Array.Empty<RcFieldStar>() } });
        }
        await shown.ApplyAsync(f.Camera.Applied!);
        await f.FeedOne(Session, shown.RenderFrame()!.Value.Frame.Image);
        Frames++;
        if (rest > 0) rest--;
        if (Seen.Count == 0 || Seen[^1] != Panel.Panel) Seen.Add(Panel.Panel);
    }

    /// <summary>Does what the app says until a condition holds.</summary>
    /// <param name="until">The condition.</param>
    /// <returns>A task that fails when that takes too long.</returns>
    public async Task Follow(Func<bool> until)
    {
        while (!until())
        {
            Assert.True(Frames < FrameLimit, $"endless after {Turns} turns, last: {Panel.Title}, {Display.Headline} {Display.Amount}");
            Assert.False(string.IsNullOrEmpty(Panel.Title));
            Assert.True(Panel.Hint is not null || Panel.Text is not null, $"{Panel.Title}: nothing to do or to wait for");
            Act();
            await Frame();
        }
    }

    /// <summary>Does the next thing that the app asks for, if anything.</summary>
    private void Act()
    {
        if (Panel.Panel == GuidancePanel.Comparison && Panel.OtherSideLabel == "It's on the Other Side" && Panel.OtherSideCommand.CanExecute(null) && !isCrossing)
        {
            travel = Star.Scene.Defocus < 0 ? 1 : -1;
            isCrossing = true;
        }
        if (isCrossing)
        {
            Star.SetDefocus(Star.Scene.Defocus + 0.05 * travel);
            isCrossing = Star.Scene.Defocus * travel < 0.9; // a quarter of the picture high, or a little more
            return;
        }
        Point2 off = Star.Scene.StarOffset;
        if (Panel.Title == "Recenter the star")
        {
            RoomMissed++;
            Star.MoveStar(off * -0.9);
        }
        if (Panel.Panel == GuidancePanel.Star || (!IsPatient && off.Length > 60 && Session.LatestResult is not null && !Session.Mount.IsCalibrated && Session.Mount.Activity.Kind == MountActivityKind.Idle))
        {
            Star.MoveStar(off * -0.9);
            if (Panel.Panel == GuidancePanel.Instructions) Recentered++;
        }
        if (Panel.OtherSideCommand.CanExecute(null)) Panel.OtherSideCommand.Execute(null);
        bool hasNoShadow = Session.LatestResult is { } result && result.Quality.HasFlag(AnalysisQuality.NoShadow);
        if (hasNoShadow && Star.Scene.Defocus is < 0 and > -1 && Panel.Hint?.Contains("Defocus further", StringComparison.Ordinal) == true)
            Star.SetDefocus(Star.Scene.Defocus - 0.05);
        switch (Panel.Panel)
        {
            case GuidancePanel.Focus when Panel.DefocusCommand.CanExecute(null): Panel.DefocusCommand.Execute(null); break;
            case GuidancePanel.Focus when Panel.InsideCommand.CanExecute(null):
                (Star.Scene.Defocus < 0 ? Panel.InsideCommand : Panel.OutsideCommand).Execute(null);
                break;
            case GuidancePanel.Focus when Panel.Title == "Too close to focus": Star.SetDefocus(Star.Scene.Defocus - 0.05); break; // the ring grows inside focus
            case GuidancePanel.MountCalibration when Panel.CalibrateMountCommand.CanExecute(null): Panel.CalibrateMountCommand.Execute(null); break;
            case GuidancePanel.StepDone:
                Assert.True(Panel.SwitchStepCommand.CanExecute(null), Panel.Hint);
                Assert.True(Locking is null || isLocked, "a step ended with loose locking screws");
                Panel.SwitchStepCommand.Execute(null);
                StepChanged?.Invoke();
                break;
            case GuidancePanel.Locks:
                bool tightens = Panel.Title == "Tighten the locking screws";
                Assert.NotEqual(tightens, isLocked);
                if (tightens) TiltPrimary(Locking!(Locked++));
                isLocked = tightens;
                Panel.DoneCommand.Execute(null);
                break;
            case GuidancePanel.Uncalibrated: Panel.CalibrateCommand.Execute(null); break;
            case GuidancePanel.Doubtful when Panel.KeepLabel == "It Hasn't Moved": Panel.KeepCommand.Execute(null); break;
            case GuidancePanel.Doubtful when hasNoShadow && made.TryPop(out var last): // "turn the last screw back"
                Assert.Contains("turn the last screw back", Panel.Hint, StringComparison.Ordinal);
                Turn(last.Screw, -last.Turns);
                break;
            case GuidancePanel.Doubtful: Panel.CalibrateCommand.Execute(null); break;
            case GuidancePanel.Calibrating when Panel.RepeatCommand.CanExecute(null): Panel.RepeatCommand.Execute(null); break;
            case GuidancePanel.Calibrating when Panel.HasFailed: Panel.CalibrateCommand.Execute(null); break;
            case GuidancePanel.Calibrating when Panel.DoneCommand.CanExecute(null):
                Turn(Panel.Screw!.Value, Session.Guidance.CalibrationStep);
                Panel.DoneCommand.Execute(null);
                break;
            case GuidancePanel.Instructions when rest == 0 && Display is { Kind: LargeDisplayKind.Turn, Turn: { } turn }:
                double amount = Math.Abs(turn.Turns) < GuidanceSolver.TinyTurn ? Math.CopySign(1.0 / 64, turn.Turns) // "a tiny amount"
                    : Math.Abs(turn.Turns) > 0.5 ? turn.Turns / 2 : turn.Turns; // "do about half"
                Turn(turn.Screw, amount);
                if (Session.IsSecondaryStep) Panel.DoneCommand.Execute(null);
                made.Push((turn.Screw, amount));
                Turns++;
                rest = (int)(SecondsPerTurn / FrameSeconds);
                break;
        }
    }

    /// <summary>Tilts the primary, as locking it can do.</summary>
    /// <param name="change">The change of its tilt, pixels of shadow movement.</param>
    private void TiltPrimary(Point2 change)
    {
        RcTelescope rc = Star.Scene.Rc!;
        Star.SetScene(Star.Scene with { Rc = rc with { Primary = rc.Primary with { Tilt = rc.Primary.Tilt + change } } });
    }

    /// <summary>Turns a screw about as far as told.</summary>
    /// <param name="screw">The screw.</param>
    /// <param name="turns">How far.</param>
    private void Turn(ScrewID screw, double turns)
    {
        Mirror mirror = Star.Scene.Rc is null || Session.IsSecondaryStep ? Mirror.Secondary : Mirror.Primary;
        Assert.False(Locking is not null && isLocked && mirror == Mirror.Primary, "the locking screws are tight");
        double done = turns * (1 + 0.05 * Math.Clamp(hand.NextGaussian(), -2, 2));
        Star.TurnScrew(screw, done, mirror);
        if (Star.Scene.Rc is null) Star.MoveStar(Star.Scene.ScrewResponses[screw] * (done * StarShift));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Panel?.Dispose();
        Display?.Dispose();
    }
}
