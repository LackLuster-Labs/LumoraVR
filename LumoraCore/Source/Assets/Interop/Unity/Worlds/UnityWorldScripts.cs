// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets.Interop.Scripts;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Logging;
using Lumora.Core.Scripting;
using Lumora.Script;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Unity;

// merge the runtime behaviour document with its serialized script-field document before conversion - xlinka
internal sealed class UnityWorldScripts
{
    private const string BehaviourScript = "45115577ef41a5b4ca741ed302693907";
    private const string BackingField = "_udonSharpBackingUdonBehaviour";
    private const int MaxTextAssetBytes = 1 << 20;

    internal sealed class Found
    {
        public UnityWorldNode Node = null!;
        public PackageScriptClass Class = null!;
        public PackageScriptInstance Instance = null!;
        public readonly Dictionary<string, UnityWorldNode?> References = new(StringComparer.Ordinal);

        // fields that point at a component, by the component's id, and the behaviours among those
        public readonly Dictionary<string, long> ComponentIds = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Found> Behaviours = new(StringComparer.Ordinal);
        public readonly List<long> Ids = new();

        // fields that point at a material, texture, mesh or sound in the package, bound to what the build made of it
        public readonly Dictionary<string, (string Guid, long FileId, string Kind)> Assets = new(StringComparer.Ordinal);
        public PackageScriptConversion? Conversion;
        public bool Placed;

        // the slot the behaviour's graph is packed on, made the first time it is placed or pointed at
        public Slot? Home;
    }

    public readonly List<Found> Behaviours = new();
    public readonly HashSet<UnityDocument> Carried = new();

    internal sealed class Wire
    {
        public UnityWorldNode Control = null!;
        public string Kind = "button";
        public readonly List<(long Target, UnityWorldNode? Node, string Method, int Mode, string Text, bool Flag, float Number)> Calls = new();
    }

    public readonly List<Wire> Wires = new();
    public int UiWired, UiUnwired;

    // the package assets the fields point at, so the import stores and builds them as it does the scene's own
    public readonly HashSet<string> WantedMaterials = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> WantedSkies = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> WantedTextures = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> WantedClips = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<(string Guid, long FileId)> WantedMeshes = new();
    public readonly PackageScriptReport Report = new();
    public int GraphPrograms, GraphsSkipped, NoSource, OldStorage, LeftOut, UiCalls, Unconverted, Distinct, CompiledClean, CompileFailed, Placed;
    public double HarvestSeconds, ConvertSeconds, CompileSeconds, PlaceSeconds;

    private readonly UnityPackageArchive _archive;
    private readonly PackageScriptProgram _program;
    private readonly Dictionary<string, PackageScriptClass?> _classByScript = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _sourceByProgram = new(StringComparer.OrdinalIgnoreCase);

    private UnityWorldScripts(UnityPackageArchive archive, bool createCloudVariables)
    {
        _archive = archive;
        _program = new PackageScriptProgram { CreateCloudVariables = createCloudVariables };
    }

    // ---------------------------------------------------------------- harvest

    // a script reader that falls over leaves the world as it would have been with no scripts, never a failed import
    public static UnityWorldScripts Harvest(UnityPackageArchive archive, UnityWorldScene scene, NodeRegistry registry, bool createCloudVariables)
    {
        try
        {
            return HarvestAll(archive, scene, registry, createCloudVariables);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            Logger.Warn($"UnityWorld: the package scripts could not be read, the world comes in without them: {ex}");
            return new UnityWorldScripts(archive, createCloudVariables);
        }
    }

