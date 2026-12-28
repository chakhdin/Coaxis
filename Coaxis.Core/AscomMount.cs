// Coaxis.Core/AscomMount.cs
// Purpose:
//   A real mount, driven through the ASCOM telescope interface (locally or over Alpaca): axis moves at the speeds the
//   driver reports, or guide pulses for a driver without them. The primary axis (right ascension or azimuth) is
//   MountAxis.Azimuth, the secondary one (declination or altitude) MountAxis.Altitude.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Coaxis.Core;

/// <summary>
/// A mount behind an ASCOM driver. Safe from any thread. Commands go out one at a time, and a command that was sent is
/// not abandoned when its caller is cancelled, so that a stop always comes after the move it ends.
/// </summary>
public sealed class AscomMount : IMountController
{
    /// <summary>
    /// How much faster or slower than <see cref="SlewRate"/> asks a driver's nearest speed may be. Neighbouring rates of
    /// the app are about 2 times apart, so a speed further off belongs to another rate, or could move the star out of view.
    /// </summary>
    public const double RateTolerance = 2.5;

    /// <summary>Half the sidereal rate in arcseconds per second: the usual guide rate, for drivers that do not tell theirs.</summary>
    private const double UsualGuideSpeed = 7.52;

    /// <summary>
    /// How long one guide pulse lasts, in seconds. A move is a chain of them and can only end with one: shorter pulses end
    /// closer to the time asked for, but spend more of it on requests.
    /// </summary>
    private const double PulseLength = 0.25;

    /// <summary>How long the mount may take to come to rest after a stop, in seconds, before the stop counts as not confirmed.</summary>
    private const double RestTime = 3;

    /// <summary>Seconds between questions whether the mount still moves.</summary>
    private const double PollInterval = 0.05;

    /// <summary>Both axes.</summary>
    private static readonly MountAxis[] AllAxes = { MountAxis.Azimuth, MountAxis.Altitude };

    /// <summary>Opens the driver.</summary>
    private readonly Func<CancellationToken, Task<IAscomDevice>> open;

    /// <summary>Time for the guide pulses and for coming to rest.</summary>
    private readonly IMountClock clock;

    /// <summary>How long the driver may take to answer.</summary>
    private readonly TimeSpan requestTimeout;

    /// <summary>How long the driver may take to connect to the mount.</summary>
    private readonly TimeSpan connectTimeout;

    /// <summary>The log's buffer.</summary>
    private readonly MountEventStream<MountLogEntry> log = new(200);

    /// <summary>The buffer of lost connections.</summary>
    private readonly MountEventStream<string> lost = new(4);

    /// <summary>Lets one command through at a time.</summary>
    private readonly SemaphoreSlim commands = new(1, 1);

    /// <summary>Guards the fields below; never held across an await.</summary>
    private readonly object gate = new();

    /// <summary>The connection, or null.</summary>
    private Session? session;

    /// <summary>Cancels a connect that is under way, or null.</summary>
    private CancellationTokenSource? connecting;

    /// <summary>What the driver of the last connection can do; kept after a drop.</summary>
    private Abilities abilities = Abilities.None;

    /// <summary>The number of the last log line.</summary>
    private int logId;

    /// <summary>Creates the controller; nothing happens until <see cref="ConnectAsync"/>.</summary>
    /// <param name="open">Opens the driver, for each connection anew. Fails with <see cref="AscomException"/>.</param>
    /// <param name="clock">The time source; null for the real clock.</param>
    /// <param name="requestTimeout">How long the driver may take to answer; null for 5 seconds.</param>
    /// <param name="connectTimeout">How long it may take to connect to the mount; null for a minute, as some drivers search every port.</param>
    public AscomMount(Func<CancellationToken, Task<IAscomDevice>> open, IMountClock? clock = null,
        TimeSpan? requestTimeout = null, TimeSpan? connectTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        this.open = open;
        this.clock = clock ?? new SystemMountClock();
        this.requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(5);
        this.connectTimeout = connectTimeout ?? TimeSpan.FromMinutes(1);
    }

    /// <inheritdoc/>
    public IAsyncEnumerable<MountLogEntry> Log => log;

