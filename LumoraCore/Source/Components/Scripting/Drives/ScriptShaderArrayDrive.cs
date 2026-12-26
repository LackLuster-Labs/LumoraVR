// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

// a shader array driven from a list, one link per entry since the entries are the synced fields. every machine shows
// its own list there and a driven entry never goes over the network, which is the whole point for a visualiser
[ComponentCategory("Hidden")]
public sealed class ScriptShaderArrayDrive<T> : Component, IScriptDrive
{
    public readonly SyncRef<ScriptGraphNode> Maker = new();
    public readonly Sync<string> Node = new();

    // host only, see ScriptFieldDrive.Granted
    public readonly Sync<bool> Granted = new();
    public readonly SyncList<FieldDrive<float4>> Entries = new();

    private ScriptList<T>? _shown;
    private bool _hasShown;

    public override void OnAwake()
    {
        base.OnAwake();
        Granted.MarkHostOnly();
    }

    private ShaderUniformParam? Param
        => Entries.Count > 0 && Entries[0].Target is SyncElement { Parent: SyncElement { Parent: ShaderUniformParam param } } ? param : null;

    void IScriptDrive.Report(IWorldElement? heard, IWorldElement? heardCount)
    {
    }

    ScriptGraphNode? IScriptDrive.Owner
    {
        get => Maker.Target;
        set => Maker.Target = value!;
    }

    string IScriptDrive.NodeId
    {
        get => Node.Value ?? string.Empty;
        set => Node.Value = value;
    }

    bool IScriptDrive.IsGone => IsDestroyed;

    bool IScriptDrive.Holds
    {
        get
        {
            if (Entries.Count == 0)
                return false;
            for (int i = 0; i < Entries.Count; i++)
            {
                if (!Entries[i].IsLinkValid)
                    return false;
            }
            return true;
        }
    }

    bool IScriptDrive.Aimed
    {
        get
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (Entries[i].HasTarget)
                    return true;
            }
            return false;
        }
    }

    // switched off keeps the links, empty, so switching back on takes the same entries again
    void IScriptDrive.Aim(IWorldElement? target)
    {
        _hasShown = false;
        if ((target as ShaderArrayField<T>)?.Param is not { IsDestroyed: false } param)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (Entries[i].HasTarget)
                    Entries[i].DriveTarget(null);
            }
            return;
        }
        var entries = param.Elements;
        int count = ShaderArrayField<T>.Count(param);
        while (Entries.Count > count)
            Entries.RemoveAt(Entries.Count - 1);
        while (Entries.Count < count)
            Entries.Add();
        for (int i = 0; i < count; i++)
        {
            var entry = entries.GetElement(i);
            if (!ReferenceEquals(Entries[i].Target, entry))
                Entries[i].DriveTarget(entry);
        }
    }

    void IScriptDrive.Confirm()
    {
        if (World is not { IsAuthority: true } world)
            return;
        bool holds = ((IScriptDrive)this).Holds;
        if (Granted.Value == holds)
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
            Granted.Value = holds;
    }

    // false while any entry isnt held yet, so the list gets shown again once they all are
    bool IScriptDrive.Show(object? value)
    {
        if (World is not { IsAuthority: true } && !Granted.Value || Param is not { } param)
            return false;
        var list = value as ScriptList<T>;
        bool three = ShaderPropertyLanes.IsThreeNumbers(param);
        bool all = true;
        for (int i = 0; i < Entries.Count; i++)
        {
            var drive = Entries[i];
            if (!drive.IsLinkValid || drive.Target is not SyncField<float4> held)
            {
                all = false;
                continue;
            }
            drive.LocalValueOnly = true;
            var next = ShaderArrayField<T>.Entry(list, i, three);
            if (held.Value != next)
                drive.SetValue(next);
        }
        _shown = list;
        _hasShown = true;
        return all;
    }

    // also true when the list shown last changed in place, the same list coming back is not shown again otherwise
    bool IScriptDrive.Drifted
    {
        get
        {
            if (!_hasShown || Param is not { } param)
                return false;
            bool three = ShaderPropertyLanes.IsThreeNumbers(param);
            for (int i = 0; i < Entries.Count; i++)
            {
                if (Entries[i].IsLinkValid && Entries[i].Target is SyncField<float4> held && held.Value != ShaderArrayField<T>.Entry(_shown, i, three))
                    return true;
            }
            return false;
        }
    }
}
