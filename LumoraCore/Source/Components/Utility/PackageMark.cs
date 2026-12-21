// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// says a thing came out of somebody's locked package. whoever opened it wears, edits and saves it as their own, only
// packaging it up again stays with the maker, see PackageRights
// a sticker, not a wall. somebody rebuilding the thing piece by piece leaves it behind -xlinka
[ComponentCategory("Hidden")]
[SingleInstancePerSlot]
public sealed class PackageMark : Component
{
    [HideInInspector] public readonly Sync<string> MakerName = new();

    // LAST, once it lands nobody but the maker writes or removes the mark, see PackageMarkRule
    [HideInInspector] public readonly Sync<string> Maker = new();

    public bool IsMadeBy(string? account)
        => !string.IsNullOrEmpty(account) && string.Equals(account, Maker.Value, System.StringComparison.Ordinal);

    public override void OnAwake()
    {
        base.OnAwake();
        Enabled.MarkNonDrivable();
        MakerName.MarkNonDrivable();
        Maker.MarkNonDrivable();
    }

    internal void Write(string maker, string makerName)
    {
        MakerName.Value = makerName;
        Maker.Value = maker;
    }
}
