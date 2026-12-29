// Coaxis.ViewModels.Tests/KeyboardJogTests.cs
// Purpose:
//   Tests of moving the scope with the keyboard.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;
using Coaxis.ViewModels;
using Coaxis.ViewModels.Panels;
using static Coaxis.ViewModels.Tests.UiThread;

namespace Coaxis.ViewModels.Tests;

/// <summary>Tests of <see cref="KeyboardJog"/>.</summary>
public class KeyboardJogTests
{
    /// <summary>What was asked of the mount.</summary>
    private readonly List<JogDirection?> asked = new();

    /// <summary>Runs a test with a connected mount.</summary>
    /// <param name="body">The test.</param>
    /// <returns>The running test.</returns>
    private Task Run(Func<ScopeSession, FakeMount, KeyboardJog, Task> body) => PanelTests.Run(async f =>
    {
        SessionMountTests.Prepare(f, p => p with { MountCalibration = SessionMountTests.Calibration });
        var (s, mount) = await SessionMountTests.Connect(f);
        s.Coordinator.Tuning = s.Coordinator.Tuning with { Heartbeat = null, JogTimeout = 1e9 };
        using var vm = new MountViewModel(s);
        vm.Jogging = asked.Add;
        await body(s, mount, new KeyboardJog(vm));
    });

    /// <summary>Holding an arrow jogs once however often the key repeats, and letting go ends it.</summary>
    [Fact]
    public Task HoldingAnArrowJogs() => Run((_, _, keys) =>
    {
        Assert.True(keys.KeyDown(JogKey.Left, KeyUse.None));
        for (int i = 0; i < 5; i++) Assert.True(keys.KeyDown(JogKey.Left, KeyUse.None)); // Windows repeats a held key
        Assert.Equal(new JogDirection?[] { JogDirection.Left }, asked);
        Assert.True(keys.KeyUp(JogKey.Left));
        Assert.Equal(new JogDirection?[] { JogDirection.Left, null }, asked);
        Assert.False(keys.KeyUp(JogKey.Left));
        Assert.Equal(2, asked.Count);
        return Task.CompletedTask;
    });

    /// <summary>A second arrow takes over; letting go of the first one then changes nothing.</summary>
    [Fact]
    public Task TheLastArrowCounts() => Run((_, _, keys) =>
    {
        keys.KeyDown(JogKey.Left, KeyUse.None);
        keys.KeyDown(JogKey.Up, KeyUse.None);
        keys.KeyUp(JogKey.Left);
        Assert.Equal(new JogDirection?[] { JogDirection.Left, JogDirection.Up }, asked);
        keys.KeyUp(JogKey.Up);
        Assert.Null(asked[^1]);
        return Task.CompletedTask;
    });

    /// <summary>When the window loses the keyboard no key-up comes, so the move ends then; the repeats of a key still down do not restart it.</summary>
    [Fact]
    public Task LosingTheKeyboardEndsIt() => Run((_, _, keys) =>
    {
        keys.Release();
        Assert.Empty(asked);
        keys.KeyDown(JogKey.Down, KeyUse.None);
        keys.Release();
        Assert.Equal(new JogDirection?[] { JogDirection.Down, null }, asked);
        keys.KeyDown(JogKey.Down, KeyUse.None, isRepeat: true);
        Assert.Equal(2, asked.Count);
        return Task.CompletedTask;
    });

    /// <summary>Arrows belong to a slider, list or text box that has the focus.</summary>
    /// <param name="use">What the focused control uses.</param>
    [Theory]
    [InlineData(KeyUse.Arrows)]
    [InlineData(KeyUse.Text)]
    public Task ControlsKeepTheirArrows(KeyUse use) => Run((_, _, keys) =>
    {
        Assert.False(keys.KeyDown(JogKey.Left, use));
        Assert.Empty(asked);
        return Task.CompletedTask;
    });