    /// <inheritdoc/>
    public IAsyncEnumerable<string> ConnectionLost => lost;

    /// <inheritdoc/>
    public bool CanPulseGuide
    {
        get { lock (gate) return abilities.CanPulseGuide; }
    }

    /// <inheritdoc/>
    public bool UsesPulseGuiding { get; set; }

    /// <inheritdoc/>
    /// <remarks>Guide pulses have one speed, whatever the rate.</remarks>
    public double Speed(MountAxis axis, int rate)
    {
        Abilities can;
        lock (gate) can = abilities;
        if (UsesPulseGuiding) return can.CanPulseGuide ? can.GuideSpeeds[(int)axis] : 0;
        double wanted = SlewRate.Speed(rate), best = 0, bestFactor = RateTolerance;
        if (!(wanted > 0)) return 0;
        foreach (AxisRate range in can.Rates[(int)axis])
        {
            double speed = Math.Clamp(wanted, range.Minimum * 3600, range.Maximum * 3600);
            double factor = Math.Max(speed / wanted, wanted / speed);
            if (factor > bestFactor || (best > 0 && factor == bestFactor)) continue;
            best = speed;
            bestFactor = factor;
        }
        return best;
    }

    /// <inheritdoc/>
    /// <remarks>Closes an earlier connection first. When it fails, the driver is let go again.</remarks>
    public async Task<string> ConnectAsync(CancellationToken cancellationToken)
    {
        await DisconnectAsync().ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationTokenSource? other;
        lock (gate)
        {
            other = connecting;
            connecting = limit;
        }
        try { other?.Cancel(); }
        catch (ObjectDisposedException) { } // it has just ended by itself
        limit.CancelAfter(connectTimeout);
        Session? opened = null;
        try
        {
            opened = new Session(await open(limit.Token).ConfigureAwait(false));
            Note(MountLogEntry.LineKind.Sent, "Connected = True");
            await opened.Device.SetAsync("Connected", true, limit.Token).ConfigureAwait(false);
            if (!await opened.Device.GetAsync<bool>("Connected", limit.Token).ConfigureAwait(false))
                throw new AscomException(AscomErrorKind.NotConnected, Texts.Get("MountDriverNotConnected"));
            Abilities can = await AbilitiesOfAsync(opened.Device, limit.Token).ConfigureAwait(false);
            string name = await OptionalAsync(opened.Device, "Name", "", limit.Token).ConfigureAwait(false);
            lock (gate)
            {
                limit.Token.ThrowIfCancellationRequested(); // a disconnect came in between
                connecting = null;
                abilities = can;
                session = opened;
            }
            string description = string.IsNullOrWhiteSpace(name) ? Texts.Get("MountUnnamed") : name.Trim();
            Note(MountLogEntry.LineKind.Info, Texts.Format("LogMountConnected", description, Describe(can, MountAxis.Azimuth), Describe(can, MountAxis.Altitude)));
            return description;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            bool overtaken;
            lock (gate)
            {
                overtaken = connecting != limit;
                if (!overtaken) connecting = null;
            }
            if (opened is not null) await CloseAsync(opened).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            string why = e is not OperationCanceledException ? e.Message : overtaken ? Texts.Get("MountConnectCancelled") : Texts.Get("MountConnectTimeout");
            Note(MountLogEntry.LineKind.Error, why);
            throw MountException.ConnectionFailed(why);
        }
    }

    /// <inheritdoc/>
    /// <remarks>Also ends a connect that is under way. Does not stop the axes.</remarks>
    public async Task DisconnectAsync()
    {
        Session? old;
        CancellationTokenSource? attempt;
        lock (gate)
        {
            attempt = connecting;
            connecting = null;
            old = session;
            session = null;
            if (old is not null) NoteStop(old, AllAxes);
        }
        try { attempt?.Cancel(); }
        catch (ObjectDisposedException) { } // it has just ended by itself
        if (old is null) return;
        await EndPulsesAsync(old, AllAxes).ConfigureAwait(false);
        await CloseAsync(old).ConfigureAwait(false);
        Note(MountLogEntry.LineKind.Info, Texts.Get("LogDisconnected"));
    }

