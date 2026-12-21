using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Godot;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

// first autoload, pins the data folder before anything writes to disk then folds in the folders older builds
// scattered all over the profile
// runs before the engine exists so nothing is open yet and a folder move is a same-volume rename -xlinka
public partial class PathResolverSetup : Node
{
    public override void _EnterTree()
    {
        base._EnterTree();
        // LUMORA_DATA_DIR gives a run its own folder, a second copy on the same machine gets its own store, settings,
        // sign-in and machine id and acts like another computer
        var custom = System.Environment.GetEnvironmentVariable("LUMORA_DATA_DIR");
        bool own = !string.IsNullOrWhiteSpace(custom);
        string root = own ? custom!.Trim() : OS.GetUserDataDir();
        // an exported game started without a window stops here, before it touches a folder. hosting is the server build's
        // job - xlinka
        if (Lumora.Source.Godot.Bootstrap.ServerBoot.WindowlessGame)
        {
            LumoraLogger.WriteFile = false;
            System.Console.Error.WriteLine(Lumora.Source.Godot.Bootstrap.ServerBoot.WindowlessLine);
            GetTree().Quit(Lumora.Source.Godot.Bootstrap.ServerBoot.WindowlessExit);
            return;
        }
        // a server keeps its own data folder from its config and never folds a player's folders into it - xlinka
        bool server = Lumora.Source.Godot.Bootstrap.ServerBoot.Active;
        if (server)
        {
            Lumora.Source.Godot.Bootstrap.ServerBoot.UseConsole();
            Lumora.Core.Engine.IsDedicatedServer = true;
            if (!Lumora.Source.Godot.Bootstrap.ServerBoot.ConfigOk())
            {
                LumoraLogger.WriteFile = false;
                GetTree().Quit(Lumora.Source.Godot.Bootstrap.ServerBoot.ConfigFailed);
                return;
            }
            Lumora.Source.Godot.Bootstrap.ServerBoot.EarlySettings();
            if (!own)
                root = Lumora.Source.Godot.Bootstrap.ServerBoot.DataFolder()!;
            own = true;
        }
        else if (!Lumora.Source.Godot.Bootstrap.DiscordManager.PrepareLaunch(root))
        {
            GetTree().Quit();
            return;
        }
        try { Directory.CreateDirectory(root); } catch { }
        PathResolver.Initialize(root);
        StartJitProfile();

        var notes = new List<string>();
        foreach (var legacy in own ? (IEnumerable<string>)Array.Empty<string>() : LegacyRoots(PathResolver.Root))
        {
            try { FoldInto(legacy, PathResolver.Root, notes); }
            catch (Exception ex) { notes.Add($"Data folder: could not fold '{legacy}' in: {ex.Message}"); }
        }
        LumoraLogger.Log($"Data folder: {PathResolver.Root}");
        foreach (var note in notes)
            LumoraLogger.Log(note);
    }

    public override void _ExitTree()
    {
        Lumora.Source.Godot.Bootstrap.DiscordManager.StopLaunchRelay();
        // stopping writes the profile cos .NET doesnt reliably write it on engine exit, ffs
        try { ProfileContext.StartProfileOptimization(null); } catch { }
        base._ExitTree();
    }

    private static AssemblyLoadContext ProfileContext
        => AssemblyLoadContext.GetLoadContext(typeof(PathResolverSetup).Assembly) ?? AssemblyLoadContext.Default;

    // our assemblies load here too, the background compiler just gives up at the first one not loaded yet, useless shit -xlinka
    private static void StartJitProfile()
    {
        try
        {
            var context = ProfileContext;
            string folder = PathResolver.Resolve("jit");
            Directory.CreateDirectory(folder);
            context.SetProfileOptimizationRoot(folder);
            context.StartProfileOptimization(OS.HasFeature("template") ? "game.jitprofile" : "editor.jitprofile");
            LoadReferences(context, typeof(PathResolverSetup).Assembly, new HashSet<string>(StringComparer.Ordinal));
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"JIT profile not started: {ex.Message}");
        }
    }

    private static void LoadReferences(AssemblyLoadContext context, Assembly from, HashSet<string> seen)
    {
        foreach (var reference in from.GetReferencedAssemblies())
        {
            string? name = reference.Name;
            if (name == null || IsPlatformAssembly(name) || !seen.Add(name))
                continue;
            try
            {
                LoadReferences(context, context.LoadFromAssemblyName(reference), seen);
            }
            catch (Exception)
            {
                // optional, loads or doesnt when something first needs it
            }
        }
    }

    // the server assembly only loads in server mode, a game never has it in memory - xlinka
    private static bool IsPlatformAssembly(string name)
        => name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft", StringComparison.Ordinal)
            || name.StartsWith("Godot", StringComparison.Ordinal) || name is "netstandard" or "mscorlib" or "LumoraServer";

    // fold order, a folder nested inside another candidate goes first or its parents pass carries it as one entry
    private static IEnumerable<string> LegacyRoots(string root)
    {
        string godotDir = RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "godot" : "Godot";
        string oldGodotUserDir = Path.Combine(OS.GetDataDir(), godotDir, "app_userdata", PathResolver.FolderName);
        var candidates = new[]
        {
            Path.Combine(oldGodotUserDir, PathResolver.FolderName),
            Path.Combine(OS.GetCacheDir(), PathResolver.FolderName),
            Path.Combine(OS.GetConfigDir(), PathResolver.FolderName),
            Path.Combine(OS.GetDataDir(), PathResolver.FolderName),
            oldGodotUserDir,
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            string full;
            try { full = Path.GetFullPath(candidate); } catch { continue; }
            if (!seen.Add(full) || !Directory.Exists(full))
                continue;
            if (SamePath(full, root) || IsUnder(root, full) || IsUnder(full, root))
                continue;
            yield return full;
        }
    }

    private static void FoldInto(string source, string destination, List<string> notes)
    {
        int moved = 0, kept = 0;
        MergeDirectory(source, destination, ref moved, ref kept);
        TryDeleteEmpty(source);
        if (moved > 0 || kept > 0)
            notes.Add($"Data folder: folded '{source}' in ({moved} moved, {kept} left behind because the folder already had them)");
    }

    // move what the destination lacks, recurse into what it has, never overwrite
    // a file the destination already has stays put, so nothing this session opened gets yanked and nothing newer gets
    // replaced by older
    private static void MergeDirectory(string source, string destination, ref int moved, ref int kept)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.GetDirectories(source))
        {
            string target = Path.Combine(destination, Path.GetFileName(dir));
            if (!Directory.Exists(target) && !File.Exists(target))
            {
                try { Directory.Move(dir, target); moved++; continue; }
                catch { }
            }
            if (Directory.Exists(target))
            {
                MergeDirectory(dir, target, ref moved, ref kept);
                TryDeleteEmpty(dir);
            }
            else
            {
                kept++;
            }
        }
        foreach (var file in Directory.GetFiles(source))
        {
            string target = Path.Combine(destination, Path.GetFileName(file));
            if (File.Exists(target) || Directory.Exists(target))
            {
                kept++;
                continue;
            }
            try { File.Move(file, target); moved++; }
            catch { kept++; }
        }
    }

    private static void TryDeleteEmpty(string directory)
    {
        try
        {
            if (Directory.Exists(directory)
                && Directory.GetFiles(directory).Length == 0
                && Directory.GetDirectories(directory).Length == 0)
                Directory.Delete(directory);
        }
        catch { }
    }

    private static bool SamePath(string a, string b)
        => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsUnder(string path, string ancestor)
        => Normalize(path).StartsWith(Normalize(ancestor) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
