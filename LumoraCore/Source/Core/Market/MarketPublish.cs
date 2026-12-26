// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Lumora.Core.Localization;
using Lumora.Core.Packages;
using Lumora.Core.Security;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// putting something of your own on the Market. the thing in the world stays as it is: a copy of it is saved with every
// protection taken off and, when locked, one seal for the listing put on its root, and that copy is what the listing
// hands out. the gate is the package one, every part has to be the publisher's own -xlinka
public static class MarketPublish
{
    public const string FolderName = "Market";
    // a big avatar on a slow line takes a while to go up
    private static readonly TimeSpan UploadPatience = TimeSpan.FromMinutes(15);

    // world thread. empty = it may go up from here, the service still checks the store, the email and the item
    public static LocaleText RefusedHere(Slot? slot, MarketPublishDraft draft)
    {
        if (slot == null || slot.IsDestroyed || slot.World == null)
            return MarketCoreLocale.NothingThere;
        if (string.IsNullOrEmpty(SealCloud.SignedInAccount))
            return MarketCoreLocale.SignIn;
        if (AccountEmail.SavesHeld || (AccountEmail.Known && !AccountEmail.Verified))
            return MarketCoreLocale.Verify;
        if (!draft.Rights)
            return MarketCoreLocale.Rights;
        if (!MarketKinds.IsKind(draft.Kind))
            return MarketCoreLocale.Kind;
        var verdict = PackageRights.Judge(slot, out var reason);
        if (verdict == SealVerdict.Pending)
            return MarketCoreLocale.StillChecking;
        if (verdict == SealVerdict.Refused)
            return reason != null ? LocaleText.Plain(reason) : MarketCoreLocale.NotYours;
        return default;
    }

