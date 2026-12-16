// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

// has to be the same object that takes the eyes or the mouth on HeadDevice and MouthDevice
public interface IFaceSource
{
    FaceSourceKind Kind { get; }

    // polled a few times a second while something shows it, so only read what is at hand
    FaceSourceState State { get; }

    // the port it listens on, 0 for one that has none
    int Port { get; }
}
