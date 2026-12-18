// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

// AVATAR ARRIVAL
// LOCAL per peer, nothing replicates or saves. failed mesh fails the arrival, failed texture doesn't -xlinka
[ComponentCategory("Hidden")]
public sealed class AvatarArrival : Component
{
    public const string RootSlotName = "Avatar Arrival";

    private const float GraceSeconds = 0.5f;
    private const float FadeInSeconds = 0.4f;
    private const float DissolveSeconds = 0.9f;
    private const float EvaluateSeconds = 0.2f;
    private const float FailedEvaluateSeconds = 1f;
    private const float RetakeSeconds = 1f;

    private const float StuckGateSeconds = 10f;

    // downloading or preparing with no part done, no part added and not one byte more for this long, the body shows as
    // it is and a late part swaps in when it lands. one dead fetch held a whole body behind its figure at 99% for good.
    // past the slowest quiet stretch a live transfer has (re-asks, a sender restart, the cache's own stall guard) - xlinka
    internal static float StallGateSeconds = 60f;

    private const int MaxNameChars = 24;

    private enum Phase { Idle, Holding, Showing, Revealing, Failed }

    private readonly AvatarArrivalCensus _census = new();
    private AvatarEquipManager? _manager;
    private NameplateManager? _nameplate;
    private float _nameplateSearchIn;
    private Slot? _avatar;
    private Slot? _hidden;
    private AvatarArrivalFigure? _figure;
    private AvatarArrivalPlate? _plate;
    private bool _visualsOn;

    private Phase _phase;
    private float _phaseAge;
    private float _evaluateIn;
    private float _retakeIn;
    private int _censusEpoch;
    private float _stuckFor;
    private float _stalledFor;
    private int _seenParts;
    private int _seenDone;
    private long _seenBytes;
    private bool _readySeen;

    private float _shown;
    private float _bar;
    private float _presence;

    private AvatarArrivalCensus.Stage _textStage = (AvatarArrivalCensus.Stage)(-1);
    private int _textPercent = -1;
    private int _textParts = -1;
    private int _textDone = -1;
    private long _textTenths = -1;
    private int _textMissing = -1;
    private int _textBroken = -1;
    private string _stateText = string.Empty;
    private string _percentText = string.Empty;
    private string _detailText = string.Empty;
    private string _avatarName = string.Empty;

    // find or build next to the user's equip manager, on every peer
    public static AvatarArrival? Ensure(AvatarEquipManager manager)
    {
        var slot = manager?.Slot;
        if (slot == null || slot.IsDestroyed || manager!.World == null)
            return null;

        var existing = slot.FindChild(RootSlotName, recursive: false);
        var found = existing?.GetComponent<AvatarArrival>();
        if (found != null && !found.IsDestroyed)
            return found;
        existing?.Destroy();

        var root = slot.AddLocalSlot(RootSlotName);
        root.Persistent.Value = false;
        root.GetOrAttachComponent<ImmutableComponent>();
        var arrival = root.AttachComponent<AvatarArrival>();
        arrival.Bind(manager);
        return arrival;
    }

    private void Bind(AvatarEquipManager? manager)
    {
        if (ReferenceEquals(manager, _manager))
            return;
        if (_manager != null && !_manager.IsDestroyed)
            _manager.OnAvatarChanged -= OnAvatarChanged;
        _manager = manager;
        if (manager != null)
            manager.OnAvatarChanged += OnAvatarChanged;
    }

    // re-check a fresh equip even if its the avatar already tracked, off and on within one update it can carry new parts
    private void OnAvatarChanged(Slot _)
    {
        if (!IsDestroyed && _manager != null)
            Follow(_manager, again: _phase == Phase.Idle);
    }

