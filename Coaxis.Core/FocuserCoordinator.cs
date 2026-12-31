// Coaxis.Core/FocuserCoordinator.cs
// Purpose:
//   Drives the motor focuser: connecting, moving within its limits, stopping, and defocusing the star by the right amount
//   on a side of focus, by watching how the star's size changes.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

namespace Coaxis.Core;

/// <summary>The state of the connection to a focuser.</summary>
public enum FocuserConnection
{
    /// <summary>There is none.</summary>
    Disconnected,

    /// <summary>It is being made.</summary>
    Connecting,

    /// <summary>The focuser can be used.</summary>
    Connected,

    /// <summary>It could not be made, or it was lost; the message says why.</summary>
    Failed,
}

/// <summary>What the app does with the focuser.</summary>
public enum FocuserActivity
{
    /// <summary>Nothing.</summary>
    Idle,

    /// <summary>A move the user asked for.</summary>
    Moving,

    /// <summary>Defocusing the star.</summary>
    Defocusing,
}

/// <summary>Everything the user sees of the focuser.</summary>
public sealed record FocuserState
{
    /// <summary>The connection.</summary>
    public FocuserConnection Connection { get; init; }

    /// <summary>The focuser's name; empty when unknown.</summary>
    public string Name { get; init; } = "";

    /// <summary>What the app does with it.</summary>
    public FocuserActivity Activity { get; init; }

    /// <summary>True from a stop until the focuser stands still or does not confirm it.</summary>
    public bool IsStopping { get; init; }

    /// <summary>True when the driver says that the focuser moves, whoever moves it.</summary>
    public bool ReportsMotion { get; init; }

    /// <summary>The position in steps, or null when not connected.</summary>
    public int? Position { get; init; }

    /// <summary>The highest position; null when not connected or when the focuser does not know its position.</summary>
    public int? Limit { get; init; }

    /// <summary>The side of focus, found from the position; null until the app has found the focus.</summary>
    public FocusSide? Side { get; init; }

    /// <summary>What went wrong, or null.</summary>
    public string? Message { get; init; }

    /// <summary>Whether the focuser can be used.</summary>
    public bool IsConnected => Connection == FocuserConnection.Connected;

    /// <summary>Whether the star may be changing size: during a move, between the moves of the app, and until a stop is confirmed.</summary>
    public bool IsBusy => Activity != FocuserActivity.Idle || IsStopping || ReportsMotion;
}

/// <summary>The star cannot be defocused. The message is for the user.</summary>
/// <param name="message">The message.</param>
public sealed class FocusingException(string message) : Exception(message);

/// <summary>
/// Drives one focuser at a time. It lives on one thread, the UI thread in the app: call it only there; <see cref="Changed"/>
/// is raised there. Its tasks never fail; what goes wrong is in <see cref="State"/>.
/// </summary>
/// <param name="measure">
/// Measures the star in pictures taken after the call: its size, or null when there is no star. Fails with
/// <see cref="FocusingException"/> when there are no pictures.
/// </param>
/// <param name="clock">The time of moves.</param>
/// <param name="time">The time between looks at a focuser that stands still.</param>
public sealed class FocuserCoordinator(Func<CancellationToken, Task<StarSize?>> measure, IMountClock clock, TimeProvider time)
{
    /// <summary>Seconds between questions whether a move is over.</summary>
    private const double PollInterval = 0.2;

    /// <summary>How long a focuser may take to stand still after a stop, seconds.</summary>
    private const double StopTime = 5;

    /// <summary>Time between looks at a focuser that stands still: they show a lost connection, and moves by others.</summary>
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The first step of the search for focus, as a share of the travel. It must not pass through focus; the steps double
    /// until the star changes, so a small one costs little.
    /// </summary>
    private const double FirstStep = 1.0 / 2000;

    /// <summary>The longest way to look for an effect in one direction, as a share of the travel.</summary>
    private const double LongestSearch = 1.0 / 4;

