// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script;

public interface IScriptBoxedDictionary
{
    IEnumerable<(object Key, object? Value)> BoxedEntries();

    void SetBoxed(object key, object? value);
}