    private static UnityWorldScripts HarvestAll(UnityPackageArchive archive, UnityWorldScene scene, NodeRegistry registry, bool createCloudVariables)
    {
        var scripts = new UnityWorldScripts(archive, createCloudVariables);
        var clock = Stopwatch.StartNew();
        // a behaviour leans on any script in the project, base classes, enums and partial parts in other files
        foreach (var asset in archive.OfExtension(".cs"))
        {
            if (archive.ReadText(asset) is { } text)
                scripts._program.Add(asset.Path, text);
        }
        scripts.AddGraphs(scene);
        scripts.AddPrograms(scene);
        scripts._program.Build();
        scripts._program.StoreKey = archive.Name;
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (node.Components == null)
                continue;
            foreach (var doc in node.Components)
            {
                if (IsBehaviourDocument(doc))
                    scripts.Read(scene, node, doc);
            }
        }
        scripts.CountLeftOut(scene);
        scripts.ReadWires(scene);
        scripts.LinkBehaviours();
        UnityWorldScriptedParts.Harvest(scene, scripts);
        scripts.HarvestSeconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        scripts.Convert(registry);
        scripts.ConvertSeconds = clock.Elapsed.TotalSeconds;
        return scripts;
    }

    // graph programs get written out as script text first so they go through the same lowering as a script - xlinka
    private readonly HashSet<string> _graphSources = new(StringComparer.Ordinal);
    public int GraphNodes, GraphLeftOut;

    private void AddGraphs(UnityWorldScene scene)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var api = PackageScriptApi.Shared;
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (node.Components == null)
                continue;
            foreach (var doc in node.Components)
            {
                if (doc.ClassId != UnityWorldObjects.MonoBehaviourClass || doc["m_Script"]?.Ref.Guid != BehaviourScript
                    || doc["programSource"]?.Ref.Guid is not { Length: > 0 } programGuid || !seen.Add(programGuid))
                    continue;
                var program = _archive.Find(programGuid);
                if (program == null || _archive.ReadText(program) is not { } text || !text.Contains("graphData:", StringComparison.Ordinal))
                    continue;
                try
                {
                    var asset = UnityYaml.Parse(text).FirstOrDefault(d => d.ClassId == UnityWorldObjects.MonoBehaviourClass);
                    if (asset?["graphData"] == null)
                        continue;
                    var written = UnityGraphSource.Write(asset, api, UnityGraphSource.ClassName(program.Name));
                    if (written == null || written.Events == 0)
                        continue;
                    var path = program.Path + ".graph.cs";
                    _program.Add(path, written.Text);
                    _sourceByProgram[programGuid] = path;
                    _graphSources.Add(path);
                    GraphNodes += written.Nodes;
                    GraphLeftOut += written.LeftOut;
                }
                catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
                {
                    Logger.Warn($"UnityWorld: the graph program '{program.Path}' did not read: {ex.Message}");
                }
            }
        }
    }

    // ---------------------------------------------------------------- programs with no script

    // lift each compiled program once and prefer actual source over an empty class stub - xlinka
    private readonly HashSet<string> _liftedSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _liftByAsset = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, UnityPackageAsset>? _compiledByName;
    public int LiftedPrograms, LiftedBehaviours, LiftFailed, LiftedStepped, LiftedLookups;

    // the behaviour's own script or a proxy standing in for it with the program and values - xlinka
    internal static bool IsBehaviourDocument(UnityDocument doc) => doc.ClassId == UnityWorldObjects.MonoBehaviourClass
        && (doc["m_Script"]?.Ref.Guid == BehaviourScript || doc["serializedProgramAsset"] != null && doc["serializedPublicVariablesBytesString"] != null);

    private static string? ProgramKey(UnityDocument doc)
        => doc["programSource"]?.Ref.Guid is { Length: > 0 } source ? source : doc["serializedProgramAsset"]?.Ref.Guid is { Length: > 0 } compiled ? compiled : null;

    private void AddPrograms(UnityWorldScene scene)
    {
        var api = PackageScriptApi.Shared;
        // every class the package's scripts declare, by full name, with whether it has anything in it
        var declared = new Dictionary<string, (string Path, bool Code)>(StringComparer.Ordinal);
        foreach (var file in _program.Files)
        {
            foreach (var type in file.Types)
                Declare(type, file.Path, declared);
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var wanted = new List<(string Key, UnityPackageAsset Asset)>();
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (node.Components == null)
                continue;
            foreach (var doc in node.Components)
            {
                if (!IsBehaviourDocument(doc) || ProgramKey(doc) is not { } key || !seen.Add(key))
                    continue;
                if (_sourceByProgram.TryGetValue(key, out var known) && known != null)
                    continue;
                if (SourceOf(key) is { } script && declared.Values.Any(d => d.Code && string.Equals(d.Path, script, StringComparison.OrdinalIgnoreCase)))
                    continue;
                // the world's walking speeds and height limits keep the stand-ins made for them
                if (StandinKind(UnityBehaviourValues.Read(doc["serializedPublicVariablesBytesString"]?.Text)) != null)
                    continue;
                if (CompiledProgram(key, doc) is { } asset)
                    wanted.Add((key, asset));
            }
        }
        if (wanted.Count == 0)
            return;
        // keyed by compile number so a class lookup in one lift names the class another becomes - xlinka
        var classes = new Dictionary<long, string>();
        foreach (var asset in _compiledByName!.Values)
        {
            if (Decoded(asset) is { TypeId: { } id } program && declared.TryGetValue(PackageProgramLifter.ClassNameOf(program, asset.Name), out var own) && own.Code)
                classes.TryAdd(id, PackageProgramLifter.ClassNameOf(program, asset.Name));
        }
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, asset) in wanted)
        {
            if (names.ContainsKey(asset.Guid) || Decoded(asset) is not { } program)
                continue;
            var fullName = PackageProgramLifter.ClassNameOf(program, UnityGraphSource.ClassName(asset.Name));
            if (declared.TryGetValue(fullName, out var own) && own.Code)
            {
                names[asset.Guid] = fullName;
                continue;
            }
            var unique = fullName;
            for (int n = 2; declared.ContainsKey(unique) || names.ContainsValue(unique); n++)
                unique = fullName + "Lifted" + n.ToString(CultureInfo.InvariantCulture);
            names[asset.Guid] = unique;
            if (program.TypeId is { } id)
                classes[id] = unique;
        }
        var fields = PackageProgramLifter.FieldTypes(_compiledByName!.Values.Select(Decoded).OfType<PackageProgram>());
        var bases = new List<(string Name, string Base)>();
        foreach (var (key, asset) in wanted)
        {
            if (LiftProgram(asset, api, declared, names, classes, fields, bases) is { } path)
                _sourceByProgram[key] = path;
        }
        if (bases.Count > 0)
            _program.Add("lifted.bases.cs", PackageProgramLifter.BaseText(bases));
    }

    private readonly Dictionary<string, PackageProgram?> _decoded = new(StringComparer.OrdinalIgnoreCase);

    private PackageProgram? Decoded(UnityPackageAsset asset)
    {
        if (_decoded.TryGetValue(asset.Guid, out var known))
            return known;
        var program = _archive.ReadText(asset) is { } text && text.Contains("serializedProgramCompressedBytes:", StringComparison.Ordinal)
            ? PackageProgramReader.FromAsset(text, out _) : null;
        _decoded[asset.Guid] = program;
        return program;
    }

    private static void Declare(PackageScriptTypeDeclaration type, string path, Dictionary<string, (string, bool)> into)
    {
        if (type.Kind is "class" or "struct")
        {
            bool code = type.Members.Count > 0;
            if (!into.TryGetValue(type.FullName, out var held) || code && !held.Item2)
                into[type.FullName] = (path, code);
        }
        foreach (var nested in type.Nested)
            Declare(nested, path, into);
    }

    // the one named after its program asset, else the one it points at, else the one that asset points at - xlinka
    private UnityPackageAsset? CompiledProgram(string key, UnityDocument doc)
    {
        if (_compiledByName == null)
        {
            _compiledByName = new Dictionary<string, UnityPackageAsset>(StringComparer.OrdinalIgnoreCase);
            foreach (var asset in _archive.OfExtension(".asset"))
            {
                if (asset.Path.Contains("/SerializedUdonPrograms/", StringComparison.OrdinalIgnoreCase))
                    _compiledByName.TryAdd(asset.Name, asset);
            }
        }
        if (_compiledByName.TryGetValue(key, out var byName) && HoldsProgram(byName))
            return byName;
        if (doc["serializedProgramAsset"]?.Ref.Guid is { Length: > 0 } pointed && _archive.Find(pointed) is { } direct && HoldsProgram(direct))
            return direct;
        if (_archive.Find(key) is { } source && _archive.ReadText(source) is { } text)
        {
            int at = text.IndexOf("serializedUdonProgramAsset:", StringComparison.Ordinal);
            int guid = at < 0 ? -1 : text.IndexOf("guid: ", at, StringComparison.Ordinal);
            if (guid > 0 && guid + 38 <= text.Length && _archive.Find(text.Substring(guid + 6, 32)) is { } named && HoldsProgram(named))
                return named;
        }
        return null;
    }

    private bool HoldsProgram(UnityPackageAsset asset)
        => asset.Extension == ".asset" && _archive.ReadText(asset) is { } text && text.Contains("serializedProgramCompressedBytes:", StringComparison.Ordinal);

    // a program lifted into script text beside its asset, or the script of its class when the package has that after all
    private string? LiftProgram(UnityPackageAsset asset, PackageScriptApi api, Dictionary<string, (string Path, bool Code)> declared,
        Dictionary<string, string> names, Dictionary<long, string> classes, Dictionary<string, string> fields, List<(string Name, string Base)> bases)
    {
        if (_liftByAsset.TryGetValue(asset.Guid, out var known))
            return known;
        string? result = null;
        var program = Decoded(asset);
        if (program == null || !names.TryGetValue(asset.Guid, out var name))
        {
            LiftFailed++;
            _liftByAsset[asset.Guid] = null;
            return null;
        }
        if (declared.TryGetValue(name, out var own) && own.Code)
        {
            _liftByAsset[asset.Guid] = own.Path;
            return own.Path;
        }
        var lifted = PackageProgramLifter.Lift(program, api, name, classes, fields);
        if (lifted.Usable)
        {
            var path = asset.Path + ".lift.cs";
            if (_program.Add(path, lifted.Text))
            {
                result = path;
                _liftedSources.Add(path);
                declared[name] = (path, true);
                bases.AddRange(PackageProgramLifter.BaseChain(program));
                LiftedPrograms++;
                LiftedStepped += lifted.Stepped;
                LiftedLookups += lifted.Lookups;
            }
        }
        if (result == null)
        {
            LiftFailed++;
            Logger.Warn($"UnityWorld: the compiled program '{asset.Path}' did not lift: {string.Join("; ", lifted.Problems.Take(3))}");
        }
        _liftByAsset[asset.Guid] = result;
        return result;
    }

    // unsupported height limits remain visible as placeholders - xlinka
    internal sealed class Standin
    {
        public UnityWorldNode Node = null!;
        public string Kind = string.Empty;
        public List<(string Name, object? Value)> Values = new();
    }

    public readonly List<Standin> Standins = new();
    public readonly List<string> NoSourceUnknown = new();
    public int PaceSettings, StubPrograms;

    private void NoSourceProgram(UnityWorldScene scene, UnityWorldNode node, UnityDocument backing)
    {
        NoSource++;
        var values = UnityBehaviourValues.Read(backing["serializedPublicVariablesBytesString"]?.Text);
        var names = values.Select(v => v.Name).ToHashSet(StringComparer.Ordinal);
        string? kind = StandinKind(values);
        if (kind == null)
        {
            NoSourceUnknown.Add(node.Name + ": " + string.Join(", ", names.OrderBy(n => n, StringComparer.Ordinal)));
            return;
        }
        Standins.Add(new Standin { Node = node, Kind = kind, Values = values });
        node.Scripted = true;
    }

    private static string? StandinKind(List<(string Name, object? Value)> values)
    {
        var names = values.Select(v => v.Name).ToHashSet(StringComparer.Ordinal);
        return names.Contains("walkSpeed") && names.Contains("runSpeed") && names.Contains("jumpImpulse") ? "pace"
            : names.Contains("minimumHeight") && names.Contains("maximumHeight") ? "height" : null;
    }

    private static string Number(List<(string Name, object? Value)> values, string name, double fallback)
    {
        double value = fallback;
        foreach (var (key, held) in values)
        {
            if (key == name && held is double number && double.IsFinite(number))
                value = number;
        }
        return ((float)value).ToString("R", CultureInfo.InvariantCulture) + "f";
    }

    // the walking speeds as a start that sets this machine's person's pace, the rest a card saying what it was
    private void PlaceStandin(Standin standin)
    {
        if (standin.Node.Slot is not { IsDestroyed: false } host)
            return;
        var values = standin.Values;
        string text, name;
        if (standin.Kind == "pace")
        {
            name = "Player Speeds";
            text = "loom 1;\n\non OnStart() {\n    SetUserMovePace(user: MachineUser(), walk: " + Number(values, "walkSpeed", 2) + ", run: " + Number(values, "runSpeed", 4)
                + ", jump: " + Number(values, "jumpImpulse", 3) + ");\n}\n";
        }
        else
        {
            name = "Avatar Height Limits";
            text = "loom 1;\n\nnode limits = " + Lumora.Script.NodePlaceholder.For("AvatarHeightLimits") + "(minimum: " + Number(values, "minimumHeight", 0.2)
                + ", maximum: " + Number(values, "maximumHeight", 5) + ");\n";
        }
        var parsed = LoomText.Parse(text, ScriptEnvironment.Registry);
        if (!parsed.Success || parsed.Graph == null)
        {
            Logger.Warn($"UnityWorld: the stand-in for '{host.Name.Value}' did not read: {string.Join("; ", parsed.Diagnostics.Take(3))}");
            return;
        }
        var graph = parsed.Graph;
        ScriptGraphLayout.Arrange(graph, GraphLanguage.Script);
        var holder = host.AddSlot(name);
        ScriptGraphPacking.MakeNodes(holder, graph, Array.Empty<IWorldElement?>(), ScriptGraphPlacement.Above(holder, ScriptGraphLayout.Extent(graph, GraphLanguage.Script)), packed: true);
        if (standin.Kind == "pace")
            PaceSettings++;
        else
            StubPrograms++;
    }

    // with fill on it only gives what the field copy beside the behaviour left out - xlinka
    private void ReadTable(UnityWorldScene scene, Found found, UnityDocument backing, bool fill = false)
    {
        var objects = backing["publicVariablesUnityEngineObjects"] as UnitySeq;
        foreach (var (name, value) in UnityBehaviourValues.Read(backing["serializedPublicVariablesBytesString"]?.Text))
        {
            if (found.Class.Field(name) is not { Kind: PackageScriptMemberKind.Field } || fill && found.Instance.Values.ContainsKey(name))
                continue;
            found.Instance.Values[name] = TableValue(scene, found, value, objects, name);
        }
    }

    private PackageScriptValue TableValue(UnityWorldScene scene, Found found, object? value, UnitySeq? objects, string key)
    {
        switch (value)
        {
            case UnityBehaviourValues.ObjectIndex index:
                return objects != null && index.Index >= 0 && index.Index < objects.Items.Count ? Value(scene, found, objects.Items[index.Index], key) : PackageScriptValue.To(null);
            case bool flag:
                return PackageScriptValue.Of(flag);
            case double number:
                return PackageScriptValue.Of(number);
            case string text:
                return PackageScriptValue.Of(text);
            case double[] lanes:
                return PackageScriptValue.Of(lanes);
            case List<object?> items:
                {
                    var list = new PackageScriptValue { Kind = PackageScriptValueKind.List };
                    for (int i = 0; i < items.Count; i++)
                        list.Items.Add(TableValue(scene, found, items[i], objects, key + "[" + i.ToString(CultureInfo.InvariantCulture) + "]"));
                    return list;
                }
        }
        return PackageScriptValue.Nothing;
    }

    private void Read(UnityWorldScene scene, UnityWorldNode node, UnityDocument backing)
    {
        var programGuid = ProgramKey(backing);
        var source = programGuid != null ? SourceOf(programGuid) : null;
        if (source == null)
        {
            if (programGuid != null && _sourceByProgram.TryGetValue(programGuid, out var kind) && kind == "graph")
                GraphsSkipped++;
            else
                NoSourceProgram(scene, node, backing);
            return;
        }
        var owner = ClassOf(source);
        if (owner == null)
        {
            NoSource++;
            return;
        }
        UnityDocument? proxy = null;
        foreach (var doc in node.Components!)
        {
            if (doc.ClassId == UnityWorldObjects.MonoBehaviourClass && doc[BackingField]?.Ref.FileId == backing.FileId && backing.FileId != 0)
            {
                proxy = doc;
                break;
            }
        }
        var found = new Found
        {
            Node = node,
            Class = owner,
            Instance = new PackageScriptInstance { ObjectName = node.Name, SyncMethod = backing["_syncMethod"]?.Int() ?? 0, EmptyStaysEmpty = proxy != null },
        };
        bool lifted = _liftedSources.Contains(source);
        if (lifted)
            LiftedBehaviours++;
        if (proxy != null)
        {
            ReadFields(scene, found, proxy);
            if (lifted)
                ReadTable(scene, found, backing, fill: true);
        }
        else if (_graphSources.Contains(source) || lifted)
        {
            ReadTable(scene, found, backing);
            if (!lifted)
                GraphPrograms++;
        }
        else
            OldStorage++;
        Carried.Add(backing);
        if (proxy != null)
            Carried.Add(proxy);
        found.Ids.Add(backing.FileId);
        if (proxy != null)
            found.Ids.Add(proxy.FileId);
        Behaviours.Add(found);
    }

    // a field holding another behaviour gets its graph whichever of its two documents it points at. any text a
    // behaviour was saved with could be an event name so the by-name entries learn them all - xlinka
    private void LinkBehaviours()
    {
        var byId = new Dictionary<long, Found>();
        foreach (var found in Behaviours)
        {
            foreach (long id in found.Ids)
            {
                if (id != 0)
                    byId.TryAdd(id, found);
            }
        }
        var names = _program.Reach.EventNames;
        foreach (var found in Behaviours)
        {
            foreach (var (key, id) in found.ComponentIds)
            {
                if (byId.TryGetValue(id, out var other))
                    found.Behaviours[key] = other;
            }
            foreach (var value in found.Instance.Values.Values)
                Texts(value, names);
            // a text a by-name read or write uses names a field on another script's graph - xlinka
            foreach (var (key, value) in found.Instance.Values)
            {
                if (value.Kind != PackageScriptValueKind.String || string.IsNullOrEmpty(value.Text) || value.Text.Length > 256)
                    continue;
                if (_program.Reach.NameFieldsRead.Contains(key))
                    _program.Reach.Read.Add(value.Text);
                if (_program.Reach.NameFieldsWritten.Contains(key))
                    _program.Reach.Written.Add(value.Text);
            }
        }
    }

    private static void Texts(PackageScriptValue value, HashSet<string> into)
    {
        if (value.Kind == PackageScriptValueKind.String && !string.IsNullOrEmpty(value.Text) && value.Text.Length <= 256)
            into.Add(value.Text);
        foreach (var item in value.Items)
            Texts(item, into);
    }

    // the behaviour names its program asset, the program asset names its script. a graph program has no script, it is counted
    private string? SourceOf(string programGuid)
    {
        if (_sourceByProgram.TryGetValue(programGuid, out var known))
            return known is null or "graph" ? null : known;
        string? result = null;
        var program = _archive.Find(programGuid);
        if (program != null && _archive.ReadText(program) is { } text)
        {
            try
            {
                var doc = UnityYaml.Parse(text).FirstOrDefault(d => d.ClassId == UnityWorldObjects.MonoBehaviourClass);
                if (doc?["sourceCsScript"]?.Ref.Guid is { } scriptGuid && _archive.Find(scriptGuid) is { } script && script.Extension == ".cs")
                    result = script.Path;
                else if (doc?["graphData"] != null)
                    result = "graph";
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
            {
                result = null;
            }
        }
        _sourceByProgram[programGuid] = result;
        return result is "graph" ? null : result;
    }

    private PackageScriptClass? ClassOf(string path)
    {
        if (_classByScript.TryGetValue(path, out var known))
            return known;
        var owner = _program.ClassOfFile(path);
        if (owner != null && (!owner.IsBehaviour || owner.IsAbstract))
            owner = null;
        _classByScript[path] = owner;
        return owner;
    }

    // prefab overrides are already applied here. object refs key by field so instances that only differ in what they
    // point at share one conversion - xlinka
    private void ReadFields(UnityWorldScene scene, Found found, UnityDocument proxy)
    {
        foreach (var field in found.Class.AllFields())
        {
            if (field.Kind != PackageScriptMemberKind.Field || proxy[field.Name] is not { } raw)
                continue;
            found.Instance.Values[field.Name] = Value(scene, found, raw, field.Name);
        }
    }

    private PackageScriptValue Value(UnityWorldScene scene, Found found, UnityNode raw, string key)
    {
        switch (raw)
        {
            case UnitySeq seq:
                {
                    var list = new PackageScriptValue { Kind = PackageScriptValueKind.List };
                    for (int i = 0; i < seq.Items.Count; i++)
                        list.Items.Add(Value(scene, found, seq.Items[i], key + "[" + i.ToString(CultureInfo.InvariantCulture) + "]"));
                    return list;
                }
            case UnityMap map:
                {
                    if (map["fileID"] != null)
                    {
                        var reference = map.Ref;
                        if (!string.IsNullOrEmpty(reference.Guid))
                            return AssetValue(found, key, reference.Guid!, reference.FileId);
                        if (reference.FileId == 0)
                            return PackageScriptValue.To(null);
                        var target = scene.NodeOfReference(reference.FileId);
                        found.References[key] = target;
                        found.ComponentIds[key] = reference.FileId;
                        if (target != null)
                            target.Scripted = true;
                        return PackageScriptValue.To(key);
                    }
                    if (map["m_Bits"] is { } bits)
                        return PackageScriptValue.Of((double)bits.Long());
                    // a web address is kept as its text
                    if (map["url"] is UnityScalar address)
                        return PackageScriptValue.Of(address.Value);
                    var lanes = Lanes(map, "x", "y", "z", "w") ?? Lanes(map, "r", "g", "b", "a");
                    if (lanes != null)
                        return PackageScriptValue.Of(lanes);
                    return PackageScriptValue.Nothing;
                }
            case UnityScalar scalar:
                return PackageScriptValue.Of(scalar.Value);
        }
        return PackageScriptValue.Nothing;
    }

    private static double[]? Lanes(UnityMap map, params string[] names)
    {
        var lanes = new List<double>();
        foreach (var name in names)
        {
            if (map[name] is not { } lane)
                break;
            lanes.Add(lane.Float());
        }
        return lanes.Count >= 2 ? lanes.ToArray() : null;
    }

    // text is its words, materials pictures meshes and sounds bind to what the build made, anything else drops - xlinka
    private PackageScriptValue AssetValue(Found found, string key, string guid, long fileId)
    {
        var asset = _archive.Find(guid);
        if (asset?.Extension is ".txt" or ".json" or ".csv" or ".xml" or ".md" or ".bytes" && asset.Size <= MaxTextAssetBytes && _archive.ReadText(asset) is { } text)
            return PackageScriptValue.Of(text);
        if (asset == null)
            return PackageScriptValue.To(null);
        string? kind = null;
        // an object inside an asset file goes by its class, a file of its own by its extension
        int saved = UnityPackageArchive.IsSavedAsset(asset) ? _archive.ClassOf(guid) : 0;
        bool material = asset.Extension.Equals(".mat", StringComparison.OrdinalIgnoreCase) || saved == 21;
        if (material && IsSky(guid))
        {
            // a sky material is made a sky of ours, for a script that puts it up
            kind = "sky";
            WantedSkies.Add(guid);
        }
        else if (material)
        {
            kind = "material";
            WantedMaterials.Add(guid);
        }
        else if (UnityPackageImporter.ReadableImages.Contains(asset.Extension) || saved is UnityTexturePixels.TextureClass or UnityTexturePixels.SpriteClass)
        {
            kind = "texture";
            WantedTextures.Add(guid);
        }
        else if (UnityCandidateFinder.IsModelFile(asset) || saved == 43 || asset.Extension.Equals(".asset", StringComparison.OrdinalIgnoreCase) && fileId != 0
            && found.Class.Field(key.Split('[')[0])?.Type?.Last == "Mesh")
        {
            kind = "mesh";
            WantedMeshes.Add((guid, fileId));
        }
        else if (Lumora.Audio.AudioDecoders.IsSupportedExtension(asset.Extension))
        {
            kind = "clip";
            WantedClips.Add(guid);
        }
        if (kind == null)
            return PackageScriptValue.To(null);
        found.Assets[key] = (guid, fileId, kind);
        return PackageScriptValue.To(key);
    }

    private readonly Dictionary<string, bool> _skyMaterials = new(StringComparer.OrdinalIgnoreCase);

    private bool IsSky(string key)
    {
        if (_skyMaterials.TryGetValue(key, out bool known))
            return known;
        bool sky = false;
        try
        {
            sky = UnityMaterialData.Parse(_archive.ObjectText(key)) is { } mat && UnityWorldSky.IsSkyMaterial(mat);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
        {
            sky = false;
        }
        _skyMaterials[key] = sky;
        return sky;
    }

    // behaviours on objects the import leaves out, editor only ones, and the UI button calls into scripts
    private void CountLeftOut(UnityWorldScene scene)
    {
        if (scene.Graph == null)
            return;
        foreach (var obj in scene.Graph.Objects)
        {
            foreach (var doc in obj.Components)
            {
                if (doc.ClassId != UnityWorldObjects.MonoBehaviourClass)
                    continue;
                if (IsBehaviourDocument(doc) && scene.NodeOf(obj) == null)
                    LeftOut++;
                if (doc["m_OnClick"]?["m_PersistentCalls"]?["m_Calls"] is UnitySeq calls)
                {
                    foreach (var call in calls.Items)
                    {
                        if (call["m_MethodName"]?.Text == "SendCustomEvent")
                            UiCalls++;
                    }
                }
            }
        }
    }

    private void ReadWires(UnityWorldScene scene)
    {
        foreach (var node in UnityWorldScene.All(scene.Roots))
        {
            if (!node.InUi || node.Components == null)
                continue;
            foreach (var doc in node.Components)
            {
                string? kind = UnityWorldUi.IsButton(doc) ? "button" : UnityWorldUi.IsToggle(doc) ? "toggle" : UnityWorldUi.IsSlider(doc) ? "slider"
                    : UnityWorldUiControls.IsDropdown(doc) && !UnityWorldDropdowns.IsBare(doc) ? "dropdown" : null;
                List<UnityNode>? calls = kind != null && UnityWorldUi.Calls(doc) is { } listed ? listed.Items : null;
                // a text field calls when an edit ends, a picture with a pointer trigger when it is pressed
                if (kind == null && UnityWorldUiControls.IsInputField(doc))
                    (kind, calls) = ("input", UnityWorldUiControls.FieldCalls(doc).ToList());
                else if (kind == null && UnityWorldUiControls.IsEventTrigger(doc))
                    (kind, calls) = ("button", UnityWorldUiControls.PressCalls(doc).ToList());
                if (kind == null || calls is not { Count: > 0 })
                    continue;
                var wire = new Wire { Control = node, Kind = kind };
                foreach (var call in calls)
                {
                    long target = call["m_Target"]?.Ref.FileId ?? 0;
                    var method = call["m_MethodName"]?.Text ?? string.Empty;
                    var arguments = call["m_Arguments"];
                    var text = arguments?["m_StringArgument"]?.Text ?? string.Empty;
                    var reached = scene.NodeOfReference(target);
                    int mode = call["m_Mode"]?.Int(1) ?? 1;
                    wire.Calls.Add((target, reached, method, mode, text, (arguments?["m_BoolArgument"]?.Int() ?? 0) != 0,
                        (mode == 3 ? arguments?["m_IntArgument"] : arguments?["m_FloatArgument"])?.Float() ?? 0f));
                    if (method == "SendCustomEvent" && text.Length > 0)
                        _program.Reach.EventNames.Add(text);
                    if (reached != null)
                        reached.Scripted = true;
                }
                Wires.Add(wire);
            }
        }
    }

    // ---------------------------------------------------------------- conversion

    // instances with the same values and the same empty references read the same text, so they share one
    private void Convert(NodeRegistry registry)
    {
        var api = PackageScriptApi.Shared;
        var cache = new Dictionary<string, PackageScriptConversion>(StringComparer.Ordinal);
        foreach (var found in Behaviours)
        {
            var key = found.Class.FullName + "|" + string.Join(";", found.Instance.Values.OrderBy(v => v.Key, StringComparer.Ordinal)
                .Select(v => v.Key + "=" + Fingerprint(v.Value, found)));
            if (!cache.TryGetValue(key, out var conversion))
            {
                try
                {
                    conversion = PackageScriptLowerer.Convert(_program, api, registry, found.Class, found.Instance);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Logger.Warn($"UnityWorld: script {found.Class.Name} could not be converted: {ex.Message}");
                    conversion = null;
                }
                if (conversion != null)
                {
                    cache[key] = conversion;
                    Distinct++;
                    Report.Add(conversion.Report);
                }
            }
            found.Conversion = conversion;
            if (conversion?.Graph == null)
            {
                Unconverted++;
                continue;
            }
            found.Node.Scripted = true;
            if (conversion.UsesTriggers || conversion.UsesInteract || conversion.UsesPickup)
                found.Node.KeepTriggers = true;
        }
    }

    private static string Fingerprint(PackageScriptValue value, Found found) => value.Kind switch
    {
        PackageScriptValueKind.Reference => value.Reference is string key && (found.References.GetValueOrDefault(key) != null || found.Assets.ContainsKey(key)) ? "ref" : "none",
        PackageScriptValueKind.List => "[" + string.Join(",", value.Items.Select(i => Fingerprint(i, found))) + "]",
        _ => value.ToString(),
    };

    // ---------------------------------------------------------------- placement

    // compile each converted graph once then bind and pack it under its object - xlinka
    public async Task PlaceAsync(World world, Slot root, UnityImportResult result, Func<Action, Task> onWorld, CancellationToken cancel,
        Func<string, long, string, IWorldElement?>? assets = null)
    {
        _assets = assets;
        if (Behaviours.Count == 0 && Standins.Count == 0)
            return;
        var clock = Stopwatch.StartNew();
        var compiled = new Dictionary<PackageScriptConversion, bool>(ReferenceEqualityComparer.Instance);
        foreach (var conversion in Behaviours.Select(b => b.Conversion).Where(c => c?.Graph != null).Distinct())
        {
            cancel.ThrowIfCancellationRequested();
            ScriptGraphLayout.Arrange(conversion!.Graph!, GraphLanguage.Script);
            try
            {
                var outcome = await ScriptEnvironment.CompileAsync(conversion.Graph!).ConfigureAwait(false);
                bool clean = outcome.Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error);
                compiled[conversion] = clean;
                if (clean)
                    CompiledClean++;
                else
                    CompileFailed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                compiled[conversion] = false;
                CompileFailed++;
                Logger.Warn($"UnityWorld: script {conversion.ClassName} did not compile: {ex.Message}");
            }
        }
        CompileSeconds = clock.Elapsed.TotalSeconds;
        clock.Restart();

        // an import's graphs start together, no flow runs till the last is placed and running, same on load - xlinka
        var pending = new Queue<Found>(Behaviours.Where(b => b.Conversion?.Graph != null && b.Node.Slot is { IsDestroyed: false }));
        ScriptStartTogether? together = null;
        if (pending.Count > 0)
        {
            await onWorld(() =>
            {
                if (root.IsDestroyed)
                    return;
                together = root.GetComponent<ScriptStartTogether>() ?? root.AttachComponent<ScriptStartTogether>();
                together.Gathering.Value = true;
            }).ConfigureAwait(false);
        }
        if (together == null && Wires.Count > 0)
        {
            await onWorld(() =>
            {
                if (root.IsDestroyed)
                    return;
                together = root.GetComponent<ScriptStartTogether>() ?? root.AttachComponent<ScriptStartTogether>();
                together.Gathering.Value = true;
            }).ConfigureAwait(false);
        }
        // a behaviour's graph is made a slice at a time too, the table's main one alone was a third of a second in one
        // frame - xlinka
        ScriptGraphMaker? making = null;
        Found? makingFor = null;
        try
        {
            while (pending.Count > 0 || making != null)
            {
                cancel.ThrowIfCancellationRequested();
                await onWorld(() =>
                {
                    long started = Stopwatch.GetTimestamp();
                    while (pending.Count > 0 || making != null)
                    {
                        long left = PlaceSliceTicks - (Stopwatch.GetTimestamp() - started);
                        if (left <= 0)
                            break;
                        if (making == null)
                        {
                            makingFor = pending.Dequeue();
                            making = Begin(makingFor, root);
                        }
                        if (making.Step(left))
                        {
                            makingFor!.Placed = true;
                            Placed++;
                            making = null;
                        }
                    }
                }).ConfigureAwait(false);
            }
            var wires = new Queue<Wire>(Wires);
            while (wires.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                await onWorld(() =>
                {
                    var slice = Stopwatch.StartNew();
                    while (wires.Count > 0 && slice.Elapsed.TotalMilliseconds < 4)
                        PlaceWire(wires.Dequeue());
                }).ConfigureAwait(false);
            }
            if (Standins.Count > 0)
            {
                await onWorld(() =>
                {
                    foreach (var standin in Standins)
                        PlaceStandin(standin);
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            // a graph left half made groups what it has
            if (making is { } unfinished)
                await onWorld(unfinished.Abandon).ConfigureAwait(false);
            if (together != null)
            {
                await onWorld(() =>
                {
                    if (!together.IsDestroyed)
                        together.Gathering.Value = false;
                }).ConfigureAwait(false);
            }
        }
        PlaceSeconds = clock.Elapsed.TotalSeconds;
        result.Notes.Add(UnityImportLocale.ScriptsConverted(Placed, CompiledClean, Report.CallsPlaceholder).Resolve());
        if (LiftedBehaviours > 0)
            result.Notes.Add(UnityImportLocale.ScriptsLifted(LiftedBehaviours, LiftedPrograms).Resolve());
        if (NoSource > 0)
            result.Notes.Add(UnityImportLocale.ScriptsWithoutSource(NoSource, PaceSettings, StubPrograms).Resolve());
        Logger.Log($"UnityWorld: lifted {LiftedPrograms} compiled programs for {LiftedBehaviours} behaviours ({LiftedStepped} methods as steps, {LiftedLookups} lookups by class, {LiftFailed} did not lift)");
        Logger.Log($"UnityWorld: scripts {Behaviours.Count} found with source, {Placed} placed, {Distinct} distinct graphs ({CompiledClean} compile clean, "
            + $"{CompileFailed} not), {Unconverted} did not convert; {GraphPrograms} from node graphs ({GraphNodes} nodes, {GraphLeftOut} left out), "
            + $"{GraphsSkipped} graphs skipped, {NoSource} without source ({PaceSettings} walking speeds, {StubPrograms} placeholders), {OldStorage} without proxy values, "
            + $"{LeftOut} on objects the import leaves out, {UiCalls} UI button calls into scripts with no UI here; harvest {HarvestSeconds:0.00} s, "
            + $"convert {ConvertSeconds:0.00} s, compile {CompileSeconds:0.00} s, place {PlaceSeconds:0.00} s");
    }

    // a behaviour's own slot under its object, named and tagged for its class so a lookup by class finds it
    internal static Slot HomeFor(Slot host, string className)
    {
        var home = host.AddSlot(className);
        home.Tag.Value = className;
        return home;
    }

    private static Slot? HomeOf(Found found)
    {
        if (found.Home is { IsDestroyed: false } made)
            return made;
        if (found.Node.Slot is not { IsDestroyed: false } host)
            return null;
        return found.Home = HomeFor(host, found.Class.Name);
    }

    private Func<string, long, string, IWorldElement?>? _assets;
    private Dictionary<long, Found>? _byId;

    // each control callback needs its own flow so a missing target does not stop the rest - xlinka
    private void PlaceWire(Wire wire)
    {
        if (wire.Control.Slot is not { IsDestroyed: false } control)
            return;
        if (_byId == null)
        {
            _byId = new Dictionary<long, Found>();
            foreach (var found in Behaviours)
                foreach (long id in found.Ids)
                    if (id != 0)
                        _byId.TryAdd(id, found);
        }
        var text = new StringBuilder();
        var bound = new List<IWorldElement?>();
        text.Append("loom 1;\n\nref slot control = \"control\";\n");
        bound.Add(control);
        string source = "control";
        if (wire.Kind != "button")
        {
            IWorldElement? field = wire.Kind switch
            {
                "toggle" => control.GetComponent<Helio.UI.Checkbox>()?.IsChecked,
                "input" => control.GetComponent<Helio.UI.TextInput>()?.Text,
                "dropdown" => control.GetComponent<Helio.UI.Dropdown>()?.Selected,
                _ => control.GetComponent<Helio.UI.Slider>()?.Value,
            };
            if (field == null)
                return;
            text.Append("ref anyfield changed = \"changed\";\n");
            bound.Add(field);
            source = "changed";
        }
        var bodies = new List<string>();
        foreach (var call in wire.Calls)
        {
            string? body = null;
            string name = "t" + bound.Count.ToString(CultureInfo.InvariantCulture);
            if (_byId.TryGetValue(call.Target, out var behaviour) && HomeOf(behaviour) is { } home)
            {
                if (call.Method == "SendCustomEvent" && call.Text.Length > 0)
                    body = $"RunScriptFunction<eventName:string|>(target: {name}, function: \"NamedEvent\", eventName: {Quote(call.Text)});";
                else if (call.Method == "Interact")
                    body = $"RunScriptFunction<|>(target: {name}, function: \"Interact\");";
                if (body != null)
                    bound.Add(home);
            }
            else if (call.Method == "SetActive" && call.Node?.Slot is { IsDestroyed: false } target)
            {
                string active = call.Mode == 0 && wire.Kind == "toggle"
                    ? "GetField<bool>(field: FieldNamed<bool>(component: FindComponent(slot: control, type: \"Checkbox\"), name: \"IsChecked\"))"
                    : call.Flag ? "true" : "false";
                body = $"SetSlotActive(slot: {name}, active: {active});";
                bound.Add(target);
            }
            else if (call.Node?.Slot is { IsDestroyed: false } other && PropertyCall(wire.Kind, call.Method, call.Mode, call.Flag, call.Number, other, name) is { } set)
            {
                body = set;
                bound.Add(other);
            }
            if (body == null)
            {
                UiUnwired++;
                continue;
            }
            text.Append($"ref slot {name} = \"{name}\";\n");
            bodies.Add(body);
        }
        if (bodies.Count == 0)
            return;
        text.Append('\n');
        string trigger = wire.Kind == "button" ? $"OnPressed(source: {source})" : $"OnFieldChanged(source: {source})";
        foreach (var body in bodies)
            text.Append($"on {trigger} {{\n    {body}\n}}\n");
        var parsed = LoomText.Parse(text.ToString(), ScriptEnvironment.Registry);
        if (!parsed.Success || parsed.Graph == null)
        {
            Logger.Warn($"UnityWorld: the calls on '{control.Name.Value}' did not read: {string.Join("; ", parsed.Diagnostics.Take(3))}");
            UiUnwired += bodies.Count;
            return;
        }
        var graph = parsed.Graph;
        ScriptGraphLayout.Arrange(graph, GraphLanguage.Script);
        var holder = control.AddSlot("Calls");
        ScriptGraphPacking.MakeNodes(holder, graph, bound.ToArray(), ScriptGraphPlacement.Above(holder, ScriptGraphLayout.Extent(graph, GraphLanguage.Script)), packed: true);
        UiWired += bodies.Count;
    }

    private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    // calls that set a slider value, toggle, dropdown index or interactable directly, to the calls
    // fixed value or the controls own - xlinka
    private static string? PropertyCall(string kind, string method, int mode, bool flag, float number, Slot target, string name)
    {
        string type, field, of;
        switch (method)
        {
            case "set_value" or "SetValueWithoutNotify" when target.GetComponent<Helio.UI.Dropdown>() != null:
                (type, field, of) = ("Dropdown", "Selected", "int");
                break;
            case "set_value" when target.GetComponent<Helio.UI.Slider>() != null:
                (type, field, of) = ("Slider", "Value", "float");
                break;
            case "set_isOn" when target.GetComponent<Helio.UI.Checkbox>() != null:
                (type, field, of) = ("Checkbox", "IsChecked", "bool");
                break;
            case "set_interactable" when target.GetComponent<Helio.UI.PointerElement>() != null:
                (type, field, of) = ("PointerElement", "Interactable", "bool");
                break;
            default:
                return null;
        }
        string? value = mode switch
        {
            0 when kind == "slider" && of == "float" => "GetField<float>(field: FieldNamed<float>(component: FindComponent(slot: control, type: \"Slider\"), name: \"Value\"))",
            0 when kind == "toggle" && of == "bool" => "GetField<bool>(field: FieldNamed<bool>(component: FindComponent(slot: control, type: \"Checkbox\"), name: \"IsChecked\"))",
            0 when kind == "dropdown" && of == "int" => "GetField<int>(field: FieldNamed<int>(component: FindComponent(slot: control, type: \"Dropdown\"), name: \"Selected\"))",
            3 when of == "int" => ((int)number).ToString(CultureInfo.InvariantCulture),
            4 when of == "float" && float.IsFinite(number) => number.ToString("0.0########", CultureInfo.InvariantCulture) + "f",
            6 when of == "bool" => flag ? "true" : "false",
            _ => null,
        };
        return value == null ? null
            : $"SetField<{of}>(field: FieldNamed<{of}>(component: FindComponent(slot: {name}, type: \"{type}\"), name: \"{field}\"), value: {value});";
    }

    private static readonly long PlaceSliceTicks = Stopwatch.Frequency * 4 / 1000;

    // the maker for one behaviour's graph, the caller steps it and counts it placed once done
    private ScriptGraphMaker Begin(Found found, Slot root)
    {
        var conversion = found.Conversion!;
        var host = found.Node.Slot!;
        var home = HomeOf(found)!;
        UnityWorldScriptedParts.SyncOn(host);
        var bindings = new IWorldElement?[conversion.Bindings.Count];
        for (int i = 0; i < bindings.Length; i++)
        {
            var key = conversion.Bindings[i].Key;
            if (ReferenceEquals(key, PackageScriptBinding.Self))
                bindings[i] = host;
            else if (ReferenceEquals(key, PackageScriptBinding.Root))
                bindings[i] = root;
            else if (key is string behaviour && found.Behaviours.TryGetValue(behaviour, out var other) && HomeOf(other) is { } otherHome)
                bindings[i] = otherHome;
            else if (key is string field && found.References.GetValueOrDefault(field) is { Slot: { IsDestroyed: false } target })
                bindings[i] = target;
            else if (key is string held && found.Assets.TryGetValue(held, out var asset) && _assets?.Invoke(asset.Guid, asset.FileId, asset.Kind) is { } made)
                bindings[i] = made;
        }
        var graph = conversion.Graph!;
        // laid out once for every behaviour it stands for, before the compile -xlinka
        return new ScriptGraphMaker(home, graph, bindings, ScriptGraphPlacement.Above(home, ScriptGraphLayout.Extent(graph, GraphLanguage.Script)), packed: true, arranged: true);
    }
}