    /// <summary>A driver that takes this long to accept a move, seconds, accepts it only when it is over, and may not hear a stop before.</summary>
    private const double LateAnswer = 1;

    /// <summary>A focuser that cannot stop moves by at most this share of its travel at a time, so that a stop still helps.</summary>
    private const double UnstoppableStep = 1.0 / 100;

    /// <summary>How much the star's radius must change to be an effect of a move, as a share of it.</summary>
    private const double Effect = 0.15;

    /// <summary>The same in pixels, for a small star.</summary>
    private const double LeastEffect = 3;

    /// <summary>How near to the wanted radius is near enough, as a share of it.</summary>
    private const double Tolerance = 0.15;

    /// <summary>The most moves to bring the star to its size, once the focus is known.</summary>
    private const int MostCorrections = 6;

    /// <summary>The focuser, or null.</summary>
    private IFocuser? focuser;

    /// <summary>What it says about itself.</summary>
    private FocuserInfo info = new("", null, 1, false);

    /// <summary>Whether the driver took long to accept a move, so that a stop may have to wait for the end of one.</summary>
    private bool acceptsLate;

    /// <summary>Ends the connection attempt and the watch.</summary>
    private CancellationTokenSource? link;

    /// <summary>The work under way: how to cancel it, and a task that ends with it. Null when idle.</summary>
    private (CancellationTokenSource Cancel, Task Done)? job;

    /// <summary>The stop under way, or null.</summary>
    private Task<bool>? stopping;

    /// <summary>Where the star is in focus, and how fast its radius grows from there, pixels per step; null until found.</summary>
    private (double Position, double Growth)? focus;

    /// <summary>The radius last aimed for, pixels; 0 before the first time.</summary>
    private double lastAim;

    /// <summary>Raised when <see cref="State"/> has changed.</summary>
    public event Action? Changed;

    /// <summary>The state.</summary>
    public FocuserState State { get; private set; } = new();

    /// <summary>The steps of the user's large and small moves.</summary>
    public (int Large, int Small) Steps => (Math.Max(1, Range / 100), Math.Max(1, Range / 1000));

    /// <summary>The travel, or a guess at it from the longest move.</summary>
    private int Range => info.Limit ?? info.LargestMove;

    /// <summary>The position; only while connected.</summary>
    private int Position => State.Position ?? 0;

    /// <summary>Connects to a focuser, in place of the one before.</summary>
    /// <param name="next">The focuser.</param>
    /// <returns>A task that completes when that has worked or failed.</returns>
    public async Task ConnectAsync(IFocuser next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (State.Connection == FocuserConnection.Connecting) return;
        await DisconnectAsync();
        var cancel = new CancellationTokenSource();
        link = cancel;
        Set(new FocuserState { Connection = FocuserConnection.Connecting });
        try
        {
            FocuserInfo connected = await next.ConnectAsync(cancel.Token);
            FocuserReading reading = await next.ReadAsync(cancel.Token);
            if (link != cancel) throw new OperationCanceledException();
            (focuser, info, acceptsLate) = (next, connected, false);
            Set(new FocuserState
            {
                Connection = FocuserConnection.Connected, Name = connected.Name, Position = reading.Position, ReportsMotion = reading.IsMoving,
                Limit = connected.Limit, Message = connected.CanHalt ? null : Texts.Get("FocuserCannotHalt"),
            });
            _ = WatchAsync(next, cancel.Token);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (link == cancel)
            {
                link = null;
                Set(new FocuserState { Connection = FocuserConnection.Failed, Message = e.Message });
            }
            await next.DisconnectAsync();
        }
    }

    /// <summary>Stops the focuser and disconnects. Also ends a connection attempt.</summary>
    /// <returns>A task that completes when done.</returns>
    public async Task DisconnectAsync()
    {
        if (focuser is { } f)
        {
            if (State.IsBusy) await StopAsync();
            if (focuser == f) Release(null);
            else return; // lost during the stop, and let go already
            await f.DisconnectAsync();
        }
        else if (link is not null || State.Connection == FocuserConnection.Failed) Release(null);
    }