    /// <inheritdoc/>
    /// <exception cref="OperationCanceledException">Also when the axis was stopped or the mount disconnected before the move was sent.</exception>
    public async Task MoveAsync(MountAxis axis, MoveDirection direction, int rate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Session s = Current();
        double speed = Speed(axis, rate);
        if (!(speed > 0)) throw MountException.Unsupported(CannotMove(axis, rate));
        int stops;
        lock (gate) stops = s.Stops[(int)axis];
        if (UsesPulseGuiding)
        {
            await StartPulsesAsync(s, axis, direction, stops, cancellationToken).ConfigureAwait(false);
            return;
        }
        // Some drivers end a move with the tracking off. Remember what it was before the first move.
        bool first;
        lock (gate) first = s.Moving.Count == 0;
        if (first)
        {
            bool tracks = await ReadAsync<bool>(s, "Tracking", cancellationToken).ConfigureAwait(false);
            lock (gate) s.TracksAfterMove = tracks;
        }
        await CommandAsync(s, d => d.CallAsync, "MoveAxis", () =>
        {
            ThrowIfStopped(s, axis, stops);
            s.Moving.Add(axis);
        }, cancellationToken, ("Axis", (int)axis), ("Rate", speed / 3600 * (int)direction)).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>With guide pulses it completes when the last pulse has ended.</remarks>
    /// <exception cref="MountException">Also when a guide pulse of the move failed.</exception>
    public async Task StopAsync(MountAxis axis, CancellationToken cancellationToken)
    {
        Session s = Current();
        lock (gate) NoteStop(s, axis);
        Exception? failure = await EndPulsesAsync(s, axis).ConfigureAwait(false);
        if (CanMove(axis)) await StopAxisAsync(s, axis, cancellationToken).ConfigureAwait(false);
        await RestoreTrackingAsync(s).ConfigureAwait(false);
        if (failure is not null) throw failure;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Stops both axes and asks whether the mount moves. When a stop is refused or the mount goes on, it aborts all
    /// movement, which also ends a slew started by another program. A parked mount refuses both, and counts as stopped
    /// when it is at rest.
    /// </remarks>
    public async Task<bool> StopAllAsync()
    {
        try
        {
            Session s = Current();
            lock (gate) NoteStop(s, AllAxes);
            Exception? pulses = await EndPulsesAsync(s, AllAxes).ConfigureAwait(false);
            // Both are asked for at once, so that nothing else gets in between.
            bool[] accepted = await Task.WhenAll(AllAxes.Where(CanMove).Select(axis => TryAsync(() => StopAxisAsync(s, axis, CancellationToken.None)))).ConfigureAwait(false);
            bool parked = !accepted.All(a => a) && await TryReadAsync<bool>(s, "AtPark", CancellationToken.None).ConfigureAwait(false) == true;
            bool stopped = (accepted.All(a => a) || parked) && await IsAtRestAsync(s, RestTime / 2).ConfigureAwait(false);
            if (!stopped)
            {
                stopped = await TryAsync(() => CommandAsync(s, d => d.CallAsync, "AbortSlew", CancellationToken.None)).ConfigureAwait(false)
                    && await IsAtRestAsync(s, RestTime).ConfigureAwait(false);
            }
            if (stopped) lock (gate) s.Moving.Clear();
            if (stopped && !parked) await RestoreTrackingAsync(s).ConfigureAwait(false);
            return stopped && pulses is not MountException { Kind: MountErrorKind.Timeout or MountErrorKind.NotConnected };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Note(MountLogEntry.LineKind.Error, Texts.Format("LogStopFailed", e.Message));
            return false;
        }
    }

    /// <inheritdoc/>
    public async Task SetTrackingAsync(bool on, CancellationToken cancellationToken)
    {
        Session s = Current();
        if (await ReadAsync<bool>(s, "Tracking", cancellationToken).ConfigureAwait(false) != on)
        {
            if (!await ReadAsync<bool>(s, "CanSetTracking", cancellationToken).ConfigureAwait(false))
                throw MountException.Unsupported(Texts.Get("MountCannotSetTracking"));
            await CommandAsync(s, d => (name, token, a) => d.SetAsync(name, a[0].Value, token), "Tracking", cancellationToken, ("Tracking", on)).ConfigureAwait(false);
        }
        lock (gate) s.TracksAfterMove = on;
        if (!on) return;
        try
        {
            if (await ReadAsync<int>(s, "TrackingRate", cancellationToken).ConfigureAwait(false) != 0)
                await CommandAsync(s, d => (name, token, a) => d.SetAsync(name, a[0].Value, token), "TrackingRate", cancellationToken, ("TrackingRate", 0)).ConfigureAwait(false);
        }
        catch (MountException e) when (e.Kind is MountErrorKind.Refused or MountErrorKind.Unsupported)
        {
            // A driver without a choice of rates tracks at the sidereal one.
        }
    }

    /// <inheritdoc/>
    public async Task<MountReading> ReadAsync(CancellationToken cancellationToken)
    {
        Session s = Current();
        bool tracks = await ReadAsync<bool>(s, "Tracking", cancellationToken).ConfigureAwait(false);
        double? declination = await TryReadAsync<double>(s, "Declination", cancellationToken).ConfigureAwait(false);
        if (declination is not { } dec || !double.IsFinite(dec)) return new MountReading(null, tracks);
        MountPierSide side = await TryReadAsync<int>(s, "SideOfPier", cancellationToken).ConfigureAwait(false) switch
        {
            0 => MountPierSide.East,
            1 => MountPierSide.West,
            _ => MountPierSide.Unknown,
        };
        return new MountReading(new MountPointing(dec, side), tracks);
    }

    /// <inheritdoc/>
    /// <remarks>The right ascension and the declination, whatever the kind of mount.</remarks>
    public async Task<IReadOnlyDictionary<MountAxis, double>> PositionsAsync(CancellationToken cancellationToken)
    {
        Session s = Current();
        return new Dictionary<MountAxis, double>
        {
            [MountAxis.Azimuth] = await ReadAsync<double>(s, "RightAscension", cancellationToken).ConfigureAwait(false) / 24,
            [MountAxis.Altitude] = await ReadAsync<double>(s, "Declination", cancellationToken).ConfigureAwait(false) / 360,
        };
    }

    /// <inheritdoc/>
    /// <remarks>Never works: an ASCOM mount is pointed by its own software.</remarks>
    public Task GotoAsync(MountAxis axis, double position, CancellationToken cancellationToken) =>
        Task.FromException(MountException.Unsupported(Texts.Get("MountCannotGoto")));

    /// <inheritdoc/>
    public async Task<bool> IsSlewDoneAsync(MountAxis axis, CancellationToken cancellationToken) =>
        !await ReadAsync<bool>(Current(), "Slewing", cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task PingAsync(CancellationToken cancellationToken)
    {
        Session s = Current();
        if (await ReadAsync<bool>(s, "Connected", cancellationToken).ConfigureAwait(false)) return;
        Lose(s, Texts.Get("MountDriverNotConnected"));
        throw MountException.NotConnected();
    }

    #region Moves

    /// <summary>Whether the driver moves an axis at any speed.</summary>
    /// <param name="axis">The axis.</param>
    /// <returns>True when it does.</returns>
    private bool CanMove(MountAxis axis)
    {
        lock (gate) return abilities.Rates[(int)axis].Length > 0;
    }

    /// <summary>What to tell the user when an axis cannot move at a rate.</summary>
    /// <param name="axis">The axis.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>A whole sentence.</returns>
    private string CannotMove(MountAxis axis, int rate)
    {
        lock (gate)
        {
            return abilities.Rates[(int)axis].Length == 0 ? Texts.Format("MountNoAxisMoves", axis.ShortName())
                : Texts.Format("MountNoSuchRate", axis.ShortName(), SlewRate.Speed(rate) / 3600, Describe(abilities, axis));
        }
    }

    /// <summary>Notes that axes were asked to stop, so that a move asked for before is no longer sent. Call it with the lock held.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="axes">The axes.</param>
    private static void NoteStop(Session s, params MountAxis[] axes)
    {
        foreach (MountAxis axis in axes) s.Stops[(int)axis]++;
    }

    /// <summary>Ends a move that was overtaken by a stop. Call it with the lock held.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="axis">The axis.</param>
    /// <param name="stops">The axis's <see cref="Session.Stops"/> when the move was asked for.</param>
    /// <exception cref="OperationCanceledException">When a stop or a disconnect was asked for since.</exception>
    private static void ThrowIfStopped(Session s, MountAxis axis, int stops)
    {
        if (s.Stops[(int)axis] != stops) throw new OperationCanceledException();
    }

    /// <summary>Sends the stop for an axis.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="axis">The axis.</param>
    /// <param name="cancellationToken">Cancels it while it waits for its turn.</param>
    /// <returns>A task that completes when the driver accepted it.</returns>
    private async Task StopAxisAsync(Session s, MountAxis axis, CancellationToken cancellationToken)
    {
        await CommandAsync(s, d => d.CallAsync, "MoveAxis", cancellationToken, ("Axis", (int)axis), ("Rate", 0.0)).ConfigureAwait(false);
        lock (gate) s.Moving.Remove(axis);
    }

    /// <summary>Turns the tracking back on when the driver left it off after the last move. Never throws.</summary>
    /// <param name="s">The connection.</param>
    /// <returns>A task.</returns>
    private async Task RestoreTrackingAsync(Session s)
    {
        lock (gate)
            if (s.Moving.Count > 0 || !s.TracksAfterMove) return;
        // A failure is logged; the next reading then says that the mount does not track.
        await TryAsync(async () =>
        {
            if (!await ReadAsync<bool>(s, "Tracking", CancellationToken.None).ConfigureAwait(false))
                await SetTrackingAsync(true, CancellationToken.None).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Waits until the mount has come to rest.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="seconds">How long to wait at most.</param>
    /// <returns>Whether it has; also true for a driver that cannot tell.</returns>
    /// <exception cref="MountException">When the mount does not answer.</exception>
    private async Task<bool> IsAtRestAsync(Session s, double seconds)
    {
        double end = clock.Now + seconds;
        while (await TryReadAsync<bool>(s, "Slewing", CancellationToken.None).ConfigureAwait(false) == true)
        {
            if (clock.Now >= end) return false;
            await clock.SleepAsync(PollInterval, CancellationToken.None).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>Starts moving an axis by a chain of guide pulses.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="axis">The axis.</param>
    /// <param name="direction">The direction.</param>
    /// <param name="stops">The axis's <see cref="Session.Stops"/> when the move was asked for.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>A task that completes when the driver accepted the first pulse.</returns>
    /// <exception cref="OperationCanceledException">When cancelled, or stopped before the chain was running; at most one pulse was sent.</exception>
    private async Task StartPulsesAsync(Session s, MountAxis axis, MoveDirection direction, int stops, CancellationToken cancellationToken)
    {
        if (await EndPulsesAsync(s, axis).ConfigureAwait(false) is { } failure) throw failure;
        // ASCOM's guide directions: north 0, south 1, east 2, west 3.
        int guide = (axis == MountAxis.Azimuth ? 2 : 0) + (direction == MoveDirection.Positive ? 0 : 1);
        double start = clock.Now;
        await PulseAsync(cancellationToken).ConfigureAwait(false);
        lock (gate)
        {
            ThrowIfStopped(s, axis, stops); // that stop did not find the chain, so nothing would end it
            var stop = new CancellationTokenSource();
            s.Pulses[axis] = (stop, Task.Run(() => RunAsync(stop.Token), CancellationToken.None));
        }

        Task PulseAsync(CancellationToken token) =>
            CommandAsync(s, d => d.CallAsync, "PulseGuide", () => ThrowIfStopped(s, axis, stops), token, ("Direction", guide), ("Duration", (int)(PulseLength * 1000)));

        // Sends pulse after pulse. Ends when the pulse has ended during which it was cancelled.
        async Task RunAsync(CancellationToken token)
        {
            while (true)
            {
                // Some drivers answer at once, others when the pulse is over.
                double end = start + PulseLength;
                while (clock.Now < end) await clock.SleepAsync(end - clock.Now, CancellationToken.None).ConfigureAwait(false);
                while (await TryReadAsync<bool>(s, "IsPulseGuiding", CancellationToken.None).ConfigureAwait(false) == true)
                {
                    if (clock.Now >= end + RestTime) throw MountException.Timeout("PulseGuide");
                    await clock.SleepAsync(PollInterval, CancellationToken.None).ConfigureAwait(false);
                }
                if (token.IsCancellationRequested) return;
                start = clock.Now;
                try { await PulseAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; } // stopped just before it was sent
            }
        }
    }

    /// <summary>Ends the guide pulses of some axes and waits for the last ones.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="axes">The axes.</param>
    /// <returns>Why the pulses had failed, or null.</returns>
    private async Task<Exception?> EndPulsesAsync(Session s, params MountAxis[] axes)
    {
        var chains = new List<Task>();
        lock (gate)
        {
            foreach (MountAxis axis in axes)
            {
                if (!s.Pulses.Remove(axis, out (CancellationTokenSource Stop, Task Chain) p)) continue;
                p.Stop.Cancel();
                chains.Add(p.Chain);
            }
        }
        try
        {
            await Task.WhenAll(chains).ConfigureAwait(false);
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return e; }
    }

    #endregion

    #region Requests

    /// <summary>The connection.</summary>
    /// <returns>The connection in use.</returns>
    /// <exception cref="MountException">When there is none.</exception>
    private Session Current()
    {
        lock (gate) return session is { IsLost: false } s ? s : throw MountException.NotConnected();
    }

    /// <inheritdoc cref="CommandAsync(Session, Func{IAscomDevice, Send}, string, Action?, CancellationToken, ValueTuple{string, object}[])"/>
    private Task CommandAsync(Session s, Func<IAscomDevice, Send> how, string member, CancellationToken cancellationToken, params (string Name, object Value)[] arguments) =>
        CommandAsync(s, how, member, null, cancellationToken, arguments);

    /// <summary>Sends a command after those before it.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="how">Which method of the device sends it.</param>
    /// <param name="member">The member's name.</param>
    /// <param name="onTurn">Called with the lock held when its turn has come, just before it is sent; it may throw to call it off. Null for nothing.</param>
    /// <param name="cancellationToken">Cancels it while it waits for its turn.</param>
    /// <param name="arguments">Its parameters.</param>
    /// <returns>A task that completes when the driver accepted it.</returns>
    /// <exception cref="MountException">When it did not.</exception>
    private async Task CommandAsync(Session s, Func<IAscomDevice, Send> how, string member, Action? onTurn, CancellationToken cancellationToken, params (string Name, object Value)[] arguments)
    {
        await commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (gate) onTurn?.Invoke();
            string values = string.Join(", ", arguments.Select(a => string.Create(CultureInfo.InvariantCulture, $"{a.Name} = {a.Value:0.######}")));
            Note(MountLogEntry.LineKind.Sent, $"{member} {values}".TrimEnd());
            await RequestAsync(s, member, async token =>
            {
                await how(s.Device)(member, token, arguments).ConfigureAwait(false);
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (MountException e)
        {
            Note(MountLogEntry.LineKind.Error, e.Message);
            throw;
        }
        finally { commands.Release(); }
    }

    /// <summary>Reads a property; not logged.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="s">The connection.</param>
    /// <param name="member">Its name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The value.</returns>
    /// <exception cref="MountException">When the driver does not give it.</exception>
    private Task<T> ReadAsync<T>(Session s, string member, CancellationToken cancellationToken) =>
        RequestAsync(s, member, token => s.Device.GetAsync<T>(member, token), cancellationToken);

    /// <summary>Reads a property that a driver may lack; one that it lacks is not asked for again.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="s">The connection.</param>
    /// <param name="member">Its name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The value, or null when the driver does not give it.</returns>
    /// <exception cref="MountException">When the mount cannot be reached or does not answer.</exception>
    private async Task<T?> TryReadAsync<T>(Session s, string member, CancellationToken cancellationToken) where T : struct
    {
        lock (gate)
            if (s.Lacks.Contains(member)) return null;
        try { return await ReadAsync<T>(s, member, cancellationToken).ConfigureAwait(false); }
        catch (MountException e) when (e.Kind == MountErrorKind.Unsupported)
        {
            lock (gate) s.Lacks.Add(member);
            return null;
        }
        catch (MountException e) when (e.Kind == MountErrorKind.Refused) { return null; }
    }

    /// <summary>Makes a request with the time limit, and turns the driver's errors into the mount's.</summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="s">The connection; it counts as lost when the driver cannot be reached.</param>
    /// <param name="member">The member's name, for the message.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="MountException">When it fails.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task<T> RequestAsync<T>(Session s, string member, Func<CancellationToken, Task<T>> request, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(requestTimeout);
        try { return await request(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { throw MountException.Timeout(member); }
        catch (AscomException e)
        {
            switch (e.Kind)
            {
                case AscomErrorKind.NotConnected or AscomErrorKind.Unreachable:
                    Lose(s, e.Message);
                    throw MountException.NotConnected();
                case AscomErrorKind.NotImplemented:
                    throw MountException.Unsupported(Texts.Format("MountLacks", member));
                case AscomErrorKind.Parked:
                    throw MountException.Refused(Texts.Get("MountParked"));
                default:
                    throw MountException.Refused(e.Message);
            }
        }
    }

    /// <summary>Reports a connection that dropped by itself, once.</summary>
    /// <param name="s">The connection.</param>
    /// <param name="reason">Why.</param>
    private void Lose(Session s, string reason)
    {
        lock (gate)
        {
            if (session != s || s.IsLost) return;
            s.IsLost = true;
        }
        Note(MountLogEntry.LineKind.Error, reason);
        lost.Publish(reason);
    }

    /// <summary>Does something that may fail.</summary>
    /// <param name="action">What to do; it logs its own failures.</param>
    /// <returns>Whether it worked.</returns>
    private static async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
            return true;
        }
        catch (MountException) { return false; }
    }

    /// <summary>Lets a driver go, and tells it to disconnect when it still answers. Never throws.</summary>
    /// <param name="s">The connection, no longer in use.</param>
    /// <returns>A task.</returns>
    private async Task CloseAsync(Session s)
    {
        try
        {
            using var limit = new CancellationTokenSource(requestTimeout);
            if (!s.IsLost) await s.Device.SetAsync("Connected", false, limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is AscomException or OperationCanceledException)
        {
            // It is let go below all the same.
        }
        finally { s.Device.Dispose(); }
    }

    /// <summary>Adds a line to the log.</summary>
    /// <param name="kind">The kind of line.</param>
    /// <param name="text">The text.</param>
    private void Note(MountLogEntry.LineKind kind, string text) => log.Publish(new MountLogEntry(Interlocked.Increment(ref logId), kind, text));

    #endregion

    #region Abilities

    /// <summary>Asks a driver what it can do.</summary>
    /// <param name="device">The connected driver.</param>
    /// <param name="token">Cancels it.</param>
    /// <returns>The answers; what a driver does not implement, it cannot do.</returns>
    /// <exception cref="AscomException">When the driver cannot be reached.</exception>
    private static async Task<Abilities> AbilitiesOfAsync(IAscomDevice device, CancellationToken token)
    {
        var rates = new AxisRate[AllAxes.Length][];
        foreach (MountAxis axis in AllAxes)
        {
            (string, object) argument = ("Axis", (int)axis);
            AxisRate[] all = await OptionalAsync(device, "CanMoveAxis", false, token, argument).ConfigureAwait(false)
                ? await OptionalAsync(device, "AxisRates", Array.Empty<AxisRate>(), token, argument).ConfigureAwait(false) : Array.Empty<AxisRate>();
            rates[(int)axis] = all.Where(r => r.Minimum >= 0 && r.Maximum > 0 && r.Minimum <= r.Maximum && double.IsFinite(r.Maximum)).ToArray();
        }
        bool pulses = await OptionalAsync(device, "CanPulseGuide", false, token).ConfigureAwait(false);
        var guide = new double[AllAxes.Length];
        foreach (MountAxis axis in AllAxes)
        {
            string member = axis == MountAxis.Azimuth ? "GuideRateRightAscension" : "GuideRateDeclination";
            double speed = pulses ? await OptionalAsync(device, member, 0.0, token).ConfigureAwait(false) * 3600 : 0;
            guide[(int)axis] = double.IsFinite(speed) && speed > 0 ? speed : UsualGuideSpeed;
        }
        return new Abilities(rates, pulses, guide);
    }

    /// <summary>Reads something that a driver may lack.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="device">The driver.</param>
    /// <param name="member">The member's name.</param>
    /// <param name="otherwise">What to take when the driver does not give it.</param>
    /// <param name="token">Cancels it.</param>
    /// <param name="arguments">Its parameters.</param>
    /// <returns>The value.</returns>
    /// <exception cref="AscomException">When the driver cannot be reached.</exception>
    private static async Task<T> OptionalAsync<T>(IAscomDevice device, string member, T otherwise, CancellationToken token, params (string Name, object Value)[] arguments)
    {
        try { return await device.GetAsync<T>(member, token, arguments).ConfigureAwait(false); }
        catch (AscomException e) when (e.Kind is AscomErrorKind.NotImplemented or AscomErrorKind.Refused or AscomErrorKind.Parked) { return otherwise; }
    }

    /// <summary>Describes the speeds of an axis.</summary>
    /// <param name="can">What the driver can do.</param>
    /// <param name="axis">The axis.</param>
    /// <returns>Such as "0.004–0.13, 3.4", or a dash when there are none.</returns>
    private static string Describe(Abilities can, MountAxis axis)
    {
        AxisRate[] rates = can.Rates[(int)axis];
        return rates.Length == 0 ? "–" : string.Join(", ", rates.Select(r => r.Minimum == r.Maximum ? $"{r.Maximum:0.####}" : $"{r.Minimum:0.####}–{r.Maximum:0.####}"));
    }

    #endregion

    /// <summary>A method of a device that sends a command.</summary>
    /// <param name="member">The member's name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <param name="arguments">Its parameters.</param>
    /// <returns>A task that completes when the driver accepted it.</returns>
    private delegate Task Send(string member, CancellationToken cancellationToken, params (string Name, object Value)[] arguments);

    /// <summary>What a driver can do.</summary>
    /// <param name="Rates">For each axis the speeds of its moves, degrees per second; none when it cannot move.</param>
    /// <param name="CanPulseGuide">Whether it takes guide pulses.</param>
    /// <param name="GuideSpeeds">For each axis the speed of a guide pulse, arcseconds per second.</param>
    private sealed record Abilities(AxisRate[][] Rates, bool CanPulseGuide, double[] GuideSpeeds)
    {
        /// <summary>Nothing, before the first connection.</summary>
        public static Abilities None { get; } = new(new[] { Array.Empty<AxisRate>(), Array.Empty<AxisRate>() }, false, new double[2]);
    }

    /// <summary>One connection to a driver. Its fields are guarded by the mount's lock.</summary>
    /// <param name="device">The driver.</param>
    private sealed class Session(IAscomDevice device)
    {
        /// <summary>The driver.</summary>
        public IAscomDevice Device { get; } = device;

        /// <summary>The connection dropped by itself.</summary>
        public bool IsLost { get; set; }

        /// <summary>The mount tracked before the move, so it must do so after it.</summary>
        public bool TracksAfterMove { get; set; }

        /// <summary>The axes sent on a move and not stopped since.</summary>
        public HashSet<MountAxis> Moving { get; } = new();

        /// <summary>For each axis how often it was asked to stop, a disconnect included.</summary>
        public int[] Stops { get; } = new int[AllAxes.Length];

        /// <summary>The running guide pulses.</summary>
        public Dictionary<MountAxis, (CancellationTokenSource Stop, Task Chain)> Pulses { get; } = new();

        /// <summary>Properties that the driver turned out to lack.</summary>
        public HashSet<string> Lacks { get; } = new();
    }
}
