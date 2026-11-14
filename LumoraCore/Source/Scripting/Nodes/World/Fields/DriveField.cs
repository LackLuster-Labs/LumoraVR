// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Fields/Drive Field", Capability.WorldWrite, Description = "Holds a field at value while the script runs.",
    Keywords = "bind, link, hold value, copy value, keep set, override")]
public sealed class DriveField<T> : DriveNode
{
    public override void Build(FlowBuilder f)
        => f.Drive(f.Setting<IField<T>>("field"), f.Input<T>("value"), f.Input<bool>("on", true), f.Setting<IField<T>>("heard"),
            f.Setting<IField<int>>("heardCount"));
}
