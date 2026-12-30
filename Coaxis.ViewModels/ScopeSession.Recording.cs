// Coaxis.ViewModels/ScopeSession.Recording.cs
// Purpose:
//   Saving what the camera sees, and playing it back.
// Copyright (c) 2026 David Mercer
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <content>Recording frames, and replaying them.</content>
public sealed partial class ScopeSession
{
    /// <summary>The recording in progress, or null.</summary>
    private FrameRecorder? recorder;

    /// <summary>What was last asked for; the folder may still be being made.</summary>
    private bool wantsRecording;

    /// <summary>Goes up with every request, so a folder made for an older one is let go.</summary>
    private int recordingRequest;

    /// <summary>Completes when the frames of every ended recording are on disk.</summary>
    private Task recordingsEnded = Task.CompletedTask;

    /// <summary>Backs <see cref="RecordedFrames"/>.</summary>
    private int? recordedFrames;

    /// <summary>Frames saved so far; null when not recording.</summary>
    public int? RecordedFrames { get => recordedFrames; private set => SetProperty(ref recordedFrames, value); }

    /// <summary>Backs <see cref="Replay"/>.</summary>
    private string? replay;

    /// <summary>
    /// The recording that is played back in place of the camera, or null. The readings and the verdict are made anew from its
    /// pictures. The mode, the side of focus and the screw calibration are those of the recording. It changes nothing that is
    /// saved and moves nothing.
    /// </summary>
    public string? Replay { get => replay; private set => SetProperty(ref replay, value); }

    /// <summary>The mirror whose screws the replayed screw calibration is for; null until the replay has shown one, and without a replay.</summary>
    private Mirror? recordedMirror;

    /// <summary>Whether a recording is played back.</summary>
    private bool IsReplaying => replay is not null;

    /// <summary>How frames are turned before they are analysed; those of a recording have been turned already.</summary>
    private ImageOrientation FrameOrientation => IsReplaying ? Upright : ImageOrientation;

    /// <summary>Leaves a picture as it is.</summary>
    private static readonly ImageOrientation Upright = new() { Rotation = ImageRotation.None };

    /// <summary>Lists the recordings.</summary>
    /// <returns>Their names, newest first; empty when the folder cannot be read. The task never faults.</returns>
    public Task<IReadOnlyList<string>> RecordingsAsync() => Task.Run<IReadOnlyList<string>>(() =>
    {
        try
        {
            return new DirectoryInfo(services.RecordingsDirectory).EnumerateDirectories()
                .Where(d => File.Exists(Path.Combine(d.FullName, FrameRecording.FramesFile)))
                .Select(d => d.Name).OrderByDescending(n => n, StringComparer.Ordinal).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); } // none made yet, for example
    });

    /// <summary>
    /// Plays a recording back from its beginning, in place of the camera or the simulated star. Disconnects the mount and the
    /// focuser, because a recorded star does not follow them, and ends a recording in progress.
    /// </summary>
    /// <param name="name">One of <see cref="RecordingsAsync"/>.</param>
    public void StartReplay(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        services.Ui.VerifyAccess();
        if (IsClosing || IsPickingDevice || name != Path.GetFileName(name)) return;
        _ = SetRecordingAsync(false);
        if (Mount.Connection.Kind != MountConnectionKind.Disconnected) DisconnectMount();
        DisconnectFocuser();
        ReplaceSource(() =>
        {
            Replay = name;
            recordedMirror = null;
            sourceCalls = Task.WhenAll(sourceCalls, recordingsEnded); // it may be the recording that has just ended
            calibrations = new Dictionary<(Mirror, AnalysisMode), ScrewCalibration>();
            ForgetSetup();
        });
        Start(); // also when the camera was off
    }

    /// <summary>Goes back to the camera or the simulated star; ignored when nothing is played back.</summary>
    public void StopReplay()
    {
        services.Ui.VerifyAccess();
        if (!IsReplaying) return;
        ReplaceSource(() =>
        {
            Replay = null;
            recordedMirror = null;
            CameraSettings = UsesSimulatedStar ? preferences.SimulatedCamera : profileStore.Active.CameraSettings;
            LoadCalibrations();
            ForgetSetup();
        });
    }

    /// <summary>What was measured or said about the star on screen does not hold for the one that comes.</summary>
    private void ForgetSetup()
    {
        calibrator = null;
        calibrationMonitor.DoubtAll();
        ForgetFocusSide();
    }

    /// <summary>Takes over what the app knew when it recorded a frame.</summary>
    /// <param name="recorded">The notes on the frame.</param>
    private void FollowRecording(RecordedFrame recorded)
    {
        SetAnalysisMode(recorded.AnalysisMode);
        if (recorded.Side != FocusSide)
        {
            FocusSide? before = FocusSide;
            lastSide = recorded.Side;
            SideChanged(before);
        }
        recordedMirror = recorded.ScrewCalibration?.Mirror ?? recordedMirror; // the telescope in use may be of another type
        if (recorded.ScrewCalibration == ActiveScrewCalibration) return;
        if (recorded.ScrewCalibration is { } calibration)
        {
            calibrations[(calibration.Mirror, calibration.Mode)] = calibration;
            calibrationMonitor.Calibrated(calibration.Mode); // the user trusted it then
        }
        else calibrations.Remove((Mirror, AnalysisMode));
        RefreshGuidance();
    }

    /// <summary>Starts or ends a recording. A failure is shown in <see cref="StatusMessage"/>.</summary>
    /// <param name="enabled">Whether to record.</param>
    /// <returns>A task that completes when recording has begun, or when the last frame is on disk; it never faults.</returns>
    public async Task SetRecordingAsync(bool enabled)
    {
        services.Ui.VerifyAccess();
        if (enabled == wantsRecording || (enabled && (IsClosing || IsReplaying))) return;
        wantsRecording = enabled;
        int request = ++recordingRequest;
        if (!enabled)
        {
            if (recorder is { } ending) recordingsEnded = Task.WhenAll(recordingsEnded, ending.FinishAsync());
            recorder = null;
            RecordedFrames = null;
            await recordingsEnded;
            return;
        }
        var info = new RecordingInfo(services.AppVersion, "Windows PC", preferences.ObservingMode, UsesSimulatedStar, services.Time.GetUtcNow());
        try
        {
            FrameRecorder opened = await Task.Run(() => new FrameRecorder(services.RecordingsDirectory, info));
            if (request != recordingRequest) return;
            recorder = opened;
            RecordedFrames = 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (request != recordingRequest) return;
            wantsRecording = false;
            StatusMessage = Texts.Format("RecordingFailed", e.Message);
        }
    }

    /// <summary>The screw calibration that instructions are made with; null while the user has not said that it still fits, and in the secondary step, whose pictures of the field are not recorded.</summary>
    private ScrewCalibration? CalibrationInUse =>
        !IsSecondaryStep && ActiveScrewCalibration is { Side: not null } c && calibrationMonitor.Doubt(c.Mode) != CalibrationDoubt.MayHaveMoved ? c : null;

    /// <summary>Saves a frame if recording, and ends a full recording.</summary>
    /// <param name="image">The picture on screen.</param>
    /// <param name="result">Its analysis.</param>
    private void Record(LumaImage image, AnalysisResult result)
    {
        if (recorder is null) return;
        if (recorder.Add(image, result, AnalysisMode, CameraSettings, services.Time.GetUtcNow(), FocusSide, CalibrationInUse)) RecordedFrames = recorder.FrameCount;
        if (recorder.IsFull) _ = SetRecordingAsync(false);
    }
}
