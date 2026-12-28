// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core;

public enum InventoryRowState
{
    Pending,
    Syncing,
    Synced,
    Failed,
}

// persist pending saves locally so upload progress survives restart - xlinka
public sealed class InventoryRow
{
    // made here and reused as the service item id, so sending twice can only ever make one item
    public string Id = "";
    // only sent while this account is signed in
    public string Account = "";
    public string Name = "";
    // Avatar, Object or World
    public string Kind = "";
    public string Folder = Inventory.Root;
    // null = the account's own, else a group id or the account whose shared folder it went into
    public string? Owner;
    public string? Mode;
    // local database files for the saved tree and the picture
    public string LocalUri = "";
    public string? ThumbnailUri;
    public long Size;
    public DateTime SavedUtc;
    public InventoryRowState State;
    public int Attempts;
    public string? LastError;
    public DateTime NextAttemptUtc;
    // packed tree hash on the service, once uploaded
    public string? CloudHash;
    // parked, account storage full
    public bool OutOfSpace;
    // sent at least once, the service may have it even with no answer back
    public bool Sent;
    // service version this save was made over, null for a new item. a newer one there means another machine saved it
    // meanwhile and this save goes in beside it instead of over it
    public long? BaseVersion;
    // root marked 18+, read off the saved tree. null for worlds and rows saved before the flag
    public bool? Mature;

    // Held = an edit has it and the queue leaves it alone till done. Gone = deleted while something still held it
    // neither is persisted
    internal bool Held;
    internal bool Gone;

    public InventoryRow Clone() => (InventoryRow)MemberwiseClone();

    public bool IsWorld => string.Equals(Kind, Inventory.WorldKind, StringComparison.OrdinalIgnoreCase);

    // listing entry before the service has it. hashes are the local files' own, so a world's picture keeps the same
    // name once uploaded
    internal InventoryEntry ToEntry() => new(Id, Name, IsWorld ? InventoryEntryKind.World : InventoryEntryKind.Item, SavedUtc, Size, 0,
        IsWorld ? Mode ?? string.Empty : Kind, KeyOf(LocalUri), ThumbnailUri == null ? null : KeyOf(ThumbnailUri), Folder, null)
    {
        OwnerId = Owner,
        Mature = Mature == true,
    };

    // null is the account's own inventory on either side
    internal bool GoesTo(string? ownerId)
        => string.IsNullOrEmpty(Owner) ? string.IsNullOrEmpty(ownerId) || ownerId == Account : string.Equals(Owner, ownerId, StringComparison.Ordinal);

    private static string KeyOf(string localUri)
    {
        int slash = localUri.StartsWith("local://", StringComparison.Ordinal) ? localUri.IndexOf('/', 8) : -1;
        return slash < 0 ? localUri : localUri.Substring(slash + 1);
    }

    internal Dictionary<string, string> ToFields()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["account"] = Account,
            ["name"] = Name,
            ["kind"] = Kind,
            ["folder"] = Folder,
            ["local"] = LocalUri,
            ["size"] = Size.ToString(CultureInfo.InvariantCulture),
            ["saved"] = SavedUtc.ToString("o", CultureInfo.InvariantCulture),
            ["state"] = State.ToString(),
            ["attempts"] = Attempts.ToString(CultureInfo.InvariantCulture),
            ["next"] = NextAttemptUtc.ToString("o", CultureInfo.InvariantCulture),
            ["full"] = OutOfSpace ? "1" : "0",
            ["sent"] = Sent ? "1" : "0",
        };
        if (Mode != null)
            fields["mode"] = Mode;
        if (!string.IsNullOrEmpty(Owner))
            fields["owner"] = Owner!;
        if (ThumbnailUri != null)
            fields["thumbnail"] = ThumbnailUri;
        if (LastError != null)
            fields["error"] = LastError;
        if (CloudHash != null)
            fields["cloud"] = CloudHash;
        if (BaseVersion is long based)
            fields["base"] = based.ToString(CultureInfo.InvariantCulture);
        if (Mature is bool mature)
            fields["mature"] = mature ? "1" : "0";
        return fields;
    }

    internal static InventoryRow? FromFields(string id, IReadOnlyDictionary<string, string> fields)
    {
        string Text(string key) => fields.TryGetValue(key, out var value) ? value : string.Empty;
        string? Maybe(string key) => fields.TryGetValue(key, out var value) ? value : null;
        DateTime When(string key) => DateTime.TryParse(Text(key), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            ? at.ToUniversalTime() : DateTime.MinValue;

        var row = new InventoryRow
        {
            Id = id,
            Account = Text("account"),
            // saves from older builds may carry markup or a slash the service refuses
            Name = Inventory.CleanName(Text("name")),
            Kind = Text("kind"),
            Folder = string.IsNullOrEmpty(Text("folder")) ? Inventory.Root : Text("folder"),
            Owner = Maybe("owner"),
            Mode = Maybe("mode"),
            LocalUri = Text("local"),
            ThumbnailUri = Maybe("thumbnail"),
            Size = long.TryParse(Text("size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ? size : 0,
            SavedUtc = When("saved"),
            State = Enum.TryParse(Text("state"), out InventoryRowState state) ? state : InventoryRowState.Pending,
            Attempts = int.TryParse(Text("attempts"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var attempts) ? attempts : 0,
            LastError = Maybe("error"),
            NextAttemptUtc = When("next"),
            CloudHash = Maybe("cloud"),
            OutOfSpace = Text("full") == "1",
            Sent = Text("sent") == "1",
            BaseVersion = long.TryParse(Text("base"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var based) && based > 0 ? based : null,
            Mature = Maybe("mature") switch { "1" => true, "0" => false, _ => null },
        };
        return string.IsNullOrEmpty(row.Id) || string.IsNullOrEmpty(row.LocalUri) || string.IsNullOrEmpty(row.Account) ? null : row;
    }
}
