// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

public enum CloudVariableState
{
    // asked for, no answer yet
    Unknown,
    // as the service last gave it
    Loaded,
    // set on this machine and not stored yet
    ChangedHere,
    // no such variable, a bad path or owner, or no definition
    Invalid,
}

// snapshot of one variable, taken in one go under the cache's lock
public readonly record struct CloudVariableView(CloudVariableState State, string? Text, CloudVariableDefinitionInfo? Definition,
    CloudVariableAccessInfo Access, string? Error, DateTime? Stored, int Version)
{
    // the definition is known, so the value, the type and who may do what are too
    public bool Known => Definition != null && State is CloudVariableState.Loaded or CloudVariableState.ChangedHere;
}

// one owner's value of one definition. everything but the names changes only under CloudVariableCache's lock
public sealed class CloudVariableEntry
{
    internal CloudVariableEntry(string owner, string path, string definitionOwner, string subpath)
    {
        Owner = owner;
        Path = path;
        DefinitionOwner = definitionOwner;
        Subpath = subpath;
    }

    // who holds the value
    public string Owner { get; }
    public string Path { get; }
    public string DefinitionOwner { get; }
    public string Subpath { get; }

    // goes up on every change of value, definition, access or state, for whatever polls it
    public int Version => Volatile.Read(ref _version);

    private int _version;

    internal CloudVariableState State = CloudVariableState.Unknown;
    internal string? Text;
    internal CloudVariableDefinitionInfo? Definition;
    internal CloudVariableAccessInfo Access = CloudVariableAccessInfo.None;
    internal string? Error;
    internal DateTime? Stored;

    internal int Listeners;
    internal DateTime LastUse;
    internal DateTime LastRead;
    internal DateTime LastSent = DateTime.MinValue;
    internal DateTime Queued;
    internal TaskCompletionSource<string?>? Reading;
    internal bool InReadQueue;
    internal bool InWriteQueue;
    internal bool Sending;
    // sets made here, and how many of them the call under way carries
    internal int Changes;
    internal int SentChanges;

    internal void Bump() => Interlocked.Increment(ref _version);

    internal CloudVariableView View() => new(State, Text, Definition, Access, Error, Stored, Version);

    public override string ToString() => $"{Owner} {Path}";
}
