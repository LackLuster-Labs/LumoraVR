// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

// per-user load tracker reads for the scripts machine, each machine loads its own copy -xlinka
internal static partial class PackageNodeTable
{
    private static void Playback()
    {
        Map("Pause", "PauseMedia", null, ins: "Target=slot", ops: "=in", exits: "Next=next");
        Map("Resume", "ResumeMedia", null, ins: "Target=slot", ops: "=in", exits: "Next=next");
        // held when it plays, set going when it does not -xlinka
        On("Toggle", s =>
        {
            string state = s.Add("MediaState");
            s.In("Target", state, "slot");
            string check = s.Add("If");
            s.Wire(state, "playing", check, "condition");
            s.Op("", check);
            string pause = s.Add("PauseMedia");
            s.In("Target", pause, "slot");
            string resume = s.Add("ResumeMedia");
            s.In("Target", resume, "slot");
            s.Flow(check, "true", pause);
            s.Flow(check, "false", resume);
            s.Exit("Next", pause, "next");
            s.Exit("Next", resume, "next");
        });
        Map("ShiftPosition", "SkipMedia", null, ins: "Target=slot Delta=seconds", ops: "=in", exits: "Next=next", values: "Delta=0");
        Map("SetNormalizedPosition", "SeekMediaFraction", null, ins: "Target=slot NormalizedPosition=fraction", ops: "=in", exits: "Next=next");
        Map("SetLoop", "SetMediaLoop", null, ins: "Target=slot Loop=loop", ops: "=in", exits: "Next=next", values: "Loop=false");
        Map("SetSpeed", "SetMediaSpeed", null, ins: "Target=slot Speed=speed", ops: "=in", exits: "Next=next", values: "Speed=0");

        Map("Position", "MediaState", null, ins: "Source=slot", outs: "=position");
        Map("IsLooped", "MediaState", null, ins: "Source=slot", outs: "=loop");
        Map("Speed", "MediaState", null, ins: "Source=slot", outs: "=speed");

        // unknown length or fraction reads -1 here, 0 in the package, and graphs divide by it and draw bars with it, lovely
        Same(s =>
        {
            bool exact = s.Node.Class == "ClipLengthDouble";
            string length = s.Add("MediaState");
            s.In("Source", length, "slot");
            s.Out("", AtLeastZero(s, length, exact ? "exact" : "length", exact ? "double" : "float"), "result");
        }, "ClipLengthFloat", "ClipLengthDouble");
        On("NormalizedPosition", s =>
        {
            string state = s.Add("MediaState");
            s.In("Source", state, "slot");
            s.Out("", AtLeastZero(s, state, "fraction", "float"), "result");
        });
        On("PlaybackState", s =>
        {
            string state = s.Add("MediaState");
            s.In("Source", state, "slot");
            foreach (var (theirs, ours) in new[] { ("IsPlaying", "playing"), ("Loop", "loop"), ("Position", "position"), ("Speed", "speed") })
                s.Out(theirs, state, ours);
            s.Out("NormalizedPosition", AtLeastZero(s, state, "fraction", "float"), "result");
            s.Out("ClipLength", AtLeastZero(s, state, "length", "float"), "result");
        });

        // waits a frame after the player stops, however it stopped
        foreach (var (cls, play, begun) in new[] { ("PlayAndWait", true, "OnStarted"), ("Wait", false, "OnWaitBegin") })
        {
            On(cls, s =>
            {
                string wait = s.Add("AwaitMediaStop");
                s.In("Target", wait, "slot");
                string? started = null;
                if (play)
                {
                    started = s.Add("PlayMedia");
                    s.In("Target", started, "slot");
                }
                string next = wait;
                if (s.Wired(begun))
                {
                    next = s.Add("Sequence");
                    s.Exit(begun, next, "out0");
                    s.Flow(next, "out1", wait);
                }
                if (started != null)
                {
                    s.Flow(started, "next", next);
                    s.Op("", started);
                }
                else
                {
                    s.Op("", next);
                }
                s.Exit("OnPlaybackFinished", wait, "ended");
                s.Exit("OnPlaybackFinished", wait, "stopped");
            });
        }

        On("AssetLoadProgress", s =>
        {
            var asset = TrackedAsset(s, "Tracker", out string why);
            if (asset is not IAssetProvider provider || AssetHandle(provider) is not { } type)
            {
                s.Fail(why);
                return;
            }
            string load = s.Add("AssetLoadInfo", type);
            s.Bind(load, "asset", provider, type);
            s.Out("LoadState", load, "state");
            s.Out("DownloadProgress", load, "progress");
            if (s.Wired("User") && s.Feeder("User")?.Class is not ("LocalUser" or "MachineUser"))
                s.Problem("reads someone's load, which only their machine knows; this machine's own is read");
        });

        // only read by the load node above, which finds the tracker by name itself
        if (TryGet("DynamicVariableObjectInput", out var variable))
        {
            On("DynamicVariableObjectInput", s =>
            {
                if (s.Node.Args.Count == 0 || !s.Node.Args[0].StartsWith("UsersAssetLoadProgress", StringComparison.Ordinal))
                {
                    variable(s);
                    return;
                }
                s.OutConstant("Value", null);
                s.OutConstant("HasValue", TrackerNamed(s.Index, s.Index.ConstantText(s.Node.Ref("VariableName")), out _));
            });
        }

        // a player in a named variable is held as its component here, the media nodes take its slot
        foreach (var cls in new[] { "DynamicVariableObjectInput", "ReadDynamicObjectVariable" })
        {
            if (!TryGet(cls, out var plain))
                continue;
            On(cls, s =>
            {
                if (s.Node.Args.Count == 0 || s.Node.Args[0] != "IPlayable")
                {
                    plain(s);
                    return;
                }
                bool named = s.Node.Class == "DynamicVariableObjectInput";
                string read = s.Add("ReadScopedVariable", "component");
                if (!named && s.Wired("Source"))
                    s.In("Source", read, "slot");
                else if (named)
                    FromOwnSlot(s, read);
                else
                    s.Wire(s.Add("SelfSlot"), "slot", read, "slot");
                s.In(named ? "VariableName" : "Path", read, "path");
                string slot = s.Add("ComponentSlot");
                s.Wire(read, "value", slot, "component");
                s.Out("Value", slot, "slot");
                s.Out(named ? "HasValue" : "FoundValue", read, "found");
            });
        }
    }

