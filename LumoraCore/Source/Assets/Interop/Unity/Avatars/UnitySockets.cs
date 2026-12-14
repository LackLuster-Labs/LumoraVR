// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Sockets;
using Lumora.Core.Components.Utility;
using Lumora.Core.Input;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// the packages socket and plug scripts land on our Socket and Plug, picked out by the fields they carry, a socket by
// its light kind and depth reactions and a plug by its auto renderer and length switches
// the menu gets a Sockets folder with a switch per socket that asked for one, only one on at a time, plus an
// all sockets switch and auto pick - xlinka
public static partial class UnityAvatarBuilder
{
    private sealed class SocketSet
    {
        public readonly List<(UnityNodeRef Node, UnityDocument Doc)> Sockets = new();
        public readonly List<(UnityNodeRef Node, UnityDocument Doc)> Plugs = new();
    }

    private static readonly ConditionalWeakTable<UnityImportCandidate, SocketSet> SocketSets = new();

    private const string SocketMenu = "Sockets";
    private const string SocketGroupName = "sockets";

    internal static bool CollectSockets(UnityImportCandidate candidate, UnityDocument d, UnityNodeRef node)
    {
        if (d.Stripped || d.ClassId != ScriptClass)
            return false;
        if (IsSocketScript(d))
        {
            SocketSets.GetOrCreateValue(candidate).Sockets.Add((node, d));
            return true;
        }
        if (IsPlugScript(d))
        {
            SocketSets.GetOrCreateValue(candidate).Plugs.Add((node, d));
            return true;
        }
        return false;
    }

    internal static bool IsSocketScript(UnityDocument d)
        => d["addLight"] != null && d["addMenuItem"] != null && d["enableDepthAnimations"] != null;

    internal static bool IsPlugScript(UnityDocument d)
        => d["autoRenderer"] != null && d["autoLength"] != null && (d["configureTps"] != null || d["enableSps"] != null);

    public static (int Sockets, int Plugs) SocketCounts(UnityImportCandidate candidate)
        => SocketSets.TryGetValue(candidate, out var set) ? (set.Sockets.Count, set.Plugs.Count) : (0, 0);

    private sealed partial class FeatureBuilder
    {
        private SocketGroup? _socketGroup;
        private int _socketHoles, _socketRings, _socketSwitches, _socketRanges, _plugs, _plugRenderers, _plugsFound;
        private readonly List<(string Parameter, IField<float> Value, float Scale)> _socketFeeds = new();

        public void Sockets()
        {
            if (!SocketSets.TryGetValue(_candidate, out var set) || set.Sockets.Count + set.Plugs.Count == 0)
                return;
            var rig = _model.GetComponent<HumanoidRig>() ?? _model.GetComponentInChildren<HumanoidRig>();
            foreach (var (node, doc) in set.Sockets)
            {
                try
                {
                    BuildSocket(node, doc, rig);
                }
                catch (Exception ex)
                {
                    Skip("broken sockets");
                    Logger.Warn($"UnityPackage: a socket on '{node.Name}' could not be built: {ex.Message}");
                }
            }
            if (_socketGroup != null && set.Sockets.Any(s => (s.Doc["enableAuto"]?.Int() ?? 0) != 0 && (s.Doc["m_Enabled"]?.Int(1) ?? 1) != 0))
            {
                var auto = NewToggle(SocketMenu + "/Options/Auto pick", false, "");
                Switch(_socketGroup.AutoPick, false, true, auto.State, auto.Slot);
            }
            foreach (var (node, doc) in set.Plugs)
            {
                try
                {
                    BuildPlug(node, doc);
                }
                catch (Exception ex)
                {
                    Skip("broken plugs");
                    Logger.Warn($"UnityPackage: a plug on '{node.Name}' could not be built: {ex.Message}");
                }
            }
            FeedSocketParameters();
            int sockets = _socketHoles + _socketRings;
            if (sockets + _plugs > 0)
                _result.Notes.Add($"Sockets: {sockets} ({_socketHoles} holes, {_socketRings} rings), {_socketSwitches} menu switches, "
                    + $"{_socketRanges} depth reactions. Plugs: {_plugs}, {_plugRenderers} meshes named, {_plugsFound} finding their meshes on the body.");
        }

