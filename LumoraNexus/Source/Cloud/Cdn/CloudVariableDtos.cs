// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Nexus.Cloud.Cdn;

// values kept with an account. a definition (owner + subpath) holds the type, the default and read/write/list rights
// every account or group holds its own value under the definition owner's id, a dot and the subpath
// a batch is a 200 with each item's refusal in Error: bad_owner, bad_path, unknown_owner, no_definition, read_denied,
// write_denied, bad_value, value_limit
// a definition change refuses with bad_type, bad_default, bad_permissions, definition_limit, type_change_with_values,
// type_mismatch, not_definition_owner, email_not_verified

public sealed class CloudVariableDefinitionInfo
{
    public string DefinitionOwnerId { get; set; } = string.Empty;
    public string Subpath { get; set; } = string.Empty;
    public string VariableType { get; set; } = string.Empty;
    public string? DefaultValue { get; set; }
    public List<string> ReadPermissions { get; set; } = new();
    public List<string> WritePermissions { get; set; } = new();
    public List<string> ListPermissions { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// what the signed-in account may do with one value. World* = what a world's scripts get (anyone and the _unsafe words
// only), the rest only counts in the private space
public sealed class CloudVariableAccessInfo
{
    public bool Read { get; set; }
    public bool Write { get; set; }
    public bool WorldRead { get; set; }
    public bool WorldWrite { get; set; }

    public static readonly CloudVariableAccessInfo None = new();
}

public sealed record CloudVariableKey(string OwnerId, string Path);

public sealed record CloudVariableWriteItem(string OwnerId, string Path, string? Value);

public sealed class CloudVariableReadResult
{
    public string? OwnerId { get; set; }
    public string? Path { get; set; }
    // the stored text, else the definition's default
    public string? Value { get; set; }
    // null until the first write
    public DateTime? Timestamp { get; set; }
    public CloudVariableDefinitionInfo? Definition { get; set; }
    public CloudVariableAccessInfo? Access { get; set; }
    public string? Error { get; set; }
}

public sealed class CloudVariableWriteResult
{
    public string? OwnerId { get; set; }
    public string? Path { get; set; }
    public string? Value { get; set; }
    public DateTime? Timestamp { get; set; }
    public string? Error { get; set; }
}

public sealed class CloudVariableValueInfo
{
    public string OwnerId { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string? Value { get; set; }
    public DateTime Timestamp { get; set; }
}

// Subpath is only read by ensure, a single define takes it from the route
public sealed record CloudVariableDefinitionDraft(string VariableType, string? DefaultValue, IReadOnlyList<string> ReadPermissions,
    IReadOnlyList<string> WritePermissions, IReadOnlyList<string> ListPermissions, string? Subpath = null);

public sealed class CloudVariableEnsureResult
{
    public string? Subpath { get; set; }
    public bool Created { get; set; }
    // the one stored, also for type_mismatch
    public CloudVariableDefinitionInfo? Definition { get; set; }
    public string? Error { get; set; }
}
