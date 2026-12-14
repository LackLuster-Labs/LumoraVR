// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Touch;

// stored as target plus method name so it survives duplication and save/load, same as a Helio button action
public delegate void TouchAction(TouchControl source, TouchContact contact);