        private void BuildSocket(UnityNodeRef node, UnityDocument d, HumanoidRig? rig)
        {
            var owner = _nodes.Resolve(node);
            if (owner == null)
            {
                Skip("sockets on objects this avatar does not have");
                return;
            }
            _actionRoot = node;
            var host = owner;
            var offset = Mirror(Vector(d["position"])) / _unit;
            var turn = d["rotation"] is { } r ? Euler(r) : floatQ.Identity;
            if (offset.LengthSquared > 1e-12f || MathF.Abs(turn.w) < 0.99999f)
            {
                host = owner.AddSlot("Socket");
                host.LocalPosition.Value = offset;
                host.LocalRotation.Value = turn;
            }
            if (_socketGroup == null)
            {
                var holder = _model.AddSlot("Sockets");
                _socketGroup = holder.AttachComponent<SocketGroup>();
                var all = NewToggle(SocketMenu + "/Options/All sockets", true, "");
                Switch(_socketGroup.On, false, true, all.State, all.Slot);
            }

            var socket = host.AttachComponent<Socket>();
            int light = d["addLight"]?.Int() ?? 3;
            socket.Kind.Value = light switch
            {
                1 => SocketKind.Hole,
                2 => SocketKind.Ring,
                4 => SocketKind.OneWayRing,
                _ => LooksLikeHole(host, rig) ? SocketKind.Hole : SocketKind.Ring,
            };
            if (socket.Kind.Value == SocketKind.Hole)
                _socketHoles++;
            else
                _socketRings++;
            // no light = nothing bends in, its readings still work
            socket.Guides.Value = light != 0;
            socket.Group.Target = _socketGroup;
            socket.AutoPick.Value = (d["enableAuto"]?.Int() ?? 0) != 0;
            socket.OwnPlugs.Value = (d["useHipAvoidance"]?.Int(1) ?? 1) == 0 || NearestBody(host, rig) != BodyNode.Hips;
            socket.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
            bool meters = (d["unitsInMeters"]?.Int(1) ?? 1) != 0;
            float length = d["length"]?.Float() ?? 0f;
            if (length > 0f)
                socket.ChannelDepth.Value = meters ? length / Scale(host) : length;

            string name = d["name"]?.Text is { Length: > 0 } given ? given.Trim('/') : owner.SlotName.Value ?? "Socket";
            if ((d["addMenuItem"]?.Int(1) ?? 1) != 0)
            {
                var toggle = NewToggle(SocketMenu + "/" + name, false, SocketGroupName);
                if (UnityVrcFury.Guid(d["menuIcon"]) is { } icon)
                    _furyIcons.Add((toggle.Icon, icon));
                Switch(socket.On, false, true, toggle.State, toggle.Slot);
                _socketSwitches++;
            }
            else
            {
                socket.On.Value = true;
            }

            var references = UnityVrcFury.References(d);
            if ((d["enableActiveAnimation"]?.Int() ?? 0) != 0)
            {
                foreach (var action in UnityVrcFury.Actions(d["activeActions"], references))
                {
                    if (action.Class == "FxFloatAction")
                        FeedLater(action, socket.Active, host);
                    else
                        Action(action, socket.Active, null, SkinnedMeshRenderer.BlendShapePriorityToggle, 0f, host);
                }
            }
            if ((d["enableDepthAnimations"]?.Int() ?? 0) != 0 && d["depthActions"] is UnitySeq depths)
            {
                foreach (var item in depths.Items)
                {
                    var range = host.AttachComponent<SocketDepthRange>();
                    range.Socket.Target = socket;
                    // newer saves say the unit per reaction, 1 = plug lengths 2 = this objects own units
                    int units = item["units"]?.Int(-1) ?? -1;
                    bool plugs = units == 1 || (units < 0 && !meters);
                    float scale = plugs || units == 2 ? 1f : 1f / Scale(host);
                    range.InPlugLengths.Value = plugs;
                    range.Start.Value = (item["startDistance"]?.Float() ?? 0f) * scale;
                    range.End.Value = (item["endDistance"]?.Float() ?? -0.25f) * scale;
                    range.IncludeOwn.Value = (item["enableSelf"]?.Int(1) ?? 1) != 0;
                    range.Smoothing.Value = MathF.Max(0f, item["smoothingSeconds"]?.Float() ?? 0f);
                    _socketRanges++;
                    foreach (var action in UnityVrcFury.Actions(item["state"], references))
                    {
                        if (action.Class == "FxFloatAction")
                            FeedLater(action, range.Amount, host);
                        else
                            Action(action, range.Reacting, range.Amount, SkinnedMeshRenderer.BlendShapePriorityGesture, 0f, host);
                    }
                }
            }
            if ((d["enablePlugLengthParameter"]?.Int() ?? 0) != 0 && d["plugLengthParameterName"]?.Text is { Length: > 0 } lengthName)
                _socketFeeds.Add((lengthName, socket.PlugLength, 1f));
            if ((d["enablePlugWidthParameter"]?.Int() ?? 0) != 0 && d["plugWidthParameterName"]?.Text is { Length: > 0 } widthName)
                _socketFeeds.Add((widthName, socket.PlugWidth, 1f));
            if ((d["enableHandTouchZone2"]?.Int() ?? 0) == 1)
                Skip("socket hand touch zones");
        }

