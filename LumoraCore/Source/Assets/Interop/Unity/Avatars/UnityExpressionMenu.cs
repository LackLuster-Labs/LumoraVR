// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Unity;

public sealed class UnityExpressionMenu
{
    public enum ControlType { Button = 101, Toggle = 102, SubMenu = 103, TwoAxis = 201, FourAxis = 202, Radial = 203 }

    public sealed class Control
    {
        public string Name = "";
        // false when the menu gave it no words, only a picture
        public bool Named = true;
        public ControlType Type;
        public string Parameter = "";
        public float Value;
        public string? SubMenu;
        public string? Icon;
        public readonly List<string> SubParameters = new();
        // stick direction labels, up right down left, text or empty for none, and an icon
        public readonly List<(string Name, string? Icon)> Labels = new();
    }

    public readonly List<Control> Controls = new();

    public static UnityExpressionMenu? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var doc = UnityYaml.Parse(text).FirstOrDefault(d => d["controls"] is UnitySeq);
        if (doc?["controls"] is not UnitySeq controls)
            return null;
        var menu = new UnityExpressionMenu();
        foreach (var c in controls.Items)
        {
            var control = new Control
            {
                Name = CleanName(c["name"]?.Text),
                Named = Tags.Replace(c["name"]?.Text ?? "", "").Trim().Length > 0,
                Type = (ControlType)(c["type"]?.Int() ?? 102),
                Parameter = c["parameter"]?["name"]?.Text ?? "",
                Value = c["value"]?.Float(1f) ?? 1f,
                SubMenu = c["subMenu"]?.Ref.Guid,
                Icon = c["icon"]?.Ref.Guid,
            };
            if (c["subParameters"] is UnitySeq sub)
                foreach (var p in sub.Items)
                    control.SubParameters.Add(p["name"]?.Text ?? "");
            ReadLabels(c, control);
            menu.Controls.Add(control);
        }
        return menu;
    }

    public static void ReadLabels(UnityNode? node, Control control)
    {
        if (node?["labels"] is not UnitySeq labels)
            return;
        foreach (var label in labels.Items)
        {
            var icon = label["icon"]?.Ref.Guid;
            control.Labels.Add((Tags.Replace(label["name"]?.Text ?? "", "").Replace('\n', ' ').Trim(), string.IsNullOrEmpty(icon) ? null : icon));
        }
    }

    // menu names carry rich text tags for colour and size, and a slash would read as a folder here
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);

    public static string CleanName(string? name)
    {
        var text = Tags.Replace(name ?? "", "").Replace('/', '-').Replace('\n', ' ').Trim();
        return text.Length > 0 ? text : "Unnamed";
    }

    // strip icon and ic prefixes when deriving menu labels from filenames - xlinka
    public static string? Words(string? stem)
    {
        if (string.IsNullOrWhiteSpace(stem))
            return null;
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        void Flush()
        {
            if (word.Length > 0)
                words.Add(word.ToString());
            word.Clear();
        }
        foreach (char c in stem)
        {
            if (c is '_' or '-' or ' ' or '.' or '/')
            {
                Flush();
                continue;
            }
            if (char.IsUpper(c) && word.Length > 0 && char.IsLower(word[^1]))
                Flush();
            word.Append(c);
        }
        Flush();
        if (words.Count > 1 && (words[0].Equals("icon", StringComparison.OrdinalIgnoreCase) || words[0].Equals("ic", StringComparison.OrdinalIgnoreCase)))
            words.RemoveAt(0);
        var text = string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..])).Trim();
        return text.Length > 0 ? text : null;
    }
}

public sealed class UnityExpressionParameters
{
    public enum ValueType { Int = 0, Float = 1, Bool = 2 }

    public sealed record Parameter(string Name, ValueType Type, float Default, bool Saved, bool Synced = true);

    public readonly Dictionary<string, Parameter> ByName = new(StringComparer.Ordinal);
    // a name listed again with another starting value, the first entry is the one kept - xlinka
    public readonly List<(string Name, float Kept, float Other)> Repeats = new();

    public static UnityExpressionParameters? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var doc = UnityYaml.Parse(text).FirstOrDefault(d => d["parameters"] is UnitySeq);
        if (doc?["parameters"] is not UnitySeq parameters)
            return null;
        var result = new UnityExpressionParameters();
        foreach (var p in parameters.Items)
        {
            var name = p["name"]?.Text;
            if (string.IsNullOrEmpty(name))
                continue;
            var parameter = new Parameter(name, (ValueType)(p["valueType"]?.Int() ?? 0), p["defaultValue"]?.Float() ?? 0f,
                (p["saved"]?.Int(1) ?? 1) != 0, (p["networkSynced"]?.Int(1) ?? 1) != 0);
            if (result.ByName.TryGetValue(name, out var kept))
            {
                if (kept.Default != parameter.Default)
                    result.Repeats.Add((name, kept.Default, parameter.Default));
                continue;
            }
            result.ByName[name] = parameter;
        }
        return result;
    }
}
