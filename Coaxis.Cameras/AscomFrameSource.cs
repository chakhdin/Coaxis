// Coaxis.Cameras/AscomFrameSource.cs
// Purpose:
//   Captures frames from a camera behind an ASCOM or Alpaca driver, one exposure after the other.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Threading.Channels;
using Coaxis.Core;

namespace Coaxis.Cameras;

/// <summary>
/// An ASCOM or Alpaca camera. Only the newest frame is kept, so a slow reader never falls behind; and a frame taken with
/// settings that have been replaced is dropped, so that a slow camera does not show the past.
/// </summary>
/// <param name="open">Opens the driver, for each start anew. Fails with <see cref="AscomException"/>.</param>
/// <param name="clock">Time for the exposures; null for the real clock.</param>
/// <param name="limits">How long the driver may take; null for the usual limits.</param>
public sealed class AscomFrameSource(Func<CancellationToken, Task<IAscomDevice>> open, IMountClock? clock = null, AscomCameraLimits? limits = null)
    : IFrameSource, ICameraErrorReporting
{
    /// <summary>Time for the exposures.</summary>
    private readonly IMountClock clock = clock ?? new SystemMountClock();

    /// <summary>How long the driver may take.</summary>
    private readonly AscomCameraLimits limits = limits ?? AscomCameraLimits.Default;

    /// <summary>One start or stop at a time, so the camera is let go before it is opened again.</summary>
    private readonly SemaphoreSlim lifecycle = new(1);

    /// <summary>The run started last, or null when stopped.</summary>
    private volatile Run? run;

    /// <inheritdoc/>
    public Exception? LastError => run?.Error;

    /// <inheritdoc/>
    public async Task<FrameStreamStart> StartAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EndAsync().ConfigureAwait(false);
            AscomCamera? camera = null;
            try
            {
                camera = await AscomCamera.ConnectAsync(open, clock, limits, cancellationToken).ConfigureAwait(false);
                CameraSettings used = await camera.PrepareAsync(settings, cancellationToken).ConfigureAwait(false);
                var started = new Run(camera, clock, used);
                run = started;
                return new FrameStreamStart(started.Frames, camera.Capabilities, used);
            }
            catch (Exception e)
            {
                if (camera is not null) await camera.CloseAsync().ConfigureAwait(false);
                if (e is AscomException) throw new CameraMissingException(Texts.Format("AscomCannotConnect", e.Message));
                throw;
            }
        }
        finally { lifecycle.Release(); }
    }

    /// <inheritdoc/>
    /// <remarks>Completes when the camera uses the settings, which is after the exposure that is under way.</remarks>
    public Task<(CameraSettings Settings, CameraCapabilities Capabilities)> ApplyAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return run?.ApplyAsync(settings, cancellationToken)
            ?? Task.FromException<(CameraSettings, CameraCapabilities)>(new CameraMissingException(Texts.Get("CameraNotRunning")));
    }

    /// <inheritdoc/>
    public bool HasField => true;

    /// <inheritdoc/>
    public Task<FieldPicture> CaptureFieldAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return run?.TakeFieldAsync(settings, cancellationToken)
            ?? Task.FromException<FieldPicture>(new CameraMissingException(Texts.Get("CameraNotRunning")));
    }

    /// <inheritdoc/>
    public async Task StopAsync()
    {
        run?.End(); // the frames end at once, also while another call is still busy
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try { await EndAsync().ConfigureAwait(false); }
        finally { lifecycle.Release(); }
    }

    /// <summary>Ends the run, if any, and waits until the camera is let go. Call with <see cref="lifecycle"/> held.</summary>
    /// <returns>A task.</returns>
    private async Task EndAsync()
    {
        if (run is not { } old) return;
        old.End();
        await old.Closed.ConfigureAwait(false);
        run = null;
    }

    /// <summary>One run of the camera, from its start until it is let go.</summary>
    private sealed class Run
    {
        /// <summary>How many exposures in a row may fail before the run ends.</summary>
        private const int MostFailures = 3;

        /// <summary>How long to wait after a failed exposure, in seconds.</summary>
        private const double RecoveryTime = 0.5;

        /// <summary>The camera.</summary>
        private readonly AscomCamera camera;

        /// <summary>Time for the exposures.</summary>
        private readonly IMountClock clock;

        /// <summary>The newest frame, until it is read.</summary>
        private readonly Channel<CapturedFrame> frames = Channel.CreateBounded<CapturedFrame>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });

        /// <summary>Ends the run. Not disposed: a late stop may still use it.</summary>
        private readonly CancellationTokenSource stop = new();

        /// <summary>Guards the fields below.</summary>
        private readonly object gate = new();

        /// <summary>The settings in use.</summary>
        private CameraSettings used;

        /// <summary>The settings to use from the next exposure on, or null.</summary>
        private Change? waiting;

        /// <summary>The picture of the field to take next, or null.</summary>
        private FieldRequest? field;

        /// <summary>Whether the camera may still have the gain of a picture of the field. Only used by the loop that takes the pictures.</summary>
        private bool hasFieldGain;

        /// <summary>Whether the frames have ended.</summary>
        private bool hasEnded;

        /// <summary>Backs <see cref="Error"/>.</summary>
        private volatile Exception? error;

        /// <summary>Starts taking pictures.</summary>
        /// <param name="camera">The camera, with its gain set.</param>
        /// <param name="clock">Time for the exposures.</param>
        /// <param name="settings">The settings, as the camera has them.</param>
        public Run(AscomCamera camera, IMountClock clock, CameraSettings settings)
        {
            this.camera = camera;
            this.clock = clock;
            used = settings;
            Closed = Task.Run(CaptureAsync);
        }

        /// <summary>Settings on their way to the camera.</summary>
        /// <param name="Settings">The settings, as the camera has them.</param>
        /// <param name="Done">Completes when they are in use.</param>
        private sealed record Change(CameraSettings Settings, TaskCompletionSource Done);

        /// <summary>A picture of the whole field that was asked for.</summary>
        /// <param name="Settings">Its settings, as the camera has them.</param>
        /// <param name="Cancelled">Cancelled when it is no longer wanted.</param>
        /// <param name="Done">Completes with the picture.</param>
        private sealed record FieldRequest(CameraSettings Settings, CancellationToken Cancelled, TaskCompletionSource<FieldPicture> Done);

        /// <summary>Completes when the camera is let go. Never faults.</summary>
        public Task Closed { get; }

        /// <summary>Why the run ended by itself, or null.</summary>
        public Exception? Error => error;

        /// <summary>The frames.</summary>
        public IAsyncEnumerable<CapturedFrame> Frames => frames.Reader.ReadAllAsync();

        /// <summary>Uses settings from the next exposure on. Frames taken with the old ones no longer come out.</summary>
        /// <param name="wanted">The settings asked for.</param>
        /// <param name="cancellationToken">Ends the wait.</param>
        /// <returns>The settings used, and what the camera offers.</returns>
        public async Task<(CameraSettings Settings, CameraCapabilities Capabilities)> ApplyAsync(CameraSettings wanted, CancellationToken cancellationToken)
        {
            CameraSettings settings = camera.Fit(wanted);
            var change = new Change(settings, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _ = change.Done.Task.ContinueWith(static t => t.Exception, TaskScheduler.Default); // whoever asked may have stopped waiting
            lock (gate)
            {
                if (hasEnded) throw new CameraMissingException(Texts.Get("CameraNotRunning"));
                if (waiting is null && settings == used) return (settings, camera.Capabilities);
                waiting?.Done.TrySetCanceled(CancellationToken.None); // replaced by this one
                waiting = change;
                frames.Reader.TryRead(out _);
            }
            await change.Done.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return (settings, camera.Capabilities);
        }

        /// <summary>Takes a picture of the whole field after the exposure that is under way. It replaces one that still waits.</summary>
        /// <param name="wanted">The settings asked for.</param>
        /// <param name="cancellationToken">Cancels it.</param>
        /// <returns>The picture.</returns>
        public async Task<FieldPicture> TakeFieldAsync(CameraSettings wanted, CancellationToken cancellationToken)
        {
            var request = new FieldRequest(camera.Fit(wanted with { Zoom = 1 }), cancellationToken, new TaskCompletionSource<FieldPicture>(TaskCreationOptions.RunContinuationsAsynchronously));
            _ = request.Done.Task.ContinueWith(static t => t.Exception, TaskScheduler.Default); // whoever asked may have stopped waiting
            lock (gate)
            {
                if (hasEnded) throw new CameraMissingException(Texts.Get("CameraNotRunning"));
                field?.Done.TrySetCanceled(CancellationToken.None);
                field = request;
            }
            return await request.Done.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Ends the frames at once; the camera is let go soon after.</summary>
        public void End()
        {
            lock (gate)
            {
                if (hasEnded) return;
                hasEnded = true;
                waiting?.Done.TrySetException(new CameraMissingException(Texts.Get("CameraNotRunning")));
                waiting = null;
                field?.Done.TrySetException(new CameraMissingException(Texts.Get("CameraNotRunning")));
                field = null;
                frames.Writer.TryComplete();
            }
            stop.Cancel();
        }

        /// <summary>Takes pictures until told to stop or the camera fails, then lets the camera go.</summary>
        /// <returns>A task that never faults.</returns>
        private async Task CaptureAsync()
        {
            try
            {
                int failures = 0;
                while (!stop.IsCancellationRequested)
                {
                    await UseWaitingAsync().ConfigureAwait(false);
                    try
                    {
                        await TakeWaitingFieldAsync().ConfigureAwait(false);
                        await RestoreGainAsync().ConfigureAwait(false);
                        CapturedFrame frame = await camera.TakeAsync(used, stop.Token).ConfigureAwait(false);
                        failures = 0;
                        lock (gate)
                        {
                            if (waiting is null && !hasEnded) frames.Writer.TryWrite(frame);
                        }
                    }
                    catch (AscomException e) when (!AscomCamera.IsLoss(e))
                    {
                        if (++failures == MostFailures) throw new AscomException(e.Kind, Texts.Format("AscomNoPictures", e.Message));
                        await camera.RecoverAsync(stop.Token).ConfigureAwait(false);
                        await clock.SleepAsync(RecoveryTime, stop.Token).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { } // told to stop
            catch (AscomException e) when (AscomCamera.IsLoss(e)) { Fail(new CameraMissingException(Texts.Format("AscomCameraLost", e.Message))); }
            catch (Exception e) { Fail(e); } // reported by the source; nobody awaits this task for its result
            finally { End(); }
            await camera.CloseAsync().ConfigureAwait(false);
        }

        /// <summary>Takes the picture of the field that was asked for, if any.</summary>
        /// <returns>A task. Fails when the picture cannot be taken, also for whoever asked for it.</returns>
        private async Task TakeWaitingFieldAsync()
        {
            FieldRequest? next;
            lock (gate) (next, field) = (field, null);
            if (next is null || next.Cancelled.IsCancellationRequested) return;
            hasFieldGain = true;
            try
            {
                await camera.UseGainAsync(next.Settings, stop.Token).ConfigureAwait(false);
                LumaImage image = await camera.TakeFieldAsync(next.Settings, stop.Token).ConfigureAwait(false);
                next.Done.TrySetResult(new FieldPicture(image, next.Settings));
            }
            catch (Exception e)
            {
                next.Done.TrySetException(e);
                throw;
            }
        }

        /// <summary>Gives the camera the gain of the frames again after a picture of the field.</summary>
        /// <returns>A task. Fails when the camera refuses it; it is tried again before the next exposure.</returns>
        private async Task RestoreGainAsync()
        {
            if (!hasFieldGain) return;
            await camera.UseGainAsync(used, stop.Token).ConfigureAwait(false);
            hasFieldGain = false;
        }

        /// <summary>Gives the camera the waiting settings, if any. A refusal goes to whoever asked for them.</summary>
        /// <returns>A task. Fails when the connection is gone.</returns>
        private async Task UseWaitingAsync()
        {
            Change? next;
            lock (gate) next = waiting;
            if (next is null) return;
            AscomException? refusal = null;
            try { await camera.UseGainAsync(next.Settings, stop.Token).ConfigureAwait(false); }
            catch (AscomException e) when (!AscomCamera.IsLoss(e)) { refusal = e; }
            lock (gate)
            {
                if (refusal is null) used = next.Settings;
                if (waiting == next) waiting = null; // else a newer one has come
            }
            if (refusal is null) next.Done.TrySetResult();
            else next.Done.TrySetException(refusal);
        }

        /// <summary>Notes why the run ends by itself.</summary>
        /// <param name="reason">The reason.</param>
        private void Fail(Exception reason)
        {
            lock (gate)
            {
                if (!hasEnded) error = reason;
            }
        }
    }
}
