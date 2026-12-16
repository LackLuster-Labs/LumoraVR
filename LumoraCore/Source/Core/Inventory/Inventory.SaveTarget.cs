// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;

namespace Lumora.Core;

public static partial class Inventory
{
    private static readonly object OpenGate = new();
    private static InventoryPlace? _open;
    private static string? _openRefusal;
    private static string? _openAccount;

    public static void ShowingFolder(InventoryPlace place, string? refusal)
    {
        lock (OpenGate)
        {
            _open = place;
            _openRefusal = refusal;
            _openAccount = AccountNow;
        }
    }

    // signed-in account, known at sign in before the sync has its database
    private static string? AccountNow => InventorySync.Account ?? InventorySync.Service?.Account;

    public static InventoryPlace? OpenFolder
    {
        get
        {
            lock (OpenGate)
                return _openAccount != null && _openAccount == AccountNow ? _open : null;
        }
    }

    public static InventoryPlace SavePlace(out string? notice)
    {
        notice = null;
        InventoryPlace? open;
        string? refusal;
        lock (OpenGate)
        {
            bool current = _openAccount != null && _openAccount == AccountNow;
            open = current ? _open : null;
            refusal = current ? _openRefusal : null;
        }
        if (open == null)
            return InventoryPlace.OwnRoot;
        if (refusal == null)
            return open.Value;
        notice = $"{refusal} Saved to your inventory.";
        return InventoryPlace.OwnRoot;
    }

    public static string WentToOwn(string notice, string saveMessage)
        => saveMessage.EndsWith(SyncingTail, System.StringComparison.Ordinal)
            ? notice.TrimEnd('.') + SyncingTail
            : $"{notice} {saveMessage}";

    internal const string SyncingTail = ", syncing in the background.";

    public static string SavePlaceLabel()
    {
        var place = SavePlace(out _);
        if (place.IsRoot)
            return place.IsOwn ? InventoryPlace.OwnRoot.Name : place.OwnerName.Length > 0 ? place.OwnerName : place.Name;
        return place.Name;
    }

    public static Task<InventoryResult> SaveItemHereAsync(Slot slot, string? name)
    {
        var place = SavePlace(out var notice);
        return WithNotice(SaveItemAsync(slot, name, place), notice);
    }

    public static Task<InventoryResult> SaveWorldHereAsync(World world, string? name)
    {
        var place = SavePlace(out var notice);
        return WithNotice(SaveWorldAsync(world, name, place), notice);
    }

    public static Task<InventoryResult> KeepSentHereAsync(InventoryEntry sent)
    {
        var place = SavePlace(out var notice);
        return WithNotice(KeepSentAsync(sent, place), notice);
    }

    private static async Task<InventoryResult> WithNotice(Task<InventoryResult> save, string? notice)
    {
        var result = await save.ConfigureAwait(false);
        if (notice == null || !result.Ok)
            return result;
        return InventoryResult.Success(WentToOwn(notice, result.Message), result.ItemId);
    }
}
