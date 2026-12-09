// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Lumora.Core.Media;
using LumoraLogger = Lumora.Core.Logging.Logger;
using NetHttpClient = System.Net.Http.HttpClient;
using HttpCompletionOption = System.Net.Http.HttpCompletionOption;
using HttpMethod = System.Net.Http.HttpMethod;
using HttpRequestMessage = System.Net.Http.HttpRequestMessage;

namespace Lumora.Source.Godot.Services;

public sealed class VideoServiceResolver : IVideoServiceResolver
{
    private const int ProcessTimeoutMs = 60_000;
    private const long MinimumBinaryBytes = 1_000_000;
    private const string LogPrefix = "[yt-dlp]";

    private const string VersionFile = "yt-dlp.version";
    private const string NightlyReleases = "https://github.com/yt-dlp/yt-dlp-nightly-builds/releases";

    private static readonly NetHttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private static readonly SemaphoreSlim BinaryGate = new(1, 1);
    private static string? _binary;
    private static string[]? _jsRuntimeArguments;

    // picking a dub the stream doesnt carry rebuilds the master from the last answer, yt-dlp takes seconds to ask again.
    // stream addresses outlive this by hours, live answers never get kept
    private static readonly TimeSpan RecentFor = TimeSpan.FromMinutes(20);
    private const int RecentMax = 8;
    private static readonly Dictionary<string, (DateTime At, string Json)> Recent = new();

    // every rendition in a master is one more playlist libVLC fetches before the first frame, about 0.3 s each,
    // measured 0.65 s for one and 8.6 s for all 24 of a dubbed upload, which is fucking awful. so the original plus a
    // couple asked for
    private const int MaxMasterRenditions = 3;

