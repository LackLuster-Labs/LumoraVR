// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Math;
using Lumora.Core.Networking.Osc;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// fails on every machine but the handling user's, and until allowed. the graph runs everywhere, the packet only
// leaves from one machine
[Node("Network/OSC/Send Message", Capability.Web, Description = "Sends one OSC message with one value, or none, through a sender. Fails unless this machine handles the sender and its user allowed the address.",
    Keywords = "osc, udp, send, midi, lighting")]
public sealed class SendOscMessage : ActionNode
{
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, float value) => Send(ctx, sender, path, OscArgument.Float(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, int value) => Send(ctx, sender, path, OscArgument.Int(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, long value) => Send(ctx, sender, path, OscArgument.Long(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, double value) => Send(ctx, sender, path, OscArgument.Double(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, string? value) => Send(ctx, sender, path, OscArgument.String(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, bool value) => Send(ctx, sender, path, OscArgument.Bool(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, color value) => Send(ctx, sender, path, OscArgument.From(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, colorHDR value) => Send(ctx, sender, path, OscArgument.From(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, DateTime value) => Send(ctx, sender, path, OscArgument.From(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path, byte value) => Send(ctx, sender, path, OscArgument.Byte(value));
    public static void Run(ScriptContext ctx, OscSender? sender, string? path) => Send(ctx, sender, path, null);

    private static void Send(ScriptContext ctx, OscSender? sender, string? path, OscArgument? value)
    {
        if (sender == null)
        {
            ctx.Fail("no OSC sender");
            return;
        }
        if (!OscAddress.IsValid(path))
        {
            ctx.Fail("not an OSC path: it starts with / and holds no spaces");
            return;
        }
        var message = value is { } one ? new OscMessage(path!, one) : new OscMessage(path!);
        if (sender.Send(message) is { } why)
            ctx.Fail(why);
    }
}
