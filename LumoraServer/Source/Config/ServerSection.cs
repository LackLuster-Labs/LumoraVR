// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Server.Config;

// folders are full paths by now, relative ones were taken from the config file's own folder - xlinka
public sealed record ServerSection
{
    public string Name { get; init; } = "Lumora server";
    public string? KeyFile { get; init; }
    public int TickRate { get; init; } = 60;
    public string DataFolder { get; init; } = string.Empty;
    public string? CacheFolder { get; init; }
    public string? LogFolder { get; init; }
    public bool WriteLogFiles { get; init; }
    public ConsoleSection Console { get; init; } = ConsoleSection.Default;
    // an official node id or auto, never an address - xlinka
    public string PreferredRelay { get; init; } = "auto";
    public IReadOnlyList<string> WebHosts { get; init; } = new List<string>();
    public bool Steam { get; init; }
}
