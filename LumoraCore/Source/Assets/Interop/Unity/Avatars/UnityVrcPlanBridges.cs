// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Lumora.Core.Assets.Interop.Unity;

// a layer reading a parameter nothing in the package sets was fed by a controller the package left out, so ours
// takes its place from what the package declares around it
// the control that fed it is found by structure first, a control on the same object as the merge naming the
// missing controller, then by the words the two names share, then by how the value is read, and that control
// drives the parameter itself
// whatever stays unmatched keeps the packages default and every takeover and leftover gets one line - xlinka
public sealed partial class UnityVrcPlan
{
    // read by a layer and set by nothing in the package, true when a blend, speed, time or offset reads it
    private readonly Dictionary<string, bool> _orphans = new(StringComparer.Ordinal);
    // menu controls whose parameter no layer reads, held back until the orphans are known
    private readonly List<(Switch? Switch, Slider? Slider)> _unread = new();
    // a control's parameter = the parameters it drives instead
    public readonly Dictionary<string, List<string>> Bridges = new(StringComparer.Ordinal);
    // one line each, what was missing, from where and what took over
    public readonly List<string> Takeovers = new();

    private static readonly string[] BoneOutputs = { "_IsGrabbed", "_IsPosed", "_Angle", "_Stretch", "_Squish" };

    private void Bridge(IReadOnlyList<Merge> merges, IEnumerable<string>? contactParameters)
    {
        if (Program != null)
            FindOrphans(merges, contactParameters ?? Array.Empty<string>());
        var claimed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var merge in merges)
        {
            if (merge.Absent.Count == 0)
                continue;
            var fed = merge.Reads.Select(merge.Rename).Where(_orphans.ContainsKey).Distinct().ToList();
            var took = new List<string>();
            foreach (var (path, control, slider) in merge.Inputs)
            {
                if (_referenced.Contains(control) || Bridges.ContainsKey(control))
                    continue;
                var picked = Pick(control, slider, fed, structural: true, out var why);
                if (picked.Count == 0)
                    continue;
                Bridges[control] = picked;
                claimed.UnionWith(picked);
                took.Add($"{string.Join(", ", picked.Select(p => $"'{p}'"))} now follows '{Leaf(path)}' on the same object ({why})");
            }
            foreach (var (_, guid, from) in merge.Absent)
            {
                string what = $"'{ControllerName(from, guid)}' is not in the package{FromWhere(from)}";
                var left = fed.Where(o => !claimed.Contains(o)).ToList();
                if (took.Count > 0)
                    Takeovers.Add($"{what}, {string.Join(" and ", took)}.");
                else if (left.Count > 0)
                    Takeovers.Add($"{what}, nothing in the package drives what it fed ({string.Join(", ", left.Take(8))}), left at the package default.");
                else
                    Takeovers.Add($"{what}, nothing the rest of the avatar reads came from it.");
                took.Clear();
            }
        }

        // a switch or dial the package's own tools declare that nothing reads, by name and how it is read
        foreach (var merge in merges)
            foreach (var (path, parameter, slider, _) in merge.Controls)
            {
                var control = merge.Rename(parameter);
                if (_referenced.Contains(control) || Bridges.ContainsKey(control))
                    continue;
                var picked = Pick(control, slider, _orphans.Keys.Where(o => !claimed.Contains(o)), structural: false, out var why);
                if (picked.Count == 0)
                    continue;
                Bridges[control] = picked;
                claimed.UnionWith(picked);
                Takeovers.Add($"'{Leaf(path)}' drives {string.Join(", ", picked.Select(p => $"'{p}'"))}, which nothing else sets ({why}).");
            }

