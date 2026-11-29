// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Rig;

internal interface IChainCompanion
{
    void BeforeSolve(ChainSolver solver);

    void AfterSolve(ChainSolver solver);

    // what it moves and reads, counted as the solvers own
    void CompanionLinks(RigLinks links);
}
