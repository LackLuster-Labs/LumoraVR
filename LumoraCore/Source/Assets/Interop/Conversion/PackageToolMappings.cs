// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesK11(Dictionary<string, string> aliases)
    {
        // a handle passing presses, the beam and the tip on to the head picked by index
        aliases["ToolMultiplexer"] = "ToolSelector";
        // every stroke kind is our brush, the tip is picked per kind in ToolKindK11
        foreach (var brush in BrushTips.Keys)
            aliases[brush] = "BrushTool";
        aliases["MicrophoneTool"] = "MicTool";
        aliases["DevTool"] = "DevToolItem";
        aliases["ProtoFluxTool"] = "ScriptNodeTool";
        aliases["ColorTool"] = "TintTool";
        aliases["ColorTip"] = "TintTool";
    }

    // closest tip of ours per package stroke kind
    internal static readonly Dictionary<string, BrushTip> BrushTips = new(StringComparer.Ordinal)
    {
        ["GeometryLineBrushTool"] = BrushTip.Tube,
        ["ConvexHullBrushTool"] = BrushTip.Fill,
        ["MeshPlaneBrushTool"] = BrushTip.Fill,
        ["QuadBrushTool"] = BrushTip.Ribbon,
        ["BoxBrushTool"] = BrushTip.Confetti,
        ["BillboardBrushTool"] = BrushTip.Confetti,
        ["PointBrushTool"] = BrushTip.Confetti,
        ["ParticleBrushTool"] = BrushTip.Confetti,
    };
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyK11 works them out
    private const string HandledK11 = "\u0000k11";

    static partial void MemberAliasesK11(Dictionary<string, Dictionary<string, string>> table)
    {
        ToolsK11.Alias(table, "ToolSelector", ("ActiveToolIndex", "Index"));
        ToolsK11.Alias(table, "TintTool", ("Color", "Tint"), ("EnsureUniqueMaterial", "IsolateMaterial"),
            ("ColorIndicators", HandledK11));
        ToolsK11.Alias(table, "MicTool", ("Format", HandledK11), ("Mode", HandledK11), ("Source", HandledK11));
        ToolsK11.Alias(table, "DevToolItem", ("SelectionMode", "Selection"));
    }

    static partial void ApplyK11(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        // a package tool always brings its own model, ours would build a cone over it or move its Visual child about
        switch (component)
        {
            case TintTool tint:
                tint.OwnLook.Value = true;
                WorldK3.JoinDriveList(tint, data, "ColorIndicators", queueReference, "Indicators");
                break;
            case BrushTool brush:
                brush.OwnLook.Value = true;
                break;
            case MicTool mic:
                mic.OwnLook.Value = true;
                ToolsK11.Mic(mic, data);
                break;
            case ShapeTool shape:
                shape.OwnLook.Value = true;
                break;
            case LightTool light:
                light.OwnLook.Value = true;
                break;
            case MaterialTool material:
                material.OwnLook.Value = true;
                ToolsK11.Cartridge(material, data, queueReference);
                break;
            case DevToolItem dev:
                dev.OwnLook.Value = true;
                break;
            case ScriptNodeTool nodes:
                nodes.OwnLook.Value = true;
                break;
        }
    }

    // the package kind decides the tip, the data alone doesn't say which stroke kind it was
    // a name the package gave it stays, otherwise our name for that tip
    internal static void ToolKindK11(Component component, string simpleName, DataTreeDictionary data)
    {
        if (component is not BrushTool brush || !PackageTypeMap.BrushTips.TryGetValue(simpleName, out var tip))
            return;
        var colour = brush.Color.Value;
        brush.UsePreset(tip);
        if (data.TryGetNode("Color") != null)
            brush.Color.Value = colour;
        if (ToolsK11.Text(data, "EquipName") is { } named && !string.IsNullOrWhiteSpace(named))
            brush.EquipName.Value = named;
    }

    private static class ToolsK11
    {
        public static void Alias(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Package, string Ours)[] pairs)
        {
            if (!table.TryGetValue(ours, out var names))
                table[ours] = names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (package, mine) in pairs)
                names[package] = mine;
        }

        public static string? Text(DataTreeDictionary data, string member)
            => ((data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value as string;

        // lossless stays lossless, the compressed one is our compressed one
        public static void Mic(MicTool mic, DataTreeDictionary data)
        {
            mic.Format.Value = Text(data, "Format") switch
            {
                "WAV" or "FLAC" => Audio.RecordingFormat.Wav,
                _ => Audio.RecordingFormat.Opus,
            };
            mic.Press.Value = Text(data, "Mode") == "Press" ? MicPress.Toggle : MicPress.Hold;
            mic.Signal.Value = Text(data, "Source") == "Raw" ? MicSignal.Raw : MicSignal.Voice;
        }

        // the package names the slot its orb socket sits on, ours holds the socket itself
        public static void Cartridge(MaterialTool tool, DataTreeDictionary data, Action<ISyncRef, string> queueReference)
        {
            if (Text(data, "_orbSlot") is not { Length: > 0 } id || IsNullId(id))
                return;
            queueReference(new Arrival(target =>
            {
                if (target is Slot slot && !tool.IsDestroyed && slot.GetComponent<MagnetSocket>() is { } socket)
                    tool.UseCartridge(socket);
            }), id);
        }

        // takes what the import joins and keeps nothing itself
        private sealed class Arrival : ISyncRef
        {
            private readonly Action<IWorldElement> _seen;

            public Arrival(Action<IWorldElement> seen) => _seen = seen;

            public RefID Value { get => RefID.Null; set { } }
            public IWorldElement Target { get => null!; set => TrySet(value); }
            public IWorldElement RawTarget => null!;
            public Type TargetType => typeof(IWorldElement);
            public ReferenceState State => default;
            public void Clear() { }

            public bool TrySet(IWorldElement target)
            {
                if (target != null)
                    _seen(target);
                return true;
            }
        }
    }
}
