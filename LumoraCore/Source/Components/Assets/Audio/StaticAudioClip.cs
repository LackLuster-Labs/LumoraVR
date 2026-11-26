// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Assets;

[ComponentCategory("Assets")]
public sealed class StaticAudioClip : StaticAssetProvider<AudioClip>
{
    private const int MaxQueuedEdits = 8;
    private static readonly TimeSpan GatherTimeout = TimeSpan.FromMinutes(10);

    // empty when idle, the running edit while one runs, the failure reason after a failed one
    [NonPersistent]
    [DontCopy]
    public readonly Sync<string> EditStatus;

    [NonPersistent]
    [DontCopy]
    [HideInInspector]
    public readonly SyncRef<User> Editor;

    private readonly Queue<AudioClipEdit> _queued = new();
    private bool _editing;

    public StaticAudioClip()
    {
        EditStatus = new Sync<string>(this, "");
        Editor = new SyncRef<User>(this);
    }

    // edit running or queued here, or running on another machine
    public bool IsEditing => _editing || OtherEditor != null;

    [SyncMethod]
    public void NormalizePeak(float peakDb = -1f) => Edit(AudioClipEdit.NormalizePeak(peakDb));

    [SyncMethod]
    public void NormalizeRms(float rmsDb = -20f) => Edit(AudioClipEdit.NormalizeRms(rmsDb));

    [SyncMethod]
    public void AdjustVolume(float decibels = -3f) => Edit(AudioClipEdit.AdjustVolume(decibels));

    [SyncMethod]
    public void TrimSilence(float thresholdDb = -50f, float minimumSilence = 0.1f, ClipTrimEnds ends = ClipTrimEnds.Both, float pad = 0.05f)
        => Edit(AudioClipEdit.TrimSilence(thresholdDb, minimumSilence, ends, pad));

    [SyncMethod]
    public void TrimStart(float seconds = 0.5f) => Edit(AudioClipEdit.TrimStart(seconds));

    [SyncMethod]
    public void TrimEnd(float seconds = 0.5f) => Edit(AudioClipEdit.TrimEnd(seconds));

    [SyncMethod]
    public void FadeIn(float seconds = 0.5f, ClipFadeCurve curve = ClipFadeCurve.EqualPower) => Edit(AudioClipEdit.FadeIn(seconds, curve));

    [SyncMethod]
    public void FadeOut(float seconds = 0.5f, ClipFadeCurve curve = ClipFadeCurve.EqualPower) => Edit(AudioClipEdit.FadeOut(seconds, curve));

    [SyncMethod]
    public void MakeLoopable(float crossfade = 0.5f) => Edit(AudioClipEdit.MakeLoopable(crossfade));

    [SyncMethod]
    public void ToMono() => Edit(AudioClipEdit.ToMono());

    [SyncMethod]
    public void ExtractMid() => Edit(AudioClipEdit.ExtractMid());

    [SyncMethod]
    public void ExtractSides() => Edit(AudioClipEdit.ExtractSides());

    [SyncMethod]
    public void SwapChannels() => Edit(AudioClipEdit.SwapChannels());

    [SyncMethod]
    public void Reverse() => Edit(AudioClipEdit.Reverse());

    [SyncMethod]
    public void Resample(int sampleRate = 48000) => Edit(AudioClipEdit.Resample(sampleRate));

    [SyncMethod]
    public void Denoise() => Edit(AudioClipEdit.Denoise());

    [SyncMethod]
    public void ExportWav(WavSampleFormat format = WavSampleFormat.Pcm16) => Edit(AudioClipEdit.ExportWav(format));

    // queues the edit locally. false when refused and logged, a user the gate turns away gets no status line either
    public bool Edit(AudioClipEdit edit)
    {
        if (edit == null || IsDestroyed || World == null)
            return false;
        string name = edit.Name.Resolve();

        if (!URL.IsWriteAllowed())
        {
            LumoraLogger.Warn($"StaticAudioClip: {name} refused, this user may not change the clip");
            return false;
        }

        // another machine's edit is running, don't overwrite its status line
        var other = OtherEditor;
        if (other != null)
        {
            LumoraLogger.Warn($"StaticAudioClip: {name} refused, {other.UserName.Value} is already editing this clip");
            return false;
        }

        LocaleText? refusal = edit.Invalid;
        if (refusal == null && URL.IsBlockedByDrive)
            refusal = AudioClipEdit.Reasons.Driven;
        if (refusal == null && URL.Value == null)
            refusal = AudioClipEdit.Reasons.NoClip;
        if (refusal is { } reason)
        {
            Report(edit, reason);
            return false;
        }

        if (_queued.Count >= MaxQueuedEdits)
        {
            LumoraLogger.Warn($"StaticAudioClip: {name} refused, {MaxQueuedEdits} edits are already waiting on this clip");
            return false;
        }

        _queued.Enqueue(edit);
        if (!_editing)
            StartNext();
        return true;
    }

