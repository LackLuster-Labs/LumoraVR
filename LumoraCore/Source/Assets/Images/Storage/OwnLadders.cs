// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Core.Networking;

namespace Lumora.Core.Assets;

// build local variants one at a time after active loads and verify the base hash first
// failure leaves existing variant addresses intact - xlinka
internal static class OwnLadders
{
    private static readonly SemaphoreSlim One = new(1, 1);
    private const int LoadPatienceMs = 20000;

    public static long Built;
    public static double LastBuildMs;

    public static void Build(Uri own, IReadOnlyList<Uri> addresses, bool isNormalMap, bool mipmaps, Action<bool> done)
    {
        _ = Task.Run(async () =>
        {
            bool built = false;
            await One.WaitAsync().ConfigureAwait(false);
            try
            {
                var db = Engine.Current?.LocalDB;
                if (db == null)
                    return;
                await Task.WhenAny(TextureAsset.LoadsIdle, Task.Delay(LoadPatienceMs)).ConfigureAwait(false);
                string ownUri = own.OriginalString;
                var watch = Stopwatch.StartNew();
                foreach (var address in addresses)
                {
                    if (db.Exists(ownUri))
                        break;
                    if (address.OriginalString != ownUri)
                        await AssetFetcher.EnsureLocalAsync(address.OriginalString).ConfigureAwait(false);
                }
                if (!db.Exists(ownUri))
                    return;
                TextureVariantStore.BackgroundLadders[ownUri] = 0;
                try
                {
                    await TextureVariantStore.GenerateAsync(db, ownUri, isNormalMap, mipmaps).ConfigureAwait(false);
                }
                finally
                {
                    TextureVariantStore.BackgroundLadders.TryRemove(ownUri, out _);
                }
                built = TextureVariantStore.ListCachedVariants(db, ownUri).Count > 0;
                LastBuildMs = watch.Elapsed.TotalMilliseconds;
                if (built)
                    Interlocked.Increment(ref Built);
            }
            catch (Exception ex)
            {
                Logger.Warn($"OwnLadders: could not build {own}: {ex.Message}");
            }
            finally
            {
                One.Release();
                try { done(built); }
                catch (Exception ex) { Logger.Warn($"OwnLadders: moving onto {own} failed: {ex.Message}"); }
            }
        });
    }
}
