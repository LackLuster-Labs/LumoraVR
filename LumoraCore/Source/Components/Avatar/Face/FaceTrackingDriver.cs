// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar/Face")]
public sealed class FaceTrackingDriver : Component
{
    public readonly Sync<float> StrengthMultiplier = new(1f);
    public readonly SyncList<FaceTrackingBinding> Mappings = new();

    private readonly AvatarFaceWearer _wearer = new();
    private MouthStreamManager? _mouth;
    private EyeStreamManager? _eyes;
    private readonly Dictionary<FaceTrackingBinding, LocalShowDrive<float>> _drives = new();
    private readonly Dictionary<FaceTrackingBinding, (SyncField<float> Target, float Value)> _desired = new();
    private readonly List<(FaceTrackingBinding Mapping, SyncField<float> Target, float Value)> _pending = new();
    private readonly HashSet<SyncField<float>> _targets = new();
    private readonly List<FaceTrackingBinding> _releasing = new();
    private bool _updating;

    public FaceTrackingDriver()
    {
        Mappings.ElementsRemoving += OnMappingsRemoving;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_updating)
            return;
        _updating = true;
        try
        {
            UpdateMappings();
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateMappings()
    {
        if (_wearer.Update(Slot))
            Release();
        var wearer = _wearer.Current;
        if (wearer == null)
            return;

        if (_mouth is { IsDestroyed: true }) _mouth = null;
        if (_eyes is { IsDestroyed: true }) _eyes = null;
        _mouth ??= wearer.GetRegisteredComponent<MouthStreamManager>();
        _eyes ??= wearer.GetRegisteredComponent<EyeStreamManager>();
        bool mouthTracked = _mouth is { IsTracking: true };
        bool eyesTracked = _eyes is { IsTracking: true };
        var form = OwnParts.Above<AvatarForm>(Slot);
        float strength = StrengthMultiplier.Value;
        _desired.Clear();
        _pending.Clear();
        _targets.Clear();
        // a mapping for the lips-together shape lets JawOpen carry the whole jaw
        bool closesLips = false;
        foreach (var mapping in Mappings)
        {
            if (mapping.Enabled.Value && mapping.Expression.Value == FaceExpression.MouthClosed && mapping.Target.Target != null)
            {
                closesLips = true;
                break;
            }
        }
        foreach (var mapping in Mappings)
        {
            if (!mapping.Enabled.Value || mapping.Target.Target is not SyncField<float> target
                || !CanDrive(target, form))
                continue;
            var expression = mapping.Expression.Value;
            bool eye = FaceExpressionValues.IsEye(expression);
            if ((eye ? !eyesTracked : !mouthTracked) || !Enum.IsDefined(expression))
                continue;
            float value = eye ? FaceExpressionValues.Eye(_eyes, expression) : FaceExpressionValues.Mouth(_mouth, expression, closesLips);
            value = (mapping.Min.Value + (mapping.Max.Value - mapping.Min.Value) * System.Math.Clamp(value, 0f, 1f)) * strength;
            if (!float.IsFinite(value) || !_targets.Add(target))
                continue;
            _desired.Add(mapping, (target, value));
            _pending.Add((mapping, target, value));
        }

        // release both sides of a swap before either new mapping takes its stored value - xlinka
        _releasing.Clear();
        foreach (var (mapping, drive) in _drives)
        {
            if (!_desired.TryGetValue(mapping, out var desired) || !ReferenceEquals(drive.Target, desired.Target) || !drive.IsLinkValid)
                _releasing.Add(mapping);
        }
        for (int i = 0; i < _releasing.Count; i++)
            Release(_releasing[i]);
        _releasing.Clear();

        for (int i = 0; i < _pending.Count; i++)
        {
            var (mapping, target, value) = _pending[i];
            if (!StillWanted(mapping, target, form))
                continue;
            if (!_drives.TryGetValue(mapping, out var drive))
            {
                if (target.ActiveLink is { } holder && holder is not IYieldingLink)
                    continue;
                float stored = target.ActiveLink is IKeepsStoredValue<float> keeps ? keeps.Stored : target.Value;
                using (World.ReferenceController.LocalAllocationScope())
                {
                    drive = new LocalShowDrive<float> { Stored = stored };
                    drive.MarkNonPersistent();
                    drive.Initialize(World, mapping);
                    drive.EndInitPhase();
                }
                drive.DriveTarget(target);
                if (!drive.IsLinkValid || !StillWanted(mapping, target, form))
                {
                    LetGo(drive);
                    continue;
                }
                _drives.Add(mapping, drive);
            }
            drive.SetValue(value);
        }
        _desired.Clear();
        _pending.Clear();
        _targets.Clear();
    }

    private bool CanDrive(SyncField<float> target, AvatarForm? form)
        => !target.IsDestroyed && target.World == World && target.IsDrivable && !target.IsConfigLocked && !target.IsHostOnly
           && form is { IsDestroyed: false } && ReferenceEquals(OwnParts.Above<AvatarForm>(ObjectBoundary.SlotOf(target)), form);

    private bool StillWanted(FaceTrackingBinding mapping, SyncField<float> target, AvatarForm? form)
        => !IsDestroyed && Enabled.Value && Slot.IsActive && !mapping.IsDisposed && mapping.Enabled.Value
           && _desired.ContainsKey(mapping) && ReferenceEquals(mapping.Target.Target, target) && CanDrive(target, form);

    public bool TrackerOwnsMouth
    {
        get
        {
            foreach (var (mapping, drive) in _drives)
                if (mapping.Expression.Value == FaceExpression.JawOpen && drive.IsLinkValid
                    && drive.Target is SyncField<float> { Parent: SyncFieldList<float> weights }
                    && weights.Parent is SkinnedMeshRenderer renderer && ReferenceEquals(weights, renderer.BlendShapeWeights))
                    return true;
            return false;
        }
    }

    private void Release(FaceTrackingBinding mapping)
    {
        if (!_drives.Remove(mapping, out var drive))
            return;
        LetGo(drive);
    }

    private static void LetGo(LocalShowDrive<float> drive)
    {
        try
        {
            if (drive.IsLinkValid)
                drive.SetValue(drive.Stored);
        }
        catch (Exception error)
        {
            Logging.Logger.Warn($"FaceTrackingDriver: could not restore target: {error.Message}");
        }
        finally
        {
            drive.Dispose();
        }
    }

    private void Release()
    {
        var released = new List<LocalShowDrive<float>>(_drives.Values);
        _drives.Clear();
        _desired.Clear();
        _pending.Clear();
        _targets.Clear();
        _releasing.Clear();
        _mouth = null;
        _eyes = null;
        foreach (var drive in released)
            LetGo(drive);
    }

    private void OnMappingsRemoving(SyncElementList<FaceTrackingBinding> list, int index, int count)
    {
        for (int i = index; i < index + count; i++)
        {
            _desired.Remove(list[i]);
            Release(list[i]);
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Slot.ActiveChanged += OnSlotActiveChanged;
    }

    private void OnSlotActiveChanged(Slot slot)
    {
        if (!slot.IsActive)
            Release();
    }

    public override void OnDisabled()
    {
        Release();
        base.OnDisabled();
    }

    public override void OnDestroy()
    {
        Slot.ActiveChanged -= OnSlotActiveChanged;
        Mappings.ElementsRemoving -= OnMappingsRemoving;
        Release();
        base.OnDestroy();
    }
}
