// Coaxis.ViewModels.Tests/PanelMountTests.cs
// Purpose:
//   Tests of the mount, star guide, settings and history panels.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.PanelTests;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of the panels that open over the picture.</summary>
public class PanelMountTests
{
    #region Mount

    /// <summary>Each connection state has its title and detail.</summary>
    [Fact]
    public void ConnectionTexts()
    {
        // The title and the detail shown for a connection state.
        static (string, string?) Texts(MountConnection c, bool simulated = false)
        {
            var state = new MountState { Connection = c, IsSimulated = simulated };
            return (MountViewModel.TitleOf(state), MountViewModel.DetailOf(state));
        }
        Assert.Equal(("Not connected", null), Texts(MountConnection.Disconnected));
        Assert.Equal(("Connecting…", null), Texts(MountConnection.Connecting));
        Assert.Equal(("Reconnecting…", "gone"), Texts(MountConnection.Reconnecting("gone")));
        Assert.Equal(("Mount connected", "EQ6"), Texts(MountConnection.Connected("EQ6")));
        Assert.Equal(("Simulated mount", null), Texts(MountConnection.Connected("Simulated"), simulated: true));
        Assert.Equal(("Connection failed", "no"), Texts(MountConnection.Failed("no")));
    }

    /// <summary>Each activity has its text.</summary>
    [Fact]
    public void ActivityTexts()
    {
        Assert.Equal("", MountViewModel.TextOf(MountActivity.Idle));
        Assert.Equal("Moving…", MountViewModel.TextOf(MountActivity.Jogging));
        Assert.Equal("Calibrating: AZ", MountViewModel.TextOf(MountActivity.Calibrating("AZ")));
        Assert.Equal("Recentering (move 2)…", MountViewModel.TextOf(MountActivity.Recentering(2)));
        Assert.Equal("Searching for the star (3 of 24)…", MountViewModel.TextOf(MountActivity.Searching(3, 24)));
        Assert.Equal("Going to Vega…", MountViewModel.TextOf(MountActivity.Slewing("Vega")));
    }

