// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Fields/Tween Field", Capability.WorldWrite, Description = "Animates a field to a target value over a duration, reporting when it completes or is interrupted.",
    Keywords = "animate, lerp, smooth, ease, transition, interpolate over time")]
[Answers("done", "stopped")]
public sealed class TweenField<T> : AwaitNode<TweenEnded>
{
    public static bool IsValidGenericType => ScriptTweens.CanTween(typeof(T));

    public static void Start(ScriptContext ctx, AwaitTicket<TweenEnded> ticket, IField<T>? field, T to, float duration = 1f,
        EaseCurve curve = EaseCurve.Smooth, EaseDirection direction = EaseDirection.InOut, bool useFrom = false, T from = default!, bool perUnit = false)
    {
        if (field == null || field.IsDestroyed || !ScriptTweens.Usable(ref to) || (useFrom && !ScriptTweens.Usable(ref from)))
        {
            ticket.Answer("stopped", new TweenEnded(0f));
            return;
        }
        try
        {
            if (ScriptWrites.Member(field) is { } element)
                ScriptWrites.Check(ctx, element);
            else if (!ReferenceEquals(field.World, ctx.World))
                throw new UnauthorizedAccessException("scripts tween only fields of their own world they may write");
        }
        catch (UnauthorizedAccessException)
        {
            ticket.Answer("stopped", new TweenEnded(0f));
            throw;
        }
        var start = useFrom ? from : field.Value;
        float seconds = perUnit ? duration * ScriptTweens.Distance(start, to) : duration;
        ScriptTweens.Start(ctx, ticket, field, start, to, seconds, curve, direction);
    }
}
