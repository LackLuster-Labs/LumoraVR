// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarPad : Component
{
    public readonly Sync<string> Path;

    // four ways up right down left, each 0..1, how far the dot sits that way. otherwise two axes, horizontal and
    // vertical, each -1..1
    public readonly Sync<bool> FourWay;

    // what the dot sets, horizontal then vertical or up right down left. a value a dial also turns is that dial's
    // own field so both show one value, and a way with nothing behind it keeps the dot from going that way -xlinka
    public readonly SyncRefList<IField<float>> Ways;

    public readonly Sync<string> UpLabel;
    public readonly Sync<string> RightLabel;
    public readonly Sync<string> DownLabel;
    public readonly Sync<string> LeftLabel;

    public readonly Sync<float2> Default;

    public readonly Sync<bool> Saved;

    public readonly AssetRef<TextureAsset> Icon;

    // true while this control's pad is up, for an animator that reads a control being held open
    public readonly Sync<bool> Open;

    public AvatarPad()
    {
        Path = new Sync<string>(this, "");
        FourWay = new Sync<bool>(this, false);
        Ways = new SyncRefList<IField<float>>();
        UpLabel = new Sync<string>(this, "");
        RightLabel = new Sync<string>(this, "");
        DownLabel = new Sync<string>(this, "");
        LeftLabel = new Sync<string>(this, "");
        Default = new Sync<float2>(this, float2.Zero);
        Saved = new Sync<bool>(this, true);
        Icon = new AssetRef<TextureAsset>(this);
        Open = new Sync<bool>(this, false);
    }

    public override void Load(Persistence.DataTreeNode node, Persistence.LoadControl control)
    {
        base.Load(node, control);
        Open.Value = false;
        // its own values come back after this, so the reset waits for the whole load
        if (!Saved.Value)
            control.OnLoaded(() => { if (!IsDestroyed) ResetOwn(); });
    }

    public string Label => AvatarToggle.LabelOf(Path.Value, Slot);

    public string[] Folders => AvatarToggle.FoldersOf(Path.Value);

    public string[] Labels => new[] { UpLabel.Value ?? "", RightLabel.Value ?? "", DownLabel.Value ?? "", LeftLabel.Value ?? "" };

    private IField<float>? WayField(int way)
        => way < Ways.Count && Ways[way] is { IsDestroyed: false } field ? field : null;

    private bool Has(int way) => WayField(way) != null;

    private float Read(int way) => WayField(way)?.Value is float value && float.IsFinite(value) ? value : 0f;

    public float2 Min => FourWay.Value
        ? new float2(Has(3) ? -1f : 0f, Has(2) ? -1f : 0f)
        : new float2(Has(0) ? -1f : 0f, Has(1) ? -1f : 0f);

    public float2 Max => FourWay.Value
        ? new float2(Has(1) ? 1f : 0f, Has(0) ? 1f : 0f)
        : new float2(Has(0) ? 1f : 0f, Has(1) ? 1f : 0f);

    // where the dot is, read back from what it set since something else might have moved a value
    public float2 Position
    {
        get
        {
            float2 at = FourWay.Value
                ? new float2(Clamp01(Read(1)) - Clamp01(Read(3)), Clamp01(Read(0)) - Clamp01(Read(2)))
                : new float2(Read(0), Read(1));
            return Clamp(at);
        }
    }

    public void Set(float2 at)
    {
        at = Clamp(at);
        if (FourWay.Value)
        {
            for (int way = 0; way < 4; way++)
                Write(way, Reach(at, way));
            return;
        }
        Write(0, at.x);
        Write(1, at.y);
    }

    // a value a dial also turns resets with that dial
    private void ResetOwn()
    {
        var at = Clamp(Default.Value);
        int ways = FourWay.Value ? 4 : 2;
        for (int way = 0; way < ways; way++)
        {
            if (Owns(WayField(way)))
                Write(way, FourWay.Value ? Reach(at, way) : way == 0 ? at.x : at.y);
        }
    }

    // up, right, down, left
    private static float Reach(in float2 at, int way) => way switch
    {
        0 => System.MathF.Max(0f, at.y),
        1 => System.MathF.Max(0f, at.x),
        2 => System.MathF.Max(0f, -at.y),
        _ => System.MathF.Max(0f, -at.x),
    };

    private bool Owns(IField<float>? field) => field is SyncElement { Parent: ValueHolder<float> holder } && ReferenceEquals(holder.Slot, Slot);

    private void Write(int way, float value)
    {
        if (WayField(way) is not { IsDriven: false } field || field.Value == value)
            return;
        field.Value = value;
    }

    private float2 Clamp(in float2 at)
    {
        var min = Min;
        var max = Max;
        float x = float.IsFinite(at.x) ? at.x : 0f;
        float y = float.IsFinite(at.y) ? at.y : 0f;
        return new float2(System.Math.Clamp(x, min.x, max.x), System.Math.Clamp(y, min.y, max.y));
    }

    private static float Clamp01(float value) => System.Math.Clamp(value, 0f, 1f);
}