    // asset a load tracker watches, tracker read from a named variable through relays then its asset
    private static IWorldElement? TrackedAsset(PackageNodeScope s, string input, out string why)
    {
        var feeder = s.Feeder(input);
        if (feeder?.Class is not ("DynamicVariableObjectInput" or "ReadDynamicObjectVariable"))
        {
            why = "reads a load tracker the graph works out as it runs";
            return null;
        }
        string? name = s.Index.ConstantText(feeder.Ref(feeder.Class == "DynamicVariableObjectInput" ? "VariableName" : "Path"));
        why = $"reads a load tracker named '{name}' that nothing in the package holds";
        if (!TrackerNamed(s.Index, name, out var asset))
            return null;
        if (asset == null)
            why = $"reads a load tracker named '{name}' whose asset did not come across";
        return asset;
    }

    // true if a variable of that name holds a load tracker, plus the asset it watches
    // imported trackers are read off their component, others off what the package stored for it and its variable
    private static bool TrackerNamed(PackageNodeIndex index, string? name, out IWorldElement? asset)
    {
        asset = null;
        if (string.IsNullOrEmpty(name))
            return false;
        foreach (var element in index.Built)
        {
            if (element is not Component variable || !variable.GetType().IsGenericType
                || variable.GetType().GetGenericTypeDefinition() != typeof(Components.Variables.ReferenceVariable<>)
                || (PackageNodeIndex.MemberOf(variable, "VariableName", -1) as IField)?.BoxedValue as string != name
                || (PackageNodeIndex.MemberOf(variable, "Reference", -1) as ISyncRef)?.Target is not Component tracker
                || !tracker.GetType().IsGenericType || tracker.GetType().GetGenericTypeDefinition() != typeof(Components.Assets.AssetLoadTally<>))
                continue;
            asset = (PackageNodeIndex.MemberOf(tracker, "Asset", -1) as ISyncRef)?.Target;
            return true;
        }
        foreach (var (_, part) in index.UnattachedParts)
        {
            if (part.Type != "DynamicReferenceVariable" || Stored(part.Data, "VariableName") as string != name
                || Stored(part.Data, "Reference") is not string trackerId
                || index.UnattachedPart(trackerId) is not { Type: "UsersAssetLoadProgress" } tracker)
                continue;
            asset = index.World(Stored(tracker.Data, "Asset") as string);
            return true;
        }
        return false;
    }

    private static string AtLeastZero(PackageNodeScope s, string node, string port, string type)
    {
        string floor = s.Add("Max", $"{type},{type}");
        s.Wire(node, port, floor, "a");
        s.Set(floor, "b", 0d);
        return floor;
    }

    private static object? Stored(DataTreeDictionary data, string member)
        => ((data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value;

    private static string? AssetHandle(IAssetProvider provider) => provider switch
    {
        IAssetProvider<TextureAsset> => "texture",
        IAssetProvider<MeshDataAsset> => "mesh",
        IAssetProvider<MaterialAsset> => "material",
        IAssetProvider<AudioClip> => "audioclip",
        IAssetProvider<FontSet> => "font",
        IAssetProvider<AnimationAsset> => "animation",
        IAssetProvider<CubemapAsset> => "cubemap",
        _ => null,
    };
}
