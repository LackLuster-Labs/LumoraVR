// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Assets;
using Helio.UI;

namespace Lumora.Core.Components.Avatar;

// momentary = on for a moment at least so a quick tap reaches every reader -xlinka
[ComponentCategory("Users/Avatar")]
public class AvatarToggle : Component
{
    public const float MomentaryMinimum = 0.3f;

    public readonly Sync<string> Path;

    public readonly Sync<bool> State;

    public readonly Sync<string> ExclusiveGroup;

    public readonly Sync<bool> Momentary;

    public readonly Sync<bool> Default;

    public readonly Sync<bool> Saved;

    public readonly AssetRef<TextureAsset> Icon;

    // same switch shown again on another page of the menu, this one shows and sets that ones state -xlinka
    public readonly SyncRef<AvatarToggle> Shares;

    public AvatarToggle Holder => Shares.Target is { IsDestroyed: false } other && !ReferenceEquals(other, this) ? other : this;

    private Button? _heldBy;
    private double _pressedAt;
    private bool _releasing;

    public AvatarToggle()
    {
        Path = new Sync<string>(this, "");
        State = new Sync<bool>(this, false);
        ExclusiveGroup = new Sync<string>(this, "");
        Momentary = new Sync<bool>(this, false);
        Default = new Sync<bool>(this, false);
        Saved = new Sync<bool>(this, true);
        Icon = new AssetRef<TextureAsset>(this);
        Shares = new SyncRef<AvatarToggle>(this);
    }

    public override void Load(Persistence.DataTreeNode node, Persistence.LoadControl control)
    {
        base.Load(node, control);
        if (!Saved.Value)
            State.Value = Default.Value;
    }

    public string Label => LabelOf(Path.Value, Slot);

    public string[] Folders => FoldersOf(Path.Value);

    // last menu path segment, or the slot name when the path has none
    public static string LabelOf(string? path, Slot? slot)
    {
        path ??= "";
        int slash = path.LastIndexOf('/');
        var label = slash >= 0 ? path[(slash + 1)..] : path;
        return label.Length > 0 ? label : slot?.SlotName.Value ?? "";
    }

    // outermost first
    public static string[] FoldersOf(string? path)
    {
        path ??= "";
        int slash = path.LastIndexOf('/');
        return slash > 0 ? path[..slash].Split('/', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
    }

    public void Set(bool on)
    {
        if (Holder is var holder && !ReferenceEquals(holder, this))
        {
            holder.Set(on);
            return;
        }
        State.Value = on;
        var group = ExclusiveGroup.Value;
        if (!on || string.IsNullOrEmpty(group))
            return;
        var form = OwnParts.Above<AvatarForm>(Slot);
        var scope = form?.Slot ?? Slot?.Parent;
        if (scope == null)
            return;
        foreach (var other in OwnParts.Components<AvatarToggle>(scope))
        {
            if (!ReferenceEquals(other, this) && other.ExclusiveGroup.Value == group && other.State.Value && BelongsTo(other, form))
                other.State.Value = false;
        }
    }

    // a control is the nearest avatars, never past a body. a seat in this avatar hangs a whole other user root under
    // it, that avatar and its menu included -xlinka
    public static bool BelongsTo(Component control, AvatarForm? form)
        => ReferenceEquals(OwnParts.Above<AvatarForm>(control.Slot), form);

    public void Press(Button? by)
    {
        if (Holder is var holder && !ReferenceEquals(holder, this))
        {
            holder.Press(by);
            return;
        }
        Set(true);
        _heldBy = by;
        _pressedAt = World?.Time.TotalTime ?? 0;
        if (_releasing)
            return;
        _releasing = true;
        StartTask(async () =>
        {
            try
            {
                while (!IsDestroyed)
                {
                    await WorldContext.NextUpdate();
                    bool held = _heldBy is { IsDestroyed: false } button && button.IsPressed.Value;
                    if (!held && (World?.Time.TotalTime ?? 0) - _pressedAt >= MomentaryMinimum)
                        break;
                }
                if (!IsDestroyed)
                    State.Value = false;
            }
            finally
            {
                _releasing = false;
                _heldBy = null;
            }
        });
    }
}
