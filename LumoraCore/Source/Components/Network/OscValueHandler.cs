// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Networking.Osc;

namespace Lumora.Core.Components.Network;

public abstract class OscValueHandler : Component
{
    public readonly SyncRef<OscHandler> Handler = new();

    public readonly Sync<string> Path = new();

    public readonly Sync<int> ArgumentIndex = new();

    private OscHandler? _registeredOn;
    private string? _registeredPath;
    private int _registeredIndex;

    internal double LastSendTime { get; set; } = double.NegativeInfinity;

    internal bool IsOn => Enabled.Value && Slot.IsActive;

    internal abstract bool HasChanged { get; }

    internal abstract void Receive(in OscArgument argument);

    internal abstract OscArgument TakeForSending(double now);

    public override void OnChanges()
    {
        base.OnChanges();
        var handler = Handler.Target;
        string? path = Path.Value;
        int index = ArgumentIndex.Value;
        if (ReferenceEquals(_registeredOn, handler) && _registeredPath == path && _registeredIndex == index)
            return;
        Unregister();
        if (handler == null || !OscAddress.IsValid(path) || index is < 0 or >= OscMessage.MaxArguments)
            return;
        _registeredOn = handler;
        _registeredPath = path;
        _registeredIndex = index;
        handler.Register(path!, index, this);
        OnRegistered();
    }

    protected virtual void OnRegistered()
    {
    }

    public override void OnDestroy()
    {
        Unregister();
        base.OnDestroy();
    }

    private void Unregister()
    {
        _registeredOn?.Unregister(_registeredPath!, _registeredIndex, this);
        _registeredOn = null;
        _registeredPath = null;
        _registeredIndex = 0;
    }
}

public abstract class OscValueHandler<T> : OscValueHandler
{
    private OscArgument _lastSent;
    private bool _sentAny;

    public static bool IsValidGenericType
    {
        get
        {
            var type = typeof(T);
            return type == typeof(int) || type == typeof(long) || type == typeof(float) || type == typeof(double)
                || type == typeof(string) || type == typeof(bool) || type == typeof(color) || type == typeof(colorHDR)
                || type == typeof(DateTime) || type == typeof(byte);
        }
    }

    protected abstract T ReadValue();

    protected abstract void WriteValue(T value);

    internal override bool HasChanged => !_sentAny || OscArgument.From(ReadValue()) != _lastSent;

    protected override void OnRegistered() => _sentAny = false;

    internal override void Receive(in OscArgument argument)
    {
        if (IsOn && argument.TryGet<T>(out var value))
            WriteValue(value);
    }

    internal override OscArgument TakeForSending(double now)
    {
        _lastSent = OscArgument.From(ReadValue());
        _sentAny = true;
        LastSendTime = now;
        return _lastSent;
    }
}