    private void Follow(AvatarEquipManager manager, bool again = false)
    {
        var avatar = EngineSettings.AvatarArrival ? manager.EquippedAvatar : null;
        if (avatar != null && avatar.IsDestroyed)
            avatar = null;
        if (again || !ReferenceEquals(avatar, _avatar))
            Track(avatar);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var manager = _manager;
        if (manager == null || manager.IsDestroyed)
        {
            Bind(Slot?.Parent?.GetComponent<AvatarEquipManager>());
            manager = _manager;
            if (manager == null)
                return;
        }

        Follow(manager);
        if (_phase == Phase.Idle)
            return;

        _phaseAge += delta;
        _retakeIn -= delta;

        switch (_phase)
        {
            case Phase.Holding:
                if (Step(delta))
                {
                    Release();
                    return;
                }
                if (_phaseAge >= GraceSeconds)
                    Enter(Phase.Showing);
                break;

            case Phase.Showing:
            case Phase.Failed:
                if (Step(delta))
                    Reveal();
                break;

            case Phase.Revealing:
                if (_phaseAge >= DissolveSeconds)
                {
                    Retire();
                    return;
                }
                break;
        }

        if (_visualsOn)
            Animate(manager, delta);
    }

    // new avatar or none, unhide whatever was held first
    private void Track(Slot? avatar)
    {
        Unhide();
        bool wasShowing = _phase is Phase.Showing or Phase.Failed;
        _avatar = avatar;
        _census.Clear();
        _shown = _bar = 0f;
        _readySeen = false;
        _stuckFor = 0f;
        _stalledFor = 0f;
        _seenParts = _seenDone = -1;
        _seenBytes = -1;
        _textStage = (AvatarArrivalCensus.Stage)(-1);
        _textPercent = _textParts = _textDone = _textMissing = _textBroken = -1;
        _textTenths = -1;

        if (avatar == null)
        {
            Retire();
            return;
        }

        _census.Take(avatar);
        _censusEpoch = Slot.StructureEpoch;
        _retakeIn = RetakeSeconds;
        _census.Evaluate(World);
        if (_census.Ready)
        {
            Retire();
            return;
        }

        _avatarName = NameOf(avatar);
        _hidden = avatar;
        avatar.SetLocallyHidden(true);
        _evaluateIn = EvaluateSeconds;
        // swapping between arriving avatars keeps the figure up, no blink
        Enter(wasShowing ? Phase.Showing : Phase.Holding);
        Readout();
    }

    // two ready checks in a row, so a surface mid material swap isn't caught
    private bool Step(float delta)
    {
        _evaluateIn -= delta;
        if (_evaluateIn > 0f)
            return false;
        float interval = _phase == Phase.Failed ? FailedEvaluateSeconds : EvaluateSeconds;
        _evaluateIn = interval;

        var avatar = _avatar;
        if (avatar == null || avatar.IsDestroyed)
            return false;
        int epoch = Slot.StructureEpoch;
        if (epoch != _censusEpoch && _retakeIn <= 0f)
        {
            _census.Take(avatar);
            _censusEpoch = epoch;
            _retakeIn = RetakeSeconds;
        }
        _census.Evaluate(World);
        // 100% is the reveal, which waits for a second check, until then 99 max
        _shown = MathF.Max(_shown, MathF.Min(_census.Progress, 0.99f));

        _stuckFor = _census.AssetsIn && _census.State == AvatarArrivalCensus.Stage.Building ? _stuckFor + interval : 0f;
        bool waiting = _census.State is AvatarArrivalCensus.Stage.Downloading or AvatarArrivalCensus.Stage.Preparing;
        bool moved = _census.Parts != _seenParts || _census.PartsDone != _seenDone || _census.BytesReceived != _seenBytes;
        _seenParts = _census.Parts;
        _seenDone = _census.PartsDone;
        _seenBytes = _census.BytesReceived;
        bool stalled = waiting && !moved && _stalledFor < StallGateSeconds && _stalledFor + interval >= StallGateSeconds;
        _stalledFor = waiting && !moved ? _stalledFor + interval : 0f;
        if (stalled)
            LumoraLogger.Warn($"AvatarArrival: showing '{_avatarName}' with {_census.PartsDone} of {_census.Parts} parts in, nothing arrived for "
                + $"{StallGateSeconds:0} s; still waiting on {_census.DescribeWaiting()}");
        bool ready = _census.Ready || _stuckFor >= StuckGateSeconds || _stalledFor >= StallGateSeconds;

        if (_census.BlockingFailure && _phase == Phase.Showing)
            Enter(Phase.Failed);
        else if (!_census.BlockingFailure && _phase == Phase.Failed)
            Enter(Phase.Showing);

        if (!ready)
        {
            _readySeen = false;
            Readout();
            return false;
        }
        if (!_readySeen)
        {
            _readySeen = true;
            Readout();
            return false;
        }
        return true;
    }

