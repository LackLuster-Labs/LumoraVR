// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Media;

[ComponentCategory("Media")]
public sealed class VideoPlayerPart : Component
{
    public readonly SyncRef<VideoPlayer> Owner;
    public readonly Sync<VideoPlayerPartKind> Kind;

    // only set when it hid itself because the player went away, so manual switch-offs stay off
    // per machine through a local drive so a viewer who cant edit the part hides it too and nothing gets sent -xlinka
    private bool _hiddenForOwner;
    private LocalDriveSet? _shown;

    public VideoPlayerPart()
    {
        Owner = new SyncRef<VideoPlayer>(this);
        Kind = new Sync<VideoPlayerPartKind>(this, VideoPlayerPartKind.Chat);
    }

    public VideoPlayer? Player => Owner.Target is { IsDestroyed: false } player ? player : null;

    // still a child of the player, which places it beside the screen on resize
    public bool Docked => Player is { } player && Slot is { IsDestroyed: false } slot && ReferenceEquals(slot.Parent, player.Slot);

    // a duplicated or pasted copy still names the player but isn't tracked
    public bool Tracked => Player is { } player && player.Tracks(this);

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        control.OnLoaded(DropIfStranded);
    }

    // saved hidden with its player put away and not saved, nothing would ever show it again so drop it
    private void DropIfStranded()
    {
        if (World is not { IsAuthority: true } || Owner.RawTarget != null || Slot is not { IsDestroyed: false } slot || slot.ActiveSelf.Value)
            return;
        try { slot.Destroy(); }
        catch (UnauthorizedAccessException) { }
    }

    internal void ShowForOwner()
    {
        if (!_hiddenForOwner || Slot is not { IsDestroyed: false } slot)
            return;
        _hiddenForOwner = false;
        _shown?.Release(slot.ActiveSelf, true);
    }

    public override void OnDestroy()
    {
        _shown?.Dispose();
        _shown = null;
        base.OnDestroy();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (Slot is not { IsDestroyed: false } slot || World == null)
            return;

        // player deleted, the part goes too. one that never had a player, saved alone or respawned, stays since it
        // works alone and its close button removes it
        var raw = Owner.RawTarget;
        if (raw != null && raw.IsDestroyed)
        {
            if (World.IsAuthority)
            {
                try { slot.Destroy(); }
                catch (UnauthorizedAccessException) { }
            }
            return;
        }

        var player = Player;
        if (player == null)
            return;

        if (!player.Tracks(this))
        {
            if (World.IsAuthority)
            {
                try { Owner.Target = null!; }
                catch (UnauthorizedAccessException) { }
            }
            return;
        }
        if (Docked)
            return;

        // carried off so the players slot going inactive doesnt reach it, follow by hand
        // player turns it back on from its own update once its active again
        bool ownerLive = player.Slot is { IsDestroyed: false } playerSlot && playerSlot.IsActive;
        if (!ownerLive && !_hiddenForOwner && slot.ActiveSelf.Value)
        {
            _hiddenForOwner = true;
            (_shown ??= new LocalDriveSet(this)).Set(slot.ActiveSelf, false);
        }
    }
}
