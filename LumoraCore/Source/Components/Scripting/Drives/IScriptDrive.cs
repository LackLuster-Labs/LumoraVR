// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

public interface IScriptDrive
{
    ScriptGraphNode? Owner { get; set; }
    string NodeId { get; set; }
    bool IsGone { get; }
    void Aim(IWorldElement? target);
    void Report(IWorldElement? heard, IWorldElement? heardCount);
    void Confirm();
    bool Show(object? value);

    // the value still in its lanes, a drive that knows its own type reads it without a box
    bool ShowLanes(Lumora.Script.ScriptInstance instance, int index, System.ReadOnlySpan<ulong> lanes) => Show(instance.DecodeDrive(index, lanes));

    // true when the link holds the field, a refused one holds nothing
    bool Holds { get; }

    // still names its field. a refused link gets cleared, one waiting on another drive keeps it
    bool Aimed { get; }

    // something else wrote the field since the drive last did. those writes never leave their machine, only the drive
    // can undo them
    bool Drifted { get; }
}
