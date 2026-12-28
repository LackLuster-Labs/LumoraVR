// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// on a sealed thing only the seal's owner can edit or remove this, ItemInfoRule enforces it
// keep every field before Mature a plain Sync, MatureBatch finds Mature in a raw batch by a fixed id count -xlinka
[ComponentCategory("Utility")]
[SingleInstancePerSlot]
public sealed class ItemInfo : Component
{
    public const int MaxCredits = 4000;
    public const int MaxLicenceText = 500;

    public readonly Sync<bool> Mature = new();
    public readonly Sync<bool> MadeWithAi = new();
    public readonly Sync<string> Credits = new();
    public readonly Sync<ItemLicence> Licence = new();
    public readonly Sync<string> LicenceText = new();

    private static readonly Func<string, IField<string>, string> CutCredits = (text, _) => Cut(text, MaxCredits);
    private static readonly Func<string, IField<string>, string> CutLicenceText = (text, _) => Cut(text, MaxLicenceText);

    private ulong _madeIn = ulong.MaxValue;

    // true in the update this was made in. a copy fills its fields after the seal above it already exists, ItemInfoRule
    // lets those writes through or a copy by anyone but the owner would lose its credits and 18+ mark
    internal bool IsBeingMade => World is { } world && world.Time.UpdateIndex == _madeIn;

    public override void OnAwake()
    {
        base.OnAwake();
        _madeIn = World?.Time.UpdateIndex ?? ulong.MaxValue;
        Networking.Sync.MatureBatch.Confirm(this);
        // a drive could switch a mark off for everyone looking without touching what's saved
        Enabled.MarkNonDrivable();
        Mature.MarkNonDrivable();
        MadeWithAi.MarkNonDrivable();
        Credits.MarkNonDrivable();
        Licence.MarkNonDrivable();
        LicenceText.MarkNonDrivable();
        Credits.LocalFilter = CutCredits;
        LicenceText.LocalFilter = CutLicenceText;
    }

    // never splits an emoji's surrogate pair at the cut
    public static string Cut(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        if (text.Length <= max)
            return text;
        int at = max;
        if (at > 0 && char.IsHighSurrogate(text[at - 1]))
            at--;
        return text.Substring(0, at);
    }
}
