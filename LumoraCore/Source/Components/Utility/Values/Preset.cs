// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

// IsActive requires every field to match the stored value. Updates are change-driven, with no frame loop.
[ComponentCategory("Utility/Values")]
public class Preset : ButtonAction
{
    public readonly SyncRefList<IPresetEntry> Entries;

    // computed on every machine from the fields
    public readonly Sync<bool> IsActive;

    private readonly FieldDrive<bool> _isActive;

    private ChangeFollow? _follow;

    public Preset()
    {
        Entries = new SyncRefList<IPresetEntry>(this);
        IsActive = new Sync<bool>(this, false);
        _isActive = new FieldDrive<bool>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        if (!ReferenceEquals(_isActive.Target, IsActive))
            _isActive.DriveTarget(IsActive);
        MarkChangeDirty();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        var follow = _follow ??= new ChangeFollow(this);
        follow.Begin();
        follow.AddList(Entries);
        bool active = true;
        foreach (var entry in Entries)
        {
            if (entry == null || entry.IsDestroyed)
                continue;
            entry.Follow(follow);
            if (entry.HasTarget && !entry.Matches)
                active = false;
        }
        follow.End();
        if (_isActive.IsLinkValid)
            _isActive.SetValue(active);
    }

    public override void OnDestroy()
    {
        _follow?.Clear();
        base.OnDestroy();
    }

    [SyncMethod]
    public void Apply()
    {
        foreach (var entry in Entries)
        {
            if (entry is { IsDestroyed: false, HasTarget: true })
                entry.Apply();
        }
    }

    [SyncMethod]
    public void Capture()
    {
        foreach (var entry in Entries)
        {
            if (entry is { IsDestroyed: false, HasTarget: true })
                entry.Capture();
        }
    }

    protected override void Pressed(User? actor) => Apply();
}
