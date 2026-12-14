// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class MemberStateTint : Component
{
    public readonly SyncRef<IWorldElement> TargetMember;
    public readonly SyncRef<Text> Label;
    public readonly Sync<color> BaseColor;

    // optional value-widget color field, like a ref rows readout backing, on the same state
    public readonly SyncRef<IField<color>> StateTint;
    public readonly Sync<color> TintBaseColor;
    // a row with a box per lane, a vector, keeps the first box in StateTint and the rest here so every lane follows
    // the drive, not just the last one bound - xlinka
    public readonly SyncRefList<IField<color>> MoreTints = new();
    // the row's chip, magenta while driven and its kind colour otherwise, it went stale the same way - xlinka
    public readonly SyncRef<IField<color>> ChipTint = new();
    public readonly Sync<color> ChipBaseColor = new();

    private int _appliedState = -1; // 0 normal, 1 linked, 2 driven, 3 broken

    public MemberStateTint()
    {
        TargetMember = new SyncRef<IWorldElement>(this);
        Label = new SyncRef<Text>(this);
        BaseColor = new Sync<color>(this, InspectorUI.MutedColor);
        StateTint = new SyncRef<IField<color>>(this);
        TintBaseColor = new Sync<color>(this, InspectorUI.RowColor);
    }

    // the state comes off synced fields so every machine works out the same colour. the authority writes it like the
    // row text, see EditorRow.KeepDisplay. a guest writing it too gets every row of a host built panel refused
    public override void OnUpdate(float delta)
    {
        if (World is not { IsAuthority: true } world)
            return;
        var label = Label.Target;
        var tint = StateTint.Target;
        bool hasLabel = label != null && !label.IsDestroyed;
        bool hasTint = tint != null && !tint.IsDestroyed;
        if (!hasLabel && !hasTint)
            return;

        // broken = the MEMBER ITSELF is gone. a kind with no links like delegate or bag is normal and keeps its base color -xlinka
        var member = TargetMember.Target;
        int state;
        if (member == null || member.IsDestroyed)
            state = 3;
        else if (member is ILinkable linkable)
            state = linkable.IsDriven ? 2 : (linkable.IsLinked ? 1 : 0);
        else
            state = 0;

        // only write on transitions, a per-frame color write re-meshes the row chunk every bloody frame
        if (state == _appliedState)
            return;
        _appliedState = state;

        using var keep = world.DataModelPermissions?.EnterUiUpkeep(this);
        if (hasLabel)
            label!.Color.Value = StateColor(state, BaseColor.Value);
        // through ApplyStateTint never a raw write, Helio buttons DRIVE their backing tint from a StateTint
        // a direct write only lasts till the first hover
        if (hasTint)
            InspectorUI.ApplyStateTint(tint, StateColor(state, TintBaseColor.Value));
        foreach (var more in MoreTints)
            InspectorUI.ApplyStateTint(more, StateColor(state, TintBaseColor.Value));
        if (ChipTint.Target is { IsDestroyed: false } chip)
            InspectorUI.ApplyStateTint(chip, state == 2 ? InspectorUI.DrivenColor : ChipBaseColor.Value);
    }

    private static color StateColor(int state, in color baseColor) => state switch
    {
        3 => InspectorUI.BrokenColor,
        2 => InspectorUI.DrivenColor,
        1 => InspectorUI.LinkedColor,
        _ => baseColor,
    };
}
