// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal sealed class ScriptDriveApplier
{
    private const double LookSeconds = 0.5;

    // seconds a link gets to take its field before its maker is told it failed
    private const double GrantSeconds = 2.0;

    private readonly ScriptGroupRuntime _runtime;
    private readonly IScriptDrive?[] _links;
    private readonly ulong[][] _shown;
    private readonly object?[] _shownObjects;
    private readonly bool[] _stale;
    // host only, whether each link is aimed at its field. a switched off drive isnt
    private readonly bool[] _aimed;
    private readonly bool[] _told;
    private double _nextLook = double.NegativeInfinity;

    public ScriptDriveApplier(ScriptGroupRuntime runtime)
    {
        _runtime = runtime;
        var drives = runtime.Runner.Compiled.Drives;
        _links = new IScriptDrive?[drives.Count];
        _shown = new ulong[drives.Count][];
        _shownObjects = new object?[drives.Count];
        _stale = new bool[drives.Count];
        _aimed = new bool[drives.Count];
        _told = new bool[drives.Count];
        for (int i = 0; i < drives.Count; i++)
        {
            _aimed[i] = true;
            _shown[i] = new ulong[drives[i].ValueType.LaneCount];
            _stale[i] = true;
        }
    }

    public void Apply(double now)
    {
        var instance = _runtime.Runner.Instance;
        var drives = instance.Compiled.Drives;
        bool authority = _runtime.Group.World?.IsAuthority == true;
        bool look = now >= _nextLook;
        if (look)
            _nextLook = now + LookSeconds;
        Span<ulong> lanes = stackalloc ulong[16];
        for (int i = 0; i < drives.Count; i++)
        {
            var link = _links[i];
            if (link == null || link.IsGone || !ReferenceEquals(link.Owner?.CurrentGroup, _runtime.Group))
            {
                link = look ? Find(drives[i].NodeId) : null;
                _links[i] = link;
                _stale[i] = true;
                if (link == null)
                    continue;
            }
            bool on = instance.DriveOn(i);
            if (on != _aimed[i] && ScriptDriveLinks.MakesLink(_runtime.Group, Target(drives[i])))
            {
                Aim(link, on ? Target(drives[i]) : null);
                _aimed[i] = on;
                _stale[i] = true;
            }
            if (authority)
                link.Confirm();
            // slot off or node disabled, the drive holds the field where it last put it
            if (!on || !_runtime.Group.NodeLive(drives[i].NodeId))
                continue;
            if (look && !_told[i] && !link.Holds && now - _runtime.Stats.StartedAt >= GrantSeconds
                && ScriptDriveLinks.MakesLink(_runtime.Group, Target(drives[i])))
            {
                _told[i] = true;
                _runtime.Runner.Context.Warn(ScriptWarning.Fault, link.Aimed
                    ? $"drive {drives[i].NodeId} does not hold its field: another drive has it, or the field cannot be driven"
                    : $"drive {drives[i].NodeId} does not hold its field: it is under someone who has not let these nodes in");
            }

            var type = drives[i].ValueType;
            if (type.LaneCount > lanes.Length)
                continue;
            var current = lanes[..type.LaneCount];
            instance.ReadDriveLanes(i, current);
            if (type.IsHandle)
            {
                var value = instance.DecodeDrive(i, current);
                if (!_stale[i] && Equals(value, _shownObjects[i]) && !link.Drifted)
                    continue;
                if (link.Show(value))
                {
                    _shownObjects[i] = value;
                    _stale[i] = false;
                }
                continue;
            }
            if (!_stale[i] && current.SequenceEqual(_shown[i]) && !link.Drifted)
                continue;
            if (link.ShowLanes(instance, i, current))
            {
                current.CopyTo(_shown[i]);
                _stale[i] = false;
            }
        }
    }

    private IWorldElement? Target(ScriptDriveEntry entry)
        => entry.Binding >= 0 && entry.Binding < _runtime.Bindings.Count ? _runtime.Bindings[entry.Binding] as IWorldElement : null;

    // aimed as the link was made, the engine releases it
    private void Aim(IScriptDrive link, IWorldElement? target)
    {
        var permissions = _runtime.Group.World?.DataModelPermissions;
        try
        {
            using (target == null ? permissions?.EnterSystemBypass() : permissions?.EnterActor(_runtime.Runner.Context.Actor))
                link.Aim(target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            _runtime.Runner.Context.Warn(ScriptWarning.Fault, $"drive {link.NodeId} could not be linked: {ex.Message}");
        }
    }

    private IScriptDrive? Find(string nodeId)
    {
        foreach (var drive in ScriptDriveLinks.Owned(_runtime.Group))
        {
            if (drive.NodeId == nodeId)
                return drive;
        }
        return null;
    }
}
