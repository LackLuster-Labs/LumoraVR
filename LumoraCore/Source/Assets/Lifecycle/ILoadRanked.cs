// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// offer renderer load priority only from the world thread - xlinka
internal interface ILoadRanked
{
    void OfferRank(double rank);
}
