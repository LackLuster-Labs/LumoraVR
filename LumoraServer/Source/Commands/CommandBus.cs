// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Server.Commands;

// typed on the console thread, queued here, taken on the main thread a few a frame. nothing on the console side
// ever touches a world - xlinka
public sealed class CommandBus
{
    public const int QueueCap = 256;
    public const int PerFrame = 16;

    private static readonly HashSet<string> Switches = new(StringComparer.OrdinalIgnoreCase) { "--nosave", "--save", "--force" };
    private static readonly HashSet<string> Valued = new(StringComparer.OrdinalIgnoreCase) { "--access", "--name", "--max" };

    private readonly ConcurrentQueue<ServerCommand> _queue = new();
    private int _count;

    public int Waiting => System.Threading.Volatile.Read(ref _count);

    // null command = the problem says why, nothing was queued - xlinka
    public static ServerCommand? Parse(string line, string? focus, out string? problem)
    {
        problem = null;
        var words = CommandText.Split(line);
        if (words.Count == 0)
            return null;
        var spec = CommandTable.Find(words[0]);
        if (spec == null)
        {
            problem = $"no command '{words[0]}', type help for the list";
            return null;
        }
        var args = new List<string>();
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? world = spec.TakesWorld ? focus : null;
        for (int i = 1; i < words.Count; i++)
        {
            string word = words[i];
            if (spec.TakesWorld && (word == "-w" || string.Equals(word, "--world", StringComparison.OrdinalIgnoreCase)))
            {
                if (i + 1 >= words.Count)
                {
                    problem = $"{word} needs a world number or name";
                    return null;
                }
                world = words[++i];
                continue;
            }
            if (Switches.Contains(word))
            {
                flags.Add(word.ToLowerInvariant());
                continue;
            }
            if (Valued.Contains(word))
            {
                if (i + 1 >= words.Count)
                {
                    problem = $"{word} needs a value";
                    return null;
                }
                options[word.ToLowerInvariant()] = words[++i];
                continue;
            }
            args.Add(word);
        }
        if (spec.TakesWorld && string.IsNullOrWhiteSpace(world))
        {
            problem = "which world? focus one with world <number> or add -w <number>";
            return null;
        }
        return new ServerCommand(spec.Verb, args, world, flags, options, line);
    }

    public bool Submit(ServerCommand command)
    {
        if (System.Threading.Interlocked.Increment(ref _count) > QueueCap)
        {
            System.Threading.Interlocked.Decrement(ref _count);
            return false;
        }
        _queue.Enqueue(command);
        return true;
    }

    // main thread - xlinka
    public int Drain(Action<ServerCommand> run, int max = PerFrame)
    {
        int ran = 0;
        while (ran < max && _queue.TryDequeue(out var command))
        {
            System.Threading.Interlocked.Decrement(ref _count);
            ran++;
            run(command);
        }
        return ran;
    }

    public static bool TryNumber(string? text, out int number)
        => int.TryParse(text?.Trim().TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out number);
}
