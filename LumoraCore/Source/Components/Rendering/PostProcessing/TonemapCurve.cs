// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// how a world's light past white folds back into the picture. Linear clips it, which is what every world gets without
// a PostProcessing of its own - xlinka
public enum TonemapCurve
{
    Linear,
    Reinhard,
    Filmic,
    Aces,
    AgX,
}
