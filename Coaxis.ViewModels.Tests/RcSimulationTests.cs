// Coaxis.ViewModels.Tests/RcSimulationTests.cs
// Purpose:
//   Tests of the simulated RC telescope in the session: when it is used, and that the app works with it.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of the simulated star of an RC profile.</summary>
public class RcSimulationTests
{
    /// <summary>What the user says about an RC.</summary>
    private static readonly Telescope Rc = new(TelescopeType.Rc);

    /// <summary>Makes a quick simulated star of half the usual size.</summary>
    /// <param name="type">The type of telescope.</param>
    /// <returns>The star.</returns>
    private static SyntheticFrameSource SmallStar(TelescopeType type) => new((type == TelescopeType.Rc
        ? SyntheticFrameSource.SceneSettings.DefaultRc : new SyntheticFrameSource.SceneSettings()) with
        {
            Width = 480, Height = 327, OuterRadius = 30, InnerRadius = 13.5, FramesPerSecond = 100, SeeingJitter = 0.1,
        });

    /// <summary>The simulated star follows the type of the telescope in use, and only that.</summary>
    [Fact]
    public Task SimulatedStarIsOfTheTelescopesType() => PanelTests.Run(async f =>
    {
        var made = new List<TelescopeType>();
        f.MakeStar = type =>
        {
            made.Add(type);
            return SmallStar(type);
        };
        ScopeSession s = await f.CreateAsync();
        s.Activate();
        Guid sct = s.ActiveProfileId;
        s.CreateProfile("RC8", Rc);
        Assert.Empty(made); // the camera is in use
        s.SetUsesSimulatedStar(true);
        await WaitFor(() => s.LatestResult is not null, "the RC");
        s.ConnectMount();
        await WaitFor(() => s.Mount.Connection.IsConnected, "the simulated mount");
        s.ConnectFocuser();
        await WaitFor(() => s.Focuser.IsConnected, "the simulated focuser");

        s.SelectProfile(sct);
        Assert.Null(s.LatestResult);
        await WaitFor(() => s.LatestResult is not null, "the SCT");
        await WaitFor(() => s.Mount.Connection.Kind == MountConnectionKind.Disconnected && !s.Focuser.IsConnected, "the devices of the old star to go");
        Assert.Null(s.FocusSide);
        s.CreateProfile("C8"); // another SCT keeps the star
        Assert.Equal(new[] { TelescopeType.Rc, TelescopeType.Sct }, made);
        s.SetTelescope(Rc);
        s.SetTelescope(Rc with { FocuserMovesWithPrimary = Answer.Yes });
        Assert.Equal(new[] { TelescopeType.Rc, TelescopeType.Sct, TelescopeType.Rc }, made);
        s.Stop();
    });

    /// <summary>A session that starts with an RC profile and the simulated star shows the RC, also without a test's own star.</summary>
    [Fact]
    public Task StartsWithTheRc() => PanelTests.Run(async f =>
    {
        ScopeSession s = await f.CreateAsync(simulated: true);
        s.SetTelescope(Rc);
        await s.FlushAsync();
        TelescopeType? made = null;
        f.MakeStar = type => SmallStar((made = type).Value);
        await f.CreateAsync(simulated: true);
        Assert.Equal(TelescopeType.Rc, made);

        var services = new SessionServices
        {
            Ui = f.Ui, Store = f.Store, HistoryDirectory = "", RecordingsDirectory = "", AppVersion = "", CreateCamera = _ => f.Camera, Feedback = f, Jpeg = f, Location = f,
        };
        Assert.NotNull(((SyntheticFrameSource)services.CreateSimulatedStar(TelescopeType.Rc)).Scene.Rc);
        Assert.Null(((SyntheticFrameSource)services.CreateSimulatedStar(TelescopeType.Sct)).Scene.Rc);
    });

    /// <summary>The simulated star moves with the primary's screws only when the user said that the focuser does.</summary>
    [Fact]
    public Task TheAnswerAboutTheFocuserIsSimulated() => PanelTests.Run(async f =>
    {
        SyntheticFrameSource star = SmallStar(TelescopeType.Rc);
        f.MakeStar = type => type == TelescopeType.Rc ? star : SmallStar(type);
        ScopeSession s = await f.CreateAsync(simulated: true);
        s.SetTelescope(Rc);
        s.SimulateScrewTurn(new ScrewInstruction(ScrewID.A, 0.5));
        Assert.Equal(default, star.Scene.StarOffset);
        s.SetTelescope(Rc with { FocuserMovesWithPrimary = Answer.Yes });
        s.SimulateScrewTurn(new ScrewInstruction(ScrewID.A, 0.5));
        Assert.Equal(40, star.Scene.StarOffset.Length, 6);
        s.Stop();
    });

    /// <summary>
    /// With an RC profile, the focuser finds its way, and the wizard and Apply turn the primary's screws until the coma is
    /// gone. The secondary stays as it was. Without a focuser, the simulated star goes to the other side of focus by itself.
    /// </summary>
    /// <param name="hasFocuser">Whether the simulated focuser is connected.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task GuidanceTurnsThePrimary(bool hasFocuser) => PanelTests.Run(async f =>
    {
        SyntheticFrameSource star = SmallStar(TelescopeType.Rc);
        f.MakeStar = type => type == TelescopeType.Rc ? star : SmallStar(type);
        f.Side = null;
        ScopeSession s = await f.CreateAsync(simulated: true);
        s.SetTelescope(Rc);
        s.Activate();
        await WaitFor(() => s.LatestResult is not null, "a frame");
        if (hasFocuser)
        {
            s.ConnectFocuser();
            await WaitFor(() => s.Focuser.IsConnected, "the focuser");
            s.Defocus(FocusSide.Inside);
            await WaitFor(() => !s.Focuser.IsBusy, "the star to be defocused");
            Assert.Null(s.Focuser.Message);
            Assert.True(star.Scene.Defocus < 0);
        }
        else s.SetFocusSide(FocusSide.Outside);
        FocusSide first = s.FocusSide!.Value;
        Assert.Equal(hasFocuser ? FocusSide.Inside : FocusSide.Outside, first);

        RcTelescope before = star.Scene.Rc!;
        s.StartScrewCalibration();
        for (int i = 0; i < 20 && s.Guidance.CalibrationPhase is { } phase; i++)
        {
            Assert.NotEqual(CalibrationPhaseKind.Failed, phase.Kind);
            if (phase.Kind == CalibrationPhaseKind.AwaitingTurn) s.ConfirmScrewTurned();
            await WaitFor(() => s.Guidance.CalibrationPhase != phase, "the next step");
        }
        Assert.True(s.Guidance.IsCalibrated);
        await WaitFor(() => s.Guidance.Comparison == SideComparison.GoToOtherSide, "the first side");
        s.GoToOtherSide();
        await WaitFor(() => s.Guidance.Comparison is null && s.IsComaMeasured, "the second side");
        Assert.NotEqual(first, s.FocusSide);
        Assert.Equal(s.FocusSide == FocusSide.Outside, star.Scene.Defocus > 0);
        for (int i = 0; i < 12 && star.Scene.Rc!.Coma.Length > 0.8; i++)
        {
            await WaitFor(() => s.Guidance.Instructions.Count > 0, "instructions");
            s.SimulateScrewTurn(s.Guidance.Instructions[0]);
        }
        Assert.InRange(star.Scene.Rc!.Coma.Length, 0, 0.8);
        Assert.NotEqual(before.Primary, star.Scene.Rc.Primary);
        Assert.Equal(before.Secondary, star.Scene.Rc.Secondary);
        s.Stop();
    });
}
