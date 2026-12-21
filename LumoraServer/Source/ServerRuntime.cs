// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Lumora.Core;
using Lumora.Core.Networking.Web;
using Lumora.Core.Security;
using Lumora.Core.Security.Integrity;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Server.Commands;
using Lumora.Server.Config;
using Lumora.Server.Host;
using Lumora.Server.Identity;
using Lumora.Server.Logging;
using Lumora.Server.Stats;
using Lumora.Server.Terminal;

namespace Lumora.Server;

// what the game drives in server mode: Prepare before the engine exists, Begin once it's up, Frame every frame on the
// main thread, Shutdown on the way out. the rest of the server hangs off this - xlinka
public sealed class ServerRuntime
{
    public const string ConfigFlag = "--config";
    public const string ConfigEnvironment = "LUMORA_SERVER_CONFIG";

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CommandBus _bus = new();
    private Action<int> _quit = _ => { };
    private Engine? _engine;
    private ServerHost? _host;
    private CommandRunner? _runner;
    private StatsCollector? _stats;
    private HostKeySession? _key;
    private OwnerContacts? _contacts;
    private StopSignals? _signals;
    private double _nextSweep;
    private double _nextWatchdog;
    private readonly double _watchdogEvery = SystemdNotify.WatchdogSeconds;
    private volatile int _focus = 1;
    private bool _quitting;

    public ServerConfig Config { get; private set; } = new();
    public LogGate Gate { get; }
    public ServerConsole Console { get; private set; } = null!;
    public ServerHost? Host => _host;
    public int TickRate => Config.Server.TickRate;
    public bool WantsSteam => Config.Server.Steam;

    public ServerRuntime()
    {
        Gate = new LogGate(() => DateTime.Now, entry => Console?.Log(entry));
    }

    public double Now => _clock.Elapsed.TotalSeconds;

    // --config=path, then LUMORA_SERVER_CONFIG, then config.json where the server was started - xlinka
    public static string ConfigPath(string? fromFlag)
    {
        if (!string.IsNullOrWhiteSpace(fromFlag))
            return fromFlag.Trim();
        var fromEnvironment = Environment.GetEnvironmentVariable(ConfigEnvironment);
        return string.IsNullOrWhiteSpace(fromEnvironment) ? Path.Combine(Directory.GetCurrentDirectory(), "config.json") : fromEnvironment.Trim();
    }