    // ui = the world of the screen asking, every report comes on its update. call from any thread
    public static void Start(World ui, Slot slot, MarketPublishDraft draft, Action<MarketPublishReport> tell)
    {
        void Say(MarketPublishStep step, LocaleText words, MarketDetail? listing = null)
            => ui.RunSynchronously(() => tell(new MarketPublishReport(step, words, listing)));
        var world = slot?.World;
        if (slot == null || world == null || world.IsDestroyed)
        {
            Say(MarketPublishStep.Refused, MarketCoreLocale.NothingThere);
            return;
        }
        world.RunSynchronously(() =>
        {
            var refused = RefusedHere(slot, draft);
            if (!refused.IsEmpty)
            {
                Say(MarketPublishStep.Refused, refused);
                return;
            }
            Say(MarketPublishStep.Checking, MarketCoreLocale.Checking);
            _ = Task.Run(async () =>
            {
                try
                {
                    await RunAsync(world, slot, draft, Say).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"Market: publishing '{draft.Name}' failed: {ex}");
                    Say(MarketPublishStep.Refused, MarketCoreLocale.Failed(ex.Message));
                }
            });
        });
    }

    private static async Task RunAsync(World world, Slot slot, MarketPublishDraft draft, Action<MarketPublishStep, LocaleText, MarketDetail?> say)
    {
        void Refuse(LocaleText why) => say(MarketPublishStep.Refused, why, null);
        var client = Engine.Current?.CDNClient;
        var routes = SealCloud.Routes;
        var account = SealCloud.SignedInAccount;
        if (client == null || routes == null || string.IsNullOrEmpty(account))
        {
            Refuse(MarketCoreLocale.SignIn);
            return;
        }

        string listingId;
        if (draft.ListingId != null)
            listingId = draft.ListingId;
        else
        {
            var reserved = await client.ReserveMarketListing().ConfigureAwait(false);
            if (reserved is not { Success: true, Data: { } reservation })
            {
                Refuse(MarketCoreLocale.Refusal(reserved));
                return;
            }
            listingId = reservation.Id;
        }
        string? hex = listingId.StartsWith(MarketLimits.ListingPrefix, StringComparison.Ordinal) ? listingId[MarketLimits.ListingPrefix.Length..] : null;
        if (MarketLicences.ListingOf(hex) == null)
        {
            LumoraLogger.Warn($"Market: '{listingId}' isn't a listing id a seal can carry");
            Refuse(MarketCoreLocale.NotSealed);
            return;
        }

        SealGrant? grant = null;
        if (draft.Locked)
        {
            say(MarketPublishStep.Sealing, MarketCoreLocale.Sealing, null);
            int rules = ProtectionRules.All | ProtectionRules.Licensed | (draft.PartsAllowed ? ProtectionRules.AddParts : 0);
            var signed = await routes.RequestSeal(hex!, rules).ConfigureAwait(false);
            if (signed is not { Success: true, Data: { } made } || made.OwnerId != account || made.ItemId != hex || made.Rules != rules)
            {
                LumoraLogger.Warn($"Market: no seal for {listingId} ({(int)signed.Status}): {signed.Message}");
                Refuse(MarketCoreLocale.NotSealed);
                return;
            }
            grant = made;
        }

        var spin = draft.Spin;
        if (spin == null)
        {
            say(MarketPublishStep.Turning, MarketCoreLocale.Turning, null);
            spin = await MarketSpinCapture.CaptureAsync(slot).ConfigureAwait(false);
        }
        var card = await Photos.ItemThumbnail.CaptureAsync(slot).ConfigureAwait(false);

        say(MarketPublishStep.Saving, MarketCoreLocale.Saving, null);
        var packed = await OnWorld<Packed>(world, () =>
        {
            // looked at again, the thing could have changed hands while the pictures were taken
            var refused = RefusedHere(slot, draft);
            if (!refused.IsEmpty)
                return new Packed(null, refused, string.Empty, string.Empty);
            try
            {
                return new Packed(Inventory.PackItem(slot), default, Inventory.CleanName(draft.Name, Inventory.CleanName(slot.Name)),
                    Inventory.ItemKindOf(slot));
            }
            catch (UnauthorizedAccessException refusal)
            {
                return new Packed(null, LocaleText.Plain(refusal.Message), string.Empty, string.Empty);
            }
        }).ConfigureAwait(false);
        if (packed.Tree is not { } tree)
        {
            Refuse(packed.Why.IsEmpty ? MarketCoreLocale.NothingThere : packed.Why);
            return;
        }
        string label = packed.Label, kind = packed.Kind;
        // a copy that is all the publisher's own, every old protection, marker and mark goes, then the listing's seal
        SealTree.TakeOff(tree);
        if (grant != null && !SealTree.PutOn(tree, grant))
        {
            Refuse(MarketCoreLocale.NotSealed);
            return;
        }
        var folder = await Inventory.TopFolderAsync(FolderName).ConfigureAwait(false) ?? Inventory.Root;
        var saved = await InventorySync.SaveAsync(tree, Inventory.ItemExtension, label, kind, new InventoryPlace(null, folder, string.Empty), card, null)
            .ConfigureAwait(false);
        if (!saved.Ok || string.IsNullOrEmpty(saved.ItemId))
        {
            Refuse(LocaleText.Plain(saved.Message));
            return;
        }

        say(MarketPublishStep.Uploading, MarketCoreLocale.Uploading, null);
        var uploaded = await UploadedAsync(client, account!, saved.ItemId!).ConfigureAwait(false);
        if (!uploaded.IsEmpty)
        {
            Refuse(uploaded);
            return;
        }
        string? spinHash = null;
        if (spin != null)
        {
            string hash = Convert.ToHexString(SHA256.HashData(spin.Bytes)).ToLowerInvariant();
            var sent = await client.UploadContent(spin.Bytes, hash, spin.Extension, MimeTypes.FromExtension(spin.Extension)).ConfigureAwait(false);
            if (sent.Success)
                spinHash = hash;
            else
                LumoraLogger.Warn($"Market: the spin of '{label}' didn't upload ({(int)sent.Status}): {sent.Message}");
        }

        say(MarketPublishStep.Listing, MarketCoreLocale.Listing, null);
        var answer = draft.ListingId == null
            ? await client.CreateMarketListing(new MarketListingDraft
            {
                Id = listingId,
                ItemId = saved.ItemId!,
                Kind = draft.Kind,
                Name = label,
                Description = draft.Description,
                Tags = new System.Collections.Generic.List<string>(draft.Tags),
                Mature = draft.Mature,
                Lock = draft.Locked ? MarketLock.Locked : MarketLock.Open,
                PartsAllowed = draft.PartsAllowed || !draft.Locked,
                Price = draft.Price,
                TrialDays = draft.TrialDays,
                Visibility = draft.Visibility,
                PictureHash = draft.PictureHash,
                SpinHash = spinHash,
                SpinFrames = spinHash != null ? spin!.Frames : 0,
                Rights = draft.Rights,
            }).ConfigureAwait(false)
            : await client.UpdateMarketListing(listingId, new MarketVersionDraft
            {
                ItemId = saved.ItemId!,
                Lock = draft.Locked ? MarketLock.Locked : MarketLock.Open,
                PartsAllowed = draft.PartsAllowed || !draft.Locked,
                PictureHash = draft.PictureHash,
                SpinHash = spinHash,
                SpinFrames = spinHash != null ? spin!.Frames : null,
            }).ConfigureAwait(false);
        if (answer is not { Success: true, Data: { } listing })
        {
            LumoraLogger.Log($"Market: listing {listingId} refused ({(int)answer.Status} {answer.Error}): {answer.Message}");
            Refuse(MarketCoreLocale.Refusal(answer));
            return;
        }
        LumoraLogger.Log($"Market: '{label}' {(draft.ListingId == null ? "published" : "updated")} as {listingId} version {listing.Version}, item {saved.ItemId}");
        say(MarketPublishStep.Done, draft.ListingId == null ? MarketCoreLocale.Published(label) : MarketCoreLocale.Updated(label), listing);
    }

    // the listing names a saved item, so it waits for the upload. empty = it's on the service
    private static async Task<LocaleText> UploadedAsync(LumoraClient client, string account, string itemId)
    {
        var until = DateTime.UtcNow + UploadPatience;
        while (true)
        {
            var row = InventorySync.Find(itemId);
            if (row == null)
            {
                // the queue forgets a row once a listing shows it, so ask the service
                var there = await client.GetInventoryItem(account, itemId).ConfigureAwait(false);
                if (there.Success)
                    return default;
            }
            else if (row.State == InventoryRowState.Synced)
                return default;
            else if (row.State == InventoryRowState.Failed)
                return LocaleText.Plain(row.LastError ?? MarketCoreLocale.UploadFailed.Resolve());
            else if (row.OutOfSpace)
                return LocaleText.Plain(row.LastError ?? MarketCoreLocale.UploadFailed.Resolve());
            if (DateTime.UtcNow >= until)
                return MarketCoreLocale.UploadFailed;
            await Task.Delay(1000).ConfigureAwait(false);
        }
    }

    private readonly record struct Packed(Persistence.DataTreeDictionary? Tree, LocaleText Why, string Label, string Kind);

    private static Task<T> OnWorld<T>(World world, Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        world.RunSynchronously(() =>
        {
            try
            {
                done.TrySetResult(work());
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        return done.Task;
    }
}
