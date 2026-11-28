// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Scripts;

// partial declarations are merged before binding - xlinka
public sealed class PackageScriptClass
{
    public string Name { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string Namespace { get; init; } = string.Empty;
    public List<PackageScriptTypeDeclaration> Parts { get; } = new();
    public PackageScriptClass? Base { get; set; }
    public string? BaseName { get; set; }
    public bool IsBehaviour { get; set; }

    public bool IsAbstract => Parts.Any(p => p.Is("abstract"));
    public bool IsStatic => Parts.Any(p => p.Is("static"));

    public IEnumerable<PackageScriptMember> OwnMembers => Parts.SelectMany(p => p.Members);

    // base first, the order the behaviour's fields are laid out in
    public IEnumerable<PackageScriptMember> AllFields()
    {
        var chain = new List<PackageScriptClass>();
        for (var at = this; at != null && chain.Count < 32; at = at.Base)
            chain.Add(at);
        chain.Reverse();
        foreach (var owner in chain)
        {
            foreach (var member in owner.OwnMembers)
            {
                if (member.Kind is PackageScriptMemberKind.Field or PackageScriptMemberKind.Const)
                    yield return member;
            }
        }
    }

    public PackageScriptMember? Field(string name)
    {
        for (var at = this; at != null; at = at.Base)
        {
            foreach (var member in at.OwnMembers)
            {
                if (member.Name == name && member.Kind is PackageScriptMemberKind.Field or PackageScriptMemberKind.Const)
                    return member;
            }
        }
        return null;
    }

    public PackageScriptMember? Property(string name)
    {
        for (var at = this; at != null; at = at.Base)
        {
            foreach (var member in at.OwnMembers)
            {
                if (member.Name == name && member.Kind == PackageScriptMemberKind.Property)
                    return member;
            }
        }
        return null;
    }

    // methods of that name, the most derived one of each parameter list, with a body or abstract
    public List<PackageScriptMember> Methods(string name)
    {
        var found = new List<PackageScriptMember>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var at = this; at != null; at = at.Base)
        {
            foreach (var member in at.OwnMembers)
            {
                if (member.Kind != PackageScriptMemberKind.Method || member.Name != name)
                    continue;
                if (seen.Add(string.Join(",", member.Parameters.Select(p => p.Modifier + p.Type))))
                    found.Add(member);
            }
        }
        return found;
    }

    public IEnumerable<PackageScriptMember> AllMethods()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var at = this; at != null; at = at.Base)
        {
            foreach (var member in at.OwnMembers)
            {
                if (member.Kind is PackageScriptMemberKind.Method or PackageScriptMemberKind.Property
                    && seen.Add(member.Name + "(" + string.Join(",", member.Parameters.Select(p => p.Modifier + p.Type)) + ")"))
                    yield return member;
            }
        }
    }

    public bool DerivesFrom(PackageScriptClass other)
    {
        for (var at = this; at != null; at = at.Base)
        {
            if (ReferenceEquals(at, other))
                return true;
        }
        return false;
    }

    public override string ToString() => FullName;
}
