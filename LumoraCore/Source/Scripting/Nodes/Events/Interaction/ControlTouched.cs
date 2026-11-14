// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

// Began is the first press frame, Held follows while pressed and Ended is the release frame
// Point is the surface hit and Tip is the fingertip or laser tip, both world-space; Fingertip=false means laser - xlinka
public readonly record struct ControlTouched(User? User, bool Began, bool Held, bool Ended, float3 Point, float3 Tip, Chirality Hand,
    bool Fingertip);
