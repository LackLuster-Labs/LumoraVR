// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Media;
using Lumora.Script;

namespace Lumora.Core.Components.Media;

// only Watcher destroys or authority after that user leaves otherwise the bloody countdowns race
// only count a live stopped playable an unresolved ref while joining is not finished - xlinka
[ComponentCategory("Media")]
public sealed class DiscardWhenStopped : Component
{
    [OldName("Playable")]
    public readonly SyncRef<Component> Player;

    // seconds stopped before the slot is destroyed, 0 destroys on the first stopped frame
    [Quantity(typeof(TimeKind))]
    [OldName("GracePeriod")]
    public readonly Sync<float> Delay;

    [OldName("CheckingUser")]
    public readonly SyncRef<User> Watcher;

    private float _stoppedFor;

    public IPlayable? Target => Player.Target as IPlayable;

    public DiscardWhenStopped()
    {
        Player = new SyncRef<Component>(this);
        Delay = new Sync<float>(this, 5f);
        Watcher = new SyncRef<User>(this);
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var local = World?.LocalUser;
        if (local != null)
            Watcher.Target = local;
    }

    private bool IsMine
    {
        get
        {
            var world = World;
            if (world == null)
                return false;
            var checker = Watcher.Target;
            if (checker != null && !checker.IsDestroyed)
                return ReferenceEquals(checker, world.LocalUser);
            return world.IsAuthority;
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (!IsMine)
            return;

        var target = Target;
        if (target == null)
        {
            _stoppedFor = 0f;
            return;
        }

        if (target.IsPlaying)
        {
            _stoppedFor = 0f;
            return;
        }

        _stoppedFor += delta;
        if (_stoppedFor >= Delay.Value)
        {
            Slot.Destroy();
        }
    }
}