    /// <summary>Space stops a moving mount, whatever has the focus but a text box. Otherwise it presses the focused button.</summary>
    [Fact]
    public Task SpaceStops() => Run(async (s, mount, keys) =>
    {
        Assert.False(keys.KeyDown(JogKey.Space, KeyUse.None)); // nothing moves
        s.Jog(JogDirection.Left);
        await WaitFor(() => s.Mount.Activity.Kind == MountActivityKind.Jogging);
        Assert.False(keys.KeyDown(JogKey.Space, KeyUse.Text));
        int stops = mount.Calls.Count(c => c.StartsWith("stop", StringComparison.Ordinal));
        Assert.True(keys.KeyDown(JogKey.Space, KeyUse.Arrows));
        await WaitFor(() => mount.Calls.Count(c => c.StartsWith("stop", StringComparison.Ordinal)) > stops);
        await WaitFor(() => s.Mount.Activity.Kind == MountActivityKind.Idle);
    });

    /// <summary>
    /// Esc stops a moving mount whatever has the focus, also a text box, and leaves the key to the control. While nothing
    /// moves it only closes what is open: automatic recentering stays on.
    /// </summary>
    /// <param name="use">What the focused control uses.</param>
    [Theory]
    [InlineData(KeyUse.None)]
    [InlineData(KeyUse.Arrows)]
    [InlineData(KeyUse.Text)]
    public Task EscapeStopsWhateverHasTheFocus(KeyUse use) => Run(async (s, mount, keys) =>
    {
        Assert.False(keys.KeyDown(JogKey.Escape, use));
        await Task.Delay(20);
        Assert.DoesNotContain("stop all", mount.Calls);
        Assert.True(s.AutoRecenter);
        s.Jog(JogDirection.Left);
        await WaitFor(() => s.Mount.Activity.Kind == MountActivityKind.Jogging);
        Assert.False(keys.KeyDown(JogKey.Escape, use));
        await WaitFor(() => mount.Calls.Contains("stop all") && s.Mount is { Activity.Kind: MountActivityKind.Idle, Stopping: MountStopping.None });
        Assert.False(s.AutoRecenter);
    });

    /// <summary>Esc also ends a jog by keyboard, before the mount has shown that it moves.</summary>
    [Fact]
    public Task EscapeEndsAHeldArrow() => Run(async (_, mount, keys) =>
    {
        keys.KeyDown(JogKey.Left, KeyUse.None);
        keys.KeyDown(JogKey.Escape, KeyUse.None);
        Assert.Equal(new JogDirection?[] { JogDirection.Left, null }, asked);
        keys.KeyDown(JogKey.Left, KeyUse.None, isRepeat: true);
        Assert.Equal(2, asked.Count);
        await WaitFor(() => mount.Calls.Contains("stop all"));
    });

    /// <summary>Space also ends a jog by keyboard, so the held arrow does not start it again.</summary>
    [Fact]
    public Task SpaceEndsAHeldArrow() => Run((_, _, keys) =>
    {
        keys.KeyDown(JogKey.Left, KeyUse.None);
        Assert.True(keys.KeyDown(JogKey.Space, KeyUse.None));
        Assert.Equal(new JogDirection?[] { JogDirection.Left, null }, asked);
        keys.KeyDown(JogKey.Left, KeyUse.None, isRepeat: true);
        Assert.Equal(2, asked.Count);
        return Task.CompletedTask;
    });

    /// <summary>R recenters only when the mount is calibrated and idle, and never while typing.</summary>
    [Fact]
    public Task RRecenters() => Run(async (s, _, keys) =>
    {
        Assert.False(keys.KeyDown(JogKey.R, KeyUse.Text));
        s.Jog(JogDirection.Left);
        await WaitFor(() => s.Mount.Activity.Kind == MountActivityKind.Jogging);
        Assert.False(keys.KeyDown(JogKey.R, KeyUse.None));
        s.StopMotion();
        await WaitFor(() => s.Mount.Activity.Kind == MountActivityKind.Idle);
        Assert.True(keys.KeyDown(JogKey.R, KeyUse.None));
        s.ClearMountCalibration();
        await WaitFor(() => !s.Mount.IsCalibrated);
        Assert.False(keys.KeyDown(JogKey.R, KeyUse.None));
    });

    /// <summary>Without a mount the keys keep their usual meaning.</summary>
    [Fact]
    public Task NothingWithoutAMount() => PanelTests.Run(async f =>
    {
        using var vm = new MountViewModel(await f.StartAsync());
        vm.Jogging = asked.Add;
        var keys = new KeyboardJog(vm);
        foreach (JogKey key in Enum.GetValues<JogKey>()) Assert.False(keys.KeyDown(key, KeyUse.None));
        Assert.Empty(asked);
    });
}
