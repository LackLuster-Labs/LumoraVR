// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input;

// needs a visible window, in a headset the dialog opens on an unseen monitor, callers fall back to a typed path
// done gets the picked path or null on cancel, on any platform thread. false when no dialog opened -xlinka
public interface IFileDialogs
{
    bool PickSave(string title, string folder, string fileName, string filter, Action<string?> done);

    bool PickOpen(string title, string folder, string filter, Action<string?> done);

    bool PickFolder(string title, string folder, Action<string?> done) => false;
}