    /// <summary>Moves by some steps, but not beyond the limits. Ignored while the focuser is busy.</summary>
    /// <param name="steps">How far; positive is out.</param>
    /// <returns>A task that completes when the move is over.</returns>
    public Task MoveByAsync(int steps) => RunAsync(FocuserActivity.Moving, async (f, token) =>
    {
        long wanted = (long)Position + steps;
        int target = Within(wanted);
        await MoveToAsync(f, target, token);
        if (target != wanted) throw new FocusingException(Texts.Get("FocuserAtLimit"));
    });

    /// <summary>
    /// Brings the star to the right size on a side of focus. It first finds the focus, unless it knows it: a small move
    /// shows whether the star grows, and two sizes give the distance. Ignored while the focuser is busy.
    /// </summary>
    /// <param name="wanted">The side; null for the one the star is on.</param>
    /// <param name="usesField">Whether the stars of the whole field are measured too, as with an RC.</param>
    /// <returns>A task that completes when the star has the size, or the attempt failed or was stopped.</returns>
    public Task DefocusAsync(FocusSide? wanted, bool usesField = false) => RunAsync(FocuserActivity.Defocusing, async (f, token) =>
    {
        StarSize? now = await measure(token);
        if (now is null && lastAim > 0 && focus is { } seen && Math.Abs(Position - seen.Position) * seen.Growth > lastAim)
        {
            // A star larger than the picture is not seen, so go back to where it should have the right size.
            await MoveToAsync(f, Within(seen.Position + Math.Sign(Position - seen.Position) * lastAim / seen.Growth), token);
            now = await measure(token);
        }
        bool isKnown = focus is { } k && now is { } n && Math.Abs(Math.Abs(Position - k.Position) * k.Growth - n.Radius) <= 0.25 * n.Radius;
        StarSize star = isKnown ? now!.Value : await LearnAsync(f, now, token);
        int side = Sign(State.Side ?? FocusSide.Outside), want = wanted is { } w ? Sign(w) : side;
        double aim = lastAim = DefocusMonitor.WantedRadius(star.ShorterSide, usesField);
        if (want != side) star = await CrossAsync(f, want, aim, token);
        for (int i = 0; i < MostCorrections && Math.Abs(star.Radius - aim) > Tolerance * aim; i++)
        {
            // Towards focus at most half the way at a time: an error in the growth must not take the star through it unseen.
            int target = Within(Position + want * Math.Max(aim - star.Radius, -star.Radius / 2) / focus!.Value.Growth);
            if (target == Position) break;
            await MoveToAsync(f, target, token);
            star = await MeasureAsync(token);
            Learned(Position - want * star.Radius / focus!.Value.Growth, focus.Value.Growth);
        }
        if (star.Radius < 1.1 * DefocusMonitor.SmallestRadius || star.Radius > DefocusMonitor.LargestShare * star.ShorterSide)
            throw new FocusingException(Texts.Get("FocuserLimitDefocus"));
    });

    /// <summary>
    /// Stops the focuser and whatever was moving it. Asks once at once, and again when a move that was just being asked for
    /// has reached the driver.
    /// </summary>
    /// <returns>Whether the focuser stands still. Also true without one.</returns>
    public Task<bool> StopAsync() => stopping is { IsCompleted: false } ? stopping : focuser is { } f ? stopping = StopAsync(f) : Task.FromResult(true);

    /// <summary>Forgets where the focus is: another telescope or camera is in use, or the star was focused in another way.</summary>
    public void ForgetFocus()
    {
        focus = null;
        Set(State);
    }

    /// <summary>A side as the sign of a direction.</summary>
    /// <param name="side">The side.</param>
    /// <returns>1 for outside, -1 for inside.</returns>
    private static int Sign(FocusSide side) => side == FocusSide.Outside ? 1 : -1;

