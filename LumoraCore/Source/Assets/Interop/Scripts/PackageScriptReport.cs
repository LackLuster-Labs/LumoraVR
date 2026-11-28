// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptReport
{
    public int Statements, StatementsReal, StatementsPlaceholder, StatementsMixed;
    public int Calls, CallsReal, CallsPlaceholder, CallsDropped;
    public int Functions, EventsMapped;
    public Dictionary<PackageScriptReason, int> Placeholders { get; } = new();
    public Dictionary<string, int> NoNode { get; } = new();
    public Dictionary<string, int> Runtime { get; } = new();
    public Dictionary<string, int> EventsUnmapped { get; } = new();
    public Dictionary<string, int> Language { get; } = new();
    public List<string> Notes { get; } = new();

    public void Placeholder(PackageScriptReason reason, string name)
    {
        CallsPlaceholder++;
        Placeholders[reason] = Placeholders.GetValueOrDefault(reason) + 1;
        if (reason == PackageScriptReason.NoNode)
            NoNode[name] = NoNode.GetValueOrDefault(name) + 1;
        else if (reason == PackageScriptReason.Language)
            Language[name] = Language.GetValueOrDefault(name) + 1;
        else
            Runtime[reason + " " + name] = Runtime.GetValueOrDefault(reason + " " + name) + 1;
    }

    public void Add(PackageScriptReport other)
    {
        Statements += other.Statements;
        StatementsReal += other.StatementsReal;
        StatementsPlaceholder += other.StatementsPlaceholder;
        StatementsMixed += other.StatementsMixed;
        Calls += other.Calls;
        CallsReal += other.CallsReal;
        CallsPlaceholder += other.CallsPlaceholder;
        CallsDropped += other.CallsDropped;
        Functions += other.Functions;
        EventsMapped += other.EventsMapped;
        foreach (var (k, v) in other.Placeholders)
            Placeholders[k] = Placeholders.GetValueOrDefault(k) + v;
        foreach (var (k, v) in other.NoNode)
            NoNode[k] = NoNode.GetValueOrDefault(k) + v;
        foreach (var (k, v) in other.Runtime)
            Runtime[k] = Runtime.GetValueOrDefault(k) + v;
        foreach (var (k, v) in other.EventsUnmapped)
            EventsUnmapped[k] = EventsUnmapped.GetValueOrDefault(k) + v;
        foreach (var (k, v) in other.Language)
            Language[k] = Language.GetValueOrDefault(k) + v;
    }
}
