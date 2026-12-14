// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// a target of the wrong type leaves it empty but still held
// own-rule refs that Set Reference Target refuses aren't held either -xlinka
[Node("World/References/Drive Reference", Capability.WorldWrite, Description = "Holds a reference field on target while the script runs, the way Drive Field holds a value: worked out every frame on every machine and shown there.",
    Keywords = "link reference, bind reference, hold reference")]
public sealed class DriveReference<T> : DriveNode where T : class, IWorldElement
{
    public override void Build(FlowBuilder f) => f.Drive(f.Setting<ISyncRef>("reference"), f.Input<T>("target"));
}