    /// <summary>The nearest position within the limits.</summary>
    /// <param name="position">Any position.</param>
    /// <returns>The position.</returns>
    private int Within(double position) => (int)Math.Round(Math.Clamp(position, info.Limit is null ? int.MinValue / 2 : 0, info.Limit ?? int.MaxValue / 2));

    /// <summary>Changes the state, and the side with it.</summary>
    /// <param name="state">The new state.</param>
    private void Set(FocuserState state)
    {
        FocusSide? side = focus is { } f && state.Position is { } p && Math.Abs(p - f.Position) >= 1
            ? p > f.Position ? FocusSide.Outside : FocusSide.Inside : null;
        state = state with { Side = side };
        if (state == State) return;
        State = state;
        Changed?.Invoke();
    }

    /// <summary>Notes where the star is in focus.</summary>
    /// <param name="position">The position.</param>
    /// <param name="growth">How fast the radius grows from there, pixels per step.</param>
    private void Learned(double position, double growth)
    {
        focus = (position, growth);
        Set(State);
    }

    /// <summary>Lets the focuser go.</summary>
    /// <param name="problem">Why, when it was not asked for.</param>
    private void Release(string? problem)
    {
        link?.Cancel();
        link = null;
        job?.Cancel.Cancel();
        focuser = null;
        focus = null;
        Set(new FocuserState { Connection = problem is null ? FocuserConnection.Disconnected : FocuserConnection.Failed, Message = problem });
    }

    /// <summary>The connection is gone.</summary>
    /// <param name="f">The focuser it was to.</param>
    /// <param name="error">The error that showed it.</param>
    private void Lose(IFocuser f, AscomException error)
    {
        if (focuser != f) return;
        Release(error.Message);
        _ = f.DisconnectAsync();
    }

    /// <summary>Does work with the focuser, unless it is busy.</summary>
    /// <param name="activity">What it is.</param>
    /// <param name="work">The work.</param>
    /// <returns>A task that completes when it is over.</returns>
    private async Task RunAsync(FocuserActivity activity, Func<IFocuser, CancellationToken, Task> work)
    {
        if (focuser is not { } f || job is not null || State.IsBusy || stopping is { IsCompleted: false }) return;
        var done = new TaskCompletionSource();
        var cancel = new CancellationTokenSource();
        job = (cancel, done.Task);
        Set(State with { Activity = activity, Message = null });
        string? message = null;
        try { await work(f, cancel.Token); }
        catch (OperationCanceledException)
        {
            if (info.Limit is null) focus = null; // nobody knows where it stopped
        }
        catch (FocusingException e) { message = e.Message; }
        catch (AscomException e) when (e.IsLoss) { Lose(f, e); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            message = e.Message;
            if (info.Limit is null) focus = null; // nobody knows whether the move was made
            await TryHaltAsync(f); // a move may be under way
        }
        job = null;
        if (focuser == f) Set(State with { Activity = FocuserActivity.Idle, Message = message });
        done.SetResult();
    }

    /// <summary>Stops a focuser.</summary>
    /// <param name="f">The focuser.</param>
    /// <returns>Whether it stands still.</returns>
    private async Task<bool> StopAsync(IFocuser f)
    {
        // A focuser that stands still is told to stop as well, but that does not disturb the measurements.
        Set(State with { IsStopping = State.IsBusy });
        job?.Cancel.Cancel();
        bool stands = false;
        await TryHaltAsync(f);
        if (job is { } running) await running.Done;
        try
        {
            if (focuser == f && info.CanHalt) await f.HaltAsync();
            // A driver that cannot stop ends its small step first.
            for (double end = clock.Now + StopTime; focuser == f; await clock.SleepAsync(PollInterval, CancellationToken.None))
            {
                stands = !await LookAsync(f, CancellationToken.None);
                if (stands || clock.Now >= end) break;
            }
        }
        catch (AscomException e) when (e.IsLoss) { Lose(f, e); }
        catch (AscomException) { } // the message below says that it may still be moving
        if (focuser == f) Set(State with { IsStopping = false, Message = stands ? State.Message : Texts.Get("FocuserStopNotConfirmed") });
        return stands;
    }

