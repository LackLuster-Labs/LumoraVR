// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Web;

// Reason is client text, never from a script. StatedReason is the worlds own text and has to be shown marked as such
public sealed class WebAccessQuestion
{
    private readonly WebAccess _owner;

    public AccessTarget Target { get; }
    public AccessScope Scope => Target.Scope;
    // empty for a port on this machine
    public string Host => Target.Host;
    public int Port => Target.Port;
    public string AskerName { get; }
    public string WorldName { get; }
    public string Reason { get; }
    public string StatedReason { get; }

    internal WebAccessQuestion(WebAccess owner, AccessTarget target, string askerName, string worldName, string reason, string statedReason)
    {
        _owner = owner;
        Target = target;
        AskerName = askerName;
        WorldName = worldName;
        Reason = reason;
        StatedReason = statedReason;
    }

    public bool IsOpen => _owner.IsShowing(this);

    // Allowed and Denied are remembered, Ignored isn't. stale answers drop
    public void Answer(WebAccessAnswer answer) => _owner.Answer(this, answer, remember: true);

    // the prompt surface is gone, counts as Denied and isn't remembered
    public void CannotShow() => _owner.Answer(this, WebAccessAnswer.Denied, remember: false);
}