    // before anything logs: no file the operator didn't ask for, the console the config wants, the game's lines through
    // the gate - xlinka
    public void Prepare(ServerConfig config, Action<int> quit)
    {
        Config = config;
        _quit = quit;
        Engine.IsDedicatedServer = true;
        Engine.CacheFolder = config.Server.CacheFolder;
        Lumora.Core.Logging.Logger.WriteFile = config.Server.WriteLogFiles;
        Lumora.Core.Logging.Logger.LogFolder = config.Server.LogFolder;

        Gate.DefaultLevel = config.Server.Console.Level;
        foreach (var (category, level) in config.Server.Console.Levels)
            Gate.SetLevel(category, level);

        bool inRedirected = System.Console.IsInputRedirected, outRedirected = System.Console.IsOutputRedirected;
        var kind = ConsoleKinds.Pick(config.Server.Console.Mode, inRedirected, outRedirected, Environment.GetEnvironmentVariable("TERM"),
            ConsoleKinds.UnderService());
        bool colour = config.Server.Console.Colour && !outRedirected && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));
        Console = new ServerConsole(kind, colour, System.Console.Out, System.Console.In)
        {
            PromptLabel = PromptLabel,
            LineEntered = OnLine,
            Completions = Complete,
            StopAsked = force =>
            {
                if (force)
                    Environment.Exit(ExitCodes.Failure);
                _signals?.Ask("console");
            },
        };
        Console.Start();
        GameLogBridge.Attach(Gate);

        _signals = new StopSignals(code => Environment.Exit(code));
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                System.Console.Error.WriteLine($"FATAL: {e.ExceptionObject}");
                Console.Stop(TimeSpan.FromSeconds(1));
            }
            catch (Exception)
            {
            }
        };

        WebAccess.ServerAnswer = WebAnswer;
        foreach (var entry in config.Worlds)
        {
            if (entry.Enabled)
            {
                _focus = entry.Number;
                break;
            }
        }
        Log(ServerLogLevel.Info, LogCategories.Server, $"server mode, {kind.ToString().ToLowerInvariant()} console, tick {config.Server.TickRate}, data in {config.Server.DataFolder}");
        if (_signals.Registered == 0)
            Log(ServerLogLevel.Warn, LogCategories.Server, "no stop signals could be hooked, Ctrl+C or SIGTERM ends the process without saving");
    }

    private bool WebAnswer(string target)
    {
        if (!Config.Features.WebAccess)
            return false;
        string host = target;
        int cut = host.IndexOfAny(new[] { '@', ':', '/' });
        if (cut >= 0)
            host = host.Substring(0, cut);
        host = host.Trim().ToLowerInvariant();
        foreach (var pattern in Config.Server.WebHosts)
        {
            if (pattern.StartsWith("*.", StringComparison.Ordinal))
            {
                string tail = pattern.Substring(1);
                if (host.EndsWith(tail, StringComparison.Ordinal) || host == pattern.Substring(2))
                    return true;
            }
            else if (host == pattern)
            {
                return true;
            }
        }
        return false;
    }

    // after the engine and its minimal userspace are up - xlinka
    public void Begin(Engine engine)
    {
        _engine = engine;
        if (Config.Server.PreferredRelay != "auto")
            EngineSettings.NatNode = Config.Server.PreferredRelay;

        string version = Version();
        _key = new HostKeySession(() => engine.CDNClient, Config.Server.KeyFile, BuildInfo.Version, MachineIdentity.Local.MachineId,
            grant => engine.ServerAccount = new AccountCard(grant.ServerId, Clip(grant.ServerName), default, false, string.Empty, default,
                AccountKind: AccountKinds.Headless), Log);
        _contacts = new OwnerContacts(() => engine.CDNClient?.GetHostFriendsAsync(), Log,
            () => _key?.State == KeyState.Ready ? engine.CDNClient?.AccountUserId : null);
        Lumora.Core.Networking.Session.HostContacts.Server = _contacts;
        var backend = new CoreWorldBackend(engine, () => Now, Log, Config.Server.DataFolder);
        _host = new ServerHost(Config, backend, _key, Log, Quit, ReadyLine);
        _stats = new StatsCollector(_host, _key, Gate, () => Now, version);
        _runner = new CommandRunner(_host, new CoreWorldOps(backend), _key, () => Now, () => ServerConfig.Load(Config.SourcePath),
            () => _stats.Latest, version, (text, problem) => Console.Reply(text, problem));
        Console.Stats = () => _stats.Latest;
        _host.Start(Now);
        Log(ServerLogLevel.Info, LogCategories.Server, $"{version}, type help for commands");
    }

    // main thread, every frame - xlinka
    public void Frame(double workMs)
    {
        if (_host == null || _quitting)
            return;
        double now = Now;
        if (_signals != null && _signals.StopWanted && !_host.Stopping)
        {
            Log(ServerLogLevel.Info, LogCategories.Server, $"stop asked ({_signals.Signal}), press it again within {StopSignals.SecondAsk.TotalSeconds:0} s to stop at once");
            _host.RequestStop(save: true, ExitCodes.Clean, now);
            SystemdNotify.Send("STOPPING=1");
        }
        _bus.Drain(command => _runner!.Run(command));
        _host.Tick(now);
        _contacts?.Tick(now, _key?.State == KeyState.Ready);
        _stats?.Frame(workMs);
        if (now >= _nextSweep)
        {
            _nextSweep = now + 1;
            Gate.Sweep();
        }
        if (_watchdogEvery > 0 && now >= _nextWatchdog)
        {
            _nextWatchdog = now + _watchdogEvery;
            SystemdNotify.Send("WATCHDOG=1");
        }
    }

    public void Shutdown()
    {
        Gate.Flush();
        GameLogBridge.Detach();
        Lumora.Core.Networking.Session.HostContacts.Server = null;
        WebAccess.ServerAnswer = null;
        _signals?.Dispose();
        Console?.Stop(TimeSpan.FromSeconds(2));
    }

    private void Quit(int code)
    {
        if (_quitting)
            return;
        _quitting = true;
        SystemdNotify.Send("STOPPING=1");
        try
        {
            // the lists are down by now, the lease goes back so another machine can take the key straight away - xlinka
            var release = _key?.Release();
            if (release != null && release.Wait(TimeSpan.FromSeconds(3)) && release.Result)
                Log(ServerLogLevel.Info, LogCategories.Key, "host key handed back");
        }
        catch (Exception)
        {
        }
        // a closing console ends the process the moment the hold lets go, so the stop marks itself clean here, the
        // way the game's own shutdown does at its end - xlinka
        Lumora.Core.Logging.Logger.MarkCleanExit();
        _signals?.Stopped();
        _quit(code);
    }

    private void ReadyLine(string text)
    {
        Console.Line(text);
        Lumora.Core.Logging.Logger.FileOnly(Lumora.Core.Logging.Logger.LogLevel.LOG, "[server] " + text);
        SystemdNotify.Send("READY=1\nSTATUS=" + text);
    }

    // the server's own lines go in the log file too, game lines are there already - xlinka
    public void Log(ServerLogLevel level, string category, string text)
    {
        Gate.Offer(level, category, text);
        Lumora.Core.Logging.Logger.FileOnly(level switch
        {
            ServerLogLevel.Debug => Lumora.Core.Logging.Logger.LogLevel.DEBUG,
            ServerLogLevel.Warn => Lumora.Core.Logging.Logger.LogLevel.WARN,
            ServerLogLevel.Error => Lumora.Core.Logging.Logger.LogLevel.ERROR,
            _ => Lumora.Core.Logging.Logger.LogLevel.LOG,
        }, $"[{category}] {Terminal.Ansi.Render(text, false)}");
    }

    public static string Version()
        => $"Lumora {BuildInfo.Version}, build {BuildIdentity.Short(BuildIdentity.Hash)}{(BuildIdentity.IsModified ? ", modified: players on the release can't join" : string.Empty)}";

    private static string Clip(string name)
    {
        name = name.Trim();
        return name.Length <= AccountCard.MaxNameLength ? name : name.Substring(0, AccountCard.MaxNameLength);
    }

    // CONSOLE THREAD - xlinka

    private string PromptLabel()
    {
        string name = "-";
        foreach (var world in (_stats?.Latest ?? ServerStats.Empty).Worlds)
        {
            if (world.Number == _focus)
                name = Ansi.OneLine(world.Name);
        }
        return $"lumora [{name}]> ";
    }

    private void OnLine(string line)
    {
        var command = CommandBus.Parse(line, _focus.ToString(System.Globalization.CultureInfo.InvariantCulture), out var problem);
        if (command == null)
        {
            if (problem != null)
                Console.Reply(problem, true);
            return;
        }
        var spec = CommandTable.Find(command.Verb)!;
        if (spec.Main)
        {
            if (_host == null)
                Console.Reply("still starting, try again in a moment", true);
            else if (!_bus.Submit(command))
                Console.Reply("too many commands waiting, try again in a moment", true);
            return;
        }
        switch (command.Verb)
        {
            case "help":
                Console.Reply(CommandTable.Help(command.Args.Count > 0 ? command.Args[0] : null));
                return;
            case "world":
                Focus(command.Args.Count > 0 ? command.Args[0] : null);
                return;
            case "top":
                if (Console.Kind != ConsoleKind.Prompt)
                    Console.Reply("the live view needs a terminal, this console is plain. status and worlds work everywhere", true);
                else
                    Console.EnterTop(_focus);
                return;
            case "log":
                LogCommand(command);
                return;
        }
    }

    private void Focus(string? query)
    {
        var worlds = (_stats?.Latest ?? ServerStats.Empty).Worlds;
        if (string.IsNullOrWhiteSpace(query))
        {
            Console.Reply($"focused on {_focus}, world <number|name> moves it");
            return;
        }
        WorldStats? found = null;
        if (CommandBus.TryNumber(query, out int number))
            found = Find(worlds, w => w.Number == number);
        found ??= Find(worlds, w => string.Equals(w.Name, query, StringComparison.OrdinalIgnoreCase))
            ?? Find(worlds, w => w.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase));
        if (found == null)
        {
            Console.Reply($"no world '{query}', worlds lists them", true);
            return;
        }
        _focus = found.Number;
        Console.Reply($"focused on {found.Number} {Ansi.OneLine(found.Name)}");
    }

    private static WorldStats? Find(IReadOnlyList<WorldStats> worlds, Func<WorldStats, bool> match)
    {
        WorldStats? hit = null;
        foreach (var world in worlds)
        {
            if (!match(world))
                continue;
            if (hit != null)
                return null;
            hit = world;
        }
        return hit;
    }

    private void LogCommand(ServerCommand command)
    {
        var args = command.Args;
        if (args.Count >= 1 && string.Equals(args[0], "filter", StringComparison.OrdinalIgnoreCase))
        {
            string text = command.Rest(1);
            Gate.Filter = text;
            Console.Reply(text.Length == 0 ? "log filter off" : $"only lines with '{text}' reach the console now, log filter on its own turns it off");
            return;
        }
        if (args.Count >= 3 && string.Equals(args[0], "level", StringComparison.OrdinalIgnoreCase))
        {
            if (!LogCategories.IsKnown(args[1]) && !string.Equals(args[1], "all", StringComparison.OrdinalIgnoreCase))
            {
                Console.Reply($"'{args[1]}' is not a category, use all or one of {string.Join(", ", LogCategories.All)}", true);
                return;
            }
            bool reset = string.Equals(args[2], "reset", StringComparison.OrdinalIgnoreCase);
            if (!reset && !ServerLogLevels.TryParse(args[2], out _))
            {
                Console.Reply($"'{args[2]}' is not one of {string.Join(", ", ServerLogLevels.Names)}, or reset", true);
                return;
            }
            ServerLogLevels.TryParse(args[2], out var level);
            if (string.Equals(args[1], "all", StringComparison.OrdinalIgnoreCase))
            {
                Gate.DefaultLevel = reset ? Config.Server.Console.Level : level;
                Gate.EngineLevel = reset ? null : level;
                Console.Reply(reset
                    ? $"every category without its own level shows {ServerLogLevels.Word(Gate.DefaultLevel).ToLowerInvariant()} and up, engine lines {ServerLogLevels.Word(Gate.EngineFloor).ToLowerInvariant()} and up"
                    : $"every category without its own level shows {ServerLogLevels.Word(Gate.DefaultLevel).ToLowerInvariant()} and up, engine lines too");
                return;
            }
            string category = LogCategories.Canonical(args[1]);
            Gate.SetLevel(category, reset ? null : level);
            string shown = ServerLogLevels.Word(Gate.LevelOf(category)).ToLowerInvariant();
            string engineShown = ServerLogLevels.Word(Gate.LevelOf(category, engine: true)).ToLowerInvariant();
            Console.Reply(shown == engineShown ? $"{category} shows {shown} and up, engine lines too"
                : $"{category} shows {shown} and up, its engine lines {engineShown} and up");
            return;
        }
        Console.Reply(CommandTable.Find("log")!.Usage, true);
    }

    private IEnumerable<string> Complete(IReadOnlyList<string> done, string partial)
    {
        if (done.Count == 0)
        {
            foreach (var spec in CommandTable.All)
                yield return spec.Verb;
            yield break;
        }
        var command = CommandTable.Find(done[0]);
        if (command == null)
            yield break;
        var snapshot = _stats?.Latest ?? ServerStats.Empty;
        if (done.Count >= 2 && (done[^1] == "-w" || done[^1] == "--world"))
        {
            foreach (var name in WorldWords(snapshot))
                yield return name;
            yield break;
        }
        var kind = done.Count == 1 ? command.First : done.Count == 2 ? command.Second : CommandArg.None;
        switch (kind)
        {
            case CommandArg.World:
                foreach (var name in WorldWords(snapshot))
                    yield return name;
                if (command.Verb is "restart" or "save")
                    yield return "all";
                break;
            case CommandArg.User:
                foreach (var world in snapshot.Worlds)
                {
                    if (world.Number != _focus)
                        continue;
                    foreach (var person in world.People)
                        yield return person.Name;
                }
                break;
            case CommandArg.Role:
                foreach (var role in RoleNames.Givable)
                    yield return role;
                break;
            case CommandArg.Access:
                foreach (var access in new[] { "Public", "Registered", "Friends", "FriendsOfFriends", "Group", "GroupOpen", "Private", "LAN" })
                    yield return access;
                break;
            case CommandArg.Start:
                foreach (var entry in Config.Worlds)
                    yield return entry.DisplayName;
                foreach (var preset in WorldSource.Presets)
                    yield return "preset:" + preset;
                break;
            case CommandArg.Log:
                yield return "level";
                yield return "filter";
                break;
        }
        if (command.Verb == "log" && done.Count == 2 && string.Equals(done[1], "level", StringComparison.OrdinalIgnoreCase))
        {
            yield return "all";
            foreach (var category in LogCategories.All)
                yield return category;
        }
        if (command.Verb == "log" && done.Count == 3 && string.Equals(done[1], "level", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var level in ServerLogLevels.Names)
                yield return level;
            yield return "reset";
        }
        if (command.Verb == "stop" || command.Verb == "close")
            yield return "--nosave";
        if (command.TakesWorld)
            yield return "-w";
    }

    private static IEnumerable<string> WorldWords(ServerStats snapshot)
    {
        foreach (var world in snapshot.Worlds)
        {
            yield return world.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            yield return world.Name;
        }
    }
}
