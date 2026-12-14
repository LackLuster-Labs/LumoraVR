// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Chat;

namespace Lumora.Core.Scripting;

// only wholly owned nodes may send chat as the local user. Every peer runs each graph,
// so allowing world-owned nodes would let the world speak as every visitor.
// world chat uses its own identity and the normal chat queue limits - xlinka
internal static class ScriptChat
{
    public const string NotTheirs = "only the local user's own nodes can chat as them: their avatar, their items or nodes they made that nobody else changed";
    public const string NotTheWorlds = "only the world's own nodes can post as the world, not ones a person made or wears";

    // null with the reason in ctx when this machines user cant be spoken for here
    public static WorldChat? AsPerson(ScriptContext ctx)
    {
        if (ctx.MachineUser is not { } person)
        {
            ctx.Fail("nobody is in this world on this machine");
            return null;
        }
        if (ctx.Group?.IsWhollyMadeBy(person) != true)
        {
            ctx.TurnDown(NotTheirs);
            return null;
        }
        return Ready(ctx);
    }

    public static WorldChat? AsWorld(ScriptContext ctx)
    {
        if (ctx.Group?.IsWorldsOwn != true)
        {
            ctx.TurnDown(NotTheWorlds);
            return null;
        }
        if (ctx.MachineUser == null)
        {
            ctx.Fail("nobody is in this world on this machine to post it");
            return null;
        }
        return Ready(ctx);
    }

    private static WorldChat? Ready(ScriptContext ctx)
    {
        if (WorldChat.For(ctx.World) is { } chat)
            return chat;
        ctx.Fail("this world has no chat");
        return null;
    }

    public static void Queued(ScriptContext ctx, bool queued, string? text)
    {
        if (queued)
            return;
        ctx.Fail(ChatText.Clean(text).Length == 0
            ? "nothing left to send once it's cleaned"
            : $"chat already has {WorldChat.MaxPending} lines waiting to go out");
    }
}
