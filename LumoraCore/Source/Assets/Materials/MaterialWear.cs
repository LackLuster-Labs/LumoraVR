// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// equal snapshots mean renderer bindings do not need updating - xlinka
public readonly record struct MaterialWear(ulong Own, ulong Shared, int Queue, bool ShaderArriving, bool DepthTested,
    bool Batchable, bool DrawsSolid);