        // a parameter an action sets, fed by the reading once every animator layer exists
        private void FeedLater(UnityVrcFury.Entry action, IField<float> value, Slot host)
        {
            var name = action.Data["name"]?.Text;
            if (string.IsNullOrEmpty(name))
                return;
            _socketFeeds.Add((name, value, action.Data["value"]?.Float(1f) ?? 1f));
        }

        private void FeedLater(UnityVrcFury.Entry action, IField<bool> on, Slot host)
        {
            var name = action.Data["name"]?.Text;
            if (string.IsNullOrEmpty(name))
                return;
            var input = _model.GetComponentsInChildren<ImportedAnimatorParameter>().FirstOrDefault(p => p.Parameter.Value == name);
            if (input == null)
            {
                Skip("socket reactions on parameters no animation layer has");
                return;
            }
            input.Switches.Add(on);
            input.SwitchValues.Add(action.Data["value"]?.Float(1f) ?? 1f);
            _carried++;
        }

        private void FeedSocketParameters()
        {
            if (_socketFeeds.Count == 0)
                return;
            var inputs = new Dictionary<string, List<ImportedAnimatorParameter>>(StringComparer.Ordinal);
            foreach (var input in _model.GetComponentsInChildren<ImportedAnimatorParameter>())
            {
                var name = input.Parameter.Value ?? "";
                if (!inputs.TryGetValue(name, out var list))
                    inputs[name] = list = new List<ImportedAnimatorParameter>();
                list.Add(input);
            }
            foreach (var (parameter, value, scale) in _socketFeeds)
            {
                if (!inputs.TryGetValue(parameter, out var list))
                {
                    Skip("socket reactions on parameters no animation layer has");
                    continue;
                }
                bool fed = false;
                foreach (var input in list)
                {
                    if (input.Source.Target != null)
                        continue;
                    input.Source.Target = value;
                    fed = true;
                }
                if (fed)
                    _carried++;
                if (MathF.Abs(scale - 1f) > 1e-3f)
                    Skip("socket parameter reactions with a value other than 1");
            }
        }

