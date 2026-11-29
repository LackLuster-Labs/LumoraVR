// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

// Values not assignable to T appear as empty references.
[ComponentCategory("Hidden")]
public sealed class ScriptReferenceDrive<T> : Component, IScriptDrive where T : class, IWorldElement
{
    public readonly SyncRef<ScriptGraphNode> Maker = new();
    public readonly Sync<string> Node = new();

    // host only, a refused link looks granted elsewhere till the refusal turns up and showing it there shows what the
    // script may not write
    public readonly Sync<bool> Granted = new();
    public readonly DriveRef<T> Drive = new();

    public override void OnAwake()
    {
        base.OnAwake();
        Granted.MarkHostOnly();
        Drive.LocalValueOnly = true;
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

    bool IScriptDrive.Holds => Drive.IsLinkValid;

    bool IScriptDrive.Aimed => Drive.HasTarget;

    void IScriptDrive.Report(IWorldElement? heard, IWorldElement? heardCount)
    {
    }

    void IScriptDrive.Aim(IWorldElement? target)
    {
        var reference = target as SyncRef<T>;
        if (!ReferenceEquals(Drive.Target, reference))
            Drive.DriveTarget(reference);
    }

    void IScriptDrive.Confirm()
    {
        if (World is not { IsAuthority: true } world || Granted.Value == Drive.IsLinkValid)
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
            Granted.Value = Drive.IsLinkValid;
    }

    bool IScriptDrive.Show(object? value)
    {
        if (!Drive.IsLinkValid || World is not { IsAuthority: true } && !Granted.Value)
            return false;
        Drive.SetValue(value as T);
        _shown = Drive.Target?.Target;
        _hasShown = true;
        return true;
    }

    private T? _shown;
    private bool _hasShown;

    bool IScriptDrive.Drifted => _hasShown && Drive.Target is { } held && !ReferenceEquals(held.Target, _shown);
}
