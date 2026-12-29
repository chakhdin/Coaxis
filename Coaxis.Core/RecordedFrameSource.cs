// Coaxis.Core/RecordedFrameSource.cs
// Purpose:
//   Plays a recording back as if it came from the camera, so that a session at the telescope can be studied indoors.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;

namespace Coaxis.Core;

/// <summary>
/// Sends the frames of a recording folder at the pace at which they were recorded, each with what the app noted about it.
/// The stream ends after the last frame. No frame is skipped: a slow reader slows the replay down instead.
/// </summary>
/// <param name="folder">The recording folder.</param>
/// <param name="time">The clock that sets the pace.</param>
public sealed class RecordedFrameSource(string folder, TimeProvider time) : IFrameSource
{
    /// <summary>
    /// The longest wait between two frames, seconds. Nothing is recorded while the mount or the focuser moves, and there is
    /// nothing to see in such a gap.
    /// </summary>
    internal const double LongestWait = SeeingMonitor.SlowestFrames;

    /// <summary>Cancels the current stream; null before the first start.</summary>
    private CancellationTokenSource? running;

    /// <inheritdoc/>
    /// <exception cref="InvalidDataException">When the recording has no frame that can be read.</exception>
    public async Task<FrameStreamStart> StartAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        await StopAsync().ConfigureAwait(false);
        RecordedFrame[] records;
        try { records = FrameRecording.Records(folder, new List<string>()).ToArray(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { records = Array.Empty<RecordedFrame>(); }
        if (records.Length == 0) throw new InvalidDataException(Texts.Get("RecordingUnreadable"));
        cancellationToken.ThrowIfCancellationRequested();
        CameraSettings used = records[0].CameraSettings;
        var capabilities = new CameraCapabilities(new[] { used.Lens }, new ClosedRange(used.ExposureDuration, used.ExposureDuration),
            new ClosedRange(used.Iso, used.Iso), new ClosedRange(used.Zoom, used.Zoom), supportsFocusLock: false, manualExposure: false);
        running = new CancellationTokenSource();
        return new FrameStreamStart(Play(records, running.Token), capabilities, used);
    }

    /// <summary>Changes nothing: the pictures are what they are.</summary>
    /// <param name="settings">Ignored.</param>
    /// <param name="cancellationToken">Not used.</param>
    /// <returns>Never; the call fails.</returns>
    /// <exception cref="NotSupportedException">Always. The capabilities offer nothing to change.</exception>
    public Task<(CameraSettings Settings, CameraCapabilities Capabilities)> ApplyAsync(CameraSettings settings, CancellationToken cancellationToken = default) =>
        Task.FromException<(CameraSettings, CameraCapabilities)>(new NotSupportedException("A recording has no settings."));

    /// <inheritdoc/>
    public Task StopAsync()
    {
        running?.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>Sends the frames. A frame whose picture cannot be read is left out.</summary>
    /// <param name="records">The list of frames; not empty.</param>
    /// <param name="stopped">Ends the stream.</param>
    /// <param name="token">Ends it too, with an exception.</param>
    /// <returns>The stream.</returns>
    private async IAsyncEnumerable<CapturedFrame> Play(RecordedFrame[] records, CancellationToken stopped, [EnumeratorCancellation] CancellationToken token = default)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stopped, token);
        double last = records[0].Time;
        long sent = time.GetTimestamp();
        var problems = new List<string>();
        foreach (RecordedFrame record in records)
        {
            LumaImage? image = await Task.Run(() => FrameRecording.LoadImage(folder, record, problems), CancellationToken.None).ConfigureAwait(false);
            if (image is null) continue;
            double wait = Math.Min(record.Time - last, LongestWait) - time.GetElapsedTime(sent).TotalSeconds;
            if (wait > 0)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(wait), time, either.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { } // seen below
            }
            token.ThrowIfCancellationRequested();
            if (stopped.IsCancellationRequested) yield break;
            last = record.Time;
            sent = time.GetTimestamp();
            yield return new CapturedFrame(image, record.Time) { Recorded = record };
        }
    }
}
