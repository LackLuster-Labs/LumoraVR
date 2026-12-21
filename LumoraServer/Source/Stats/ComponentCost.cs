// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Stats;

// one component type's update time in the last frame and how many of it ran - xlinka
public readonly record struct ComponentCost(string Name, double Ms, int Count);
