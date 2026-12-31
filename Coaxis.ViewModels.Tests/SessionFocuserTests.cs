// Coaxis.ViewModels.Tests/SessionFocuserTests.cs
// Purpose:
//   Tests of the side of focus and the motor focuser in the session and its panels.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of <see cref="ScopeSession"/>'s focus half and of <see cref="FocuserViewModel"/>.</summary>
public class SessionFocuserTests
{
    /// <summary>A focuser without optics, whose moves last until the test ends them.</summary>
    private sealed class HeldFocuser : IFocuser
    {
        /// <summary>The position.</summary>
        public int Position { get; set; } = 500;

        /// <summary>Whether it moves.</summary>
        public bool IsMoving { get; set; }

        /// <summary>The stops asked for.</summary>
        public int Halts { get; private set; }

        /// <summary>Whether the connection is gone.</summary>
        public bool IsLost { get; set; }

        /// <inheritdoc/>
        public Task<FocuserInfo> ConnectAsync(CancellationToken cancellationToken) => Task.FromResult(new FocuserInfo("Held", 1_000, 1_000, true));

        /// <inheritdoc/>
        public Task<FocuserReading> ReadAsync(CancellationToken cancellationToken) =>
            IsLost ? throw new AscomException(AscomErrorKind.NotConnected, "The cable is out.") : Task.FromResult(new FocuserReading(Position, IsMoving));

        /// <inheritdoc/>
        public Task MoveAsync(int position, CancellationToken cancellationToken)
        {
            Position = position;
            IsMoving = true;
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task HaltAsync()
        {
            Halts++;
            IsMoving = false;
            return Task.CompletedTask;
        }

        /// <inheritdoc/>
        public Task DisconnectAsync() => Task.CompletedTask;
    }

    /// <summary>Runs a test with a fixture on the UI thread.</summary>
    /// <param name="body">The test.</param>
    /// <returns>The running test.</returns>
    private static Task Run(Func<SessionFixture, Task> body) => PanelTests.Run(body);

    /// <summary>Starts a session with a simulated star, and connects the simulated focuser.</summary>
    /// <param name="f">The fixture.</param>
    /// <param name="scene">The star.</param>
    /// <returns>The session and the star.</returns>
    private static async Task<(ScopeSession, SyntheticFrameSource)> Simulated(SessionFixture f, SyntheticFrameSource.SceneSettings scene)
    {
        var star = new SyntheticFrameSource(scene with
        {
            Width = 480, Height = 270, OuterRadius = 35, InnerRadius = 12.5, // half the usual size, to be quick
            FramesPerSecond = 100, SeeingJitter = 0.1,
        });
        f.Star = star;
        f.Side = null;
        ScopeSession s = await f.CreateAsync(simulated: true);
        s.Activate();
        await WaitFor(() => s.LatestResult is not null, "a frame");
        s.ConnectFocuser();
        await WaitFor(() => s.Focuser.IsConnected, "the focuser");
        return (s, star);
    }

    /// <summary>Starts a session with a held focuser.</summary>
    /// <param name="f">The fixture.</param>
    /// <returns>The session and the focuser.</returns>
    private static async Task<(ScopeSession, HeldFocuser)> Held(SessionFixture f)
    {
        var focuser = new HeldFocuser();
        f.Focuser = () => focuser;
        ScopeSession s = await f.StartAsync();
        s.ChooseFocuser(SessionFixture.SomeFocuser);
        s.ConnectFocuser();
        await WaitFor(() => s.Focuser.IsConnected, "the focuser");
        return (s, focuser);
    }

