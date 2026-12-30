// Coaxis.ViewModels/ScopeSession.Field.cs
// Purpose:
//   The field stars of an RC: a picture of the whole sensor every few seconds, its exposure, and what is measured in it.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using Coaxis.Core;

namespace Coaxis.ViewModels;

/// <summary>A picture of the whole field, turned and mirrored, and the stars measured in it.</summary>
/// <param name="Image">The picture.</param>
/// <param name="Reading">Its stars.</param>
/// <param name="IsExposureFound">False while the app still looks for a better exposure.</param>
public sealed record FieldView(LumaImage Image, FieldReading Reading, bool IsExposureFound);

/// <content>The field stars.</content>
public sealed partial class ScopeSession
{
    /// <summary>Seconds from one measurement of the field stars to the next picture. The live star goes on in between.</summary>
    private const double FieldInterval = 2;

    /// <summary>The same while the exposure is not right yet, or until the picture stands still.</summary>
    private const double ShortFieldInterval = 0.3;

    /// <summary>The longest that anything waits for a picture of the field, seconds: more than the longest exposure and a slow download.</summary>
    private const double FieldCaptureLimit = 20;

    /// <summary>Chooses the exposure for the field stars.</summary>
    private readonly FieldExposureAssistant fieldExposure = new();

    /// <summary>Ends the measuring of the field stars; null while it is off.</summary>
    private CancellationTokenSource? fieldCancel;

    /// <summary>The picture of the field that is being taken, or the last one. The camera sends no frames meanwhile.</summary>
    private Task fieldCapture = Task.CompletedTask;

    /// <summary>Goes up with everything that changes the stars, so that a picture taken before it is dropped.</summary>
    private int fieldChanges;

    /// <summary>Backs <see cref="Field"/>.</summary>
    private FieldView? field;

    /// <summary>Backs <see cref="FieldSettings"/>.</summary>
    private CameraSettings? fieldSettings;

    /// <summary>Backs <see cref="FieldProblem"/>.</summary>
    private string? fieldProblem;

    /// <summary>Backs <see cref="AutoFieldExposure"/>.</summary>
    private bool autoFieldExposure = true;

    /// <summary>True when the field stars can be measured: with an RC, a defocused star, and a camera that gives the whole sensor.</summary>
    public bool CanShowField => !IsClosing && !IsReplaying && Telescope.Type == TelescopeType.Rc && AnalysisMode == AnalysisMode.Coarse
        && CameraCapabilities is not null && source.HasField;

    /// <summary>Whether the user wants the field stars to be measured. They are while <see cref="CanShowField"/> is true.</summary>
    public bool ShowsField => fieldCancel is not null;

    /// <summary>The field stars as measured last; null while they are off or since something changed them.</summary>
    public FieldView? Field { get => field; private set => SetProperty(ref field, value); }

    /// <summary>The picture to show: the whole field while its stars are measured, or else the live one.</summary>
    public LumaImage? ShownImage => Field?.Image ?? LatestImage;

    /// <summary>Exposure and sensitivity of the next picture of the field; null before the first.</summary>
    public CameraSettings? FieldSettings { get => fieldSettings; private set => SetProperty(ref fieldSettings, value); }

    /// <summary>Why the last picture of the field failed, or null.</summary>
    public string? FieldProblem { get => fieldProblem; private set => SetProperty(ref fieldProblem, value); }

    /// <summary>Whether the app chooses the exposure of the field stars.</summary>
    public bool AutoFieldExposure { get => autoFieldExposure; private set => SetProperty(ref autoFieldExposure, value); }

    /// <summary>Whether the field stars wait: for the mount, the focuser or the screw calibration, unless that measures them.</summary>
    internal bool IsFieldWaiting => !IsStill || (calibrator is not (null or { Phase.Kind: CalibrationPhaseKind.Failed })
        && !(IsSecondaryStep && calibrator.Phase.IsMeasuring));

    /// <summary>Starts or stops measuring the field stars. The secondary step needs them, so they stay on in it.</summary>
    /// <param name="on">Whether to measure them.</param>
    public void SetShowsField(bool on)
    {
        services.Ui.VerifyAccess();
        if (on == ShowsField || (on ? !CanShowField : IsSecondaryStep)) return;
        fieldCancel?.Cancel();
        fieldCancel = on ? new CancellationTokenSource() : null;
        ForgetField();
        FieldProblem = null;
        OnPropertyChanged(nameof(ShowsField));
        if (fieldCancel is not null) _ = FollowFieldAsync(fieldCancel.Token);
    }

