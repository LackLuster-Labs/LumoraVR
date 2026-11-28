// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class ValueProxy : Component
{
    public readonly SyncVariant Value;

    // seconds an unheld card survives, one that never reached a hand
    private const float UnheldLifetime = 10f;

    private Grabbable? _grabbable;

    public bool IsCarried => _grabbable?.IsGrabbed == true;
    private float _idleTime;

    // the field a card pulled off a field's name came from, only on the machine that pulled it
    // a drive or field slot takes the field itself so the name still drives like it always did -xlinka
    internal IField? From { get; private set; }

    public ValueProxy()
    {
        Value = new SyncVariant();
    }

    public override void OnStart()
    {
        base.OnStart();
        BindRelease();
    }

    public override void OnDestroy()
    {
        if (_grabbable != null)
            _grabbable.OnLocalReleased -= OnReleased;
        base.OnDestroy();
    }

    private void BindRelease()
    {
        if (_grabbable != null) return;
        _grabbable = Slot.GetComponent<Grabbable>();
        if (_grabbable != null) _grabbable.OnLocalReleased += OnReleased;
    }

    private void OnReleased(IGrabbable released)
    {
        // a receiver under the hand takes the card in the same release, give it that update first
        World.RunInUpdates(1, () =>
        {
            if (!IsDestroyed && !Slot.IsDestroyed && _grabbable?.IsGrabbed != true)
                Slot.Destroy();
        });
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_grabbable?.IsGrabbed == true) { _idleTime = 0; return; }
        _idleTime += delta;
        if (World.IsAuthority && _idleTime >= UnheldLifetime)
            Slot.Destroy();
    }

    public bool TryGetValue(out object? value, out Type? type)
    {
        value = null;
        type = null;
        if (Value.AsGenericField() is not { } field)
            return false;
        type = field.ValueType;
        value = field.BoxedValue;
        return true;
    }

    // spent once a field takes the value, release from the hand first then destroy, see ReferenceProxy.Consume
    public void Consume(IGrabbable? grabbed, Grabber? grabber)
    {
        if (grabbed != null)
            grabber?.Release(grabbed);
        if (Slot != null && !Slot.IsDestroyed)
            Slot.Destroy();
    }

    public static IGrabbable? Spawn(World world, IField field, float3 position, bool keepsField = false)
    {
        if (world == null || field == null || field.IsDestroyed || !ValueCardConversion.CanCarry(field.ValueType))
            return null;
        object? value;
        try { value = field.BoxedValue; }
        catch { return null; }

        string name = field is ISyncMember member ? InspectorUI.MemberDisplayName(member) : "";
        var grabbable = Spawn(world, field.ValueType, value, position, name);
        if (keepsField && grabbable is Component { Slot: { } slot } && slot.GetComponent<ValueProxy>() is { } card)
            card.From = field;
        return grabbable;
    }

    public static IGrabbable? Spawn(World world, Type type, object? value, float3 position, string name = "")
    {
        if (world == null || !ValueCardConversion.CanCarry(type))
            return null;
        using var allocation = world.EnterLocalUserAllocation();
        var slot = world.RootSlot.AddSlot("ValueProxy");
        slot.Persistent.Value = false;
        slot.Tag.Value = "Developer";
        slot.GlobalPosition = position;

        var head = world.LocalUser?.Root?.HeadSlot;
        if (head != null)
        {
            float3 toHead = head.GlobalPosition - position;
            toHead.y = 0f;
            if (toHead.LengthSquared > 1e-6f)
                slot.GlobalRotation = floatQ.LookRotation(toHead.Normalized, float3.Up).Inverse;
        }
        float userScale = world.LocalUser?.Root?.Slot?.GlobalScale.y ?? 1f;
        userScale = userScale > 0.0001f ? userScale : 1f;
        slot.LocalScale.Value = float3.One * InspectorUI.PanelScale * userScale;

        var card = slot.AttachComponent<ValueProxy>();
        card.Value.ElementType = typeof(Sync<>).MakeGenericType(type);
        if (card.Value.AsGenericField() is { } held)
            held.BoxedValue = value!;

        var grabbable = slot.AttachComponent<Grabbable>();
        grabbable.Scalable.Value = false;
        card.BindRelease();

        BuildCard(slot, name, value, type);
        return grabbable;
    }

    private static void BuildCard(Slot slot, string name, object? value, Type type)
    {
        string shownValue = ValueCardConversion.CardText(value, type);
        string label = string.IsNullOrEmpty(name)
            ? Literal(shownValue)
            : $"<color={ColorSwatchStore.FormatHex(InspectorUI.MutedColor)}>{Literal(name)}</color>  {Literal(shownValue)}";
        CardFace.Build(slot, InspectorUI.AxisZColor, label, ValueCardConversion.Swatch(value));
    }

    private static string Literal(string text) => text.Length == 0 ? "" : $"<noparse={text.Length}>{text}";
}
