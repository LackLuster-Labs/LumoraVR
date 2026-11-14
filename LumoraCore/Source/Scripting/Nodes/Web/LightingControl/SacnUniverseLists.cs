// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sacn;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal static class SacnUniverseLists
{
    public static SacnUniversesFound Found(ScriptCollectionBudget budget, SacnUniverseSearchResult result)
    {
        var universes = new ScriptList<int>(budget);
        var names = new ScriptList<string>(budget);
        var ids = new ScriptList<string>(budget);
        foreach (var row in result.Universes)
        {
            universes.Add(row.Universe);
            names.Add(row.SourceName);
            ids.Add(row.SourceId);
        }
        return new SacnUniversesFound(universes, names, ids, result.Universes.Count, result.Error);
    }
}
