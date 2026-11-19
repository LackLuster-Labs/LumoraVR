// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;

namespace Lumora.Core;

// only one thread may hold the platform main-thread role at a time - xlinka
public interface IMainThreadRole
{
    // the calling thread lets go, false when it never had it
    bool Release();

    // the calling thread takes it, false while another thread still has it. force is for a shutdown after a hang
    bool Take(bool force = false);

    // While the role is lent out, answer synchronous window sends only; run no other main-thread work. Otherwise senders can deadlock. - xlinka
    void Wait(WaitHandle wake, int timeoutMs);
}
