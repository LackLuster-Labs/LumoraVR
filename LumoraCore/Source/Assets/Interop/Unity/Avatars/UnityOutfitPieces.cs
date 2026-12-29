// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Utility;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private const int GameObjectClass = 1;
    private const int MeshRendererClass = 23;
    private const int SkinnedMeshRendererClass = 137;

    private readonly record struct OutfitHit(AvatarToggle Toggle, bool OnShows);

    private static void NoteOutfit(UnityImportCandidate candidate, Slot model, NodeIndex nodes, UnityVrcPlan? vrc, Assembly? assembly,
        UnityImportResult result)
    {
        try
        {
            if (FindOutfit(candidate, model, nodes, vrc, assembly) is { } outfit)
            {
                UnityOutfit.Note(result, outfit);
                Logger.Log($"UnityPackage: {outfit.Pieces.Count} switched pieces on '{model.SlotName.Value}', body mesh '{outfit.BodyName}'");
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityPackage: the clothing on '{model.SlotName.Value}' could not be read: {ex.Message}");
        }
    }

    // a piece is a slot with something drawn in it that a switch in the avatar's menu turns on or off, read from the
    // menu's own poses and from the switches the import built. nothing goes by names -xlinka
    private static UnityOutfit? FindOutfit(UnityImportCandidate candidate, Slot model, NodeIndex nodes, UnityVrcPlan? vrc, Assembly? assembly)
    {
        var toggles = model.GetComponentsInChildren<AvatarToggle>().Where(t => !t.IsDestroyed).ToList();
        if (toggles.Count == 0)
            return null;
        var hits = new Dictionary<Slot, List<OutfitHit>>();
        var parameters = new Dictionary<AvatarToggle, string>();
        var moved = new Dictionary<Slot, HashSet<string>>();

        void Hit(Slot? slot, AvatarToggle toggle, bool onShows)
        {
            if (slot == null || slot.IsDestroyed || ReferenceEquals(slot, model))
                return;
            if (!hits.TryGetValue(slot, out var list))
                hits[slot] = list = new List<OutfitHit>();
            if (!list.Any(h => ReferenceEquals(h.Toggle, toggle)))
                list.Add(new OutfitHit(toggle, onShows));
        }

        void Moves(UnityPose pose)
        {
            foreach (var binding in pose.Floats.Keys)
            {
                if (binding.ClassId != SkinnedMeshRendererClass || !binding.Attribute.StartsWith("blendShape.", StringComparison.Ordinal)
                    || nodes.AtPath(binding.Path) is not { } at)
                    continue;
                if (!moved.TryGetValue(at, out var set))
                    moved[at] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(binding.Attribute["blendShape.".Length..]);
            }
        }

        if (vrc != null)
        {
            foreach (var sw in vrc.Switches)
            {
                Moves(sw.On);
                Moves(sw.Off);
                var toggle = toggles.FirstOrDefault(t => t.Path.Value == sw.Path)?.Holder;
                if (toggle == null)
                    continue;
                if (sw.Parameter.Length > 0)
                    parameters.TryAdd(toggle, sw.Parameter);
                foreach (var binding in sw.On.Floats.Keys.Concat(sw.Off.Floats.Keys).Distinct())
                {
                    if (!Hides(binding) || binding.Path.Length == 0 || nodes.AtPath(binding.Path) is not { } slot)
                        continue;
                    // the import wrote the rest pose in, so a binding the rest leaves out reads off the slot as it stands
                    float rest = vrc.Rest.Floats.TryGetValue(binding, out var r) ? r : Shown(slot, binding) ? 1f : 0f;
                    float on = sw.On.Floats.TryGetValue(binding, out var a) ? a : rest;
                    float off = sw.Off.Floats.TryGetValue(binding, out var b) ? b : rest;
                    if (on > 0.5f != off > 0.5f)
                        Hit(slot, toggle, on > 0.5f);
                }
            }
            foreach (var slider in vrc.Sliders)
                foreach (var (_, pose) in slider.Samples)
                    Moves(pose);
        }

        // switches the import built itself, package toggles and reactive switches drive the slot or the renderer
        var fieldSlots = new Dictionary<object, Slot>(ReferenceEqualityComparer.Instance);
        foreach (var slot in model.GetDescendants(includeSelf: false))
            fieldSlots[slot.ActiveSelf] = slot;
        foreach (var renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            fieldSlots[renderer.Enabled] = renderer.Slot;
        foreach (var renderer in model.GetComponentsInChildren<MeshRenderer>())
            fieldSlots[renderer.Enabled] = renderer.Slot;
        var byState = new Dictionary<object, AvatarToggle>(ReferenceEqualityComparer.Instance);
        foreach (var toggle in toggles)
            byState.TryAdd(toggle.State, toggle.Holder);
        foreach (var driver in model.GetComponentsInChildren<ValueSwitchDriver<bool>>())
        {
            for (int d = 0; d < driver.Drives.Count; d++)
            {
                if (driver.Drives[d]?.Field is not { } field || !fieldSlots.TryGetValue(field, out var slot))
                    continue;
                for (int i = 0; i < driver.Switches.Count; i++)
                {
                    if (driver.Switches[i] is not { } on || !byState.TryGetValue(on, out var toggle))
                        continue;
                    bool value = i < driver.SwitchValues.Count ? driver.SwitchValues[i] : driver.OnValue.Value;
                    if (value != driver.OffValue.Value)
                        Hit(slot, toggle, value);
                }
            }
        }

        var shapes = new ShapeNames(candidate, assembly);
        var visemes = candidate.VisemeMesh != null ? nodes.Resolve(candidate.VisemeMesh) : null;
        var drawn = hits.Keys.Where(s => Draws(s)).ToList();
        var renderers = model.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => !r.IsDestroyed).ToList();
        bool InPiece(Slot slot) => drawn.Any(p => ReferenceEquals(p, slot) || slot.IsDescendantOf(p));
        var pieceNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in drawn)
            foreach (var mesh in slot.GetComponentsInChildren<SkinnedMeshRenderer>())
                pieceNames.UnionWith(shapes.Of(mesh.Slot).Where(n => !IsDivider(n)));

        // the skin is the loose mesh the pieces share the most shape names with
        SkinnedMeshRenderer? body = null;
        int best = 0;
        foreach (var renderer in renderers)
        {
            if (InPiece(renderer.Slot))
                continue;
            int shared = shapes.Of(renderer.Slot).Count(pieceNames.Contains);
            if (shared > best)
            {
                best = shared;
                body = renderer;
            }
        }
        // switching the body itself or a slot it sits in isnt clothing
        drawn.RemoveAll(s => body != null && (ReferenceEquals(s, body.Slot) || body.Slot.IsDescendantOf(s))
            || visemes != null && (ReferenceEquals(s, visemes) || visemes.IsDescendantOf(s)));
        if (drawn.Count == 0)
            return null;

        var outfit = new UnityOutfit { Avatar = model, Body = body };
        var bodyShapes = body != null ? new HashSet<string>(shapes.Of(body.Slot).Where(n => !IsDivider(n)), StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        var links = model.GetComponentsInChildren<BlendShapeLink>().Where(l => !l.IsDestroyed).ToList();
        var drivers = model.GetComponentsInChildren<BlendShapeSwitchDriver>().Where(d => !d.IsDestroyed).ToList();
        var curves = model.GetComponentsInChildren<BlendShapeCurveDriver>().Where(d => !d.IsDestroyed).ToList();
        int Order(AvatarToggle toggle) => toggles.IndexOf(toggle);

        // the most specific switch is its own, one that moves the fewest pieces
        var owned = new Dictionary<Slot, OutfitHit>();
        foreach (var slot in drawn)
            owned[slot] = hits[slot].OrderBy(h => drawn.Count(s => hits[s].Any(o => ReferenceEquals(o.Toggle, h.Toggle)))).ThenBy(h => Order(h.Toggle)).First();
        var made = new Dictionary<Slot, UnityOutfitPiece>();
        foreach (var slot in drawn.OrderBy(s => Order(owned[s].Toggle)))
        {
            var hit = owned[slot];
            var mesh = slot.GetComponentInChildren<SkinnedMeshRenderer>();
            var piece = new UnityOutfitPiece
            {
                Slot = slot,
                Mesh = mesh,
                Switch = hit.Toggle,
                OnHides = !hit.OnShows,
                Folder = string.Join(" / ", hit.Toggle.Folders),
                OnBodySkeleton = mesh != null && body != null && mesh.Skeleton.Target != null && ReferenceEquals(mesh.Skeleton.Target, body.Skeleton.Target),
            };
            if (mesh != null)
            {
                var own = shapes.Of(mesh.Slot).Where(n => !IsDivider(n)).Distinct().ToList();
                var follows = moved.TryGetValue(mesh.Slot, out var m) ? m : new HashSet<string>(StringComparer.Ordinal);
                foreach (var name in own)
                {
                    if (!bodyShapes.Contains(name))
                        piece.Own.Add(name);
                    else if (follows.Contains(name) || Driven(mesh, name, drivers, curves))
                        piece.Moved.Add(name);
                    else if (LinkedFromBody(mesh, name, links))
                        piece.Linked.Add(name);
                    else
                        piece.Loose.Add(name);
                }
            }
            made[slot] = piece;
        }

        // starts off and only comes on when its switch takes another piece off, like underwear under a dress
        foreach (var (slot, piece) in made)
        {
            if (piece.OnHides || slot.ActiveSelf.Value)
                continue;
            var main = made.FirstOrDefault(p => !ReferenceEquals(p.Key, slot) && p.Value.OnHides && ReferenceEquals(p.Value.Switch, piece.Switch)
                && p.Key.ActiveSelf.Value).Value;
            if (main != null)
                piece.ComesWith = main;
        }
        foreach (var (slot, piece) in made)
        {
            bool alone = piece.ComesWith == null && made.Values.Count(p => p.ComesWith == null && ReferenceEquals(p.Switch, piece.Switch)) == 1;
            if (!alone)
                piece.Name = slot.SlotName.Value ?? "";
            else if (piece.OnHides && piece.Switch != null && parameters.TryGetValue(piece.Switch, out var parameter) && parameter.Length > 0)
                piece.Name = parameter;
            else
                piece.Name = piece.Switch?.Label ?? slot.SlotName.Value ?? "";
        }
        outfit.Pieces.AddRange(made.Values.Where(p => p.ComesWith == null));
        outfit.Pieces.AddRange(made.Values.Where(p => p.ComesWith != null));

        foreach (var renderer in renderers)
        {
            var at = renderer.Slot;
            if (InPiece(at) || ReferenceEquals(renderer, body) || visemes != null && ReferenceEquals(at, visemes))
                continue;
            outfit.BodyParts.Add(new UnityOutfitPiece { Slot = at, Mesh = renderer, Name = at.SlotName.Value ?? "", OnBodySkeleton = body != null
                && ReferenceEquals(renderer.Skeleton.Target, body.Skeleton.Target) });
        }
        return outfit;
    }

    private static bool Hides(UnityBinding binding)
        => binding.ClassId == GameObjectClass && binding.Attribute == "m_IsActive"
           || binding.ClassId is MeshRendererClass or SkinnedMeshRendererClass && binding.Attribute == "m_Enabled";

    private static bool Shown(Slot slot, UnityBinding binding)
    {
        if (binding.ClassId == GameObjectClass)
            return slot.ActiveSelf.Value;
        Component? renderer = binding.ClassId == SkinnedMeshRendererClass ? slot.GetComponent<SkinnedMeshRenderer>() : slot.GetComponent<MeshRenderer>();
        return renderer?.Enabled.Value ?? true;
    }

    private static bool Draws(Slot slot)
        => slot.GetComponentInChildren<SkinnedMeshRenderer>() != null || slot.GetComponentInChildren<MeshRenderer>() != null;

    // section marks some models put in the shape list, "======Shrink======" moves nothing
    private static bool IsDivider(string name)
    {
        var text = name.Trim();
        if (text.Length < 3)
            return text.Length == 0;
        char c = text[0];
        return (c is '=' or '-' or '_' or '*' or '#') && text[1] == c && text[2] == c;
    }

    private static bool Driven(SkinnedMeshRenderer mesh, string name, List<BlendShapeSwitchDriver> drivers, List<BlendShapeCurveDriver> curves)
    {
        foreach (var driver in drivers)
            if (driver.BlendShape.Value == name && (ReferenceEquals(driver.Renderer.Target, mesh)
                || driver.Renderer.Target == null && Covers(driver.Scope.Target ?? driver.Slot, mesh)))
                return true;
        foreach (var curve in curves)
            if (curve.BlendShape.Value == name && (ReferenceEquals(curve.Renderer.Target, mesh)
                || curve.Renderer.Target == null && Covers(curve.Scope.Target ?? curve.Slot, mesh)))
                return true;
        return false;
    }

    private static bool Covers(Slot scope, SkinnedMeshRenderer mesh) => ReferenceEquals(mesh.Slot, scope) || mesh.Slot.IsDescendantOf(scope);

    private static bool LinkedFromBody(SkinnedMeshRenderer mesh, string name, List<BlendShapeLink> links)
    {
        foreach (var link in links)
        {
            if (!ReferenceEquals(link.Target.Target, mesh) || link.Source.Target == null && string.IsNullOrWhiteSpace(link.SourceName.Value))
                continue;
            if (link.AllShapes.Value && !link.Excluded.Contains(name))
                return true;
            for (int i = 0; i < link.SourceShapes.Count; i++)
                if ((i < link.TargetShapes.Count && !string.IsNullOrEmpty(link.TargetShapes[i]) ? link.TargetShapes[i] : link.SourceShapes[i]) == name)
                    return true;
        }
        return false;
    }

    // shape names in the package's own numbering, each model file read once
    private sealed class ShapeNames
    {
        private readonly UnityImportCandidate _candidate;
        private readonly Assembly? _assembly;
        private readonly Dictionary<string, Dictionary<string, List<UnityFbxShapes.Shape>>> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Slot, List<string>> _seen = new();

        public ShapeNames(UnityImportCandidate candidate, Assembly? assembly)
        {
            _candidate = candidate;
            _assembly = assembly;
        }

        public List<string> Of(Slot slot)
        {
            if (_seen.TryGetValue(slot, out var known))
                return known;
            var names = new List<string>();
            if (_assembly != null)
            {
                foreach (var mesh in _candidate.Meshes)
                    if (mesh.ShapeNames != null && ReferenceEquals(_assembly.Nodes.Resolve(mesh.Node), slot))
                        names.AddRange(mesh.ShapeNames);
                if (names.Count == 0)
                    foreach (var (_, file, _, files) in _assembly.Models)
                        if (files.TryGetValue(slot, out var node) && file.File != null)
                        {
                            names.AddRange(Read(file.File, node));
                            break;
                        }
            }
            else if (_candidate.Model?.File is { } own)
                names.AddRange(Read(own, slot.SlotName.Value ?? ""));
            return _seen[slot] = names;
        }

        private IEnumerable<string> Read(string file, string node)
        {
            if (!_files.TryGetValue(file, out var all))
                _files[file] = all = UnityFbxShapes.Read(file);
            return all.TryGetValue(node, out var list) ? list.Select(s => s.Name) : Enumerable.Empty<string>();
        }
    }
}
