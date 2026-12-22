// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio.Wasapi;

// Id is what StreamOutputs.Open takes, a Windows endpoint id or a linux sink name. Name is shown in the picker,
// IsDefault = the system's default output
public readonly record struct AudioOutputEndpoint(string Id, string Name, bool IsDefault);
