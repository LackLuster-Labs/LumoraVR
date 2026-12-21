// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text.RegularExpressions;
using GameLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Server.Logging;

// the game logger's console side, taken over: its lines go through the gate instead of the engine's print. the file
// side of the game logger stays as it is. these are engine lines, the console shows them from warn up by default -
// xlinka
public static class GameLogBridge
{
    private static LogGate? _gate;

    public static void Attach(LogGate gate)
    {
        _gate = gate;
        GameLogger.LogToGameEngine -= Receive;
        GameLogger.LogToGameEngine += Receive;
    }

    public static void Detach()
    {
        GameLogger.LogToGameEngine -= Receive;
        _gate = null;
    }

    private static void Receive(GameLogger.LogLevel level, string message)
    {
        var gate = _gate;
        if (gate == null || message == null)
            return;
        var mapped = Map(level);
        // a world stalling for a quarter of a second or more is the operator's business, the usual slow frame isn't
        // - xlinka
        if (mapped == ServerLogLevel.Info && SevereSlowFrame(message))
            mapped = ServerLogLevel.Warn;
        // someone in a world kicking or banning is a server line, wherever it came from - xlinka
        bool engine = !message.StartsWith("Moderation:", StringComparison.Ordinal);
        // game lines carry names and world text from anyone, nothing in them moves the cursor or fakes our bold -
        // xlinka
        gate.Offer(mapped, LogCategories.Of(message), Terminal.Ansi.Safe(message), engine);
    }

    public const int SevereFrameMs = 250;

    private static readonly Regex Worst = new(@"^World\.Update .*\bworst (\d+)\s*ms", RegexOptions.CultureInvariant);

    public static bool SevereSlowFrame(string message)
    {
        if (!message.StartsWith("World.Update ", StringComparison.Ordinal))
            return false;
        var match = Worst.Match(message);
        return match.Success && int.TryParse(match.Groups[1].Value, out int ms) && ms >= SevereFrameMs;
    }

    public static ServerLogLevel Map(GameLogger.LogLevel level) => level switch
    {
        GameLogger.LogLevel.DEBUG => ServerLogLevel.Debug,
        GameLogger.LogLevel.WARN => ServerLogLevel.Warn,
        GameLogger.LogLevel.ERROR => ServerLogLevel.Error,
        _ => ServerLogLevel.Info,
    };
}
