// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// a [FormerName] as the registry read it. Ports runs old name to new, Values is keyed by the new node's input
// a json can hold a ; or , in a string so the lists split outside quotes and brackets only -xlinka
public sealed class NodeFormerName
{
    public string Name { get; }

    // null when the old card's empty "sig" means what it means on the new node -xlinka
    public string? Signature { get; }

    public IReadOnlyDictionary<string, string> Ports { get; }

    public IReadOnlyDictionary<string, string> Values { get; }

    // an old card reads through a view of the new node, its own port names on the same call -xlinka
    public bool Reshapes => Ports.Count > 0 || Values.Count > 0;

    internal NodeFormerName(FormerNameAttribute attribute)
    {
        Name = attribute.Name;
        Signature = string.IsNullOrWhiteSpace(attribute.Signature) ? null : attribute.Signature.Trim();

        var ports = new Dictionary<string, string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in Split(attribute.Ports, ','))
        {
            var (old, now) = Pair(pair, "Ports");
            old = PortName(old, "Ports");
            now = PortName(now, "Ports");
            if (old == now)
                throw new InvalidOperationException($"Ports maps '{old}' onto itself");
            if (ports.ContainsKey(old) || !taken.Add(now))
                throw new InvalidOperationException($"Ports names '{(ports.ContainsKey(old) ? old : now)}' twice");
            ports.Add(old, now);
        }
        Ports = ports;

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in Split(attribute.Values, ';'))
        {
            var (port, json) = Pair(pair, "Values");
            port = PortName(port, "Values");
            if (values.ContainsKey(port))
                throw new InvalidOperationException($"Values fixes '{port}' twice");
            if (taken.Contains(port) || ports.ContainsKey(port))
                throw new InvalidOperationException($"'{port}' is both renamed and fixed");
            values.Add(port, json);
        }
        Values = values;
    }

    private static (string Left, string Right) Pair(string text, string list)
    {
        int at = text.IndexOf('=');
        if (at <= 0 || at == text.Length - 1)
            throw new InvalidOperationException($"{list} entry '{text}' is not name=value");
        return (text[..at].Trim(), text[(at + 1)..].Trim());
    }

    private static string PortName(string name, string list)
    {
        if (!NodePort.IsValidName(name))
            throw new InvalidOperationException($"{list} names '{name}', which is not a port name");
        return NodePort.NormalizeName(name);
    }

    private static IEnumerable<string> Split(string? text, char separator)
    {
        if (string.IsNullOrWhiteSpace(text))
            yield break;
        int depth = 0, start = 0;
        bool quoted = false, escaped = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (escaped)
                    escaped = false;
                else if (c == '\\')
                    escaped = true;
                else if (c == '"')
                    quoted = false;
                continue;
            }
            if (c == '"')
                quoted = true;
            else if (c is '[' or '{')
                depth++;
            else if (c is ']' or '}')
                depth--;
            else if (c == separator && depth == 0)
            {
                if (text[start..i].Trim() is { Length: > 0 } part)
                    yield return part;
                start = i + 1;
            }
        }
        if (text[start..].Trim() is { Length: > 0 } last)
            yield return last;
    }

    public override string ToString() => Name;
}
