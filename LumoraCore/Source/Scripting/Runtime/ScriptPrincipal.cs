// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Warden;

namespace Lumora.Core.Scripting;

// graphs run as world-owned actors, independent of their creator or whether that user remains connected - xlinka
public sealed class ScriptPrincipal : IPermissionActor
{
    private readonly ScriptContext? _running;

    private ScriptPrincipal(Slot? home, ScriptContext? running)
    {
        ScriptHome = home;
        _running = running;
    }

    public ulong Id => 0;
    public byte AllocationByte => RefIDConstants.AUTHORITY_BYTE;
    public string? DisplayName => "graph";
    public string? MachineKey => null;
    public string? AccountKey => null;
    public bool IsWorldContent => true;
    public bool IsHost => false;
    public IPermissionTarget? RootElement => null;

    public IPermissionTarget? ScriptHome { get; }

    // checks the group as it is now, not as it was when the flow began. a write with no group behind it is nobody's
    public bool IsOwnGraphOf(IPermissionActor user) => user is User person && _running?.Group?.IsOwnGraphOf(person) == true;

    // a graph with a node a person made reaches world content as that person where the world is locked for them, see
    // PermissionEngine. with no group behind it the slot it runs for says -xlinka
    private byte PersonByte => _running?.Group?.PersonByte
        ?? (ScriptHome is Slot home && RefIDConstants.IsValidUserByte(home.ReferenceID.GetUserByte()) ? home.ReferenceID.GetUserByte() : (byte)0);

    public bool IsPersonMade => PersonByte != 0;

    public IPermissionActor? Maker
        => PersonByte is var made && made != 0 ? (_running?.World ?? (ScriptHome as Slot)?.World)?.UserHoldingByte(made) : null;

    public static ScriptPrincipal At(Slot? home) => new(home, null);

    internal static ScriptPrincipal Of(ScriptContext running, Slot? home) => new(home, running);

    public override string ToString() => "graph";
}