    /// <summary>Buttons are on only when they can do something.</summary>
    [Fact]
    public Task MountCommands() => Run(async f =>
    {
        SessionMountTests.Prepare(f, p => p with { MountCalibration = SessionMountTests.Calibration });
        f.MountClock = new SystemMountClock();
        var mount = new FakeMount { Arrives = false };
        f.Mount = () => mount;
        ScopeSession s = await f.StartAsync();
        s.ChooseMount(SessionFixture.SomeMount);
        using var vm = new MountViewModel(s);
        Assert.True(vm.ConnectCommand.CanExecute(null));
        Assert.False(vm.DisconnectCommand.CanExecute(null));
        Assert.False(vm.CalibrateCommand.CanExecute(null));
        Assert.False(vm.RecenterCommand.CanExecute(null));
        Assert.False(vm.ProbeCommand.CanExecute(null));

        int changed = 0;
        vm.RecenterCommand.CanExecuteChanged += (_, _) => changed++;
        vm.ConnectCommand.Execute(null);
        await WaitFor(() => vm.IsConnected);
        Assert.True(changed > 0);
        Assert.False(vm.ConnectCommand.CanExecute(null));
        Assert.True(vm.DisconnectCommand.CanExecute(null));
        Assert.True(vm.RecenterCommand.CanExecute(null));
        Assert.Equal("Recalibrate Mount", vm.CalibrateTitle);
        Assert.Equal("Hold an arrow to move the star that way on screen.", vm.MoveHint);
        s.Jog(JogDirection.Left);
        await WaitFor(() => vm.IsJogging);
        Assert.Equal("Moving…", vm.Activity);
        Assert.False(vm.IsAutomating);
        s.StopMotion();
        await WaitFor(() => !vm.IsMoving);
        Assert.False(vm.IsJogging);
        vm.KeepCentered = true;
        await WaitFor(() => s.Mount.KeepCentered);
        vm.AutoRecenter = false;
        Assert.False(s.AutoRecenter);
        vm.JogRate = 5;
        await WaitFor(() => vm.JogRate == 5);

        _ = s.Coordinator.Slew(new Dictionary<MountAxis, double> { [MountAxis.Azimuth] = 0.5 }, "Vega");
        await WaitFor(() => vm.Activity == "Going to Vega…");
        Assert.True(vm.IsMoving);
        Assert.True(vm.IsAutomating);
        Assert.False(vm.RecenterCommand.CanExecute(null));
        Assert.False(vm.CalibrateCommand.CanExecute(null));
        Assert.False(vm.ClearCalibrationCommand.CanExecute(null));
        Assert.Equal("Stop", vm.RecenterOrStopTitle);
        Assert.Equal("Stop recentering", vm.RecenterOrStopName);
        vm.RecenterOrStopCommand.Execute(null);
        await WaitFor(() => !vm.IsMoving);
        Assert.Equal("Recenter", vm.RecenterOrStopTitle);
        Assert.Equal("Recenter star", vm.RecenterOrStopName);

        vm.ClearCalibrationCommand.Execute(null);
        await WaitFor(() => vm.CalibrateTitle == "Calibrate Mount");
        Assert.False(vm.RecenterCommand.CanExecute(null));
        Assert.Equal("Before the mount is calibrated, left/right drive the RA/azimuth axis and up/down the Dec/altitude axis.", vm.MoveHint);
        for (int i = 0; i < 70; i++) mount.Lines.Publish(new MountLogEntry(i, MountLogEntry.LineKind.Info, $"line {i}"));
        await WaitFor(() => s.Coordinator.Log.Any(l => l.Text == "line 69"));
        f.Time.Advance(TimeSpan.FromSeconds(0.2)); // the log is shown at most every 100 ms
        await WaitFor(() => vm.LogLines.Count == 60, "the newest 60 lines");
        Assert.Equal("line 69", vm.LogLines[0].Text);
        Assert.Equal($"{s.MountLog.Count} messages", vm.LogTitle);
    });

    /// <summary>
    /// ASCOM's dialog does not block the app's window, so while one is open no other device can be picked and no mount
    /// connected, however it closes.
    /// </summary>
    /// <param name="camera">Whether it is the camera's dialog.</param>
    /// <param name="end">How it closes.</param>
    [Theory]
    [InlineData(false, "picked")]
    [InlineData(false, "cancelled")]
    [InlineData(true, "picked")]
    [InlineData(true, "failed")]
    public Task NothingElseIsPickedWhileTheChooserIsOpen(bool camera, string end) => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.ChooseMount(SessionFixture.SomeMount);
        using var mount = new MountViewModel(s);
        using var view = new CameraViewModel(s);
        var dialog = new TaskCompletionSource<string?>();
        int opened = 0;
        f.PickAscom = f.PickCamera = () =>
        {
            opened++;
            return dialog.Task;
        };
        IRelayCommand[] blocked = { mount.ConnectCommand, mount.PickAscomCommand, mount.FindAlpacaCommand, view.PickAscomCommand, view.FindAlpacaCommand };
        Assert.All(blocked, c => Assert.True(c.CanExecute(null)));

        Task open = (camera ? view.PickAscomCommand : mount.PickAscomCommand).ExecuteAsync(null);
        Assert.All(blocked, c => Assert.False(c.CanExecute(null)));
        Assert.True(mount.ShowsChoice);
        Assert.False(mount.CanChoose);
        Assert.False(view.CanChoose);
        s.ConnectMount();
        Assert.Equal(MountConnectionKind.Disconnected, s.Mount.Connection.Kind);
        Assert.Null(await s.PickAscomMountAsync());
        Assert.Null(await s.PickAscomCameraAsync());
        Assert.Equal(1, opened);

