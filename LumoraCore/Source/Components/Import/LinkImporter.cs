// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Web;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Import;

// fetch non-media links only on the importing machine under file-size caps
// downloaded content enters normal import handling and is never executed - xlinka
public static class LinkImporter
{
    public const int MaxLinksPerPaste = 16;
    public const int TitleBytes = 512 * 1024;

    private const int ChunkBytes = 64 * 1024;
    private const long ReportEveryMs = 200;

    // enough of the start to tell what it is, every magic number sits well inside it
    private const int EnoughToSort = 1024;

    // a site dripping a byte just inside the quiet timeout would hold a slot forever, so filling the head and reading
    // a pages title get a time each and a download has to keep up a crawl at least
    private const long HeadFillMs = 10_000;
    private static readonly TimeSpan TitleTime = TimeSpan.FromSeconds(10);
    private const long CrawlWindowMs = 60_000;
    private const long CrawlBytes = 16 * 1024;

    // three at once, a pasted list of sixteen shouldnt open sixteen connections
    private static readonly SemaphoreSlim Running = new(3);

    public static readonly LocaleText NotFetched = "Links.Import.NotFetched".AsLocale("Link not brought in");
    public static readonly LocaleText Answered = "Links.Import.Answered".AsLocale("{0} answered {1} for that link.");
    public static readonly LocaleText Empty = "Links.Import.Empty".AsLocale("{0} sent back nothing for that link.");
    public static readonly LocaleText TooBig = "Links.Import.TooBig".AsLocale("{0} is bigger than {1}, the most a link can bring in for this kind of file.");
    public static readonly LocaleText Short = "Links.Import.Short".AsLocale("{0} stopped sending before the whole file arrived.");
    public static readonly LocaleText NoStore = "Links.Import.NoStore".AsLocale("There's nowhere on this computer to put the download right now.");
    public static readonly LocaleText Failed = "Links.Import.Failed".AsLocale("Something went wrong fetching that link.");
    public static readonly LocaleText Crawl = "Links.Import.Crawl".AsLocale("{0} is sending it too slowly to ever finish.");
    public static readonly LocaleText Downloading = "Import.Title.Download".AsLocale("Downloading");

