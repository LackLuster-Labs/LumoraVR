// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Lumora.Audio;

namespace Lumora.Core.Assets;

public sealed class AudioClip : LoadableAsset
{
    public AudioClipData? Data { get; private set; }

    public bool IsReady { get; private set; }

    public string? FailureReason { get; private set; }

    public double Duration => Data?.Duration ?? 0.0;

    public int Channels => Data?.Channels ?? 0;

    public int SampleRate => Data?.SampleRate ?? 0;

    // left in its file, decoded while it plays. Data.Samples is empty, read it through a tap
    public bool IsStreamed => Data?.IsStreamed == true;

    // raised on the loading thread, world-side handlers marshal before touching sync state
    public event Action<AudioClip>? Ready;
    public event Action<AudioClip, string>? Failed;

    // clips past a minute are never decoded whole here, they stay in the file and each player decodes its own way
    // through
    // so an hour costs a few MB, not most of a GB -xlinka
    protected override async Task LoadSelf()
    {
        AudioClipFiles.Opened? opened;
        try
        {
            opened = await AudioClipFiles.OpenAsync(AssetManager, AssetURL).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Security.Cryptography.CryptographicException)
        {
            Fail($"the audio at {AssetURL} could not be opened: {ex.Message}");
            return;
        }
        if (opened == null)
        {
            Fail($"no audio data arrived for {AssetURL}");
            return;
        }

        string? hint = ExtensionOf(AssetURL);

        // decode is the expensive half and the gather can finish on the world update loop
        // so decode off thread, dont fucking inherit whatever thread finished the fetch
        var result = await DecodeOffThread(() =>
        {
            try
            {
                AudioDecoders.TryLoad(opened.Stream, hint, opened.Reopen, out var decoded, out var error);
                return (decoded, error);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
            {
                return (decoded: (AudioClipData?)null, error: (string?)$"the audio could not be read: {ex.Message}");
            }
        }).ConfigureAwait(false);

        if (result.decoded == null)
        {
            Fail(string.IsNullOrEmpty(result.error)
                ? $"the audio at {AssetURL} could not be decoded"
                : result.error!);
            return;
        }

        Data = result.decoded;
        FailureReason = null;
        IsReady = true;
        Version++;

        try
        {
            Ready?.Invoke(this);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"AudioClip: ready handler threw for {AssetURL}: {ex.Message}");
        }
    }

    // samples made in memory by a procedural provider, not gathered from a URL. world thread
    public void SetGenerated(AudioClipData data)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        FailureReason = null;
        IsReady = true;
        Version++;
    }

    public override void Unload()
    {
        Data = null;
        IsReady = false;
    }

    private void Fail(string reason)
    {
        FailureReason = reason;
        IsReady = false;
        FailLoad(reason);
        try
        {
            Failed?.Invoke(this, reason);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"AudioClip: failure handler threw for {AssetURL}: {ex.Message}");
        }
    }

    // hint only, content-addressed URLs carry no extension and the decoder sniffs bytes anyway so wrong costs nothing
    internal static string? ExtensionOf(Uri? url)
    {
        if (url == null)
            return null;
        if (url.IsAbsoluteUri && url.Scheme == "local"
            && Engine.Current?.LocalDB?.GetExtension(url.OriginalString) is { Length: > 0 } filed)
            return filed;
        try
        {
            string path = url.IsAbsoluteUri && url.IsFile ? url.LocalPath
                : url.IsAbsoluteUri ? url.AbsolutePath
                : url.OriginalString;
            var extension = Path.GetExtension(path);
            return string.IsNullOrEmpty(extension) ? null : extension;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
