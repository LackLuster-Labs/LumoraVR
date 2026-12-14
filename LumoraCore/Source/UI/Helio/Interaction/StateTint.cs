// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio")]
public sealed class StateTint : Component
{
    public readonly SyncRef<PointerElement> Interaction;

    // the tinted field and its drive are one member, pointing this at a color field sets up the drive on every peer
    // and after a load
    // no separate local drive object to re-derive so the ref and the drive cant disagree about whats tinted -xlinka
    public readonly FieldDrive<color> Target;
    [OldName("TintColorMode")]
    public readonly Sync<TintBlend> Blend;
    [OldName("NormalColor")]
    public readonly Sync<color> RestColor;
    [OldName("HighlightColor")]
    public readonly Sync<color> HoverColor;
    [OldName("PressedColor")]
    public readonly Sync<color> PushedColor;
    public readonly Sync<color> DisabledColor;

    public StateTint()
    {
        Interaction = new SyncRef<PointerElement>(this);
        Target = new FieldDrive<color>(this);
        Blend = new Sync<TintBlend>(this, TintBlend.Default);
        RestColor = new Sync<color>(this, color.White);
        HoverColor = new Sync<color>(this, color.Lerp(color.White, color.Yellow, 0.2f));
        PushedColor = new Sync<color>(this, color.Lerp(color.White, new color(1f, 0.75f, 0f, 1f), 0.4f));
        DisabledColor = new Sync<color>(this, new color(0.65f));
    }

    public override void OnStart()
    {
        base.OnStart();
        // the maker fills it in, everyone else falls back to the slots element in Apply till the ref lands
        if (Interaction.Target == null && IsMintedHere)
        {
            Interaction.Target = Slot.GetComponent<PointerElement>();
        }
        Apply();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Apply();
    }

    public void SetColors(in color value)
    {
        RestColor.Value = value;

        var (h, s, v) = value.ToHSV();
        bool saturatePress = s >= 0.1f;
        float pressSaturation = saturatePress ? Clamp01(s + 0.2f) : s;

        if (v < 0.5f)
        {
            HoverColor.Value = color.FromHSV(h, s, Clamp01(v + 0.25f), value.a);
            PushedColor.Value = color.FromHSV(h, pressSaturation, Clamp01(v + 0.5f), value.a);
            DisabledColor.Value = new color(0.45f, value.a);
        }
        else
        {
            HoverColor.Value = color.FromHSV(h, s, Clamp01(v - 0.25f), value.a);
            PushedColor.Value = color.FromHSV(h, pressSaturation, Clamp01(v - 0.5f), value.a);
            DisabledColor.Value = new color(0.65f, value.a);
        }
    }

    public void Apply()
    {
        var interaction = Interaction.Target ?? Slot?.GetComponent<PointerElement>();
        if (interaction != null)
        {
            Apply(interaction);
        }
    }

    public void Apply(PointerElement interaction)
    {
        Target.SetValue(GetColor(interaction.CurrentInteractionState, interaction.BaseTint.Value));
    }

    private color GetColor(InteractionState state, in color baseColor)
    {
        var value = state switch
        {
            InteractionState.Disabled => DisabledColor.Value,
            InteractionState.Pressed => PushedColor.Value,
            InteractionState.Highlight => HoverColor.Value,
            _ => RestColor.Value,
        };

        return Blend.Value switch
        {
            TintBlend.Add => baseColor + value,
            TintBlend.Multiply => baseColor * value,
            TintBlend.Replace => value,
            _ => baseColor * value,
        };
    }

    private static float Clamp01(float value)
    {
        if (value < 0f) return 0f;
        if (value > 1f) return 1f;
        return value;
    }
}
