// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Media;
using Lumora.Script;

namespace Lumora.Core.Components.Media;

// only CheckingUser destroys or authority after that user leaves otherwise the bloody countdowns race
// only count a live stopped playable an unresolved ref while joining is not finished - xlinka
[ComponentCategory("Media")]
public sealed class StoppedPlayableCleaner : Component
{
    public readonly SyncRef<Component> Playable;

    // seconds stopped before the slot is destroyed, 0 destroys on the first stopped frame
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> GracePeriod;

    public readonly SyncRef<User> CheckingUser;

    private float _stoppedFor;

    public IPlayable? Target => Playable.Target as IPlayable;

    public StoppedPlayableCleaner()
    {
        Playable = new SyncRef<Component>(this);
        GracePeriod = new Sync<float>(this, 5f);
        CheckingUser = new SyncRef<User>(this);
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var local = World?.LocalUser;
        if (local != null)
            CheckingUser.Target = local;
    }

    private bool IsMine
    {
        get
        {
            var world = World;
            if (world == null)
                return false;
            var checker = CheckingUser.Target;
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
        if (_stoppedFor >= GracePeriod.Value)
        {
            Slot.Destroy();
        }
    }
}