    // every line a single address and nothing else, null when its ordinary text
    public static List<Uri>? ReadLinks(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 64 * 1024)
            return null;
        var links = new List<Uri>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim().Trim('"', '<', '>');
            if (line.Length == 0)
                continue;
            foreach (char c in line)
            {
                if (char.IsWhiteSpace(c))
                    return null;
            }
            if (!Uri.TryCreate(line, UriKind.Absolute, out var url)
                || !(LinkFetcher.IsWebAddress(url) || AssetHelper.IsStreamingProtocol(url)))
                return null;
            links.Add(url);
            if (links.Count > MaxLinksPerPaste)
                return null;
        }
        return links.Count > 0 ? links : null;
    }

    // the most a link brings down for each kind, the same ceiling that kind already has once its on the disk
    public static long CapFor(AssetClass kind) => kind switch
    {
        // a picture is held to what one texture under a model may be
        AssetClass.Texture => ModelFileAccess.MaxFileBytes,
        AssetClass.Model => ModelFileAccess.MaxTotalBytes,
        AssetClass.Audio => Lumora.Audio.AudioDecoders.MaxSourceBytes,
        // text past a sheet still goes in whole as a raw file, so its ceiling is the raw ones
        _ => StoredFiles.MaxFileBytes,
    };

    // any thread, position and rotation are from when the paste happened
    public static void Import(Uri url, World world, float3 position, floatQ rotation)
    {
        if (url == null || world == null || world.IsDestroyed)
            return;

        if (AssetHelper.IsStreamingProtocol(url) || AssetHelper.IsVideoStreamingService(url)
            || LinkSorting.ClassOfAddress(url) == AssetClass.Video)
        {
            var address = url.OriginalString;
            world.RunSynchronously(() =>
            {
                if (!world.IsDestroyed)
                    UniversalImporter.Import(AssetClass.Video, new[] { address }, world, position, rotation);
            });
            return;
        }
        if (!LinkFetcher.IsWebAddress(url))
            return;

        var clean = LinkFetcher.WithoutUserInfo(url);
        var refusal = LinkFetcher.Refusal(clean);
        if (refusal != null)
        {
            LumoraLogger.Log($"LinkImporter: {clean.IdnHost} refused before fetching");
            Tell(world, refusal);
            return;
        }
        // a world that refuses spawns from the local user gets nothing fetched for it either
        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed)
                return;
            if (ImportDialog.SpawnRefusal(world) is { } spawn)
            {
                ToolNotice.Say(world, NotFetched.Resolve(), spawn);
                return;
            }
            _ = Task.Run(() => FetchAsync(clean, world, position, rotation));
        });
    }

    private static async Task FetchAsync(Uri url, World world, float3 position, floatQ rotation)
    {
        await Running.WaitAsync().ConfigureAwait(false);
        try
        {
            if (world.IsDestroyed)
                return;
            // only the name in the address, a link that names a file and doesnt give one is a failure, one that
            // names nothing is a page that may only open in a real browser
            bool namesFile = LinkSorting.ClassOfAddress(url) != AssetClass.Unknown;
            using var answer = await LinkFetcher.Shared.OpenAsync(url, CancellationToken.None).ConfigureAwait(false);
            if (!answer.IsOpen)
            {
                if (answer.WasRefused || namesFile)
                    Tell(world, answer.Problem ?? Failed.Resolve());
                else
                    SpawnCard(url, null, world, position, rotation);
                return;
            }
            if (!answer.Succeeded)
            {
                if (namesFile)
                    Tell(world, Answered.WithArgs(answer.Address.IdnHost, answer.Status).Resolve());
                else
                    SpawnCard(url, null, world, position, rotation);
                return;
            }

            // timed between reads not by cancelling one, a cancelled read takes the connection down with it
            var head = new byte[FileSniff.HeadBytes];
            int got = 0;
            long firstAt = 0;
            try
            {
                while (got < EnoughToSort)
                {
                    int read = await answer.ReadAsync(head.AsMemory(got), CancellationToken.None).ConfigureAwait(false);
                    if (read <= 0)
                        break;
                    got += read;
                    if (firstAt == 0)
                        firstAt = Environment.TickCount64;
                    else if (Environment.TickCount64 - firstAt > HeadFillMs)
                        break;
                }
            }
            // a slow start is sorted on what came, a read after that fails by itself if the site really broke
            catch (LinkFetchException) when (got > 0)
            {
            }
            var name = LinkSorting.NameFrom(url, answer.Address, answer.FileName);
            var sort = LinkSorting.Decide(name, answer.MediaType, head.AsSpan(0, got));
            LumoraLogger.Debug($"LinkImporter: {answer.Address.IdnHost} is {sort}");

            switch (sort.Outcome)
            {
                case LinkOutcome.Page:
                    var title = await ReadTitleAsync(answer, head, got, world).ConfigureAwait(false);
                    SpawnCard(url, title, world, position, rotation);
                    return;
                case LinkOutcome.Video:
                    var address = url.OriginalString;
                    world.RunSynchronously(() =>
                    {
                        if (!world.IsDestroyed)
                            UniversalImporter.Import(AssetClass.Video, new[] { address }, world, position, rotation);
                    });
                    return;
            }

            if (got == 0)
            {
                Tell(world, Empty.WithArgs(answer.Address.IdnHost).Resolve());
                return;
            }
            await DownloadAsync(answer, head, got, sort, world, position, rotation).ConfigureAwait(false);
        }
        catch (LinkFetchException ex)
        {
            Tell(world, ex.Message);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"LinkImporter: fetching {url.IdnHost} failed: {ex.GetType().Name} {ex.Message}");
            Tell(world, Failed.Resolve());
        }
        finally
        {
            Running.Release();
        }
    }

    // stops at the end of the head, or the cap, the rest of the page is never read
    private static async Task<string?> ReadTitleAsync(LinkAnswer answer, byte[] head, int got, World world)
    {
        var page = new byte[TitleBytes];
        Array.Copy(head, page, got);
        int length = got;
        using var titleTime = new CancellationTokenSource(TitleTime);
        while (length < page.Length && !PageTitle.Ended(page.AsSpan(0, length)) && !world.IsDestroyed)
        {
            int read;
            try
            {
                read = await answer.ReadAsync(page.AsMemory(length, System.Math.Min(ChunkBytes, page.Length - length)), titleTime.Token).ConfigureAwait(false);
            }
            // a title not found by then goes without, the link still comes in
            catch (Exception ex) when (ex is LinkFetchException or OperationCanceledException)
            {
                break;
            }
            if (read <= 0)
                break;
            length += read;
        }
        return PageTitle.Find(page.AsSpan(0, length), answer.Charset);
    }

    // written to a .part beside the real name and moved in whole, so a cut-off download never sits there looking
    // like the file
    private static async Task DownloadAsync(LinkAnswer answer, byte[] head, int got, LinkSort sort, World world,
        float3 position, floatQ rotation)
    {
        long cap = CapFor(sort.Kind);
        string host = answer.Address.IdnHost;
        if (answer.Length is long declared && declared > cap)
        {
            Tell(world, TooBig.WithArgs(sort.Name, FileNames.FormatBytes(cap)).Resolve());
            return;
        }
        var db = Engine.Current?.LocalDB;
        if (db == null)
        {
            Tell(world, NoStore.Resolve());
            return;
        }

        // a folder of its own so the dialog shows the files own name and a model only ever sees its own folder
        string folder = db.GetTempFilePath();
        string target = Path.Combine(folder, FileNames.ForDisk(sort.Name));
        string part = target + ".part";
        var plate = ModelImportIndicator.Show(world, null, Downloading, sort.Name);
        long total = answer.Length ?? -1;
        long done = 0;
        long reported = Environment.TickCount64;
        long windowStart = reported;
        long windowBytes = 0;
        try
        {
            Directory.CreateDirectory(folder);
            await using (var sink = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, ChunkBytes, useAsync: true))
            {
                await sink.WriteAsync(head.AsMemory(0, got)).ConfigureAwait(false);
                done = got;
                var buffer = new byte[ChunkBytes];
                while (true)
                {
                    if (world.IsDestroyed)
                        throw new OperationCanceledException();
                    int read = await answer.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false);
                    if (read <= 0)
                        break;
                    // stops the moment the cap is crossed, a server streaming forever gets this far and no further
                    if (done + read > cap)
                        throw new LinkFetchException(TooBig.WithArgs(sort.Name, FileNames.FormatBytes(cap)).Resolve());
                    await sink.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    done += read;
                    windowBytes += read;
                    if (Environment.TickCount64 - windowStart >= CrawlWindowMs)
                    {
                        if (windowBytes < CrawlBytes)
                            throw new LinkFetchException(Crawl.WithArgs(host).Resolve());
                        windowStart = Environment.TickCount64;
                        windowBytes = 0;
                    }
                    if (Environment.TickCount64 - reported >= ReportEveryMs)
                    {
                        reported = Environment.TickCount64;
                        ModelImportIndicator.Report(new ImportProgress(ImportStage.Fetching, total > 0 ? (float)done / total : -1f), plate);
                    }
                }
            }
            if (total > 0 && done < total)
                throw new LinkFetchException(Short.WithArgs(host).Resolve());
            File.Move(part, target);
            StoredFiles.MarkFromElsewhere(target);
        }
        catch (LinkFetchException ex)
        {
            Discard(folder);
            ModelImportIndicator.Fail(ex.Message, plate);
            return;
        }
        catch (OperationCanceledException)
        {
            Discard(folder);
            ModelImportIndicator.Dismiss(plate);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Discard(folder);
            LumoraLogger.Warn($"LinkImporter: writing the download from {host} failed: {ex.Message}");
            ModelImportIndicator.Fail(ex.Message, plate);
            return;
        }

        LumoraLogger.Log($"LinkImporter: {FileNames.FormatBytes(done)} from {host} as {sort.Kind}");
        world.RunSynchronously(() =>
        {
            ModelImportIndicator.Dismiss(plate);
            if (world.IsDestroyed)
            {
                Discard(folder);
                return;
            }
            UniversalImporter.Import(sort.Kind, new[] { target }, world, position, rotation);
        });
    }

    private static void SpawnCard(Uri url, string? title, World world, float3 position, floatQ rotation)
    {
        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed)
                return;
            if (ImportDialog.SpawnRefusal(world) is { } refusal)
            {
                ToolNotice.Say(world, NotFetched.Resolve(), refusal);
                return;
            }
            UniversalImporter.SpawnLinkCard(world, url, title, position, rotation);
        });
    }

    private static void Tell(World world, string reason)
    {
        world.RunSynchronously(() => ToolNotice.Say(world, NotFetched.Resolve(), reason));
    }

    private static void Discard(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
