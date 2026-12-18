// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Networking;

namespace Lumora.Core.Assets;

// open cached files through the decrypting stream so long clips do not need a full memory copy - xlinka
internal static class AudioClipFiles
{
    public sealed class Opened
    {
        public Opened(Stream stream, Func<Task<Stream?>> reopen)
        {
            Stream = stream;
            Reopen = reopen;
        }

        public Stream Stream { get; }
        public Func<Task<Stream?>> Reopen { get; }
    }

    // null when nothing arrived
    public static async Task<Opened?> OpenAsync(AssetManager manager, Uri url)
    {
        var engine = Engine.Current;
        string address = url.OriginalString;

        if (url.IsAbsoluteUri && url.Scheme == "local" && engine?.LocalDB is { } db)
        {
            // a joiner's copy comes over the session into the store first, sealed like everything else there
            if (!await AssetFetcher.EnsureLocalAsync(address).ConfigureAwait(false))
                return null;
            var held = db.OpenRead(address);
            return held == null ? null : new Opened(held, () => Task.FromResult(db.OpenRead(address)));
        }

        if (url.IsAbsoluteUri && url.IsFile && !AssetFiles.IsNetworkPath(url))
        {
            string path = url.LocalPath;
            if (File.Exists(path))
                return new Opened(AssetFiles.Open(path), () => Task.FromResult<Stream?>(File.Exists(path) ? AssetFiles.Open(path) : null));
        }
        else if (url.IsAbsoluteUri && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps) && engine?.ContentCache is { } cache)
        {
            var file = await cache.GetFile(url).ConfigureAwait(false);
            if (file == null)
                return null;
            // a trim can delete an unopened cache file, so later readers ask the cache again, dont hang onto the bloody path - xlinka
            return new Opened(AssetFiles.Open(file), async () =>
            {
                var again = await cache.GetFile(url).ConfigureAwait(false);
                return again == null ? null : AssetFiles.Open(again);
            });
        }

        var bytes = await manager.RequestGather(url).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
            return null;
        return new Opened(new MemoryStream(bytes, writable: false), () => Task.FromResult<Stream?>(new MemoryStream(bytes, writable: false)));
    }
}
