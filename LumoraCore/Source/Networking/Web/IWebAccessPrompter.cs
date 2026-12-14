// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Web;

// calls may arrive on any thread so marshal UI work without blocking - xlinka
public interface IWebAccessPrompter
{
    bool CanAsk { get; }

    // reply through question.Answer. false if it cant show, a surface gone after returning true calls CannotShow
    bool Show(WebAccessQuestion question);

    void Withdraw(WebAccessQuestion question);
}