        if (end == "failed") dialog.SetException(new AscomException(AscomErrorKind.Unreachable, "no platform"));
        else dialog.SetResult(end == "picked" ? "Some.Driver" : null);
        await open;
        Assert.All(blocked, c => Assert.True(c.CanExecute(null)));
        Assert.Equal(camera && end == "picked" ? "Some.Driver" : null, s.CameraChoice?.Address);
        Assert.Equal(!camera && end == "picked" ? "Some.Driver" : SessionFixture.SomeMount.Address, s.MountChoice!.Address);
    });

    /// <summary>Picking a mount: the search says how it went, a single mount found is picked, and a connected mount stays.</summary>
    [Fact]
    public Task PickingAMount() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new MountViewModel(s);
        Assert.Equal("No mount chosen yet", vm.ChosenMount);
        Assert.False(vm.ConnectCommand.CanExecute(null));
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.StartsWith("No Alpaca mount found.", vm.ChoiceMessage);

        MountChoice a = new(DriverKind.Alpaca, "http://a:1", 0, "A"), b = a with { Number = 1, Name = "B" };
        string? asked = null;
        f.FindAlpaca = address =>
        {
            asked = address;
            return Task.FromResult<IReadOnlyList<MountChoice>>(new[] { a, b });
        };
        vm.AlpacaAddress = "a:1";
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.Equal("a:1", asked);
        Assert.Null(vm.ChoiceMessage);
        Assert.Null(vm.SelectedMount);
        vm.SelectedMount = b;
        Assert.Equal("Mount: B", vm.ChosenMount);
        f.FindAlpaca = _ => Task.FromResult<IReadOnlyList<MountChoice>>(new[] { a });
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.Equal(a, s.MountChoice);
        f.FindAlpaca = _ => Task.FromException<IReadOnlyList<MountChoice>>(new AscomException(AscomErrorKind.Unreachable, "no network"));
        await vm.FindAlpacaCommand.ExecuteAsync(null);
        Assert.Equal("no network", vm.ChoiceMessage);

        f.Mount = () => new FakeMount { OnlySpeed = 0, CanPulseGuide = true };
        vm.ConnectCommand.Execute(null);
        await WaitFor(() => vm.IsConnected);
        Assert.False(vm.CanChoose);
        Assert.False(vm.ShowsChoice);
        Assert.False(vm.PickAscomCommand.CanExecute(null));
        Assert.Equal("Fake mount", vm.ConnectionDetail);
        s.ChooseMount(b);
        Assert.Equal(a, s.MountChoice);
        Assert.True(vm.OffersPulseGuiding);
        Assert.Contains("Use Pulse Guiding", vm.Problem);
        vm.UsesPulseGuiding = true;
        await WaitFor(() => vm.UsesPulseGuiding && vm.Problem is null);
        Assert.True(s.MountChoice!.UsesPulseGuiding);
    });

    /// <summary>Holding an arrow repeats the jog every 250 ms; letting go, another arrow and closing end it.</summary>
    [Fact]
    public Task HeldArrowsRepeat() => Run(async f =>
    {
        var (s, mount) = await SessionMountTests.Connect(f);
        s.Coordinator.Tuning = s.Coordinator.Tuning with { Heartbeat = null };
        var vm = new MountViewModel(s);
        var asked = new List<JogDirection?>();
        vm.Jogging = direction =>
        {
            asked.Add(direction);
            s.Jog(direction);
        };
        // Lets this many seconds pass on the test's clock.
        async Task Pass(double seconds)
        {
            f.Time.Advance(TimeSpan.FromSeconds(seconds));
            await Task.Delay(5);
        }

        vm.EndJog(); // nothing held: must not stop a move of the mount's own
        Assert.Empty(asked);
        vm.BeginJog(JogDirection.Left);
        Assert.Equal(new JogDirection?[] { JogDirection.Left }, asked);
        await Pass(0.24);
        Assert.Single(asked);
        await Pass(0.02);
        Assert.Equal(2, asked.Count);

        vm.BeginJog(JogDirection.Up);
        await Pass(0.26);
        Assert.Equal(new JogDirection?[] { JogDirection.Left, JogDirection.Left, JogDirection.Up, JogDirection.Up }, asked);
        vm.EndJog();
        await Pass(1);
        Assert.Null(asked[^1]);
        Assert.Equal(5, asked.Count);

        vm.BeginJog(JogDirection.Down);
        vm.Dispose();
        await Pass(1);
        Assert.Equal(new JogDirection?[] { JogDirection.Down, null }, asked.Skip(5));
        vm.BeginJog(JogDirection.Down); // too late
        Assert.Equal(7, asked.Count);
        await WaitFor(() => mount.Calls.Contains("move"));
    });

    #endregion

    #region Star guide

    /// <summary>What stands in the way of slewing is said, and the buttons follow it.</summary>
    [Fact]
    public Task StarGuideTexts() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new StarGuideViewModel(s);
        Assert.Equal("Finding this PC's location…", vm.EmptyText);
        Assert.Equal("Unknown", vm.Location);
        Assert.Equal("Connect to the mount to sync and slew.", vm.SlewBlocker);
        await vm.OpenAsync();
        Assert.Null(vm.EmptyText);
        Assert.Equal(new GeoLocation(51.5, -0.1).Text, vm.Location);
        StarSuggestion star = s.StarGuide.Suggestions[0];
        Assert.Equal(star.Name, vm.Stars[0].Name);
        Assert.Matches(@"^[0-9]+° high · [NESW]+ · .+ · mag -?[0-9]+\.[0-9]$", vm.Stars[0].Detail);
        Assert.False(vm.SyncCommand.CanExecute(star.Name));
        Assert.Equal("Not synced yet.", vm.SyncStatus);

        var mount = new FakeMount { Arrives = false };
        f.Mount = () => mount;
        s.ChooseMount(SessionFixture.SomeMount);
        s.ConnectMount();
        await WaitFor(() => s.Mount.Connection.IsConnected);
        Assert.Equal("Sync on a star before slewing.", vm.SlewBlocker);
        Assert.True(vm.SyncCommand.CanExecute(star.Name));
        Assert.False(vm.GoCommand.CanExecute(star.Name));
        await vm.SyncCommand.ExecuteAsync(star.Name);
        Assert.Null(vm.SlewBlocker);
        Assert.Equal($"Synced on {star.Name}.", vm.SyncStatus);
        Assert.Equal("Motor directions assumed: sync on a second star in another part of the sky to confirm them.", vm.SyncDetail);
        Assert.StartsWith($"Synced on {star.Name}.", vm.Message);
        vm.ForgetSyncsCommand.Execute(null);
        Assert.False(vm.ForgetSyncsCommand.CanExecute(null));
    });

    /// <summary>
    /// Opening the guide asks where the PC is each time, because it may have moved since; the last place stays when that
    /// fails. The clock is shown, because the Sun check depends on it too.
    /// </summary>
    [Fact]
    public Task OpeningTheStarGuideUpdatesTheLocation() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new StarGuideViewModel(s);
        await vm.OpenAsync();
        f.Locate = () => Task.FromResult<(GeoLocation?, string?)>((new GeoLocation(-33.9, 151.2), null));
        await vm.OpenAsync();
        Assert.Equal(new GeoLocation(-33.9, 151.2).Text, vm.Location);
        f.Locate = () => Task.FromResult<(GeoLocation?, string?)>((null, "Location is off."));
        await vm.OpenAsync();
        Assert.Equal(new GeoLocation(-33.9, 151.2).Text, vm.Location);
        Assert.Equal("Location is off.", vm.LocationProblem);

        string before = vm.Time;
        DateTimeOffset local = f.Time.GetUtcNow().ToLocalTime();
        Assert.Equal($"{local:g} (UTC{local:zzz})", before);
        bool told = false;
        vm.PropertyChanged += (_, _) => told |= vm.Time != before;
        f.Time.Advance(TimeSpan.FromMinutes(1));
        await WaitFor(() => told, "the time to move on");
    });

    /// <summary>The altitude limits stay five degrees apart, and too narrow a range says so.</summary>
    [Fact]
    public Task StarAltitudes() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        using var vm = new StarGuideViewModel(s);
        await vm.OpenAsync();
        Assert.Equal((65.0, 25.0), (vm.HighestMinimum, vm.LowestMaximum));
        vm.MinAltitude = double.NaN; // an emptied number box
        vm.MinAltitude = 68;
        Assert.Equal(20, vm.MinAltitude);
        vm.MaxAltitude = 25;
        Assert.Equal(25, vm.MaxAltitude);
        s.SetStarAltitudes(89, 90);
        if (s.StarGuide.Suggestions.Count == 0)
            Assert.Equal("No bright stars between 85° and 90° right now. Widen the altitude range.", vm.EmptyText);
    });

    #endregion

    #region Settings

    /// <summary>A new telescope needs a name of its own.</summary>
    [Fact]
    public Task ProfileNames() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        using var vm = new SettingsViewModel(s);
        string first = s.Profiles[0].Name;
        Assert.False(vm.DeleteProfileCommand.CanExecute(null));
        foreach (string bad in new[] { "", "   ", first, $" {first.ToUpperInvariant()} " })
        {
            vm.NewProfileName = bad;
            Assert.False(vm.CreateProfileCommand.CanExecute(null), $"'{bad}'");
        }
        vm.NewProfileName = " C8 ";
        vm.CreateProfileCommand.Execute(null);
        Assert.Equal("C8", vm.SelectedProfile!.Name);
        Assert.Equal("", vm.NewProfileName);
        Assert.Equal("Delete “C8”?", vm.DeleteQuestion);
        vm.SelectedProfile = null; // a list being refilled
        Assert.Equal("C8", vm.SelectedProfile!.Name);
        vm.SelectedProfile = vm.Profiles[0];
        Assert.Equal(first, vm.SelectedProfile!.Name);
        vm.DeleteProfileCommand.Execute(null);
        Assert.Equal("C8", Assert.Single(vm.Profiles).Name);
    });

    /// <summary>A new telescope gets the type and the answers given for it, and the next one starts as an SCT again.</summary>
    [Fact]
    public Task NewProfileHasAType() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        using var vm = new SettingsViewModel(s);
        Assert.Equal(TelescopeType.Sct, vm.NewTelescope.Type);
        var rc = new Telescope(TelescopeType.Rc, Answer.Unknown, Answer.Yes);
        vm.NewProfileName = "RC10";
        vm.NewTelescope = rc;
        vm.CreateProfileCommand.Execute(null);
        Assert.Equal(rc, vm.Telescope);
        Assert.Equal(default, vm.NewTelescope);
    });

    /// <summary>Another type is asked about only when there are screw calibrations, and a refusal changes nothing.</summary>
    [Fact]
    public Task ChangingTheTypeAsksFirst() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new SettingsViewModel(s);
        var asked = new List<string>();
        bool agrees = false;
        // Notes the question and answers it.
        Task<bool> Ask(string question, string text)
        {
            Assert.Equal("Its screw calibrations that do not fit the other type will be deleted. You then calibrate the screws again.", text);
            asked.Add(question);
            return Task.FromResult(agrees);
        }
        var rc = new Telescope(TelescopeType.Rc);
        await vm.ChangeTelescopeAsync(rc, Ask);
        Assert.Empty(asked);
        Assert.Equal(rc, vm.Telescope);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);

        int raised = 0;
        vm.PropertyChanged += (_, _) => raised++;
        await vm.ChangeTelescopeAsync(default, Ask);
        Assert.Equal(new[] { "Change “My Telescope” to an SCT?" }, asked);
        Assert.Equal(rc, vm.Telescope);
        Assert.True(s.Guidance.IsCalibrated);
        Assert.Equal(1, raised); // so that the screen shows the old choice again

        await vm.ChangeTelescopeAsync(rc with { HasReducerOrFlattener = Answer.Yes }, Ask); // the same type
        Assert.Single(asked);
        Assert.Equal(Answer.Yes, vm.Telescope.HasReducerOrFlattener);

        agrees = true;
        await vm.ChangeTelescopeAsync(default, Ask);
        Assert.Equal(2, asked.Count);
        Assert.Equal(TelescopeType.Sct, vm.Telescope.Type);
        Assert.False(s.Guidance.IsCalibrated);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await vm.ChangeTelescopeAsync(rc, Ask);
        Assert.Equal("Change “My Telescope” to an RC?", asked[^1]);
        Assert.False(s.Guidance.IsCalibrated);
    });

    /// <summary>An answer that comes after another profile was chosen changes neither of them.</summary>
    [Fact]
    public Task ALateAnswerDoesNotChangeAnotherProfile() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new SettingsViewModel(s);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await vm.ChangeTelescopeAsync(new Telescope(TelescopeType.Rc), (_, _) =>
        {
            s.CreateProfile("C8");
            return Task.FromResult(true);
        });
        Assert.Equal(TelescopeType.Sct, vm.Telescope.Type);
        vm.SelectedProfile = vm.Profiles[0];
        Assert.Equal(TelescopeType.Sct, vm.Telescope.Type);
        Assert.True(s.Guidance.IsCalibrated);
    });

    /// <summary>The switches change the session and show its state.</summary>
    [Fact]
    public Task SettingsSwitches() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new SettingsViewModel(s);
        Assert.Equal("Collimation (Coarse)", vm.CollimationTitle);
        Assert.Equal($"Collimated when the shadow offset stays under {Display.Percent(CollimationThresholds.Threshold(AnalysisMode.Coarse))} for 3 seconds. Strict asks for more; Relaxed suits poor seeing.", vm.ToleranceText);
        vm.Tolerance = CollimationTolerance.Strict;
        Assert.Contains(Display.Percent(CollimationThresholds.Threshold(AnalysisMode.Coarse, CollimationTolerance.Strict)), vm.ToleranceText);
        vm.SoundCues = false;
        Assert.False(vm.CompensatesBacklash);
        vm.CompensatesBacklash = true;
        Assert.True(s.CompensatesBacklash && s.Coordinator.CompensatesBacklash);
        vm.ObservingMode = ObservingMode.Day;
        Assert.Equal(ObservingMode.Day.Summary(), vm.ObservingText);
        vm.RotateCommand.Execute(null);
        Assert.Equal("90°", vm.Rotation);
        vm.FlipHorizontal = true;
        vm.FlipVertical = true;
        Assert.True(s.ImageOrientation.FlipHorizontal && s.ImageOrientation.FlipVertical);
        Assert.True(vm.ShowStarInset);
        vm.ShowStarInset = false;
        Assert.False(s.ShowStarInset);
        Assert.Equal("Calibrate Screws", vm.CalibrateTitle);
        Assert.False(vm.ClearCalibrationCommand.CanExecute(null));
        Assert.Equal("Coaxis 1.2", vm.Version);
        Assert.Contains(f.RecordingsDirectory, vm.RecordingText);

        vm.IsRecording = true;
        await WaitFor(() => vm.IsRecording);
        Assert.Equal("0 of 600 frames", vm.Saved);
        vm.IsRecording = false;
        Assert.False(vm.IsRecording);
        await s.FlushAsync();
        SessionPreferences saved = SessionPreferences.Load(f.Store);
        Assert.Equal((false, false, ObservingMode.Day, CollimationTolerance.Strict), (saved.SoundCues, saved.ShowStarInset, saved.ObservingMode, saved.Tolerance));
        Assert.True(saved.CompensatesBacklash);
        vm.UsesSimulatedStar = true;
        Assert.True(s.UsesSimulatedStar);
    });

    /// <summary>A recording that cannot start turns its switch back off.</summary>
    [Fact]
    public Task RecordingSwitchFallsBack() => Run(async f =>
    {
        f.RecordingsDirectory = Path.GetTempFileName(); // a file, so no folder can be made in it
        try
        {
            ScopeSession s = await f.StartAsync();
            using var vm = new SettingsViewModel(s);
            int raised = 0;
            vm.IsRecording = true;
            vm.PropertyChanged += (_, _) => raised++;
            await WaitFor(() => s.StatusMessage?.StartsWith("Could not start recording") == true);
            await WaitFor(() => raised > 0, "the switch to be told");
            Assert.False(vm.IsRecording);
        }
        finally { File.Delete(f.RecordingsDirectory); }
    });

    #endregion

    #region History

    /// <summary>Rows, status and chart of a telescope's sessions.</summary>
    [Fact]
    public void HistoryRows()
    {
        DateTimeOffset at = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
        Guid scope = Guid.NewGuid();
        var done = new SessionLogEntry(Guid.NewGuid(), scope, at, new LoggedReading(AnalysisMode.Coarse, 0.123, SeeingRating.Fair),
            new LoggedReading(AnalysisMode.Coarse, 0.011, null), at.AddMinutes(14.4));
        var open = new SessionLogEntry(Guid.NewGuid(), scope, at.AddDays(1), new LoggedReading(AnalysisMode.Coarse, 0.05, null));
        var fine = new SessionLogEntry(Guid.NewGuid(), scope, at.AddDays(2), new LoggedReading(AnalysisMode.Fine, 0.02, null));
        var row = new HistoryRow(done);
        Assert.Equal(("Coarse 12.3% → 1.1%", "✓ 14 min", "Seeing fair"), (row.Readings, row.Status, row.Seeing));
        Assert.Equal(at.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture), row.Date);
        Assert.Equal(("Coarse 5.0%", "not collimated", null), (new HistoryRow(open).Readings, new HistoryRow(open).Status, new HistoryRow(open).Seeing));

        Assert.Equal(new[] { new HistoryPoint(at, 12.3), new HistoryPoint(at.AddDays(1), 5) }, HistoryViewModel.ChartOf(new[] { fine, open, done }));
        Assert.Empty(HistoryViewModel.ChartOf(new[] { fine, done })); // one coarse point is no line
    }

    /// <summary>The page follows new sessions, deletions and the chosen telescope.</summary>
    [Fact]
    public Task HistoryReloads() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        using var vm = new HistoryViewModel(s);
        await WaitFor(() => vm.Message is not null);
        Assert.Equal("No sessions yet. Each time you collimate this telescope, the app records how far off it was when you started.", vm.Message);
        await f.Feed(s, 12, new Point2(8, 0));
        await WaitFor(() => vm.Rows.Count == 1, "the new session");
        Assert.Null(vm.Message);
        Assert.NotNull(await vm.PictureAsync(vm.Rows[0], after: false));
        Assert.Null(await vm.PictureAsync(vm.Rows[0], after: true));

        Guid first = s.ActiveProfileId;
        s.CreateProfile("C8");
        await WaitFor(() => vm.Rows.Count == 0 && vm.Message is not null);
        Assert.Equal("C8", vm.ProfileName);
        s.SelectProfile(first);
        await WaitFor(() => vm.Rows.Count == 1);
        vm.DeleteCommand.Execute(vm.Rows[0]);
        await WaitFor(() => vm.Rows.Count == 0);
        Assert.Empty(await s.HistoryAsync(first));
    });

    #endregion
}
