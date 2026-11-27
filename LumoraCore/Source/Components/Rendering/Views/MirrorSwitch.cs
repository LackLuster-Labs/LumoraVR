// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// local overrides leave saved and replicated mirror state untouched - xlinka
[ComponentCategory("Rendering")]
public sealed class MirrorSwitch : Component
{
    public readonly LocalShowDrive<bool> Active;
    // the mirror's own on, empty on a switch that holds a mirror further down
    public readonly LocalShowDrive<bool> MirrorOn;

    // this machine's own choice, none shows what the world came with
    private bool? _active, _on;
    private bool _activeRead, _onRead;

    public MirrorSwitch()
    {
        Active = new LocalShowDrive<bool>(this);
        MirrorOn = new LocalShowDrive<bool>(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Active.SetupValueSetHook((_, value) =>
        {
            _active = value;
            Show();
        });
        MirrorOn.SetupValueSetHook((_, value) =>
        {
            _on = value;
            Show();
        });
    }

    public override void OnStart()
    {
        base.OnStart();
        if (Active.ShouldApplyDefault)
            Active.DriveTarget(Slot.ActiveSelf);
        Show();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Show();
    }

    // a joiner's link comes through a frame or two after the switch starts, it shows the moment it does
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_activeRead || (!_onRead && MirrorOn.Target != null))
            Show();
    }

    public override void OnDestroy()
    {
        if (Active.IsLinkValid && _activeRead)
            Active.SetValue(Active.Stored);
        if (MirrorOn.IsLinkValid && _onRead)
            MirrorOn.SetValue(MirrorOn.Stored);
        base.OnDestroy();
    }

    private void Show()
    {
        if (IsDestroyed)
            return;
        Shown(Active, ref _activeRead, _active);
        Shown(MirrorOn, ref _onRead, _on);
    }

    // the field's own value is what the world came with, read once before anything shows over it
    private static void Shown(LocalShowDrive<bool> drive, ref bool read, bool? local)
    {
        if (!drive.IsLinkValid || drive.Target is not SyncField<bool> field)
            return;
        if (!read)
        {
            drive.Stored = field.Value;
            read = true;
        }
        bool shown = local ?? drive.Stored;
        if (field.Value != shown)
            drive.SetValue(shown);
    }
}
