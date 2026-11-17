// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Chat;

public sealed class WorldChatLine
{
    public WorldChatLine(User? user, string accountId, string name, in color ink, string text, int seq, double time, bool own,
        bool fromWorld, string postedFrom, bool postedHere, DateTime sent)
    {
        User = user;
        AccountId = accountId;
        Name = name;
        Ink = ink;
        Text = text;
        Seq = seq;
        Time = time;
        Own = own;
        FromWorld = fromWorld;
        PostedFrom = postedFrom;
        PostedHere = postedHere;
        Sent = sent;
    }

    // null on a world line, the world never reads as anyone
    public User? User { get; }
    public string AccountId { get; }
    public string Name { get; }
    public color Ink { get; }
    public string Text { get; }
    public int Seq { get; }

    // World.Time.TotalTime of the world it arrived in
    public double Time { get; }

    // the local user said it
    public bool Own { get; }

    public bool FromWorld { get; }

    // account whose record carried it, the speaker or for a world line the machine that posted it
    public string PostedFrom { get; }

    public bool PostedHere { get; }

    // utc on this machine as it arrived
    public DateTime Sent { get; }

    // a world line off a blocked persons machine goes too or a modified client could talk past the block as the world
    public bool IsBlocked => !PostedHere && !string.IsNullOrEmpty(PostedFrom) && Engine.Current?.Social?.IsBlocked(PostedFrom) == true;
}
