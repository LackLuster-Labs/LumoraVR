// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
public class TimeCounter : Component
{
    // seconds counted per second, negative counts down
    public readonly Sync<float> Speed;

    public readonly Sync<double> Offset;

    public readonly Sync<double> Value;

    // the Speed that Offset was last computed for
    private readonly Sync<float> _countedSpeed;

    private readonly FieldDrive<double> _value;

    public TimeCounter()
    {
        Speed = new Sync<float>(this, 1f);
        Offset = new Sync<double>(this, 0d);
        Value = new Sync<double>(this, 0d);
        _countedSpeed = new Sync<float>(this, 1f);
        _value = new FieldDrive<double>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        if (_value.ShouldApplyDefault)
            _value.DriveTarget(Value);
    }

    public override void OnUpdate(float delta)
    {
        var world = World;
        if (world == null)
            return;

        double now = UtilityClock.Seconds(world);
        if (world.IsAuthority && Speed.Value != _countedSpeed.Value)
        {
            double count = Offset.Value + now * _countedSpeed.Value;
            _countedSpeed.Value = Speed.Value;
            Offset.Value = count - now * Speed.Value;
        }
        _value.SetValue(Offset.Value + now * _countedSpeed.Value);
    }
}