    private User? OtherEditor
    {
        get
        {
            var user = Editor.Target;
            return user != null && !user.IsDestroyed && user != World?.LocalUser ? user : null;
        }
    }

    private void StartNext()
    {
        if (_queued.Count == 0)
        {
            _editing = false;
            if (Editor.Target != null && Editor.Target == World?.LocalUser)
                Editor.Target = null!;
            return;
        }

        var edit = _queued.Dequeue();
        _editing = true;
        StartTask(() => Run(edit));
    }

    private async Task Run(AudioClipEdit edit)
    {
        LocaleText? failure;
        try
        {
            failure = await Apply(edit);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"StaticAudioClip: {edit.Name.Resolve()} threw: {ex}");
            failure = AudioClipEdit.Reasons.Error(ex.Message);
        }

        try
        {
            await WorldContext.ToWorld();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (failure is { } reason)
            Report(edit, reason);
        else
            EditStatus.Value = "";
        StartNext();
    }

    // null on success, otherwise the failure reason
    private async Task<LocaleText?> Apply(AudioClipEdit edit)
    {
        if (!URL.IsWriteAllowed())
            return AudioClipEdit.Reasons.Denied;
        var source = URL.Value;
        if (source == null)
            return AudioClipEdit.Reasons.NoClip;
        var manager = Engine.Current?.AssetManager;
        var store = Engine.Current?.LocalDB;
        if (manager == null || store == null)
            return AudioClipEdit.Reasons.NoStore;
        var resolved = ProcessURL(source);
        if (resolved == null)
            return AudioClipEdit.Reasons.NoClip;

        EditStatus.Value = AudioClipEdit.Status.Running(edit.Name).Resolve();
        Editor.Target = World.LocalUser;

        AudioClipFiles.Opened? opened;
        try
        {
            opened = await AudioClipFiles.OpenAsync(manager, resolved).WaitAsync(GatherTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return AudioClipEdit.Reasons.Timeout;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Security.Cryptography.CryptographicException)
        {
            return AudioClipEdit.Reasons.Unreadable(ex.Message);
        }
        await WorldContext.ToBackground();

        if (opened == null)
            return AudioClipEdit.Reasons.Unreadable(AssetStatsLocale.NoData.Resolve());
        var (wav, failure, detail) = Process(edit, opened.Stream, AudioClip.ExtensionOf(resolved));
        if (failure is { } refused)
            return refused;

        await WorldContext.ToWorld();
        if (!SameUrl(URL.Value, source))
            return AudioClipEdit.Reasons.Changed;
        if (!URL.IsWriteAllowed())
            return AudioClipEdit.Reasons.Denied;

        await WorldContext.ToBackground();
        string? saved = await store.SaveAssetAsync(wav!, ".wav").ConfigureAwait(false);
        await WorldContext.ToWorld();
        if (string.IsNullOrEmpty(saved))
            return AudioClipEdit.Reasons.SaveFailed;
        if (!SameUrl(URL.Value, source))
            return AudioClipEdit.Reasons.Changed;
        if (!URL.IsWriteAllowed())
            return AudioClipEdit.Reasons.Denied;

        var edited = new Uri(saved);
        URL.Value = edited;
        if (!SameUrl(URL.Value, edited))
            return AudioClipEdit.Reasons.Denied;
        InspectorUndo.Record(this, new FieldEditUndoBatch(URL, source, edited, edit.Name));
        LumoraLogger.Debug($"StaticAudioClip: {edit.Name.Resolve()} done, {saved} ({detail})");
        return null;
    }

    // off the world thread and NOT async on purpose, an async method keeps every local alive to its end, cheers .NET
    // each clip copy has to die as soon as the next exists or peak memory is three copies not two
    private static (byte[]? Wav, LocaleText? Failure, string Detail) Process(AudioClipEdit edit, Stream stream, string? hint)
    {
        AudioClipData? clip;
        bool sourceIsWav;
        int bits;
        bool isFloat;
        using (stream)
        {
            // too-long check from the headers, before reading a byte of an hour long file
            bool probed = AudioDecoders.TryProbe(stream, hint, out var probe, out _) && probe != null;
            if (probed && probe!.Samples > AudioClipEdit.MaxEditSamples)
                return (null, AudioClipEdit.Reasons.TooLongToEdit(probe.Duration / 60.0, AudioClipEdit.LimitMinutes(probe.Channels, probe.SampleRate)), "");
            if (probed && probe!.Streams)
            {
                // a clip that plays streamed is decoded for the edit the way it plays, into one array its own length
                sourceIsWav = probe.WavBits > 0;
                bits = probe.WavBits;
                isFloat = probe.WavFloat;
                try
                {
                    clip = probe.Decode(stream);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
                {
                    return (null, AudioClipEdit.Reasons.Unreadable(ex.Message), "");
                }
            }
            else
            {
                if (!stream.CanSeek || stream.Length > AudioDecoders.MaxSourceBytes)
                    return (null, AudioClipEdit.Reasons.Unreadable(AssetStatsLocale.TooLarge.Resolve()), "");
                stream.Position = 0;
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                if (bytes.Length == 0)
                    return (null, AudioClipEdit.Reasons.Unreadable(AssetStatsLocale.NoData.Resolve()), "");
                sourceIsWav = AudioDecoders.TryGetWavFormat(bytes, out bits, out isFloat);
                if (!AudioDecoders.TryDecode(new ReadOnlyMemory<byte>(bytes), hint, AudioClipEdit.MaxEditSamples, out clip, out var error) || clip == null)
                    return (null, AudioClipEdit.Reasons.Unreadable(error ?? ""), "");
            }
        }

        // result keeps the source sample format, 16-bit for compressed sources, unless it goes past full scale then
        // float since integer would clip
        var sourceFormat = !sourceIsWav ? WavSampleFormat.Pcm16
            : isFloat || bits == 32 ? WavSampleFormat.Float32
            : bits == 24 ? WavSampleFormat.Pcm24
            : WavSampleFormat.Pcm16;
        if (edit.CheckSource(clip) is { } unsuitable)
            return (null, unsuitable, "");

        var result = edit.Apply(clip);
        if (result.FrameCount == 0)
            return (null, AudioClipEdit.Reasons.Empty, "");
        if (result.Samples.Length > AudioClipEdit.MaxEditSamples)
            return (null, AudioClipEdit.Reasons.TooLong(AudioClipEdit.LimitMinutes(result.Channels, result.SampleRate)), "");

        var format = edit.Format ?? sourceFormat;
        if (edit.Format == null && format != WavSampleFormat.Float32 && ClipProcessing.Peak(result.Samples) > 1f)
            format = WavSampleFormat.Float32;
        if (SameSamples(clip, result) && (edit.Format == null || (sourceIsWav && format == sourceFormat)))
            return (null, AudioClipEdit.Reasons.NoChange, "");
        clip = null;
        var wav = WavEncoder.Encode(result.Samples, result.Channels, result.SampleRate, format);
        return (wav, null, $"{result.Channels} ch, {result.SampleRate} Hz, {result.Duration:0.###} s, {format}");
    }

    private void Report(AudioClipEdit edit, LocaleText reason)
    {
        LumoraLogger.Warn($"StaticAudioClip: {edit.Name.Resolve()} failed, {reason.Resolve()}");
        EditStatus.Value = AudioClipEdit.Status.Failed(edit.Name, reason).Resolve();
    }

    // machine id in a local:// address is case-sensitive and Uri equality lowercases it, for fucks sake
    private static bool SameUrl(Uri? a, Uri? b)
        => ReferenceEquals(a, b) || (a != null && b != null && string.Equals(a.OriginalString, b.OriginalString, StringComparison.Ordinal));

    private static bool SameSamples(AudioClipData a, AudioClipData b)
    {
        if (ReferenceEquals(a, b))
            return true;
        return a.Channels == b.Channels && a.SampleRate == b.SampleRate
            && MemoryMarshal.Cast<float, int>(a.Samples.AsSpan()).SequenceEqual(MemoryMarshal.Cast<float, int>(b.Samples.AsSpan()));
    }
}