    /// <summary>Lets the app choose the exposure of the field stars, or keeps the one in use.</summary>
    /// <param name="enabled">Whether the app chooses it.</param>
    public void SetAutoFieldExposure(bool enabled)
    {
        services.Ui.VerifyAccess();
        AutoFieldExposure = enabled;
        fieldExposure.Reset();
    }

    /// <summary>Doubles or halves the exposure of the field stars. From then on the user chooses it.</summary>
    /// <param name="longer">Whether to double it.</param>
    public void ChangeFieldExposure(bool longer)
    {
        services.Ui.VerifyAccess();
        if (FieldSettings is not { } now || CameraCapabilities is not { ManualExposure: true } can) return;
        SetAutoFieldExposure(false);
        FieldSettings = can.Clamped(now with { ExposureDuration = now.ExposureDuration * (longer ? 2 : 0.5) });
    }

    /// <summary>Measures the field stars every few seconds. Never faults.</summary>
    /// <param name="token">Ends it.</param>
    /// <returns>A task that completes when it has ended.</returns>
    private async Task FollowFieldAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                bool isDone = CanShowField && isOpen && !IsFieldWaiting && await MeasureFieldAsync(token);
                await Task.Delay(TimeSpan.FromSeconds(isDone ? FieldInterval : ShortFieldInterval), services.Time, token);
            }
        }
        catch (OperationCanceledException) { } // turned off
    }

    /// <summary>Takes a picture of the field and measures its stars.</summary>
    /// <param name="token">Ends it.</param>
    /// <returns>False when another picture should follow soon: this one was dropped, its exposure was not right, or the secondary step needs more.</returns>
    /// <exception cref="OperationCanceledException">When <paramref name="token"/> is cancelled.</exception>
    private async Task<bool> MeasureFieldAsync(CancellationToken token)
    {
        IFrameSource camera = source;
        ImageOrientation orientation = FrameOrientation;
        CameraSettings settings = (FieldSettings ?? CameraSettings) with { Zoom = 1 };
        int gen = generation, change = fieldChanges;
        try
        {
            FieldPicture picture;
            using (var either = CancellationTokenSource.CreateLinkedTokenSource(token, runCancel?.Token ?? token))
            {
                CancellationToken ends = either.Token;
                Task<FieldPicture> capture = CallSource(() => camera.CaptureFieldAsync(settings, ends));
                fieldCapture = capture;
                picture = await capture;
            }
            if (HasChanged()) return false;
            var (image, reading) = await Task.Run(() =>
            {
                LumaImage turned = picture.Image.Oriented(orientation);
                return (turned, FieldAnalyzer.Analyze(turned));
            }, token);
            if (HasChanged()) return false;
            CameraSettings? next = null;
            if (FieldSettings is null || FieldSettings with { Zoom = 1 } == settings) // else the user has changed it meanwhile
            {
                if (AutoFieldExposure && CameraCapabilities is { } can) next = fieldExposure.Suggest(picture.Settings, can, reading);
                FieldSettings = next ?? picture.Settings;
            }
            FieldProblem = null;
            Field = new FieldView(image, reading, next is null);
            if (!IsSecondaryStep) return next is null;
            MeasureBalance(reading);
            return next is null && (IsMeasured || reading.Verdict != FieldVerdict.Usable); // the first pictures after a turn follow quickly
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            token.ThrowIfCancellationRequested();
            if (HasChanged()) return false; // the camera was stopped or replaced
            ForgetField();
            FieldProblem = e.Message;
            if (IsSecondaryStep) MissBalance();
            return true; // try again, but not at once
        }

        // Whether the picture no longer shows what is there. Returns: true when it must be dropped.
        bool HasChanged()
        {
            token.ThrowIfCancellationRequested();
            return gen != generation || change != fieldChanges || IsFieldWaiting || !CanShowField;
        }
    }

    /// <summary>Waits until the camera sends frames again after a picture of the field. Never faults.</summary>
    /// <returns>A task.</returns>
    private async Task FieldCaptureEnded()
    {
        try { await fieldCapture.WaitAsync(TimeSpan.FromSeconds(FieldCaptureLimit), services.Time); }
        catch (Exception e) when (e is not OutOfMemoryException) { } // reported by MeasureFieldAsync; a camera that hangs sends no frames either
    }

    /// <summary>Forgets the field stars, because something has changed them: only pictures taken from now on count.</summary>
    private void ForgetField()
    {
        fieldChanges++;
        fieldExposure.Reset();
        Field = null;
    }
}
