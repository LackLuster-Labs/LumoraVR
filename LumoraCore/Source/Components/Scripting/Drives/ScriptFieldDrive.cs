// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

// Host-created per drive node, never saved. Each peer exposes its script value locally.
[ComponentCategory("Hidden")]
public sealed class ScriptFieldDrive<T> : Component, IScriptDrive
{
    public readonly SyncRef<ScriptGraphNode> Maker = new();
    public readonly Sync<string> Node = new();

    // host only, a refused link looks granted elsewhere till the refusal turns up and showing it there shows what the
    // script may not write
    public readonly Sync<bool> Granted = new();
    public readonly HoldingFieldDrive<T> Drive = new();
    // while set the drive holds, other writes get refused and reported here on the writing machine
    public readonly SyncRef<IField<T>> Heard = new();
    public readonly SyncRef<IField<int>> HeardCount = new();

    public override void OnAwake()
    {
        base.OnAwake();
        Granted.MarkHostOnly();
        Drive.LocalValueOnly = true;
        Drive.Holds = () => Heard.Target != null;
        Drive.SetupValueSetHook(Refused);
    }

    private void Refused(SyncField<T> field, T value)
    {
        if (Heard.Target is not { } heard)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            heard.Value = value;
            if (HeardCount.Target is { } count)
                count.Value = count.Value + 1;
        }
    }

    void IScriptDrive.Report(IWorldElement? heard, IWorldElement? heardCount)
    {
        var field = heard as IField<T>;
        if (!ReferenceEquals(Heard.Target, field))
            Heard.Target = field!;
        var count = heardCount as IField<int>;
        if (!ReferenceEquals(HeardCount.Target, count))
            HeardCount.Target = count!;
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

    void IScriptDrive.Aim(IWorldElement? target)
    {
        var field = target as IField<T>;
        if (!ReferenceEquals(Drive.Target, field))
            Drive.DriveTarget(field);
    }

    void IScriptDrive.Confirm()
    {
        if (World is not { IsAuthority: true } world || Granted.Value == Drive.IsLinkValid)
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
            Granted.Value = Drive.IsLinkValid;
    }

    bool IScriptDrive.Show(object? value) => Show(value is T typed ? typed : default!);

    bool IScriptDrive.ShowLanes(Lumora.Script.ScriptInstance instance, int index, System.ReadOnlySpan<ulong> lanes)
        => instance.TryDecodeDrive<T>(index, lanes, out var value) ? Show(value) : ((IScriptDrive)this).Show(instance.DecodeDrive(index, lanes));

    private bool Show(T value)
    {
        if (!Drive.IsLinkValid || World is not { IsAuthority: true } && !Granted.Value)
            return false;
        Drive.SetValue(value);
        if (Drive.Field is { } held)
        {
            _shown = held.Value;
            _hasShown = true;
        }
        return true;
    }

    private T _shown = default!;
    private bool _hasShown;

    bool IScriptDrive.Drifted => _hasShown && Drive.Field is { } held && !System.Collections.Generic.EqualityComparer<T>.Default.Equals(held.Value, _shown);
}