    public async Task<VideoServiceResolution?> ResolveAsync(Uri url, VideoServiceRequest request, CancellationToken cancellationToken)
    {
        if (url == null)
            return null;

        // off the callers thread, this waits on a child process for up to a minute and the world thread cant afford
        // one frame of that
        return await Task.Run(async () =>
        {
            try
            {
                string key = url + "|" + request.Cookies;
                string? kept = null;
                lock (Recent)
                {
                    if (Recent.TryGetValue(key, out var recent) && DateTime.UtcNow - recent.At < RecentFor)
                        kept = recent.Json;
                }
                if (kept != null)
                    return Parse(kept, request);

                string? binary = await EnsureBinaryAsync(cancellationToken).ConfigureAwait(false);
                if (binary == null)
                    return null;

                var arguments = new List<string> { "-J", "--no-playlist" };
                foreach (var runtime in await EnsureJsRuntimesAsync(cancellationToken).ConfigureAwait(false))
                {
                    arguments.Add("--js-runtimes");
                    arguments.Add(runtime);
                }
                string? browser = CookieBrowserName(request.Cookies);
                if (browser != null)
                {
                    arguments.Add("--cookies-from-browser");
                    arguments.Add(browser);
                }
                arguments.Add(url.ToString());

                var result = await RunAsync(binary, arguments, ProcessTimeoutMs, cancellationToken).ConfigureAwait(false);
                if (result.ExitCode != 0 || result.StandardOutput.Length == 0)
                {
                    string reason = result.Error ?? $"yt-dlp exit {result.ExitCode}";
                    LumoraLogger.Warn($"{LogPrefix} could not resolve {url}: {reason}");
                    throw new InvalidOperationException(reason);
                }

                var resolved = Parse(result.StandardOutput, request);
                if (resolved != null && !resolved.IsLive)
                    Remember(key, result.StandardOutput);
                return resolved;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"{LogPrefix} resolve failed for {url}: {ex.Message}");
                throw new InvalidOperationException(ex.Message);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private static void Remember(string key, string json)
    {
        lock (Recent)
        {
            var now = DateTime.UtcNow;
            foreach (var stale in Recent.Where(e => now - e.Value.At >= RecentFor).Select(e => e.Key).ToList())
                Recent.Remove(stale);
            while (Recent.Count >= RecentMax)
                Recent.Remove(Recent.OrderBy(e => e.Value.At).First().Key);
            Recent[key] = (now, json);
        }
    }

    // JSON

    private static VideoServiceResolution? Parse(string json, VideoServiceRequest request)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        string? title = ReadString(root, "title");
        bool isLive = ReadBool(root, "is_live");
        // twitch extractor builds the title from channel name + timestamp and keeps the real stream title in the
        // description, use that
        string? extractor = ReadString(root, "extractor_key") ?? ReadString(root, "extractor");
        if (extractor != null && extractor.Contains("twitch", StringComparison.OrdinalIgnoreCase))
        {
            string? description = ReadString(root, "description");
            if (!string.IsNullOrWhiteSpace(description))
                title = description.Trim();
        }

        var subtitles = ReadSubtitles(root);
        var formats = new List<FormatInfo>();
        if (root.TryGetProperty("formats", out var formatArray) && formatArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in formatArray.EnumerateArray())
            {
                var format = ReadFormat(element);
                if (format != null)
                    formats.Add(format);
            }
        }

        if (formats.Count == 0)
        {
            string? direct = ReadString(root, "url");
            if (direct == null || !Uri.TryCreate(direct, UriKind.Absolute, out var directUri))
                return null;

            return new VideoServiceResolution(
                directUri,
                title,
                ReadInt(root, "width") > 0,
                true,
                ReadString(root, "vcodec"),
                ReadString(root, "acodec"),
                ReadInt(root, "width"),
                ReadInt(root, "height"),
                isLive,
                Subtitles: subtitles);
        }

        // Prefer HLS with picture and audio sharing one clock. Write a compact master with pinned codec/size so HLS markers remain within the decoder's 512-byte sniff window. - xlinka
        if (!request.PreferAudioOnly)
        {
            var plan = PlanHlsMaster(formats, request, ReadString(root, "language"));
            var master = plan != null ? WriteHlsMaster(plan) : null;
            if (master != null && plan != null)
            {
                var masterVideo = plan.Video;
                var masterAudio = plan.Audio.Count > 0 ? plan.Audio[0] : null;
                LumoraLogger.Debug($"{LogPrefix} HLS {masterVideo.Id} ({masterVideo.Width}x{masterVideo.Height} {masterVideo.Vcodec})"
                    + (plan.Audio.Count > 0 ? $" + audio {string.Join(", ", plan.Audio.Select(a => $"{a.Id} ({a.Language ?? a.Note})"))}" : string.Empty)
                    + (plan.Languages.Count > 1 ? $", {plan.Languages.Count} languages on offer" : string.Empty) + $" for '{title}'");
                return new VideoServiceResolution(
                    master,
                    title,
                    true,
                    masterAudio != null || masterVideo.HasAudio,
                    masterVideo.Vcodec,
                    masterAudio?.Acodec ?? masterVideo.Acodec ?? "hls",
                    masterVideo.Width,
                    masterVideo.Height,
                    isLive,
                    OriginalLanguage: plan.Original,
                    AudioLanguages: plan.Languages,
                    Subtitles: subtitles);
            }
        }

        var picked = request.PreferAudioOnly ? PickAudioOnly(formats) : PickAudioVideo(formats, request);
        if (picked == null || !Uri.TryCreate(picked.Url, UriKind.Absolute, out var streamUri))
            return null;

        // ranking prefers muxed renditions but a service that only splits, YouTube above 360p and more and more at
        // 360p too, would play as a silent picture
        // the best audio-only rendition rides along as a second stream for the decoder to slave
        FormatInfo? audio = null;
        Uri? audioUri = null;
        if (picked.HasVideo && !picked.HasAudio)
        {
            var candidate = PickAudioOnly(formats);
            if (candidate != null && candidate.HasAudio && !candidate.HasVideo
                && Uri.TryCreate(candidate.Url, UriKind.Absolute, out var parsed))
            {
                audio = candidate;
                audioUri = parsed;
            }
        }

        LumoraLogger.Debug($"{LogPrefix} picked format {picked.Id} ({picked.Width}x{picked.Height} {picked.Vcodec}/{picked.Acodec})"
            + (audio != null ? $" + audio {audio.Id} ({audio.Acodec})" : string.Empty) + $" for '{title}'");

        return new VideoServiceResolution(
            streamUri,
            title,
            picked.HasVideo,
            picked.HasAudio || audio != null,
            picked.Vcodec,
            audio?.Acodec ?? picked.Acodec,
            picked.Width,
            picked.Height,
            isLive,
            audioUri,
            Subtitles: subtitles);
    }

    private static FormatInfo? ReadFormat(JsonElement element)
    {
        string? url = ReadString(element, "url");
        if (string.IsNullOrEmpty(url))
            return null;

        return new FormatInfo(
            ReadString(element, "format_id") ?? string.Empty,
            url!,
            ReadString(element, "vcodec"),
            ReadString(element, "acodec"),
            ReadInt(element, "width"),
            ReadInt(element, "height"),
            ReadDouble(element, "abr"),
            ReadDouble(element, "asr"),
            ReadDouble(element, "fps"),
            ReadString(element, "format_note"),
            ReadString(element, "ext"),
            ReadString(element, "protocol"),
            ReadDouble(element, "tbr"),
            ReadString(element, "language"));
    }

    private sealed record HlsPlan(FormatInfo Video, List<FormatInfo> Audio, string? Original, List<string> Languages, string Text);

    // the original first, then whatever the request asked for that the service has, one rendition each and the best
    // of each. VERSION and STREAM-INF stay up top inside the 512 bytes libVLC sniffs, the long rendition lines go
    // under them
    private static HlsPlan? PlanHlsMaster(List<FormatInfo> formats, VideoServiceRequest request, string? spoken)
    {
        var hls = formats.Where(f => f.IsHls).ToList();
        if (hls.Count == 0)
            return null;

        var video = PickAudioVideo(hls, request);
        if (video == null || !video.HasVideo || !Uri.TryCreate(video.Url, UriKind.Absolute, out _))
            return null;

        var audio = new List<FormatInfo>();
        var languages = new List<string>();
        string? original = null;
        if (!video.HasAudio)
        {
            // yt-dlp lists worst first so a tie keeps the later one
            var best = new Dictionary<string, FormatInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var format in hls)
            {
                if (format.HasVideo || !format.HasAudio || !Uri.TryCreate(format.Url, UriKind.Absolute, out _))
                    continue;
                string key = format.Language ?? string.Empty;
                if (!best.TryGetValue(key, out var held) || CompareAudio(format, held) >= 0)
                    best[key] = format;
            }
            if (best.Count == 0)
                return null;

            var first = best.Values.FirstOrDefault(f => f.IsOriginal)
                ?? (spoken != null ? best.Values.FirstOrDefault(f => SameBase(f.Language, spoken)) : null)
                ?? best.Values.Aggregate((a, b) => CompareAudio(b, a) > 0 ? b : a);
            audio.Add(first);
            original = first.Language;

            foreach (var wanted in request.AudioLanguages ?? Array.Empty<string>())
            {
                if (audio.Count >= MaxMasterRenditions || string.IsNullOrWhiteSpace(wanted))
                    break;
                var match = best.Values.FirstOrDefault(f => !audio.Contains(f) && string.Equals(f.Language, wanted, StringComparison.OrdinalIgnoreCase))
                    ?? best.Values.FirstOrDefault(f => !audio.Contains(f) && SameBase(f.Language, wanted));
                if (match != null)
                    audio.Add(match);
            }

            foreach (var format in best.Values)
            {
                if (!string.IsNullOrEmpty(format.Language))
                    languages.Add(format.Language!);
            }
            if (original != null && languages.Remove(original))
                languages.Insert(0, original);
        }

        var text = new StringBuilder();
        text.Append("#EXTM3U\n#EXT-X-VERSION:6\n#EXT-X-INDEPENDENT-SEGMENTS\n");

        string codecs = string.Join(",", new[] { video.Vcodec, audio.Count > 0 ? audio[0].Acodec : video.Acodec }
            .Where(c => !string.IsNullOrEmpty(c) && !string.Equals(c, "none", StringComparison.OrdinalIgnoreCase)));
        int bandwidth = (int)System.Math.Max(200_000, (video.Tbr > 0 ? video.Tbr : 5000) * 1000);
        text.Append("#EXT-X-STREAM-INF:BANDWIDTH=").Append(bandwidth)
            .Append(",RESOLUTION=").Append(video.Width).Append('x').Append(video.Height);
        if (codecs.Length > 0)
            text.Append(",CODECS=\"").Append(codecs).Append('"');
        if (audio.Count > 0)
            text.Append(",AUDIO=\"").Append(MediaServices.HlsAudioGroup).Append('"');
        text.Append('\n').Append(video.Url).Append('\n');

        // libVLC names a rendition "<group> <NAME>" and loses LANGUAGE, so NAME is the tag too
        foreach (var rendition in audio)
        {
            string tag = TagFor(rendition.Language);
            text.Append("#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"").Append(MediaServices.HlsAudioGroup)
                .Append("\",LANGUAGE=\"").Append(tag).Append("\",NAME=\"").Append(tag)
                .Append("\",DEFAULT=").Append(ReferenceEquals(rendition, audio[0]) ? "YES" : "NO")
                .Append(",AUTOSELECT=YES,URI=\"").Append(rendition.Url).Append("\"\n");
        }

        return new HlsPlan(video, audio, original, languages, text.ToString());
    }

    private static string TagFor(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return "und";
        var clean = new StringBuilder(language!.Length);
        foreach (char c in language)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '-')
                clean.Append(c);
        }
        return clean.Length >= 2 ? clean.ToString() : "und";
    }

    private static bool SameBase(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            return false;
        int ai = a!.IndexOf('-');
        int bi = b!.IndexOf('-');
        return string.Equals(ai < 0 ? a : a.Substring(0, ai), bi < 0 ? b : b.Substring(0, bi), StringComparison.OrdinalIgnoreCase);
    }

    private static Uri? WriteHlsMaster(HlsPlan plan)
    {
        try
        {
            string dir = ProjectSettings.GlobalizePath("user://Cache/hls");
            Directory.CreateDirectory(dir);
            SweepOldMasters(dir);

            string name;
            string identity = plan.Video.Url + "|" + string.Join("|", plan.Audio.Select(a => a.Url));
            using (var sha = SHA1.Create())
                name = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity))).Substring(0, 16).ToLowerInvariant();
            string path = Path.Combine(dir, name + ".m3u8");
            File.WriteAllText(path, plan.Text, new UTF8Encoding(false));
            return new Uri(path);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"{LogPrefix} could not write the HLS master: {ex.Message}");
            return null;
        }
    }

    // CAPTIONS
    // every caption a person wrote, plus the speech recognition of the spoken language. the service also machine
    // translates that into about 150 languages and starts throwing 429s after a few fetches, so sod those
    private static List<VideoSubtitleSource> ReadSubtitles(JsonElement root)
    {
        var result = new List<VideoSubtitleSource>();
        if (root.TryGetProperty("subtitles", out var written) && written.ValueKind == JsonValueKind.Object)
        {
            foreach (var language in written.EnumerateObject())
            {
                if (language.Name == "live_chat")
                    continue;
                var file = PickCaptionFile(language.Value);
                if (file != null)
                    result.Add(new VideoSubtitleSource(file.Value.Url, language.Name, file.Value.Name ?? language.Name, false));
            }
        }

        if (root.TryGetProperty("automatic_captions", out var automatic) && automatic.ValueKind == JsonValueKind.Object)
        {
            string? spoken = ReadString(root, "language");
            JsonProperty? pick = null;
            foreach (var language in automatic.EnumerateObject())
            {
                if (language.Name.EndsWith("-orig", StringComparison.Ordinal))
                {
                    pick = language;
                    break;
                }
                if (pick == null && spoken != null && string.Equals(language.Name, spoken, StringComparison.OrdinalIgnoreCase))
                    pick = language;
            }
            if (pick is { } chosen)
            {
                string code = chosen.Name.EndsWith("-orig", StringComparison.Ordinal) ? chosen.Name.Substring(0, chosen.Name.Length - 5) : chosen.Name;
                var file = PickCaptionFile(chosen.Value);
                if (file != null)
                    result.Add(new VideoSubtitleSource(file.Value.Url, code, file.Value.Name ?? code, true));
            }
        }
        return result;
    }

    // srt first, libVLC's plain subtitle reader takes it cleanest, then vtt, then ttml. never the HLS caption
    // playlists, libVLC 3 wont read those
    private static (string Url, string? Name)? PickCaptionFile(JsonElement files)
    {
        if (files.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var ext in new[] { "srt", "vtt", "ttml" })
        {
            foreach (var file in files.EnumerateArray())
            {
                string? url = ReadString(file, "url");
                if (url == null || !string.Equals(ReadString(file, "ext"), ext, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (url.Contains("hls_timedtext_playlist", StringComparison.Ordinal)
                    || (ReadString(file, "protocol")?.StartsWith("m3u8", StringComparison.OrdinalIgnoreCase) ?? false))
                    continue;
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                    continue;
                return (url, ReadString(file, "name"));
            }
        }
        return null;
    }

    private static void SweepOldMasters(string dir)
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (var file in Directory.EnumerateFiles(dir, "*.m3u8"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"{LogPrefix} master sweep skipped: {ex.Message}");
        }
    }

    // FORMAT RANKING

    // best audio = a codec the desktop decoder is sure of, then the highest sample rate. nothing else matters, it
    // comes out of one emitter
    private static FormatInfo? PickAudioOnly(List<FormatInfo> formats)
    {
        FormatInfo? best = null;
        foreach (var format in formats.OrderBy(f => f.Width))
        {
            if (!format.HasAudio || format.HasVideo)
                continue;
            if (best == null || CompareAudio(format, best) > 0)
                best = format;
        }
        // a stream with no audio-only rendition still has to play something
        return best ?? PickAudioVideo(formats, new VideoServiceRequest(null, null, false, CookiesBrowser.None));
    }

    // the "original" note marks the un-dubbed track on a service with machine dubs, every other language is a re-voice
    private static int CompareAudio(FormatInfo a, FormatInfo b)
    {
        int original = (a.IsOriginal ? 1 : 0).CompareTo(b.IsOriginal ? 1 : 0);
        if (original != 0) return original;
        int plain = (a.IsDrc ? 0 : 1).CompareTo(b.IsDrc ? 0 : 1);
        if (plain != 0) return plain;
        int rank = AudioCodecRank(a.Acodec).CompareTo(AudioCodecRank(b.Acodec));
        if (rank != 0) return rank;
        return a.Asr.CompareTo(b.Asr);
    }

    // sound-only tracks stay out or an "original" dub note would outrank every video
    // width-ascending order so an equal score keeps the later larger entry without a second sort -xlinka
    private static FormatInfo? PickAudioVideo(List<FormatInfo> formats, VideoServiceRequest request)
    {
        int maxWidth = request.MaxWidth ?? (request.MaxHeight.HasValue ? int.MaxValue : 1920);
        int maxHeight = request.MaxHeight ?? (request.MaxWidth.HasValue ? int.MaxValue : 1080);

        FormatInfo? best = null;
        FormatInfo? smallest = null;

        foreach (var format in formats.OrderBy(f => f.Width))
        {
            if (!format.HasVideo)
                continue;
            smallest ??= format;

            if (format.Width > maxWidth || format.Height > maxHeight)
                continue;
            if (best == null || CompareVideo(format, best) >= 0)
                best = format;
        }

        // everything is over the caps, take the least oversized one instead of refusing to play
        return best ?? smallest ?? formats.FirstOrDefault();
    }

    private static int CompareVideo(FormatInfo a, FormatInfo b)
    {
        int muxed = (a.HasVideo && a.HasAudio ? 1 : 0).CompareTo(b.HasVideo && b.HasAudio ? 1 : 0);
        if (muxed != 0) return muxed;

        int original = (a.IsOriginal ? 1 : 0).CompareTo(b.IsOriginal ? 1 : 0);
        if (original != 0) return original;

        int size = ((long)a.Width * a.Height).CompareTo((long)b.Width * b.Height);
        if (size != 0) return size;

        int codec = VideoCodecRank(a.Vcodec).CompareTo(VideoCodecRank(b.Vcodec));
        if (codec != 0) return codec;

        return a.Abr.CompareTo(b.Abr);
    }

    private static int VideoCodecRank(string? vcodec)
    {
        if (string.IsNullOrEmpty(vcodec)) return 0;
        return vcodec!.StartsWith("avc1", StringComparison.OrdinalIgnoreCase)
            || vcodec.StartsWith("h264", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static int AudioCodecRank(string? acodec)
    {
        if (string.IsNullOrEmpty(acodec)) return 0;
        return acodec!.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    // executables must stay outside the PCK, yt-dlp updates go in the user folder to survive store verification - xlinka
    // check once per run for a newer nightly, Deno stays bundled - xlinka

    private static async Task<string?> EnsureBinaryAsync(CancellationToken cancellationToken)
    {
        await BinaryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_binary != null && File.Exists(_binary))
                return _binary;

            string fileName = OperatingSystem.IsWindows() ? "yt-dlp.exe" : "yt-dlp";
            string toolsDir = ProjectSettings.GlobalizePath("user://tools");
            string owned = Path.Combine(toolsDir, fileName);
            string? shipped = ShippedPath(fileName);
            string? shippedVersion = shipped != null ? ReadVersion(Path.GetDirectoryName(shipped)!) : null;
            string? ownedVersion = File.Exists(owned) ? ReadVersion(toolsDir) : null;

            // left by builds from before the tools shipped, unknown version, and the one in tools/ is known
            if (shipped != null && ownedVersion == null)
                DeleteQuietly(owned);

            bool useOwned = ownedVersion != null && (shippedVersion == null || IsNewer(ownedVersion, shippedVersion));
            string? binary = useOwned ? owned : shipped ?? FindOnPath(fileName);
            if (binary == null)
            {
                LumoraLogger.Warn($"{LogPrefix} {fileName} is not in this build's tools folder or on the PATH");
                return null;
            }

            string? version = useOwned ? ownedVersion : shippedVersion;
            if (version != null && await UpdateIfNewerAsync(version, toolsDir, owned, cancellationToken).ConfigureAwait(false))
                binary = owned;

            _binary = Runnable(binary, toolsDir);
            LumoraLogger.Log($"{LogPrefix} using {_binary}");
            return _binary;
        }
        finally
        {
            BinaryGate.Release();
        }
    }

    private static async Task<string[]> EnsureJsRuntimesAsync(CancellationToken cancellationToken)
    {
        if (_jsRuntimeArguments != null)
            return _jsRuntimeArguments;

        await BinaryGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_jsRuntimeArguments != null)
                return _jsRuntimeArguments;

            var runtimes = new List<string>();
            string denoName = OperatingSystem.IsWindows() ? "deno.exe" : "deno";
            string toolsDir = ProjectSettings.GlobalizePath("user://tools");

            string? deno = ShippedPath(denoName);
            if (deno != null)
            {
                // 100 MB fetched by builds from before the tools shipped
                DeleteQuietly(Path.Combine(toolsDir, denoName));
                deno = Runnable(deno, toolsDir);
            }
            deno ??= FindOnPath(denoName);
            if (deno != null)
                runtimes.Add("deno:" + deno);

            foreach (var extra in new[] { "node", "bun" })
            {
                string? found = FindOnPath(OperatingSystem.IsWindows() ? extra + ".exe" : extra);
                if (found != null)
                    runtimes.Add(extra + ":" + found);
            }

            if (runtimes.Count == 0)
                LumoraLogger.Warn($"{LogPrefix} no JavaScript runtime available, YouTube will resolve to audio only");
            else
                LumoraLogger.Log($"{LogPrefix} JavaScript runtimes: {string.Join(", ", runtimes)}");

            _jsRuntimeArguments = runtimes.ToArray();
            return _jsRuntimeArguments;
        }
        finally
        {
            BinaryGate.Release();
        }
    }

    private static string? FindOnPath(string fileName)
    {
        string? path = System.Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
            return null;
        foreach (var dir in path!.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    private static string? ShippedPath(string fileName)
    {
        foreach (var root in ToolRoots())
        {
            string path = Path.Combine(root, "tools", fileName);
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    // editor runs and exported runs resolve the assembly folder differently
    private static IEnumerable<string> ToolRoots()
    {
        yield return AppContext.BaseDirectory;
        string? assemblyDir = Path.GetDirectoryName(typeof(VideoServiceResolver).Assembly.Location);
        if (!string.IsNullOrEmpty(assemblyDir))
            yield return assemblyDir!;
        string? exeDir = null;
        try { exeDir = Path.GetDirectoryName(OS.GetExecutablePath()); }
        catch (Exception ex) { LumoraLogger.Debug($"{LogPrefix} executable path unavailable: {ex.Message}"); }
        if (string.IsNullOrEmpty(exeDir))
            yield break;
        yield return exeDir!;
        string dataRoot = OperatingSystem.IsMacOS() ? Path.GetFullPath(Path.Combine(exeDir!, "..", "Resources")) : exeDir!;
        if (!Directory.Exists(dataRoot))
            yield break;
        string pattern = OperatingSystem.IsMacOS()
            ? $"data_*_macos_{(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x86_64")}" : "data_*";
        foreach (var data in Directory.GetDirectories(dataRoot, pattern))
            yield return data;
    }

    private static string? ReadVersion(string dir)
    {
        try
        {
            string path = Path.Combine(dir, VersionFile);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // nightly tags are dated numbers like 2026.11.04.232659
    private static bool IsNewer(string candidate, string than)
    {
        var a = candidate.Split('.');
        var b = than.Split('.');
        for (int i = 0; i < System.Math.Max(a.Length, b.Length); i++)
        {
            long.TryParse(i < a.Length ? a[i] : "0", out long x);
            long.TryParse(i < b.Length ? b[i] : "0", out long y);
            if (x != y)
                return x > y;
        }
        return false;
    }

    private static string ReleaseAsset()
    {
        if (OperatingSystem.IsWindows())
            return "yt-dlp.exe";
        if (OperatingSystem.IsMacOS())
            return "yt-dlp_macos";
        return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64
            ? "yt-dlp_linux_aarch64"
            : "yt-dlp_linux";
    }

    // no API call so no rate limit, the latest-release page redirects to its tag. any failure keeps the current copy
    private static async Task<bool> UpdateIfNewerAsync(string version, string toolsDir, string target, CancellationToken cancellationToken)
    {
        string temp = target + ".part";
        try
        {
            string? tag;
            using (var head = new HttpRequestMessage(HttpMethod.Head, NightlyReleases + "/latest"))
            using (var latest = await Http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                tag = latest.RequestMessage?.RequestUri?.Segments.LastOrDefault()?.Trim('/');
            if (string.IsNullOrEmpty(tag) || !IsNewer(tag!, version))
                return false;

            LumoraLogger.Log($"{LogPrefix} {tag} is out and this copy is {version}, updating");
            string asset = ReleaseAsset();
            string files = $"{NightlyReleases}/download/{tag}/";
            string sums = await Http.GetStringAsync(files + "SHA2-256SUMS", cancellationToken).ConfigureAwait(false);
            string? wanted = sums.Split('\n').Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(parts => parts.Length >= 2 && parts[^1].TrimStart('*') == asset)?[0];
            if (wanted == null)
            {
                LumoraLogger.Warn($"{LogPrefix} {tag} lists no checksum for {asset}, keeping {version}");
                return false;
            }

            Directory.CreateDirectory(toolsDir);
            using (var response = await Http.GetAsync(files + asset, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using var file = File.Create(temp);
                await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }

            string got;
            using (var written = File.OpenRead(temp))
                got = Convert.ToHexString(await SHA256.HashDataAsync(written, cancellationToken).ConfigureAwait(false));
            if (!string.Equals(got, wanted, StringComparison.OrdinalIgnoreCase) || new FileInfo(temp).Length < MinimumBinaryBytes)
            {
                LumoraLogger.Warn($"{LogPrefix} the {tag} download does not match its checksum, keeping {version}");
                return false;
            }

            File.Move(temp, target, true);
            File.WriteAllText(Path.Combine(toolsDir, VersionFile), tag);
            MakeExecutable(target);
            LumoraLogger.Log($"{LogPrefix} updated to {tag}");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LumoraLogger.Warn($"{LogPrefix} update check failed, keeping {version}: {ex.Message}");
            return false;
        }
        finally
        {
            DeleteQuietly(temp);
        }
    }

    // a depot built on Windows has no exec bit on a linux tool, cheers, and the install might not be ours to change.
    // then a copy in the users folder runs instead
    private static string Runnable(string path, string toolsDir)
    {
        if (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & UnixFileMode.UserExecute) != 0)
            return path;
        if (MakeExecutable(path))
            return path;
        Directory.CreateDirectory(toolsDir);
        string copy = Path.Combine(toolsDir, "shipped-" + Path.GetFileName(path));
        File.Copy(path, copy, true);
        MakeExecutable(copy);
        return copy;
    }

    private static bool MakeExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
            return true;
        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LumoraLogger.Warn($"{LogPrefix} could not mark {path} executable: {ex.Message}");
            return false;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LumoraLogger.Debug($"{LogPrefix} could not remove {path}: {ex.Message}");
        }
    }


    private readonly record struct ProcessResult(int ExitCode, string StandardOutput, string? Error);

    private static async Task<ProcessResult> RunAsync(string binary, List<string> arguments, int timeoutMs, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo
        {
            FileName = binary,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        // steam starts the game with its overlay preloaded and its runtime's libraries first, a tool is its own
        // program and gets neither
        if (OperatingSystem.IsLinux())
        {
            info.Environment.Remove("LD_PRELOAD");
            info.Environment.Remove("LD_LIBRARY_PATH");
        }

        using var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        var output = new StringBuilder();
        string? lastError = null;

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                output.AppendLine(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data))
                return;
            if (e.Data.StartsWith("ERROR:", StringComparison.Ordinal))
            {
                LumoraLogger.Warn($"{LogPrefix} {e.Data}");
                lastError = e.Data.Substring(6).Trim();
            }
            else
            {
                LumoraLogger.Debug($"{LogPrefix} {e.Data}");
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);

        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            LumoraLogger.Warn($"{LogPrefix} timed out after {timeoutMs} ms, killing the process");
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) { LumoraLogger.Debug($"{LogPrefix} kill failed: {ex.Message}"); }
            return new ProcessResult(-1, string.Empty, $"yt-dlp did not answer within {timeoutMs / 1000} s");
        }

        return new ProcessResult(process.ExitCode, output.ToString(), lastError);
    }

    // JSON HELPERS

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool ReadBool(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static int ReadInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : 0;

    private static double ReadDouble(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double result) ? result : 0.0;

    private static string? CookieBrowserName(CookiesBrowser browser) => browser switch
    {
        CookiesBrowser.Chrome => "chrome",
        CookiesBrowser.Firefox => "firefox",
        CookiesBrowser.Edge => "edge",
        CookiesBrowser.Brave => "brave",
        CookiesBrowser.Chromium => "chromium",
        CookiesBrowser.Opera => "opera",
        CookiesBrowser.Safari => "safari",
        CookiesBrowser.Vivaldi => "vivaldi",
        _ => null,
    };

    private sealed record FormatInfo(
        string Id,
        string Url,
        string? Vcodec,
        string? Acodec,
        int Width,
        int Height,
        double Abr,
        double Asr,
        double Fps,
        string? Note,
        string? Ext,
        string? Protocol,
        double Tbr,
        string? Language)
    {
        public bool HasVideo => !IsNone(Vcodec) && Width > 0;
        // an HLS sound-only rendition has video codec "none" and no audio codec, so an unknown codec on a
        // picture-less HLS entry is the audio
        public bool HasAudio => Acodec != null
            ? !IsNone(Acodec)
            : IsHls && string.Equals(Vcodec, "none", StringComparison.OrdinalIgnoreCase);
        public bool IsOriginal => Note != null && Note.Contains("original", StringComparison.OrdinalIgnoreCase);
        public bool IsHls => Protocol != null && Protocol.StartsWith("m3u8", StringComparison.OrdinalIgnoreCase);
        // dynamic-range-compressed twin of a track, play the plain one
        public bool IsDrc => Id.EndsWith("-drc", StringComparison.OrdinalIgnoreCase)
            || (Note != null && Note.Contains("DRC", StringComparison.Ordinal));

        private static bool IsNone(string? codec)
            => string.IsNullOrEmpty(codec) || string.Equals(codec, "none", StringComparison.OrdinalIgnoreCase);
    }
}