    /// <summary>Asks the driver to stop, whatever it answers.</summary>
    /// <param name="f">The focuser.</param>
    /// <returns>A task that never fails.</returns>
    private async Task TryHaltAsync(IFocuser f)
    {
        if (!info.CanHalt) return;
        try { await f.HaltAsync(); }
        catch (AscomException) { } // what follows notices a focuser that goes on or a lost connection
    }

    /// <summary>Reads where the focuser is, and shows it.</summary>
    /// <param name="f">The focuser.</param>
    /// <param name="token">Cancels it.</param>
    /// <returns>Whether it moves.</returns>
    private async Task<bool> LookAsync(IFocuser f, CancellationToken token)
    {
        FocuserReading reading = await f.ReadAsync(token);
        if (focuser == f) Set(State with { Position = reading.Position, ReportsMotion = reading.IsMoving });
        return reading.IsMoving;
    }

    /// <summary>Looks at a focuser that stands still, until it is let go. Never fails.</summary>
    /// <param name="f">The focuser.</param>
    /// <param name="token">Ends it.</param>
    /// <returns>A task.</returns>
    private async Task WatchAsync(IFocuser f, CancellationToken token)
    {
        while (true)
        {
            try
            {
                await Task.Delay(WatchInterval, time, token);
                if (job is null && !State.IsStopping) await LookAsync(f, token);
            }
            catch (OperationCanceledException) { return; }
            catch (AscomException e) when (e.IsLoss)
            {
                Lose(f, e);
                return;
            }
            catch (AscomException) { } // the next look may work
        }
    }

    /// <summary>Moves to a position, in several moves when the driver allows only shorter ones.</summary>
    /// <param name="f">The focuser.</param>
    /// <param name="target">The position, within the limits.</param>
    /// <param name="token">Ends it after the request under way; the focuser may then still move.</param>
    /// <returns>A task that completes when the focuser has arrived.</returns>
    /// <exception cref="FocusingException">When it stands still elsewhere.</exception>
    private async Task MoveToAsync(IFocuser f, int target, CancellationToken token)
    {
        while (Position != target)
        {
            int longest = info.CanHalt && !acceptsLate ? info.LargestMove : Math.Clamp((int)(Range * UnstoppableStep), 1, info.LargestMove);
            int start = Position, next = start + Math.Clamp(target - start, -longest, longest);
            token.ThrowIfCancellationRequested();
            double asked = clock.Now;
            await f.MoveAsync(next, CancellationToken.None); // not given up halfway: it may have reached the driver
            acceptsLate |= clock.Now - asked >= LateAnswer;
            do
            {
                token.ThrowIfCancellationRequested();
                await clock.SleepAsync(PollInterval, token);
            }
            while (await LookAsync(f, token));
            int missing = Math.Abs(next - Position);
            if (missing == 0) continue;
            // A few steps beside the place are normal for some focusers.
            if (missing > Math.Max(2, Math.Abs(next - start) / 10) || missing >= Math.Abs(next - start)) throw new FocusingException(Texts.Get("FocuserStuck"));
            if (next == target) return;
        }
    }

    /// <summary>Measures a star that must be there.</summary>
    /// <param name="token">Cancels it.</param>
    /// <returns>Its size.</returns>
    /// <exception cref="FocusingException">When there is none.</exception>
    private async Task<StarSize> MeasureAsync(CancellationToken token) => await measure(token) ?? throw new FocusingException(Texts.Get("FocuserStarLost"));

    /// <summary>Finds where the focus is.</summary>
    /// <param name="f">The focuser.</param>
    /// <param name="first">The star now; null when none is seen, which can also mean that it is sharp and so too small.</param>
    /// <param name="token">Cancels it.</param>
    /// <returns>The star afterwards.</returns>
    private async Task<StarSize> LearnAsync(IFocuser f, StarSize? first, CancellationToken token)
    {
        focus = null;
        int start = Position;
        foreach (int way in new[] { 1, -1 })
        {
            if (Position != start)
            {
                await MoveToAsync(f, start, token);
                first = await measure(token);
            }
            if (await TryLearnAsync(f, way, first?.Radius ?? 0, token) is { } star) return star;
        }
        if (Position != start) await MoveToAsync(f, start, token);
        throw new FocusingException(first is null ? Texts.Get("FocuserNoStar") : Texts.Get("FocuserNoEffect"));
    }

