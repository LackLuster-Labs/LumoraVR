// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Audio;

// this machine's media apps. every call comes from the one watch thread holding the reader -xlinka
public interface IMediaSessionSource : IDisposable
{
    // null = no session on this machine
    MediaSessionState? Read();

    // the cover of the session the last Read returned, as raw file bytes
    byte[]? ReadCover(MediaSessionState state);

    bool Send(MediaCommand command);
}