        foreach (var (toggle, dial) in _unread)
        {
            var parameter = toggle?.Parameter ?? dial!.Parameter;
            var path = toggle?.Path ?? dial!.Path;
            var picked = Pick(parameter, dial != null, _orphans.Keys.Where(o => !claimed.Contains(o)), structural: false, out var why);
            if (picked.Count == 0)
            {
                Skip(toggle != null ? "menu switches no animation layer answers" : "menu sliders that change nothing readable");
                continue;
            }
            claimed.UnionWith(picked);
            if (toggle != null)
            {
                toggle.Parameter = picked[0];
                toggle.Also.AddRange(picked.Skip(1));
                toggle.Live = toggle.Gate = true;
                Switches.Add(toggle);
            }
            else
            {
                dial!.Parameter = picked[0];
                dial.Also.AddRange(picked.Skip(1));
                dial.Live = true;
                Sliders.Add(dial);
            }
            Takeovers.Add($"The menu's '{Leaf(path)}' drives {string.Join(", ", picked.Select(p => $"'{p}'"))} instead of '{parameter}', which nothing reads ({why}).");
        }
        _unread.Clear();

        var unset = _orphans.Keys.Where(o => !claimed.Contains(o)).ToList();
        if (unset.Count > 0)
        {
            var groups = unset.GroupBy(n => n.Contains('/') ? n[..n.LastIndexOf('/')] : n, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.First());
            Takeovers.Add($"Read by the animator but set by nothing in the package, left at the package default: {string.Join(", ", groups)}.");
        }
    }

    // playable layers the descriptor leaves on defaults or that name a controller the package lacks, ours play in
    // their place and it gets said once
    private void NoteOwnLayers(UnityDocument descriptor)
    {
        var defaults = new List<string>();
        var absent = new List<string>();
        foreach (var layer in OwnLayers(descriptor))
        {
            var name = (layer["type"]?.Int() ?? -1) switch
            {
                0 => "base",
                2 => "additive",
                3 => "gesture",
                4 => "action",
                5 => "FX",
                UnityAnimatorController.SittingPlayable => "sitting",
                _ => "",
            };
            if (name.Length == 0)
                continue;
            var guid = layer["animatorController"]?.Ref.Guid;
            if ((layer["isDefault"]?.Int(1) ?? 1) != 0 || string.IsNullOrEmpty(guid))
                defaults.Add(name);
            else if (_archive.Find(guid) == null)
                absent.Add(name);
        }
        if (defaults.Count > 0)
            Takeovers.Add($"The descriptor leaves its {string.Join(", ", defaults)} layers to the avatar SDK's own defaults, our own locomotion and poses play there.");
        if (absent.Count > 0)
            Takeovers.Add($"The descriptor's {string.Join(", ", absent)} layers name controllers the package does not carry, ours play there.");
    }

    // read by a layer, not written by a clip curve or a parameter driver, not set by a menu control, contact, bone
    // or the avatar itself
    private void FindOrphans(IReadOnlyList<Merge> merges, IEnumerable<string> contactParameters)
    {
        var graph = Program!.Graph;
        var read = new Dictionary<int, bool>();
        void Read(int parameter, bool continuous)
        {
            if (parameter >= 0)
                read[parameter] = read.GetValueOrDefault(parameter) || continuous;
        }
        foreach (var tree in graph.Trees)
        {
            Read(tree.Parameter, true);
            if (tree.Type is 1 or 2 or 3)
                Read(tree.ParameterY, true);
            if (tree.Type == 4)
                foreach (var direct in tree.Direct)
                    Read(direct, true);
        }
        foreach (var transition in graph.Transitions)
            foreach (var condition in transition.Conditions)
                Read(condition.Parameter, false);
        foreach (var state in graph.States)
        {
            Read(state.SpeedParameter, true);
            Read(state.TimeParameter, true);
            Read(state.CycleOffsetParameter, true);
            Read(state.MirrorParameter, false);
        }
        var written = new HashSet<int>();
        var tracked = new HashSet<int>();
        foreach (var clip in graph.Clips)
            foreach (var track in clip.Tracks)
                tracked.Add(track.Binding);
        for (int b = 0; b < graph.Bindings.Count; b++)
            if (graph.Bindings[b].Parameter >= 0 && tracked.Contains(b))
                written.Add(graph.Bindings[b].Parameter);
        foreach (var behaviour in graph.Behaviours)
            if (behaviour is UnityAnimatorGraph.Driver driver)
                foreach (var entry in driver.Entries)
                {
                    written.Add(entry.Parameter);
                    Read(entry.Source, false);
                }

        var set = new HashSet<string>(contactParameters, StringComparer.Ordinal);
        set.UnionWith(Switches.Select(s => s.Parameter));
        set.UnionWith(Sliders.Select(s => s.Parameter));
        set.UnionWith(Sliders.Select(s => s.ControlParameter));
        set.UnionWith(Pads.SelectMany(p => p.Parameters));
        set.UnionWith(Pads.Select(p => p.ControlParameter));
        foreach (var merge in merges)
        {
            set.UnionWith(merge.Controls.Select(c => merge.Rename(c.Parameter)));
            set.UnionWith(merge.Inputs.Select(i => i.Parameter));
        }
        foreach (var (p, continuous) in read)
        {
            var name = graph.ParameterNames[p];
            if (name.Length == 0 || written.Contains(p) || IsBuiltin(name) || set.Contains(name)
                || BoneOutputs.Any(s => name.EndsWith(s, StringComparison.Ordinal)))
                continue;
            _orphans[name] = continuous;
        }
    }

    // the orphans a control most likely fed, most words shared wins and ties go to the ones read the same way, a dial
    // as a blend or speed, a switch by a condition
    // by name alone it needs two words and a matching read
    private List<string> Pick(string control, bool slider, IEnumerable<string> candidates, bool structural, out string why)
    {
        var words = Words(control);
        var scored = candidates.Select(o => (Name: o, Shared: words.Intersect(Words(o)).ToList(), Same: _orphans.GetValueOrDefault(o) == slider)).ToList();
        int best = scored.Count == 0 ? 0 : scored.Max(s => s.Shared.Count);
        string kind = slider ? "read as a blend or speed" : "read by a condition";
        if (best > 0)
        {
            var top = scored.Where(s => s.Shared.Count == best).ToList();
            var same = top.Where(s => s.Same).ToList();
            if (same.Count == 0 && !structural || !structural && best < 2)
            {
                why = "";
                return new List<string>();
            }
            var chosen = same.Count > 0 ? same : top;
            why = $"{(structural ? "same object, " : "")}names share {string.Join(" ", top[0].Shared)}{(same.Count > 0 ? ", " + kind : "")}"
                + (chosen.Count > 1 ? ", ties drive all" : "");
            return chosen.Select(s => s.Name).ToList();
        }
        var only = scored.Where(s => s.Same).ToList();
        if (structural && only.Count == 1)
        {
            why = $"same object, the only one {kind}";
            return new List<string> { only[0].Name };
        }
        why = "";
        return new List<string>();
    }

    // lower case words of a parameter name, split at separators and at a lower to upper step
    private static HashSet<string> Words(string name)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var word = new StringBuilder();
        void Flush()
        {
            if (word.Length > 1)
                words.Add(word.ToString().ToLowerInvariant());
            word.Clear();
        }
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (!char.IsLetterOrDigit(c))
            {
                Flush();
                continue;
            }
            if (char.IsUpper(c) && word.Length > 0 && char.IsLower(name[i - 1]))
                Flush();
            word.Append(c);
        }
        Flush();
        return words;
    }

    private static string Leaf(string path) => path.Contains('/') ? path[(path.LastIndexOf('/') + 1)..] : path;

    private static string ControllerName(string from, string guid)
    {
        if (from.Length == 0)
            return guid;
        var name = Leaf(from.Trim());
        return name.EndsWith(".controller", StringComparison.OrdinalIgnoreCase) ? name[..^11] : name;
    }

    private static string FromWhere(string from)
    {
        var path = from.Trim();
        if (path.StartsWith("Packages/", StringComparison.Ordinal))
        {
            int end = path.IndexOf('/', 9);
            return $" (it comes from the separate package {(end > 9 ? path[9..end] : path[9..])})";
        }
        return path.Length > 0 ? $" ({path})" : "";
    }
}
