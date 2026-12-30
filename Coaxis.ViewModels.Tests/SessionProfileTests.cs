// Coaxis.ViewModels.Tests/SessionProfileTests.cs
// Purpose:
//   Tests of the session's telescope profiles, image orientation, history and recording.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of what the session keeps on disk.</summary>
public class SessionProfileTests
{
    /// <summary>Runs a test with a fixture on the UI thread.</summary>
    /// <param name="body">The test.</param>
    /// <returns>The running test.</returns>
    private static Task Run(Func<SessionFixture, Task> body) => RunAsync(async ui =>
    {
        using var f = new SessionFixture(ui);
        await body(f);
    });

    #region Profiles

    /// <summary>Each telescope has its own calibrations, orientation and camera settings.</summary>
    [Fact]
    public Task SelectingAProfileLoadsItsSetup() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        s.SetAutoExposure(false);
        Guid first = s.ActiveProfileId;
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        s.SetCameraSettings(s.CameraSettings with { Iso = 100 });
        s.RotateImage();
        await f.Feed(s, 6);

        s.CreateProfile("  C8  ");
        Assert.Equal(new[] { "My Telescope", "C8" }, s.Profiles.Select(p => p.Name));
        Assert.NotEqual(first, s.ActiveProfileId);
        Assert.False(s.Guidance.IsCalibrated);
        Assert.Null(s.Estimate);
        Assert.Equal(ImageRotation.None, s.ImageOrientation.Rotation);
        Assert.Equal(400, s.CameraSettings.Iso);
        await WaitFor(() => f.Camera.Applied!.Iso == 400);