        private void BuildPlug(UnityNodeRef node, UnityDocument d)
        {
            var owner = _nodes.Resolve(node);
            if (owner == null)
            {
                Skip("plugs on objects this avatar does not have");
                return;
            }
            var plug = owner.AttachComponent<Plug>();
            plug.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
            bool meters = (d["unitsInMeters"]?.Int() ?? 0) != 0;
            float unit = meters ? 1f / Scale(owner) : 1f / _unit;
            if ((d["autoLength"]?.Int(1) ?? 1) == 0)
                plug.Length.Value = MathF.Max(0f, d["length"]?.Float() ?? 0f) * unit;
            if ((d["autoRadius"]?.Int(1) ?? 1) == 0)
                plug.Radius.Value = MathF.Max(0f, d["radius"]?.Float() ?? 0f) * unit;

            var renderers = new List<Component>();
            if ((d["autoRenderer"]?.Int(1) ?? 1) == 0 && d["configureTpsMesh"] is UnitySeq listed)
            {
                foreach (var item in listed.Items)
                    if (Component(item) is { } holder && RendererOn(holder) is { } found)
                        renderers.Add(found);
            }
            if (renderers.Count == 0)
            {
                foreach (var own in owner.GetComponentsInChildren<Component>())
                    if (MeshSourceRenderer(own))
                        renderers.Add(own);
            }
            if (renderers.Count == 0 && owner.Parent != null && RendererOn(owner.Parent) is { } beside && beside is MeshRenderer)
                renderers.Add(beside);
            if (renderers.Count == 0)
            {
                // part of a bigger skinned body so the plug finds the meshes with bones under the bone it hangs off once theyve
                // loaded, bones resolve late and linked ones only get merged at the very end of the import
                plug.FindRenderers.Value = true;
                _plugsFound++;
            }
            foreach (var renderer in renderers)
                plug.Renderers.Add(renderer);
            _plugs++;
            _plugRenderers += renderers.Count;
            if ((d["enableDepthAnimations"]?.Int() ?? 0) != 0 && d["depthActions"] is UnitySeq { Items.Count: > 0 })
                Skip("plug depth reactions");
        }

        private static bool MeshSourceRenderer(Component component) => component is MeshRenderer or SkinnedMeshRenderer;

        private static Component? RendererOn(Slot slot)
            => (Component?)slot.GetComponent<SkinnedMeshRenderer>() ?? slot.GetComponent<MeshRenderer>();

        private static float Scale(Slot slot)
        {
            var s = slot.GlobalScale;
            float scale = (MathF.Abs(s.x) + MathF.Abs(s.y) + MathF.Abs(s.z)) / 3f;
            return scale > 1e-6f ? scale : 1f;
        }

        // auto picks a hole on the head or right on the hips, a ring anywhere else, hands feet thighs
        private static bool LooksLikeHole(Slot slot, HumanoidRig? rig)
        {
            var body = NearestBody(slot, rig);
            return body is BodyNode.Head or BodyNode.Jaw or BodyNode.Neck or BodyNode.Hips;
        }

        // the humanoid bone it hangs off, following a constraint to the bone it rides when it isnt parented to one
        private static BodyNode NearestBody(Slot slot, HumanoidRig? rig)
        {
            if (rig == null)
                return BodyNode.NONE;
            for (var at = slot; at != null; at = at.Parent)
            {
                var kind = rig.GetBoneType(at);
                if (kind != BodyNode.NONE)
                    return kind;
                if (at.GetComponent<TransformConstraint>() is { } held && held.Sources.Count > 0 && held.Sources[0].Source.Target is { } source)
                {
                    for (var up = source; up != null; up = up.Parent)
                    {
                        var rides = rig.GetBoneType(up);
                        if (rides != BodyNode.NONE)
                            return rides;
                    }
                }
            }
            return BodyNode.NONE;
        }
    }
}