    private void Enter(Phase phase)
    {
        _phase = phase;
        _phaseAge = 0f;
        if (phase is Phase.Showing or Phase.Failed)
            ShowVisuals();
    }

    // ready before the figure came up, just unhide
    private void Release()
    {
        Unhide();
        Retire();
    }

    private void Reveal()
    {
        Unhide();
        _shown = 1f;
        _textStage = (AvatarArrivalCensus.Stage)(-1);
        Readout(revealing: true);
        if (!_visualsOn)
        {
            Retire();
            return;
        }
        _presence = 1f;
        Enter(Phase.Revealing);
    }

    private void Retire()
    {
        _phase = Phase.Idle;
        _phaseAge = 0f;
        _presence = 0f;
        HideVisuals();
    }

    private void Unhide()
    {
        var hidden = _hidden;
        _hidden = null;
        if (hidden != null && !hidden.IsDestroyed)
            hidden.SetLocallyHidden(false);
    }

    private void ShowVisuals()
    {
        if (_figure == null || _figure.Root.IsDestroyed)
        {
            var kit = AvatarArrivalKit.For(World);
            if (kit == null || Slot == null)
                return;
            _figure = new AvatarArrivalFigure(Slot, kit);
            _plate = new AvatarArrivalPlate(Slot, NameplateTheme.For(World));
            _visualsOn = true;
        }
        if (!_visualsOn)
        {
            _figure.Root.ActiveSelf.Value = true;
            if (_plate != null)
                _plate.Root.ActiveSelf.Value = true;
            _visualsOn = true;
            _presence = 0f;
        }
        _bar = _shown;
        _plate?.SetText(_stateText, _phase == Phase.Failed ? string.Empty : _percentText, _detailText, _phase == Phase.Failed);
    }

    private void HideVisuals()
    {
        if (!_visualsOn)
            return;
        _visualsOn = false;
        if (_figure != null && !_figure.Root.IsDestroyed)
            _figure.Root.ActiveSelf.Value = false;
        if (_plate != null && !_plate.Root.IsDestroyed)
            _plate.Root.ActiveSelf.Value = false;
    }

    private void Animate(AvatarEquipManager manager, float delta)
    {
        var user = manager.UserRoot.Target ?? Slot?.ActiveUserRoot;
        if (user == null || user.IsDestroyed || _figure == null || _plate == null)
            return;

        if (_phase == Phase.Revealing)
            _presence = 1f + System.Math.Clamp(_phaseAge / DissolveSeconds, 0f, 1f);
        else
            _presence = MathF.Min(1f, _presence + delta / FadeInSeconds);
        _bar += (_shown - _bar) * (1f - MathF.Exp(-8f * delta));

        _figure.Pose(user, out float floorY, out float topY);
        // quantized to cm and half percents so a millimetre of head bob repaints nothing
        _figure.Paint(Quantize(_presence, 0.01f), Quantize(floorY, 0.01f), Quantize(topY, 0.01f),
            Quantize(_bar, 0.005f), _phase == Phase.Failed);

        bool own = user.IsLocalUserRoot && !UserInputState.FocusedExternalCameraActive;
        _figure.SetOwnView(own);
        _plate.SetOwnView(own);
        _plate.SetBar(_bar);
        _plate.Place(ReadoutAnchor(manager, user, delta));
    }

    private static float Quantize(float value, float step) => MathF.Round(value / step) * step;