    /// <summary>Finds where the focus is by moving in one direction, or back when that leads into focus.</summary>
    /// <param name="f">The focuser.</param>
    /// <param name="way">1 for out, -1 for in.</param>
    /// <param name="before">The star's radius now; 0 when none is seen.</param>
    /// <param name="token">Cancels it.</param>
    /// <returns>The star afterwards, or null when this direction did not show the focus.</returns>
    private async Task<StarSize?> TryLearnAsync(IFocuser f, int way, double before, CancellationToken token)
    {
        int first = Math.Max(1, (int)(Range * FirstStep)), longest = Math.Max(1, (int)(Range * LongestSearch)), from = Position;
        bool turned = false;
        for (int step = first; ; step *= 2)
        {
            if (!CanGo(step)) return null;
            await MoveToAsync(f, Position + way * step, token);
            StarSize? seen = await measure(token);
            if (seen is null && before >= DefocusMonitor.SmallestRadius) return null; // lost, not sharp
            double radius = seen?.Radius ?? 0;
            if (Math.Abs(radius - before) < Math.Max(LeastEffect, Effect * before)) continue;
            if (radius < before && radius < 2 * DefocusMonitor.SmallestRadius)
            {
                // Another step could pass through focus, so go back, away from it.
                if (turned) return null;
                (turned, way, before, from, step) = (true, -way, radius, Position, first);
                continue;
            }
            // The first step may have been partly lost in the slack of the gears; a second one the same way is not.
            if (!CanGo(step)) return null;
            await MoveToAsync(f, Position + way * step, token);
            if (await measure(token) is not { } star) return null;
            double change = star.Radius - radius;
            if (Math.Sign(change) != Math.Sign(radius - before) || Math.Abs(change) < 1) return null;
            double growth = Math.Abs(change) / step;
            Learned(Position - way * Math.Sign(change) * star.Radius / growth, growth);
            return star;
        }

        // Whether a step stays within the limits and the search.
        bool CanGo(int step)
        {
            double next = (double)Position + way * step;
            return Within(next) == next && Math.Abs(next - from) <= longest;
        }
    }

    /// <summary>
    /// Takes the star through focus. It must grow on the way out at the other side: that proves the side, and gives the
    /// place of the focus as seen in this direction, free from the slack of the gears.
    /// </summary>
    /// <param name="f">The focuser.</param>
    /// <param name="want">The side to go to, as a sign.</param>
    /// <param name="aim">The radius wanted there, pixels.</param>
    /// <param name="token">Cancels it.</param>
    /// <returns>The star afterwards.</returns>
    private async Task<StarSize> CrossAsync(IFocuser f, int want, double aim, CancellationToken token)
    {
        (double sharp, double growth) = focus!.Value;
        int end = Within(sharp + want * aim / growth);
        if ((end - sharp) * want * growth < 1.1 * DefocusMonitor.SmallestRadius) throw new FocusingException(Texts.Get("FocuserLimitDefocus"));
        await MoveToAsync(f, Within(sharp + 0.6 * (end - sharp)), token);
        int near = Position;
        StarSize before = await MeasureAsync(token);
        await MoveToAsync(f, end, token);
        StarSize star = await MeasureAsync(token);
        if (star.Radius < 1.1 * before.Radius || Position == near)
        {
            ForgetFocus();
            throw new FocusingException(Texts.Get("FocuserUnexpected"));
        }
        growth = (star.Radius - before.Radius) / Math.Abs(Position - near);
        Learned(Position - want * star.Radius / growth, growth);
        return star;
    }
}
