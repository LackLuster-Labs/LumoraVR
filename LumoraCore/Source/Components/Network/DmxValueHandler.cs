// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Networking.Dmx;

namespace Lumora.Core.Components.Network;

// Writes occur on changes only. Multiple handlers sharing a channel use the last change.
public abstract class DmxValueHandler : Component
{
    public readonly SyncRef<DmxHandler> Handler = new();

    // 1 to 512, a value that would run past 512 stays inert
    public readonly Sync<int> Channel = new(1);

    public readonly Sync<DmxLayout> Layout = new();

    // colour channel order by letter (RGB, GRB, RGBW, RGBA...). blank follows the layout, anything else stays inert
    public readonly Sync<string> ColorOrder = new();

    private DmxHandler? _registeredOn;
    private int _registeredChannel;
    private DmxLayout _registeredLayout;
    private string? _registeredOrder;

    internal bool IsOn => Enabled.Value && Slot.IsActive;

    // true when the frame changed
    internal abstract bool Push(Span<byte> frame);

    internal abstract void Pull(ReadOnlySpan<byte> frame);

    protected abstract void Reset();

    public override void OnChanges()
    {
        base.OnChanges();
        var handler = Handler.Target;
        if (ReferenceEquals(_registeredOn, handler) && _registeredChannel == Channel.Value && _registeredLayout == Layout.Value && _registeredOrder == ColorOrder.Value)
            return;
        Unregister();
        if (handler == null)
            return;
        _registeredOn = handler;
        _registeredChannel = Channel.Value;
        _registeredLayout = Layout.Value;
        _registeredOrder = ColorOrder.Value;
        Reset();
        handler.Register(this);
    }

    public override void OnDestroy()
    {
        Unregister();
        base.OnDestroy();
    }

    private void Unregister()
    {
        _registeredOn?.Unregister(this);
        _registeredOn = null;
    }
}

public abstract class DmxValueHandler<T> : DmxValueHandler
{
    private readonly byte[] _lastBytes = new byte[DmxMapping.MaxWidth];
    private bool _known;

    public static bool IsValidGenericType => DmxMapping.Supports<T>();

    protected abstract T ReadValue();

    // false when refused, retried on the next frame heard
    protected abstract bool WriteValue(T value);

    protected override void Reset() => _known = false;

    // explicit colour order, null when the layout decides
    private string? Ordered => DmxMapping.IsColor<T>() && !string.IsNullOrEmpty(ColorOrder.Value) ? ColorOrder.Value : null;

    private bool TryPlace(out int start, out int width)
    {
        start = Channel.Value - 1;
        if (Ordered is { } order)
        {
            width = order.Length;
            return DmxColorOrder.IsValid(order) && start >= 0 && start + width <= DmxRules.ChannelCount;
        }
        width = DmxMapping.Width<T>(Layout.Value);
        return start >= 0 && start + width <= DmxRules.ChannelCount;
    }

    internal override bool Push(Span<byte> frame)
    {
        if (!TryPlace(out int start, out int width))
            return false;
        Span<byte> bytes = stackalloc byte[DmxMapping.MaxWidth];
        if (Ordered is { } order)
            DmxMapping.Encode(ReadValue(), order, bytes);
        else
            DmxMapping.Encode(ReadValue(), Layout.Value, bytes);
        var encoded = bytes.Slice(0, width);
        if (_known && encoded.SequenceEqual(_lastBytes.AsSpan(0, width)))
            return false;
        encoded.CopyTo(_lastBytes);
        _known = true;
        encoded.CopyTo(frame.Slice(start));
        return true;
    }

    internal override void Pull(ReadOnlySpan<byte> frame)
    {
        if (!TryPlace(out int start, out int width))
            return;
        var bytes = frame.Slice(start, width);
        if (_known && bytes.SequenceEqual(_lastBytes.AsSpan(0, width)))
            return;
        if (!WriteValue(Ordered is { } order ? DmxMapping.Decode<T>(bytes, order) : DmxMapping.Decode<T>(bytes, Layout.Value)))
            return;
        bytes.CopyTo(_lastBytes);
        _known = true;
    }
}
