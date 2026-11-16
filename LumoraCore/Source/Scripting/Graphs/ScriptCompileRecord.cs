// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

public readonly record struct ScriptCompileRecord(string Hash, double Milliseconds, int ModuleBytes, int Nodes, bool Success,
    bool OnWorker = false);

public readonly record struct ScriptCompileStats(int Compiles, int CacheHits, int Cached, double TotalMs, double SlowestMs,
    ScriptCompileRecord Last, double RegistryScanMs);
