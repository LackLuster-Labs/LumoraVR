// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Identity;

// the host token as the host sees it. main thread - xlinka
public interface IHostKeySession
{
    KeyState State { get; }
    // for the top line, the key's first and last few characters and its owner, never the key - xlinka
    string Label { get; }
    // one or two lines for the key command - xlinka
    string Describe(double now);
    void Start(double now);
    void Tick(double now);
    // hands the key back on a clean stop, false when there was nothing to hand back - xlinka
    System.Threading.Tasks.Task<bool> Release();
}