        s.SelectProfile(first);
        Assert.True(s.Guidance.IsCalibrated);
        Assert.Equal(ImageRotation.Clockwise90, s.ImageOrientation.Rotation);
        await WaitFor(() => f.Camera.Applied!.Iso == 100);
        await s.FlushAsync();
        Assert.Equal(first, ProfileLoader.Load(f.Store).Profiles.ActiveID);
    });

    /// <summary>With the simulated star on, a profile's camera settings wait for the real camera.</summary>
    [Fact]
    public Task SimulatedStarKeepsItsSettingsAcrossProfiles() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync(simulated: true);
        s.SetCameraSettings(s.CameraSettings with { Iso = 900 });
        s.CreateProfile("C8");
        Assert.Equal(900, s.CameraSettings.Iso);
    });

    /// <summary>Refused changes say why and change nothing.</summary>
    [Fact]
    public Task ProfileErrorsAreShown() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        s.DeleteProfile(s.ActiveProfileId);
        Assert.Equal("The last profile can't be deleted.", s.StatusMessage);
        s.CreateProfile("   ");
        Assert.Equal("Enter a name for the profile.", s.StatusMessage);
        s.CreateProfile("my telescope");
        Assert.Equal("A profile with that name already exists.", s.StatusMessage);
        Assert.Single(s.Profiles);
    });

    /// <summary>An RC is adjusted on its primary, with a calibration that is kept with that mirror and its type.</summary>
    [Fact]
    public Task AnRcCalibratesItsPrimary() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        Assert.Equal(TelescopeType.Sct, s.Telescope.Type);
        Assert.Equal(Mirror.Secondary, s.Guidance.Mirror);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        Guid sct = s.ActiveProfileId;

        var rc = new Telescope(TelescopeType.Rc, Answer.Yes, Answer.No);
        s.CreateProfile("RC10", rc);
        Assert.Equal(rc, s.Telescope);
        Assert.Equal(Mirror.Primary, s.Guidance.Mirror);
        Assert.False(s.Guidance.IsCalibrated);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        Assert.True(s.Guidance.IsCalibrated);
        await SessionGuidanceTests.CompareSides(f, s);
        await f.Feed(s, 15, new Point2(8, 0));
        Assert.NotEmpty(s.Guidance.Instructions);
        await s.FlushAsync();

        ProfileStore saved = ProfileLoader.Load(f.Store).Profiles;
        Assert.Equal(rc, saved.Active.Telescope);
        Assert.Equal(Mirror.Primary, Assert.Single(saved.Active.Calibrations).Mirror);
        Assert.Equal(Mirror.Secondary, Assert.Single(saved.Profiles.Single(p => p.Id == sct).Calibrations).Mirror);
        s.SelectProfile(sct);
        Assert.Equal(TelescopeType.Sct, s.Telescope.Type);
        Assert.Equal(Mirror.Secondary, s.Guidance.Mirror);
        Assert.True(s.Guidance.IsCalibrated);
    });

    /// <summary>A calibration of the other mirror gives no instructions, and clearing or replacing one leaves the other.</summary>
    [Fact]
    public Task MirrorsKeepSeparateCalibrations() => Run(async f =>
    {
        var secondary = new ScrewCalibration(AnalysisMode.Coarse, SessionGuidanceTests.Responses, DateTimeOffset.UnixEpoch);
        SessionMountTests.Prepare(f, p => p with { Telescope = new Telescope(TelescopeType.Rc), Calibrations = new[] { secondary } });
        ScopeSession s = await f.StartAsync();
        Assert.False(s.Guidance.IsCalibrated);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await s.FlushAsync();
        IReadOnlyList<ScrewCalibration> both = ProfileLoader.Load(f.Store).Profiles.Active.Calibrations;
        Assert.Equal(new[] { Mirror.Secondary, Mirror.Primary }, both.Select(c => c.Mirror));
        Assert.Equal(secondary, both[0]);
        s.ClearScrewCalibration();
        await s.FlushAsync();
        Assert.Equal(secondary, Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations));
    });

    /// <summary>Another type ends the wizard and drops the calibrations of the old one, but not the angles of the drawings; other answers change neither.</summary>
    [Fact]
    public Task AnotherTypeDropsCalibrationsThatNoLongerApply() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        s.StartScrewCalibration();
        s.SetTelescope(s.Telescope); // no change
        Assert.NotNull(s.Guidance.CalibrationPhase);
        s.SetTelescope(new Telescope(TelescopeType.Rc));
        Assert.Null(s.Guidance.CalibrationPhase);
        Assert.False(s.Guidance.IsCalibrated);
        Assert.Null(s.Estimate);
        s.RotateScrewDrawing(Mirror.Primary);
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        s.SetTelescope(new Telescope(TelescopeType.Rc, Answer.No, Answer.Yes));
        Assert.True(s.Guidance.IsCalibrated);
        s.SetTelescope(new Telescope(TelescopeType.Sct));
        Assert.False(s.Guidance.IsCalibrated);
        await s.FlushAsync();
        SetupProfile saved = ProfileLoader.Load(f.Store).Profiles.Active;
        Assert.Empty(saved.Calibrations);
        Assert.Equal(TelescopeType.Sct, saved.Telescope.Type);
        Assert.Equal(30, saved.ScrewDrawings.Primary);
    });

    /// <summary>Settings turns each mirror's drawing, says where screw A is now, and the angles stay with their telescope.</summary>
    [Fact]
    public Task EachScrewDrawingIsTurnedAndSaved() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        Guid first = s.ActiveProfileId;
        s.CreateProfile("RC10", new Telescope(TelescopeType.Rc));
        using var vm = new SettingsViewModel(s);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal(("Screw A is at 10 o'clock", "Screw A is at 10 o'clock"), (vm.SecondaryScrewA, vm.PrimaryScrewA));
        vm.RotateSecondaryScrewsCommand.Execute(null);
        Assert.Contains(string.Empty, changed);
        for (int i = 0; i < 3; i++) vm.RotatePrimaryScrewsCommand.Execute(null);
        Assert.Equal(("Screw A is at 11 o'clock", "Screw A is at 1 o'clock"), (vm.SecondaryScrewA, vm.PrimaryScrewA));
        await s.FlushAsync();
        ScrewDrawings saved = ProfileLoader.Load(f.Store).Profiles.Active.ScrewDrawings;
        Assert.Equal((30, 90), (saved.Secondary, saved.Primary));
        Assert.Equal(saved, vm.ScrewDrawings);

        changed.Clear();
        s.SelectProfile(first);
        Assert.Contains(string.Empty, changed);
        Assert.Equal("Screw A is at 10 o'clock", vm.SecondaryScrewA);
        s.SelectProfile(s.Profiles[1].Id);
        Assert.Equal(saved, s.ScrewDrawings);
    });

    /// <summary>Turning the drawing changes neither the screw calibration nor the instructions; the drawings on screen follow.</summary>
    [Fact]
    public Task TurningTheScrewDrawingLeavesTheGuidance() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await f.Feed(s, 6, new Point2(10, 0));
        await s.FlushAsync();
        using var guidance = new GuidanceViewModel(s);
        using var large = new LargeDisplayViewModel(s);
        ScrewStep row = guidance.Steps[0];
        GuidanceState before = s.Guidance;
        ScrewInstruction[] instructions = before.Instructions.ToArray();
        ScrewCalibration calibration = Assert.Single(ProfileLoader.Load(f.Store).Profiles.Active.Calibrations);
        int rowChanges = 0, largeChanges = 0;
        row.PropertyChanged += (_, _) => rowChanges++;
        large.PropertyChanged += (_, _) => largeChanges++;

        s.RotateScrewDrawing(Mirror.Secondary);
        Assert.Same(before, s.Guidance);
        Assert.NotNull(s.Estimate); // the measurement goes on
        Assert.Same(row, guidance.Steps[0]);
        Assert.Equal(11, row.Drawings.ClockHour(guidance.Mirror, ScrewID.A));
        Assert.Equal(row.Drawings, guidance.ScrewDrawings);
        Assert.Equal((1, true), (rowChanges, largeChanges > 0));

        await f.Feed(s, 6, new Point2(10, 0));
        Assert.Equal(instructions.Select(i => (i.Screw, i.Tighten, i.AmountText)), s.Guidance.Instructions.Select(i => (i.Screw, i.Tighten, i.AmountText)));
        await s.FlushAsync();
        SetupProfile saved = ProfileLoader.Load(f.Store).Profiles.Active;
        Assert.Equal(30, saved.ScrewDrawings.Secondary);
        Assert.Equal(calibration, Assert.Single(saved.Calibrations));
    });

    #endregion

    #region Orientation

    /// <summary>Turning the picture turns the calibration with it, so the instructions stay right.</summary>
    [Fact]
    public Task RotatingTurnsTheCalibration() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        await SessionGuidanceTests.CalibrateScrews(f, s, default);
        await f.Feed(s, 6, new Point2(10, 0));
        ScrewInstruction[] before = s.Guidance.Instructions.ToArray();
        Assert.NotEmpty(before);
        s.RotateImage();
        s.SetFlipHorizontal(true);
        Assert.Null(s.Estimate);
        Assert.True(s.Guidance.IsCalibrated);
        await f.Feed(s, 6, new Point2(10, 0));
        Assert.Equal((240, 320), (s.LatestImage!.Width, s.LatestImage.Height));
        ScrewInstruction[] after = s.Guidance.Instructions.ToArray();
        Assert.Equal(before.Select(i => i.Screw), after.Select(i => i.Screw));
        for (int i = 0; i < before.Length; i++) Assert.Equal(before[i].Turns, after[i].Turns, 2);
        s.SetFlipVertical(true);
        await s.FlushAsync();
        Assert.Equal(new ImageOrientation { Rotation = ImageRotation.Clockwise90, FlipHorizontal = true, FlipVertical = true },
            ProfileLoader.Load(f.Store).Profiles.Active.Orientation);
    });

    #endregion

    #region History

    /// <summary>The first steady reading and the collimated one are kept, each with a small picture.</summary>
    [Fact]
    public Task SessionsAreRecorded() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        await f.Feed(s, 26, new Point2(8, 0));
        await f.Feed(s, 60);
        Assert.True(s.Guidance.IsCollimated);
        await WaitFor(() => s.HistoryRevision == 2, "both readings");
        SessionLogEntry entry = Assert.Single(await s.HistoryAsync(s.ActiveProfileId));
        Assert.InRange(entry.Before.Error, 0.1, 0.16);
        Assert.NotNull(entry.After);
        Assert.True(entry.Before.Uncertainty > 0);
        Assert.True(entry.After.Error < entry.After.Uncertainty);
        Assert.Equal(f.Time.GetUtcNow().Date, entry.Started.UtcDateTime.Date);
        Assert.Equal(new[] { (0.7, 480), (0.7, 480) }, f.Encoded);
        Assert.Equal(new byte[] { 1, 2, 3 }, await s.HistoryPictureAsync(entry.Id, after: false));
        Assert.NotNull(await s.HistoryPictureAsync(entry.Id, after: true));
    });

    /// <summary>A picture that cannot be made does not lose the reading.</summary>
    /// <param name="throws">Whether the encoder throws rather than giving nothing.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ReadingSurvivesAPictureFailure(bool throws) => Run(async f =>
    {
        f.Jpeg = () => throws ? throw new InvalidOperationException("no codec") : null;
        ScopeSession s = await f.StartAsync();
        await f.Feed(s, 26, new Point2(8, 0));
        await WaitFor(() => s.HistoryRevision == 1);
        SessionLogEntry entry = Assert.Single(await s.HistoryAsync(s.ActiveProfileId));
        Assert.False(entry.HasBeforePicture);
        Assert.Null(await s.HistoryPictureAsync(entry.Id, after: false));
    });

    /// <summary>A reading that can't be written is said, with or without a picture.</summary>
    /// <param name="throws">Whether the picture fails too.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AReadingThatIsNotSavedIsSaid(bool throws) => Run(async f =>
    {
        if (throws) f.Jpeg = () => throw new InvalidOperationException("no codec");
        File.WriteAllText(f.HistoryDirectory, ""); // a file where the folder should be
        ScopeSession s = await f.StartAsync();
        await f.Feed(s, 26, new Point2(8, 0));
        await WaitFor(() => s.StatusMessage == "This session could not be saved in History.");
    });

    /// <summary>The simulated star and the wizard are not history.</summary>
    /// <param name="simulated">Whether to use the simulated star (otherwise the wizard runs).</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PracticeIsNotRecorded(bool simulated) => Run(async f =>
    {
        ScopeSession s = await f.StartAsync(simulated);
        if (!simulated) s.StartScrewCalibration();
        await f.Feed(s, simulated ? 20 : 9);
        if (!simulated) await f.Feed(s, 1);
        Assert.Empty(await s.HistoryAsync(s.ActiveProfileId));
    });

    /// <summary>An entry deleted during its session stays deleted, and another telescope starts a new one.</summary>
    [Fact]
    public Task DeletedEntryStaysDeleted() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        await f.Feed(s, 26, new Point2(8, 0));
        await WaitFor(() => s.HistoryRevision == 1);
        Guid first = s.ActiveProfileId;
        s.DeleteHistoryEntry((await s.HistoryAsync(first))[0].Id);
        await WaitFor(() => s.HistoryRevision == 2);
        await f.Feed(s, 60);
        Assert.Empty(await s.HistoryAsync(first));
        s.CreateProfile("C8");
        await f.Feed(s, 26, new Point2(8, 0));
        await WaitFor(() => s.HistoryRevision == 3);
        Guid second = s.ActiveProfileId;
        Assert.Single(await s.HistoryAsync(second));
        s.DeleteProfile(second);
        Assert.Equal(first, s.ActiveProfileId);
        await WaitFor(() => s.HistoryRevision == 4);
        Assert.Empty(await s.HistoryAsync(second));
    });

    #endregion

    #region Recording

    /// <summary>Frames are saved while recording, with how they were taken.</summary>
    [Fact]
    public Task FramesAreRecorded() => Run(async f =>
    {
        ScopeSession s = await f.StartAsync();
        Assert.Null(s.RecordedFrames);
        await s.SetRecordingAsync(true);
        Assert.Equal(0, s.RecordedFrames);
        await f.Feed(s, 3, interval: 0.5);
        Assert.Equal(3, s.RecordedFrames);
        await s.SetRecordingAsync(false);
        Assert.Null(s.RecordedFrames);
        RecordingLoadResult r = FrameRecording.Load(Assert.Single(Directory.GetDirectories(f.RecordingsDirectory)));
        Assert.Equal(3, r.Frames.Count);
        Assert.Equal(("1.2", "Windows PC", false), (r.Info!.AppVersion, r.Info.Device, r.Info.UsesSimulatedStar));
    });

    /// <summary>A full recording ends by itself.</summary>
    [Fact]
    public Task FullRecordingStops() => Run(async f =>
    {
        AnalysisResult result = RingAnalyzer.Analyze(SessionFixture.Dark());
        f.Analyze = (image, _, _) => (image, result);
        ScopeSession s = await f.StartAsync();
        await s.SetRecordingAsync(true);
        for (int i = 0; i < FrameRecorder.MaxFrames - 1; i++)
        {
            f.Time.Advance(TimeSpan.FromSeconds(0.4));
            await f.FeedOne(s, new LumaImage(4, 4));
        }
        Assert.Equal(FrameRecorder.MaxFrames - 1, s.RecordedFrames);
        f.Time.Advance(TimeSpan.FromSeconds(0.4));
        await f.FeedOne(s, new LumaImage(4, 4));
        Assert.Null(s.RecordedFrames);
        Assert.Null(s.StatusMessage);
    });

    /// <summary>A folder that cannot be made is reported, and recording can be tried again.</summary>
    [Fact]
    public Task RecordingFailureIsShown() => Run(async f =>
    {
        string file = Path.GetTempFileName();
        try
        {
            f.RecordingsDirectory = Path.Combine(file, "Recordings"); // under a file, so it cannot be created
            ScopeSession s = await f.CreateAsync();
            await s.SetRecordingAsync(true);
            Assert.StartsWith("Could not start recording: ", s.StatusMessage);
            Assert.Null(s.RecordedFrames);
        }
        finally { File.Delete(file); }
    });

    /// <summary>Turning recording off while its folder is still being made leaves it off.</summary>
    [Fact]
    public Task RecordingTurnedOffAtOnceStaysOff() => Run(async f =>
    {
        ScopeSession s = await f.CreateAsync();
        Task on = s.SetRecordingAsync(true);
        Task off = s.SetRecordingAsync(false);
        await Task.WhenAll(on, off);
        Assert.Null(s.RecordedFrames);
    });

    #endregion
}