    private float3 ReadoutAnchor(AvatarEquipManager manager, UserRoot user, float delta)
    {
        float s = System.Math.Clamp(user.GlobalScale, 0.05f, 50f);
        var up = (user.Slot.GlobalRotation * float3.Up).Normalized;
        var head = user.HeadPosition;

        var nameplate = _nameplate;
        if (nameplate == null || nameplate.IsDestroyed)
        {
            _nameplate = null;
            _nameplateSearchIn -= delta;
            if (_nameplateSearchIn <= 0f)
            {
                _nameplateSearchIn = 1f;
                _nameplate = nameplate = manager.Slot?.FindChild(NameplateManager.RootSlotName, recursive: false)
                    ?.GetComponent<NameplateManager>();
            }
        }

        var plate = nameplate?.PlateSlot;
        var at = plate != null && !plate.IsDestroyed && plate.IsActive
            ? plate.GlobalPosition - up * (0.105f * s)
            : head + up * (0.32f * s);
        float above = float3.Dot(at - head, up);
        float least = 0.22f * s;
        if (above < least)
            at += up * (least - above);
        return at;
    }

    private void Readout(bool revealing = false)
    {
        var stage = revealing ? AvatarArrivalCensus.Stage.Ready : _census.State;
        int percent = (int)MathF.Floor(_shown * 100f);
        if (!revealing)
            percent = System.Math.Min(percent, 99);
        long tenths = _census.BytesReceived * 10 / (1024 * 1024);

        if (stage != _textStage)
        {
            _textStage = stage;
            _stateText = stage switch
            {
                AvatarArrivalCensus.Stage.Downloading => "AvatarArrival.Downloading".AsLocale("Downloading").Resolve(),
                AvatarArrivalCensus.Stage.Preparing => "AvatarArrival.Preparing".AsLocale("Preparing").Resolve(),
                AvatarArrivalCensus.Stage.Building => "AvatarArrival.Building".AsLocale("Building").Resolve(),
                AvatarArrivalCensus.Stage.Failed => "AvatarArrival.Failed".AsLocale("Couldn't load").Resolve(),
                _ => "AvatarArrival.Ready".AsLocale("Ready").Resolve(),
            };
            _textParts = -1;
        }
        if (percent != _textPercent)
        {
            _textPercent = percent;
            _percentText = percent + "%";
        }

        bool failed = stage == AvatarArrivalCensus.Stage.Failed;
        if (_census.Parts != _textParts || _census.PartsDone != _textDone || tenths != _textTenths
            || _census.MissingMeshes != _textMissing || _census.BrokenMeshes != _textBroken)
        {
            _textParts = _census.Parts;
            _textDone = _census.PartsDone;
            _textTenths = tenths;
            _textMissing = _census.MissingMeshes;
            _textBroken = _census.BrokenMeshes;
            _detailText = failed ? Reason() : Detail(tenths);
        }

        _plate?.SetText(_stateText, failed ? string.Empty : _percentText, _detailText, failed);
    }

    private string Detail(long tenths)
    {
        string parts = "AvatarArrival.Parts".AsLocale("{0} of {1} parts", _census.PartsDone, _census.Parts).Resolve();
        string text = _avatarName.Length > 0 ? _avatarName + " · " + parts : parts;
        if (tenths > 0)
            text += " · " + "AvatarArrival.Megabytes".AsLocale("{0} MB", (tenths / 10f).ToString("0.0")).Resolve();
        return text;
    }

    private string Reason()
    {
        string why = _census.MissingMeshes > 0
            ? "AvatarArrival.ReasonMissing".AsLocale("{0} of its parts never arrived", _census.MissingMeshes).Resolve()
            : "AvatarArrival.ReasonBroken".AsLocale("{0} of its parts couldn't be read", _census.BrokenMeshes).Resolve();
        return _avatarName.Length > 0 ? _avatarName + " · " + why : why;
    }

    private static string NameOf(Slot avatar)
    {
        string name = (avatar.SlotName.Value ?? string.Empty).Replace('\n', ' ').Replace('\r', ' ').Trim();
        // dots not an ellipsis glyph, the plate font might not have one, see NameplateManager
        return name.Length <= MaxNameChars ? name : name[..(MaxNameChars - 3)] + "...";
    }

    public override void OnDestroy()
    {
        Bind(null);
        Unhide();
        _figure = null;
        _plate = null;
        base.OnDestroy();
    }
}