    /// <summary>
    /// The app defocuses the simulated star on either side and calibrates the screws there. The same misalignment then gives
    /// instructions that correct it, on both sides, and neither side uses the other's calibration.
    /// </summary>
    /// <param name="side">The side of the calibration.</param>
    [Theory]
    [InlineData(FocusSide.Inside)]
    [InlineData(FocusSide.Outside)]
    public Task GuidesOnBothSides(FocusSide side) => Run(async f =>
    {
        (ScopeSession s, SyntheticFrameSource star) = await Simulated(f, new() { ShadowOffset = default });
        Assert.Null(s.FocusSide);
        s.StartScrewCalibration();
        Assert.Null(s.Guidance.CalibrationPhase); // not before the side is known
        s.Defocus(side);
        Assert.True(s.Focuser.IsBusy);
        await WaitFor(() => !s.Focuser.IsBusy, "the star to be defocused");
        Assert.Null(s.Focuser.Message);
        Assert.Equal(side, s.FocusSide);
        Assert.Equal(side == FocusSide.Outside, star.Scene.Defocus > 0);
        Assert.InRange(s.LatestResult!.StarRadius!.Value, 25, 43);

        s.StartScrewCalibration();
        for (int i = 0; i < 20 && s.Guidance.CalibrationPhase is { } phase; i++)
        {
            Assert.NotEqual(CalibrationPhaseKind.Failed, phase.Kind);
            if (phase.Kind == CalibrationPhaseKind.AwaitingTurn) s.ConfirmScrewTurned();
            await WaitFor(() => s.Guidance.CalibrationPhase != phase, "the next step");
        }
        Assert.True(s.Guidance.IsCalibrated);
        Assert.Equal(side, s.CalibratedSide);

        // The three turns of the wizard cancel out, so this is the whole misalignment.
        s.SimulateScrewTurn(new ScrewInstruction(ScrewID.B, -0.5));
        await WaitFor(() => s.Guidance.Instructions.Count > 0, "instructions");
        ScrewInstruction first = s.Guidance.Instructions[0];
        Assert.Equal((ScrewID.B, true), (first.Screw, first.Tighten));
        Assert.InRange(first.Turns, 0.3, 0.7);

        FocusSide other = side == FocusSide.Inside ? FocusSide.Outside : FocusSide.Inside;
        s.Defocus(other);
        await WaitFor(() => !s.Focuser.IsBusy, "the other side");
        Assert.Equal(other, s.FocusSide);
        Assert.Equal(CalibrationDoubt.OtherSide, s.Guidance.CalibrationDoubt);
        s.KeepScrewCalibration(); // it cannot be kept
        await WaitFor(() => s.Estimate is { SampleCount: >= 10 }, "measurements");
        Assert.Equal(CalibrationDoubt.OtherSide, s.Guidance.CalibrationDoubt);
        Assert.Empty(s.Guidance.Instructions);

        s.Defocus(); // back to the side of the calibration
        await WaitFor(() => !s.Focuser.IsBusy && s.Guidance.Instructions.Count > 0, "instructions again");
        Assert.Equal(side, s.FocusSide);
        Assert.Equal((ScrewID.B, true), (s.Guidance.Instructions[0].Screw, s.Guidance.Instructions[0].Tighten));
        s.Stop();
    });

    /// <summary>The same misalignment, seen by hand on either side with a calibration made there, names the same screw and direction.</summary>
    /// <param name="side">The side.</param>
    [Theory]
    [InlineData(FocusSide.Inside)]
    [InlineData(FocusSide.Outside)]
    public Task GuidesWithoutAFocuser(FocusSide side) => Run(async f =>
    {
        f.Side = null;
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        await f.Feed(s, 6);
        Assert.Equal((GuidancePanel.Focus, "Which side of focus is the star on?"), (vm.Panel, vm.Title));
        Assert.False(vm.CalibrateCommand.CanExecute(null));
        Assert.False(vm.DefocusCommand.CanExecute(null));
        (side == FocusSide.Inside ? vm.InsideCommand : vm.OutsideCommand).Execute(null);
        Assert.Equal(GuidancePanel.Uncalibrated, vm.Panel);
        Assert.False(vm.InsideCommand.CanExecute(null));

        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await f.Feed(s, 8, new Point2(20, 0));
        ScrewInstruction first = s.Guidance.Instructions[0];
        Assert.True(first.Screw == ScrewID.A ? !first.Tighten : first.Tighten, first.ToString()); // A tightened moves the shadow right
        await s.FlushAsync();
        Assert.Equal(side, Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations).Side);

        s.SetFocusSide(side == FocusSide.Inside ? FocusSide.Outside : FocusSide.Inside);
        Assert.Null(s.Estimate);
        await f.Feed(s, 8, new Point2(20, 0));
        Assert.Equal((GuidancePanel.Doubtful, "Calibrated on the other side of focus"), (vm.Panel, vm.Title));
        Assert.Empty(s.Guidance.Instructions);
        Assert.False(vm.KeepCommand.CanExecute(null));
        Assert.True(vm.CalibrateCommand.CanExecute(null));
    });

