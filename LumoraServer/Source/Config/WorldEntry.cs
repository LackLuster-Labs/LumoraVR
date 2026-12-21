// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Warden;

namespace Lumora.Server.Config;

public sealed record WorldEntry
{
    // place in the config's list, from 1, what commands and the top view call it - xlinka
    public int Number { get; init; }
    public bool Enabled { get; init; } = true;
    public WorldSource Source { get; init; } = new(WorldSourceKind.Preset, "Grid");
    public string? Name { get; init; }
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<string> Tags { get; init; } = new List<string>();
    public AccessChoice Access { get; init; } = AccessChoice.Private;
    public string? Group { get; init; }
    public int MaxUsers { get; init; } = 16;
    public bool Hidden { get; init; }
    // null keeps the world's own - xlinka
    public WorldMode? Mode { get; init; }
    public bool Mature { get; init; }
    public string? DefaultRole { get; init; }
    public IReadOnlyDictionary<string, string> Roles { get; init; } = new Dictionary<string, string>();
    public double AwayKickMinutes { get; init; }
    public IReadOnlyList<string> AwayKickExempt { get; init; } = new List<string>();
    public double AutosaveMinutes { get; init; }
    public bool SaveOnStop { get; init; } = true;
    public SaveTarget SaveTo { get; init; } = SaveTarget.Source;
    public RestartPolicy Restart { get; init; } = RestartPolicy.Default;
    public IReadOnlyList<string> Invite { get; init; } = new List<string>();
    public ushort? Port { get; init; }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Source.Value : Name!;
}
