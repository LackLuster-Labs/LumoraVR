// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio.Wasapi;

// Id is what WasapiEndpointOutput opens, Name is shown in the picker, IsDefault = the Windows default output
public readonly record struct AudioOutputEndpoint(string Id, string Name, bool IsDefault);
