// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Components.Audio;

// Removal runs on authority, locally, or for this peer-created slot, subject to destruction permission.
// Failed loads time out after 3s; unknown lengths after 60s. Known playback length uses current speed plus 5s slack.
[ComponentCategory("Hidden")]
public sealed class OneShotSound : Component
{
    public const double UnknownLengthSeconds = 60.0;
    public const double SlackSeconds = 5.0;
    private const double GraceSeconds = 0.5;
    private const double LoadWaitSeconds = 3.0;

    private double _age;
    private double _finishedFor;
    private double _deadline = double.PositiveInfinity;
    private float _deadlineSpeed = float.NaN;
    // machine the gate refused stops asking, every frame meant 600 fucking errors a second in a full session
    private bool _refused;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var world = World;
        if (world == null || IsDestroyed || _refused || !Removes(world))
            return;
        _age += delta;
        if (Done(delta))
            Remove();
    }

    // sound a users graph played under their own body is theirs. host doesnt get to remove it, the machine that made
    // it does -xlinka
    private bool Removes(World world)
    {
        if (IsLocalElement || world.IsAuthority)
            return true;
        var me = world.LocalUser;
        var slot = Slot;
        return me != null && slot != null && slot.ReferenceID.GetUserByte() == me.ReferenceID.GetUserByte();
    }

    private bool Done(float delta)
    {
        var player = Slot?.GetComponent<AudioClipPlayer>();
        if (player == null || player.IsDestroyed || player.Clip.Target == null)
            return true;
        if (player.IsFinished)
        {
            _finishedFor += delta;
            return _finishedFor >= GraceSeconds;
        }
        if (Overstayed(player))
            return true;
        if (_age < LoadWaitSeconds || player.Clip.Target is not IUrlAssetProvider { IsLoadPending: false } || player.Clip.Asset != null)
            return false;
        if (player.LoadError is { } why)
            Logging.Logger.Warn($"One Shot: nothing played, the clip did not load: {why}");
        return true;
    }

    // deadline is set when the length is first known and again on a speed change, counted from where the clip is then
    private bool Overstayed(AudioClipPlayer player)
    {
        double length = player.ClipLength;
        float speed = player.Playback.Speed;
        if (length <= 0.0 || !double.IsFinite(length))
            return _age >= UnknownLengthSeconds;
        if (!float.IsFinite(speed) || speed <= 0f)
            return _age >= (double.IsFinite(_deadline) ? System.Math.Max(_deadline, UnknownLengthSeconds) : UnknownLengthSeconds);
        if (speed != _deadlineSpeed)
        {
            double at = System.Math.Clamp((double)player.Position, 0.0, length);
            _deadline = _age + (length - at) / speed + SlackSeconds;
            _deadlineSpeed = speed;
        }
        return _age >= _deadline;
    }

    private void Remove()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        try
        {
            using (World?.DataModelPermissions?.EnterAuthoredContentScope(this))
                slot.Destroy();
        }
        catch (System.UnauthorizedAccessException refused)
        {
            _refused = true;
            Logging.Logger.Debug($"One Shot: '{slot.Name.Value}' is not this machine's to take away ({refused.Message}); its maker removes it");
        }
    }
}
