// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Core.Physics;
using Lumora.Simulation;
using Lumora.Simulation.SoftBody;
using Lumora.Script;

namespace Lumora.Core.Components;

public enum SoftBodySkinMode
{
    FollowPose = 0,
    BakePose = 1,
}