    /// <summary>A calibration from before the app asked for the side is asked about, and then belongs to the side the user is on.</summary>
    [Fact]
    public Task AnOldCalibrationGetsItsSide() => Run(async f =>
    {
        f.Side = null;
        SessionMountTests.Prepare(f, p => p with
        {
            Calibrations = new[] { new ScrewCalibration(AnalysisMode.Coarse, SessionGuidanceTests.Responses.ToDictionary(r => r.Key, r => r.Value / 60)) },
        });
        ScopeSession s = await f.StartAsync();
        s.KeepScrewCalibration();
        await f.Feed(s, 8, new Point2(20, 0));
        Assert.Empty(s.Guidance.Instructions); // the side is not known
        s.SetFocusSide(FocusSide.Inside);
        Assert.Equal(CalibrationDoubt.MayHaveMoved, s.Guidance.CalibrationDoubt);
        s.KeepScrewCalibration();
        await f.Feed(s, 8, new Point2(20, 0));
        Assert.NotEmpty(s.Guidance.Instructions);
        await s.FlushAsync();
        Assert.Equal(FocusSide.Inside, Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations).Side);
    });

    /// <summary>A star too close to or too far from focus is not measured. The app says which way to turn, and asks for the side
    /// again when the star may have gone through focus.</summary>
    [Fact]
    public Task TheSizeIsWatched() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new GuidanceViewModel(s);
        using var status = new StatusViewModel(s);
        await f.Feed(s, 6);
        Assert.NotNull(s.Estimate);
        s.StartScrewCalibration();
        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(105));
        Assert.Equal((GuidancePanel.Focus, "Too far from focus"), (vm.Panel, vm.Title));
        Assert.StartsWith("Turn the focuser in,", vm.Hint);
        Assert.Null(s.Guidance.CalibrationPhase); // its measurements would not belong together
        Assert.Null(s.Estimate);
        Assert.Equal("Too far from focus", status.WaitingText);
        Assert.Equal(FocusSide.Outside, s.FocusSide);

        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(60));
        Assert.Equal(GuidancePanel.Uncalibrated, vm.Panel);
        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(16));
        Assert.Equal((GuidancePanel.Focus, "Too close to focus"), (vm.Panel, vm.Title));
        Assert.StartsWith("Turn the focuser either way", vm.Hint);
        Assert.Null(s.FocusSide);
        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(60));
        Assert.Equal("Which side of focus is the star on?", vm.Title);

        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(16));
        s.SetFocusSide(FocusSide.Inside); // named in the Focus panel while the star is small
        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(60));
        Assert.Null(s.FocusSide); // it may have grown on the other side
    });

    /// <summary>The size to aim for by hand is smaller for an RC, whose field stars must stay apart.</summary>
    /// <param name="type">The type of telescope.</param>
    /// <param name="share">The size of the ring in the texts.</param>
    [Theory]
    [InlineData(TelescopeType.Sct, "a quarter")]
    [InlineData(TelescopeType.Rc, "a fifth")]
    public Task TheWantedSizeDependsOnTheTelescope(TelescopeType type, string share) => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.SetTelescope(new Telescope(type));
        using var vm = new GuidanceViewModel(s);
        await f.FeedOne(s, SessionFixture.Dark());
        Assert.Equal($"Point the telescope at a bright star high in the sky and bring it to the center. Then turn the focuser until the star is a donut about {share} of the picture high.", vm.Hint);

        await f.Feed(s, 6);
        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(16));
        Expect("Turn the focuser either way");
        s.SetFocusSide(FocusSide.Inside);
        Expect("Turn the focuser further in");
        s.SetFocusSide(FocusSide.Outside);
        Expect("Turn the focuser further out");

        for (int i = 0; i < 6; i++) await f.FeedOne(s, Star(105));
        Expect("Turn the focuser so that the star shrinks");
        s.SetFocusSide(FocusSide.Inside);
        Expect("Turn the focuser out");
        s.SetFocusSide(FocusSide.Outside);
        Expect("Turn the focuser in");

        void Expect(string start) => Assert.Equal($"{start}, until the ring is about {share} of the picture high.", vm.Hint);
    });

    /// <summary>Stop, meant for the mount, does not end the screw calibration when the focuser stands still.</summary>
    [Fact]
    public Task StoppingTheMountKeepsTheWizard() => Run(async f =>
    {
        (ScopeSession s, HeldFocuser focuser) = await Held(f);
        await f.Feed(s, 6);
        s.StartScrewCalibration();
        await f.Feed(s, 12);
        Assert.Equal(CalibrationPhaseKind.AwaitingTurn, s.Guidance.CalibrationPhase?.Kind);
        s.StopMotion();
        await WaitFor(() => focuser.Halts >= 2, "both stops");
        Assert.Equal(CalibrationPhaseKind.AwaitingTurn, s.Guidance.CalibrationPhase?.Kind);
        Assert.Equal(FocusSide.Outside, s.FocusSide);
    });

    /// <summary>A focuser stops at its driver's limits, and the app says why.</summary>
    [Fact]
    public Task AFocuserAtItsLimit() => Run(async f =>
    {
        (ScopeSession s, _) = await Simulated(f, new());
        using var vm = new FocuserViewModel(s);
        Assert.Equal("Position 5700 of 10000", vm.Position);
        Assert.Equal("Out 100", vm.OutTitle);
        vm.OutCommand.Execute(null);
        await WaitFor(() => !s.Focuser.IsBusy);
        Assert.Equal((5_800, null), (s.Focuser.Position, vm.Message));
        s.Defocus();
        await WaitFor(() => !s.Focuser.IsBusy);
        s.MoveFocuser(50_000);
        await WaitFor(() => !s.Focuser.IsBusy);
        Assert.Equal(10_000, s.Focuser.Position);
        Assert.Equal("The focuser is at the limit set by its driver.", vm.Message);
        await WaitFor(() => s.LatestResult!.Quality.HasFlag(AnalysisQuality.NoStar), "the star to be larger than the picture");
        s.Defocus(); // the app gets it back even from there
        await WaitFor(() => !s.Focuser.IsBusy);
        Assert.Equal((null, FocusSide.Outside), (vm.Message, s.FocusSide));
        Assert.InRange(s.LatestResult!.StarRadius!.Value, 25, 43);

        s.MoveFocuser(7_200 - s.Focuser.Position!.Value);
        await WaitFor(() => s.Guidance.FocusNeed == FocusNeed.TooFar, "a star that is too large");
        s.Defocus();
        await WaitFor(() => !s.Focuser.IsBusy);
        await WaitFor(() => s.Guidance.FocusNeed == FocusNeed.None, "a star of the right size");
        s.Stop();
    });

    /// <summary>The mount's Stop button and the Esc key stop a moving focuser, also without a mount; guidance pauses meanwhile.</summary>
    /// <param name="byKey">Whether the key is used.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task StopDuringAMove(bool byKey) => Run(async f =>
    {
        f.MountClock = new SystemMountClock();
        (ScopeSession s, HeldFocuser focuser) = await Held(f);
        using var mount = new MountViewModel(s);
        using var guidance = new GuidanceViewModel(s);
        var keys = new KeyboardJog(mount);
        Assert.True(mount.CanStop);
        Assert.False(mount.IsMoving);
        keys.KeyDown(JogKey.Escape, KeyUse.None);
        Assert.Equal(0, focuser.Halts); // nothing moves
        s.MoveFocuser(100);
        await WaitFor(() => mount.IsMoving);
        Assert.Equal((GuidancePanel.Paused, "Paused while the focuser moves"), (guidance.Panel, guidance.Title));
        Assert.False(guidance.CalibrateCommand.CanExecute(null));
        if (byKey) keys.KeyDown(JogKey.Escape, KeyUse.Text);
        else mount.StopCommand.Execute(null);
        Assert.True(focuser.Halts >= 1);
        await WaitFor(() => !mount.IsMoving);
        Assert.False(focuser.IsMoving);
        Assert.Null(s.FocusSide); // the star may have gone through focus
        Assert.True(s.Focuser.IsConnected);
    });

    /// <summary>A connection lost during a move is shown, and the side is asked for again.</summary>
    [Fact]
    public Task ALostConnection() => Run(async f =>
    {
        f.MountClock = new SystemMountClock();
        (ScopeSession s, HeldFocuser focuser) = await Held(f);
        using var vm = new FocuserViewModel(s);
        using var status = new StatusViewModel(s);
        await f.Feed(s, 6);
        Assert.Equal(FocusSide.Outside, s.FocusSide);
        s.MoveFocuser(100);
        await WaitFor(() => s.Focuser.IsBusy);
        focuser.IsLost = true;
        await WaitFor(() => !s.Focuser.IsConnected);
        Assert.Equal(("Connection failed", "The cable is out."), (vm.ConnectionTitle, vm.Message));
        Assert.Equal("The cable is out.", status.Note);
        Assert.Null(s.FocusSide);
        Assert.Equal(FocusNeed.Side, s.Guidance.FocusNeed);
        Assert.True(vm.ConnectCommand.CanExecute(null));
        focuser.IsLost = false;
        focuser.IsMoving = false;
        vm.ConnectCommand.Execute(null);
        await WaitFor(() => vm.IsConnected);
        Assert.Null(vm.Message);
    });

    /// <summary>A deliberate disconnect leaves the star, and so its side, as it was. Shutting down stops the focuser.</summary>
    [Fact]
    public Task DisconnectingKeepsTheSide() => Run(async f =>
    {
        f.MountClock = new SystemMountClock();
        (ScopeSession s, HeldFocuser focuser) = await Held(f);
        s.DisconnectFocuser();
        await WaitFor(() => s.Focuser.Connection == FocuserConnection.Disconnected);
        Assert.Equal(FocusSide.Outside, s.FocusSide);
        s.ConnectFocuser();
        await WaitFor(() => s.Focuser.IsConnected);
        s.MoveFocuser(100);
        await WaitFor(() => s.Focuser.IsBusy);
        Assert.Equal(ShutdownProblems.None, await s.ShutdownAsync());
        Assert.True(focuser.Halts >= 1);
        Assert.False(focuser.IsMoving);
    });

    /// <summary>The focuser cannot be moved during the screw calibration, and another telescope or star forgets the side.</summary>
    [Fact]
    public Task TheSideIsForgotten() => Run(async f =>
    {
        (ScopeSession s, _) = await Held(f);
        await f.Feed(s, 6);
        Assert.True(s.CanMoveFocuser);
        s.StartScrewCalibration();
        Assert.False(s.CanMoveFocuser);
        s.CancelScrewCalibration();
        s.CreateProfile("Other", default);
        Assert.Null(s.FocusSide);
        s.SetFocusSide(FocusSide.Inside);
        s.SetAnalysisMode(AnalysisMode.Fine);
        Assert.Null(s.FocusSide);
        s.SetFocusSide(FocusSide.Inside);
        s.SetUsesSimulatedStar(true);
        Assert.Null(s.FocusSide);
        await WaitFor(() => !s.Focuser.IsConnected);
    });

    /// <summary>Picking a focuser through ASCOM's dialog or an Alpaca search, and keeping it for the next start.</summary>
    [Fact]
    public Task PickingAFocuser() => Run(async f =>
    {
        var alpaca = new FocuserChoice(DriverKind.Alpaca, "http://a:1", 0, "EAF");
        f.PickFocuser = () => Task.FromResult<string?>("ASCOM.EAF.Focuser");
        f.FindFocusers = address => address == "a" ? Task.FromResult<IReadOnlyList<FocuserChoice>>(new[] { alpaca })
            : address == "b" ? throw new AscomException(AscomErrorKind.NotConnected, "no answer") : Task.FromResult<IReadOnlyList<FocuserChoice>>(Array.Empty<FocuserChoice>());
        ScopeSession s = await f.CreateAsync();
        using var vm = new FocuserViewModel(s);
        Assert.Equal("No focuser chosen yet", vm.ChosenFocuser);
        Assert.False(vm.ConnectCommand.CanExecute(null));
        await vm.PickAscomCommand.ExecuteAsync(null);
        Assert.Equal("Focuser: ASCOM.EAF.Focuser", vm.ChosenFocuser);
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.StartsWith("No Alpaca focuser found.", vm.ChoiceMessage);
        vm.AlpacaAddress = "b";
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.Equal("no answer", vm.ChoiceMessage);
        vm.AlpacaAddress = "a";
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.Equal((null, alpaca), (vm.ChoiceMessage, vm.SelectedFocuser));
        Assert.True(vm.ConnectCommand.CanExecute(null));
        await s.FlushAsync();
        Assert.Equal(alpaca, SessionPreferences.Load(f.Store).Focuser);
    });

    /// <summary>The large display says when the focuser moves and when the star has the wrong size, and leaves the question to the panel.</summary>
    [Fact]
    public Task TheLargeDisplayKnowsTheFocus() => Run(async f =>
    {
        f.MountClock = new SystemMountClock();
        (ScopeSession s, HeldFocuser focuser) = await Held(f);
        using var vm = new LargeDisplayViewModel(s);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await f.Feed(s, 8, new Point2(20, 0));
        Assert.True(vm.IsShown);
        for (int i = 0; i < 8; i++) await f.FeedOne(s, Star(105));
        Assert.Equal((true, "Too far from focus"), (vm.IsShown, vm.Headline));
        s.MoveFocuser(-100);
        await WaitFor(() => s.Focuser.IsBusy);
        Assert.Equal((true, "Wait: focuser is moving"), (vm.IsShown, vm.Headline));
        focuser.IsMoving = false;
        await WaitFor(() => !s.Focuser.IsBusy);
        await f.Feed(s, 6);
        Assert.Equal(FocusNeed.Side, s.Guidance.FocusNeed);
        Assert.False(vm.IsShown);
        s.SetFocusSide(FocusSide.Outside);
        await f.Feed(s, 8, new Point2(20, 0));
        Assert.Equal((true, LargeDisplayKind.Turn), (vm.IsShown, vm.Kind));
    });

    /// <summary>A star of some size in the usual small picture.</summary>
    /// <param name="radius">Its radius, pixels.</param>
    /// <returns>The picture.</returns>
    private static LumaImage Star(double radius) => StarRenderer.Render(new StarRenderer.Defocused
    {
        Width = 320, Height = 240, Center = new Point2(159.5, 119.5), OuterRadius = radius, InnerRadius = radius * 0.36, Noise = 0,
    });
}
