// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Assets;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Input;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

[ComponentCategory("Animation")]
[DefaultUpdateOrder(-150)]
public sealed class ImportedAvatarAnimator : Component, ICustomInspectorUI, IInspectorActionContextHandler
{
    public void BuildInspectorBody(Helio.UI.UIBuilder ui)
    {
        InspectorUI.FixedRow(ui.Root, "Curves", InspectorUI.RowHeight, out var row, ui.Root);
        InspectorUI.RelayButton(row, this, "curves", "Inspector.Animator.ViewCurves".AsLocale("View curves"), 0f);
    }

    public void HandleInspectorAction(string argument, Helio.UI.UIInteractionContext context)
    {
        if (argument == "curves")
            CurveStudioPanel.Open(this, "");
    }

    public readonly AssetRef<ImportedAnimatorAsset> Controller = new();
    public readonly SyncRef<Slot> Root = new();
    public readonly SyncRef<HandGestureReader> Gestures = new();
    public readonly SyncRef<VisemeWeightDriver> Voice = new();
    public readonly Sync<float> UnitScale = new();
    public readonly SyncList<ImportedAnimatorBinding> Bindings = new();
    public readonly SyncRefList<ImportedAnimatorParameter> Parameters = new();
    public readonly SyncFieldList<float> MotionInputs = new();
    public readonly SyncRefList<AudioCuePlayer> AudioPlayers = new();
    public readonly SyncFieldList<string> AudioPaths = new();
    public readonly SyncAssetList<AudioClip> AudioClips = new();
    public readonly SyncFieldList<string> AudioClipKeys = new();

    private static readonly string[] MotionNames = { "VelocityX", "VelocityY", "VelocityZ", "AngularY", "Grounded", "Upright", "VRMode", "TrackingType", "Seated", "InStation" };
    private const int UprightIndex = 5, SeatedIndex = 8;
    private const float UprightDeadband = 0.02f;
    // a real crouch or stand sends at once, smaller changes wait for the next 0.1 s
    private const float UprightJump = 0.15f;

    private UnityAnimatorProgram? _importProgram, _program;
    private UnityAnimatorRuntime? _runtime;
    private bool _running;
    private readonly AvatarFaceWearer _wearer = new();
    private Output[] _outputs = Array.Empty<Output>();
    private int[][] _byProperty = Array.Empty<int[]>();
    private int[] _appliedFrame = Array.Empty<int>();
    private readonly List<int> _shapesLive = new();
    private int _applyFrame;
    private bool _applyAll;
    private Input[] _inputs = Array.Empty<Input>();
    private int[] _polled = Array.Empty<int>();
    private bool[] _dirtyFlags = Array.Empty<bool>();
    private readonly List<int> _dirty = new();
    private readonly List<(IChangeable Field, Action<IChangeable> Handler)> _watched = new();
    private bool _readAll, _readOwner;
    private int _boundCount = -1, _inputCount = -1, _inputAge;
    private float _restScale = 1f;
    private double _restScaleRead = double.NegativeInfinity;
    private Builtins _builtins;
    private readonly int[] _tracking = new int[10];
    private bool _holding;
    private floatQ _lastFacing = floatQ.Identity;
    private bool _hadMotion;
    private double _lastMotionSend;
    private float _modeFed = float.NaN;
    private Slot? _view;
    private readonly Dictionary<int, (int Last, int Next)> _audioPicks = new();
    private readonly Random _random = new();
    // avatar root for AvatarViewLod, re-found when it's worn, removed or moved
    private Slot? _lodRoot;
    private UserRoot? _lodWearer;
    private bool _lodStale = true;
    private float _lodDelta;
    // the wearers walk a states locomotion control holds off, and the tracking space moved to an animated head
    // both on the wearers machine only, both let go when the animator stops -xlinka
    private bool _walkHeld;
    private UserInputState? _heldInput;
    private readonly List<PoseSpaceWait> _poseSpaceWaits = new();
    private bool _inPoseSpace;
    // a state holds its pose space, kept on every machine from the same events, the move itself is the wearers -xlinka
    private bool _poseHeld;
    private UserRoot? _poseSpaceRoot;
    private float3 _poseSpaceBase, _poseSpaceShift;
    // the avatar's own flight, when its controller has one, switches the wearer to the fly locomotion -xlinka
    private UnityFlightStates? _flightStates;
    private bool _flightRead;
    private readonly AvatarFlightSwitch _flight = new();

    private readonly record struct PoseSpaceWait(UnityAnimatorController.PoseSpace Space, int Layer, int State, double Since);

    // a material colour or vector takes four outputs, anything else one
    private sealed class Output
    {
        public ImportedAnimatorBinding Binding = null!;
        public ImportedAnimatorChannel Channel;
        public int Property = -1;
        public int[]? Channels;
        public float4 Rest;
        public float4 Applied = new(float.NaN, float.NaN, float.NaN, float.NaN);
        public SkinnedMeshRenderer? Renderer;
        public string Shape = "";
        public int ShapeIndex = -1;
        public bool Claimed;
        public float Basis = float.NaN;
    }

    private struct Input
    {
        public ImportedAnimatorParameter? Source;
        public int Parameter;
        public bool Fed, Trigger, Polled;
        public float Last;
    }

    private struct Builtins
    {
        public int IsLocal, Voice, Viseme, GestureLeft, GestureRight, GestureLeftWeight, GestureRightWeight, Afk, MuteSelf,
            IsAnimatorEnabled, ScaleFactor, ScaleFactorInverse, ScaleModified, EyeHeightMeters, EyeHeightPercent,
            VelocityMagnitude, AvatarVersion, Friend;
        public int[] Motion;
    }

    public UnityAnimatorRuntime? Runtime => _runtime;
    public bool IsOwner { get; private set; }

    // per body part tracking control from the states, 0 untouched 1 tracked 2 animated
    // part order = head, hands, hip, feet, fingers, eyes, mouth
    public int TrackingMode(int part) => part >= 0 && part < _tracking.Length ? _tracking[part] : 0;

    public override void OnInit() { base.OnInit(); UnitScale.Value = 1f; }

    public override void OnAwake()
    {
        base.OnAwake();
        Slot.ActiveChanged += OnSlotActiveChanged;
        Slot.ParentChanged += OnLodMoved;
        Slot.ActiveUserRootChanged += OnLodMoved;
    }

    public void InitializeForImport(UnityAnimatorProgram program) => _importProgram = program;

    public override void OnUpdate(float delta)
    {
        _lodDelta += delta;
        if (Waits())
        {
            ApplyLive();
            return;
        }
        float step = _lodDelta;
        _lodDelta = 0f;
        Step(step);
    }

    private bool Waits()
    {
        if (_runtime == null || _dirty.Count > 0 || _boundCount != Bindings.Count || !Enabled.Value || !Slot.IsActive)
            return false;
        _wearer.Update(Root.Target ?? Slot);
        var wearer = _wearer.Current;
        if (wearer != null && wearer.IsLocalUserRoot)
            return false;
        if (wearer == null && OwnsUnworn() && _runtime.Graph.HasDrivers)
            return false;
        if (_lodStale || !ReferenceEquals(wearer, _lodWearer) || _lodRoot is { IsDestroyed: true })
        {
            _lodRoot = AvatarViewLod.RootOf(Slot);
            _lodWearer = wearer;
            _lodStale = false;
        }
        // runs on the avatar's own pose frames so the animation lands with the IK it rides on
        return !AvatarViewLod.Look(_lodRoot).RunsThisFrame(World.Time.UpdateIndex);
    }

    private void OnLodMoved(Slot slot) => _lodStale = true;

    private void Step(float delta)
    {
        if (!Enabled.Value || !Slot.IsActive) { Stop(); return; }
        bool playedImport = _running && _importProgram != null && ReferenceEquals(_program, _importProgram);
        if (Controller.Asset?.Program != null) _importProgram = null;
        var program = Controller.Asset?.Program ?? _importProgram;
        if (program == null) { Stop(); return; }
        long setup = !ReferenceEquals(program, _program) || _inputCount != Parameters.Count || _boundCount != Bindings.Count
            ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var carried = !ReferenceEquals(program, _program) && playedImport && _runtime != null
            ? new UnityAnimatorRuntime(program.Graph) : null;
        if (carried != null && carried.TakeOver(_runtime!))
        {
            // the stored copy of the controller the import was playing goes on where that one is, the poses, holds
            // and tracking it set stay -xlinka
            _program = program;
            _runtime = carried;
            _flightRead = false;
            _builtins = Find(carried);
            _boundCount = _inputCount = -1;
            _audioPicks.Clear();
        }
        else if (!ReferenceEquals(program, _program))
        {
            Stop();
            _program = program;
            _runtime = new UnityAnimatorRuntime(program.Graph);
            _flightRead = false;
            _builtins = Find(_runtime);
            _modeFed = float.NaN;
            _boundCount = _inputCount = -1;
            Array.Clear(_tracking);
            _audioPicks.Clear();
        }
        var runtime = _runtime!;
        _wearer.Update(Root.Target ?? Slot);
        bool owner = _wearer.Current is { } wearer ? wearer.IsLocalUserRoot : OwnsUnworn();
        IsOwner = owner;
        runtime.Owner = owner;
        // contacts and bone chains add feeds after import so re-check kinds and rebuild only on change
        // a rebuild resubscribes every input and allocates
        if (_inputCount != Parameters.Count)
            MapInputs(runtime);
        else if (++_inputAge > 600)
        {
            _inputAge = 0;
            if (Mapped(runtime))
                _readAll = true;
            else
                MapInputs(runtime);
        }
        if (_boundCount != Bindings.Count) MapBindings(runtime);
        long mapped = setup != 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        ReadInputs(runtime, owner);
        ReadBuiltins(runtime, owner, delta);
        // inputs unchanged since the last full frame and nothing playing self-animates, so output matches it and only
        // the clocks advance -xlinka
        if (!runtime.Rest(delta))
        {
            runtime.Advance(delta);
            if (owner)
                foreach (int p in runtime.Driven)
                    Push(p);
            foreach (var e in runtime.Events)
                Handle(runtime, e);
            runtime.Evaluate();
        }
        RunPoseSpaces(runtime, owner, delta);
        HoldWalk(owner);
        HoldFlight(runtime, owner);
        if (_restsMoved)
            ReadRests();
        if (_targetsMoved)
        {
            _targetsMoved = false;
            _applyAll = true;
        }
        Apply(runtime);
        Hold();
        _running = true;
        if (setup != 0)
            NoteSlowSetup(runtime, setup, mapped);
    }

    private const double SlowSetupMs = 20;

    private void NoteSlowSetup(UnityAnimatorRuntime runtime, long started, long mapped)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double toMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        double ms = (now - started) * toMs;
        if (ms < SlowSetupMs)
            return;
        var graph = runtime.Graph;
        Logging.Logger.Log($"ImportedAvatarAnimator: setup took {ms:F0} ms on '{(Root.Target ?? Slot).SlotName.Value}' "
            + $"(mapping {(mapped - started) * toMs:F0} ms, first frame {(now - mapped) * toMs:F0} ms; {graph.Layers.Count} layers, "
            + $"{graph.States.Count} states, {graph.Bindings.Count} animated, {Bindings.Count} bound, {Parameters.Count} inputs, "
            + $"owner {IsOwner})");
    }

    // not worn yet, the user whose root its under, else the host
    // without the root check the host drives a joiners avatar before the wearer turns up and every write gets refused -xlinka
    private bool OwnsUnworn() => Slot.ActiveUserRoot != null ? Slot.IsUnderLocalUser : World.IsAuthority;

    private static Builtins Find(UnityAnimatorRuntime runtime)
    {
        var b = new Builtins
        {
            IsLocal = runtime.Parameter("IsLocal"),
            Voice = runtime.Parameter("Voice"),
            Viseme = runtime.Parameter("Viseme"),
            GestureLeft = runtime.Parameter("GestureLeft"),
            GestureRight = runtime.Parameter("GestureRight"),
            GestureLeftWeight = runtime.Parameter("GestureLeftWeight"),
            GestureRightWeight = runtime.Parameter("GestureRightWeight"),
            Afk = runtime.Parameter("AFK"),
            MuteSelf = runtime.Parameter("MuteSelf"),
            IsAnimatorEnabled = runtime.Parameter("IsAnimatorEnabled"),
            ScaleFactor = runtime.Parameter("ScaleFactor"),
            ScaleFactorInverse = runtime.Parameter("ScaleFactorInverse"),
            ScaleModified = runtime.Parameter("ScaleModified"),
            EyeHeightMeters = runtime.Parameter("EyeHeightAsMeters"),
            EyeHeightPercent = runtime.Parameter("EyeHeightAsPercent"),
            VelocityMagnitude = runtime.Parameter("VelocityMagnitude"),
            AvatarVersion = runtime.Parameter("AvatarVersion"),
            Friend = runtime.Parameter("IsOnFriendsList"),
            Motion = new int[MotionNames.Length],
        };
        for (int i = 0; i < MotionNames.Length; i++)
            b.Motion[i] = runtime.Parameter(MotionNames[i]);
        return b;
    }

    // ---- Inputs ----

    private void MapInputs(UnityAnimatorRuntime runtime)
    {
        Unwatch();
        _inputCount = Parameters.Count;
        _inputAge = 0;
        var inputs = new Input[_inputCount];
        var polled = new List<int>();
        for (int i = 0; i < _inputCount; i++)
        {
            var p = Parameters[i];
            int index = p == null ? -1 : runtime.Parameter(p.Parameter.Value ?? "");
            inputs[i] = new Input
            {
                Source = index >= 0 ? p : null,
                Parameter = index,
                Fed = p?.IsFed == true || p?.OverrideInput.Value == true,
                Trigger = index >= 0 && runtime.Graph.ParameterTypes[index] == UnityAnimatorController.ParameterType.Trigger,
                Last = i < _inputs.Length && _inputs[i].Source == p ? _inputs[i].Last : float.NaN,
            };
            if (p == null || index < 0)
                continue;
            if (inputs[i].Trigger)
            {
                // a trigger fires each time its value moves, only the value is watched
                int fires = i;
                Action<IChangeable> moved = _ => Dirty(fires);
                p.Value.Changed += moved;
                _watched.Add((p.Value, moved));
                continue;
            }
            if (Measured(p))
            {
                polled.Add(i);
                inputs[i].Polled = true;
                continue;
            }
            int at = i;
            Action<IChangeable> changed = _ => Dirty(at);
            void Watch(IChangeable? field)
            {
                if (field == null)
                    return;
                field.Changed += changed;
                _watched.Add((field, changed));
            }
            Watch(p.Value);
            Watch(p.Enabled);
            Watch(p.Synced);
            Watch(p.OverrideInput);
            for (int s = 0; s < p.Switches.Count; s++)
                Watch(p.Switches[s]);
            Watch(p.Source.Target);
        }
        _inputs = inputs;
        _polled = polled.ToArray();
        _dirtyFlags = new bool[_inputCount];
        _dirty.Clear();
        _readAll = true;
    }

    private bool Mapped(UnityAnimatorRuntime runtime)
    {
        int k = 0;
        for (int i = 0; i < _inputs.Length; i++)
        {
            var p = Parameters[i];
            int index = p == null ? -1 : runtime.Parameter(p.Parameter.Value ?? "");
            ref var input = ref _inputs[i];
            if (!ReferenceEquals(input.Source, index >= 0 ? p : null) || input.Parameter != index
                || input.Fed != (p?.IsFed == true || p?.OverrideInput.Value == true))
                return false;
            if (p == null || index < 0)
                continue;
            if (input.Trigger)
            {
                if (!Watched(ref k, p.Value))
                    return false;
                continue;
            }
            if (input.Polled != Measured(p))
                return false;
            if (input.Polled)
                continue;
            if (!Watched(ref k, p.Value) || !Watched(ref k, p.Enabled) || !Watched(ref k, p.Synced) || !Watched(ref k, p.OverrideInput))
                return false;
            for (int s = 0; s < p.Switches.Count; s++)
                if (p.Switches[s] is { } field && !Watched(ref k, field))
                    return false;
            if (p.Source.Target is { } source && !Watched(ref k, source))
                return false;
        }
        return k == _watched.Count;
    }

    private bool Watched(ref int k, IChangeable field) => k < _watched.Count && ReferenceEquals(_watched[k++].Field, field);

    private static bool Measured(ImportedAnimatorParameter p)
    {
        if (p.Contacts.Count > 0)
            return true;
        if (p.Source.Target is { } source && source is not SyncElement { Parent: AvatarSlider })
            return true;
        for (int s = 0; s < p.Switches.Count; s++)
            if (p.Switches[s] is { } field && field is not SyncElement { Parent: AvatarToggle or AvatarSlider })
                return true;
        return false;
    }

    private void Dirty(int input)
    {
        if (input < _dirtyFlags.Length && !_dirtyFlags[input])
        {
            _dirtyFlags[input] = true;
            _dirty.Add(input);
        }
    }

    private void Unwatch()
    {
        foreach (var (field, handler) in _watched)
            field.Changed -= handler;
        _watched.Clear();
    }

    // plain Value applied only on change, so the animation's own writes to the parameter survive
    private void ReadInputs(UnityAnimatorRuntime runtime, bool owner)
    {
        if (owner != _readOwner)
        {
            _readOwner = owner;
            _readAll = true;
        }
        if (_readAll)
        {
            _readAll = false;
            for (int i = 0; i < _inputs.Length; i++)
                ReadInput(runtime, owner, i);
        }
        else
        {
            foreach (int i in _polled)
                ReadInput(runtime, owner, i);
            for (int k = 0; k < _dirty.Count; k++)
                ReadInput(runtime, owner, _dirty[k]);
        }
        foreach (int i in _dirty)
            _dirtyFlags[i] = false;
        _dirty.Clear();
    }

    private void ReadInput(UnityAnimatorRuntime runtime, bool owner, int i)
    {
        ref var input = ref _inputs[i];
        var p = input.Source;
        if (p == null || p.IsDestroyed || !p.Enabled.Value)
            return;
        if (input.Trigger)
        {
            // the first read only notes where it stands, a later move sets the trigger for a transition to take
            float now = p.Value.Value;
            if (!float.IsNaN(input.Last) && now != input.Last && (owner || p.Synced.Value))
                runtime.Values[input.Parameter] = 1f;
            input.Last = now;
            return;
        }
        bool mine = owner || p.Synced.Value;
        if (!input.Fed)
        {
            if (!mine)
                return;
            float held = p.Value.Value;
            if (held != input.Last)
                runtime.Values[input.Parameter] = held;
            input.Last = held;
            return;
        }
        float value = p.Read(menu: mine);
        runtime.Values[input.Parameter] = value;
        input.Last = value;
    }

    private void Push(int parameter)
    {
        float value = _runtime!.Values[parameter];
        for (int i = 0; i < _inputs.Length; i++)
        {
            ref var input = ref _inputs[i];
            if (input.Parameter != parameter || input.Source is not { IsDestroyed: false } p)
                continue;
            if (!p.Synced.Value || p.Contacts.Count > 0)
                continue;
            p.Write(value);
            input.Last = input.Fed ? p.Read(menu: true) : p.Value.Value;
        }
    }

    private void ReadBuiltins(UnityAnimatorRuntime runtime, bool owner, float delta)
    {
        var b = _builtins;
        var values = runtime.Values;
        void Set(int index, float value) { if (index >= 0) values[index] = value; }
        Set(b.IsLocal, owner ? 1f : 0f);
        Set(b.IsAnimatorEnabled, 1f);
        Set(b.AvatarVersion, 3f);
        if (Gestures.Target is { IsDestroyed: false } gestures)
        {
            Set(b.GestureLeft, (int)gestures.Left); Set(b.GestureRight, (int)gestures.Right);
            Set(b.GestureLeftWeight, gestures.LeftFist); Set(b.GestureRightWeight, gestures.RightFist);
        }
        if (Voice.Target?.VoiceSource is { } voice)
        {
            Set(b.Voice, voice.Level);
            Set(b.Viseme, voice.Dominant);
        }
        var root = _wearer.Current;
        var user = root?.ActiveUser;
        Set(b.Afk, user != null && !user.IsDestroyed && !user.IsPresent.Value ? 1f : 0f);
        Set(b.MuteSelf, user != null && !user.IsDestroyed && user.IsMuted.Value ? 1f : 0f);
        // the wearer is on this machine's friends list, never for your own avatar
        Set(b.Friend, user != null && !user.IsDestroyed && user.IsFriendOfMine ? 1f : 0f);
        if (root != null && !root.IsDestroyed)
        {
            float scale = root.GlobalScale;
            // intended wear scale rarely changes and needs a walk to find, so read it at most once a second
            double now = World.Time.TotalTime;
            if (now - _restScaleRead > 1.0 && (b.ScaleFactor >= 0 || b.ScaleFactorInverse >= 0 || b.ScaleModified >= 0))
            {
                _restScale = AvatarScale.DefaultFor(root);
                _restScaleRead = now;
            }
            float factor = _restScale > 1e-4f ? scale / _restScale : 1f;
            Set(b.ScaleFactor, factor);
            Set(b.ScaleFactorInverse, factor > 1e-4f ? 1f / factor : 1f);
            Set(b.ScaleModified, MathF.Abs(factor - 1f) > 0.01f ? 1f : 0f);
            if (b.EyeHeightMeters >= 0 || b.EyeHeightPercent >= 0)
            {
                float eye = EyeHeight(root);
                Set(b.EyeHeightMeters, eye);
                Set(b.EyeHeightPercent, System.Math.Clamp((eye - 0.2f) / 4.8f, 0f, 1f));
            }
        }
        // a sitting layer of the avatar's own needs the seat on every machine, read or not -xlinka
        bool wantsMotion = runtime.Graph.Sits;
        foreach (int index in b.Motion) wantsMotion |= index >= 0;
        if (!wantsMotion && b.VelocityMagnitude < 0)
            return;
        if (owner && root != null)
            SendMotion(root);
        else if (owner)
            _hadMotion = false;
        // unworn, or worn before the wearer's own values came in, it stands still the way this machine would wear it.
        // the plan's defaults said headset, a desktop wearer then sat in the headset idle until they walked -xlinka
        if (root == null || MotionInputs.Count < MotionNames.Length)
        {
            for (int i = 0; i < MotionNames.Length; i++)
                Set(b.Motion[i], i switch
                {
                    4 or UprightIndex => 1f,
                    6 => Engine.Current?.InputInterface?.IsVRActive == true ? 1f : 0f,
                    7 => 3f,
                    _ => 0f,
                });
            Set(b.VelocityMagnitude, 0f);
            runtime.Sit(false);
        }
        else
        {
            for (int i = 0; i < MotionNames.Length; i++)
                Set(b.Motion[i], MotionInputs[i]);
            Set(b.VelocityMagnitude, new float3(MotionInputs[0], MotionInputs[1], MotionInputs[2]).Length);
            runtime.Sit(MotionInputs[SeatedIndex] > 0.5f);
        }
        FollowMode(runtime);
    }

    // a switch between headset and screen starts the controller over, every layer again from its entry, so a state
    // picked under the other mode lets go. the controllers expect a fresh start on such a switch -xlinka
    private void FollowMode(UnityAnimatorRuntime runtime)
    {
        int index = _builtins.Motion[6];
        if (index < 0)
            return;
        float mode = runtime.Values[index];
        if (!float.IsNaN(_modeFed) && mode != _modeFed)
            Restart(runtime);
        _modeFed = mode;
    }

    private void Restart(UnityAnimatorRuntime runtime)
    {
        runtime.Restart();
        _walkHeld = false;
        _poseSpaceWaits.Clear();
        _poseHeld = false;
        LeavePoseSpace();
        Array.Clear(_tracking);
    }

    // viewpoint height above the avatar's feet, world metres
    private float EyeHeight(UserRoot root)
    {
        var model = Root.Target ?? Slot;
        if (_view == null || _view.IsDestroyed)
            _view = model.FindChild("AvatarReferences", recursive: false)?.FindChild("View", recursive: false);
        if (_view != null)
            return MathF.Max(0f, _view.GlobalPosition.y - model.GlobalPosition.y);
        return MathF.Max(0f, root.HeadPosition.y - root.FeetPosition.y);
    }

    private void SendMotion(UserRoot root)
    {
        while (MotionInputs.Count < MotionNames.Length) MotionInputs.Add(0);
        double now = World.Time.TotalTime;
        var controller = root.Slot.GetComponent<CharacterController>();
        // WorldToLocal already removes the user's scale.
        var velocity = root.Slot.GlobalVectorToLocal(controller?.GetVelocity() ?? float3.Zero);
        var input = Engine.Current?.InputInterface;
        bool vr = input?.IsVRActive == true;
        bool seated = root.Slot.GetComponent<LocomotionController>()?.SeatHoldsCharacter == true;
        // the real head, not one a pose space moved down to the animated head, over the standing eye height, 1 standing
        float headUp = root.Slot.GlobalPointToLocal(root.HeadPosition).y - (_inPoseSpace ? _poseSpaceShift.y : 0f);
        float standing = MathF.Max((input?.UserHeight ?? InputInterface.DEFAULT_USER_HEIGHT) - InputInterface.EYE_HEAD_OFFSET, .1f);
        float upright = System.Math.Clamp(headUp / standing, 0f, 1f);
        // headset never holds still so without a deadband Upright replicates every bloody frame and no avatar reading
        // it rests
        // two percent of standing height isnt an intentional crouch -xlinka
        if (MathF.Abs(upright - MotionInputs[UprightIndex]) < UprightDeadband)
            upright = MotionInputs[UprightIndex];
        var facing = root.Slot.GlobalRotation;
        double delta = now - _lastMotionSend;
        // degrees a second about up, turning right counts up. a positive turn about +Y goes left so it counts down,
        // of course -xlinka
        var turned = _lastFacing.Inverse * (facing * float3.Forward);
        float angular = _hadMotion && delta > 0 && delta < .5 ? -MathF.Atan2(turned.x, turned.z) * (180f / MathF.PI) / (float)delta : 0;
        Span<float> next = stackalloc float[MotionNames.Length];
        next[0] = velocity.x; next[1] = velocity.y; next[2] = -velocity.z; next[3] = angular;
        next[4] = controller?.IsGrounded() != false ? 1 : 0; next[5] = upright; next[6] = vr ? 1 : 0;
        // 3 head and hands, a screen when VRMode is 0, 4 with a hip tracker, 6 with a hip and both feet
        bool hip = vr && input?.GetBodyNode(BodyNode.Hips)?.IsTracking == true;
        bool feet = vr && input?.GetBodyNode(BodyNode.LeftFoot)?.IsTracking == true && input.GetBodyNode(BodyNode.RightFoot)?.IsTracking == true;
        next[7] = hip && feet ? 6 : hip ? 4 : 3;
        next[8] = seated ? 1 : 0; next[9] = seated ? 1 : 0;
        bool jump = false;
        for (int i = 0; i < next.Length; i++)
        {
            float before = MotionInputs[i];
            if (i == UprightIndex ? MathF.Abs(before - next[i]) > UprightJump
                : i >= 4 ? before != next[i] : MathF.Abs(before - next[i]) > 0.75f)
                jump = true;
        }
        if (!jump && now - _lastMotionSend < 0.1)
            return;
        for (int i = 0; i < next.Length; i++)
            if (MotionInputs[i] != next[i])
                MotionInputs[i] = next[i];
        _lastFacing = facing;
        _hadMotion = true;
        _lastMotionSend = now;
    }

    // ---- Behaviour events ----

    private void Handle(UnityAnimatorRuntime runtime, UnityAnimatorRuntime.Event e)
    {
        switch (runtime.Graph.Behaviours[e.Behaviour])
        {
            case UnityAnimatorController.TrackingControl tracking:
                for (int i = 0; i < _tracking.Length; i++)
                    if (tracking.Modes[i] != 0)
                        _tracking[i] = tracking.Modes[i];
                break;
            case UnityAnimatorGraph.PlayAudio audio:
                PlayAudio(runtime, e.Behaviour, audio, e.Kind == UnityAnimatorRuntime.EventKind.AudioEnter);
                break;
            case UnityAnimatorController.LocomotionControl locomotion:
                _walkHeld = locomotion.Disable;
                break;
            case UnityAnimatorController.PoseSpace space:
                _poseSpaceWaits.Add(new PoseSpaceWait(space, e.Layer, runtime.Layers[e.Layer].Current, World.Time.TotalTime));
                break;
        }
    }

    // a pose space goes in once its delay has run, as long as its state still plays -xlinka
    private void RunPoseSpaces(UnityAnimatorRuntime runtime, bool owner, float delta)
    {
        if (_inPoseSpace && (!owner || !ReferenceEquals(_wearer.Current, _poseSpaceRoot)))
            LeavePoseSpace();
        FollowPose(owner, delta);
        if (_poseSpaceWaits.Count == 0)
            return;
        double now = World.Time.TotalTime;
        for (int i = 0; i < _poseSpaceWaits.Count; i++)
        {
            var wait = _poseSpaceWaits[i];
            var layer = runtime.Layers[wait.Layer];
            bool gone = layer.Current != wait.State;
            bool due = wait.Space.FixedDelay ? now - wait.Since >= wait.Space.Delay : layer.Time >= wait.Space.Delay;
            if (!gone && !due)
                continue;
            _poseSpaceWaits.RemoveAt(i--);
            if (gone)
                continue;
            _poseHeld = wait.Space.Enter;
            if (owner)
                MovePoseSpace(wait.Space.Enter);
        }
    }

    // the tracking space shifts so the head target lands on the head as the animation holds it, every entry measuring
    // again from where the last one left it. leaving puts back what was there -xlinka
    private void MovePoseSpace(bool enter)
    {
        if (!enter)
        {
            LeavePoseSpace();
            return;
        }
        ShiftPoseSpace(1f);
    }

    // share of the way from the head target to the head as the animation holds it, last solve
    private void ShiftPoseSpace(float share)
    {
        var root = _wearer.Current;
        var ik = (Root.Target ?? Slot).GetComponent<AvatarIK>();
        if (root == null || root.IsDestroyed || ik?.AnimatedHeadOffset is not { } offset)
            return;
        var space = root.TrackingSpaceSlot;
        if (ReferenceEquals(space, root.Slot) || space.Parent == null)
            return;
        if (!_inPoseSpace || !ReferenceEquals(_poseSpaceRoot, root))
        {
            LeavePoseSpace();
            _poseSpaceRoot = root;
            _poseSpaceBase = space.LocalPosition.Value - float3.Up * root.SeatedLift.Value;
            _poseSpaceShift = float3.Zero;
            _inPoseSpace = true;
        }
        _poseSpaceShift += space.Parent.GlobalVectorToLocal(offset) * share;
        root.SetAvatarTrackingOffset(_poseSpaceBase + _poseSpaceShift);
    }

    // on a screen there is no real head to keep. from the moment a pose that moves the view starts playing, the view
    // eases onto the head as the animation holds it and the body rests where the clip puts it. one measure after the
    // delay caught the pose still settling and pinned the body there, prone sank under the floor and the legs swung up
    // before it. a headset keeps its one measure, the real head moves the pose from there -xlinka
    private void FollowPose(bool owner, float delta)
    {
        if (!owner || delta <= 0f || Engine.Current?.InputInterface?.IsVRActive == true)
            return;
        if (!HoldsPose)
        {
            LeavePoseSpace();
            return;
        }
        // eased, so a solve that lands a frame late cannot swing it
        ShiftPoseSpace(1f - MathF.Exp(-delta / PoseFollowTime));
    }

    private const float PoseFollowTime = 0.08f;

    private void LeavePoseSpace()
    {
        if (!_inPoseSpace)
            return;
        _inPoseSpace = false;
        if (_poseSpaceRoot is { IsDestroyed: false } root)
            root.SetAvatarTrackingOffset(_poseSpaceBase);
        _poseSpaceRoot = null;
        _poseSpaceShift = float3.Zero;
    }

    private void HoldWalk(bool owner)
    {
        var input = owner && _walkHeld && _wearer.Current is { IsDestroyed: false } root
            ? root.Slot.GetComponent<LocomotionController>()?.InputState : null;
        if (ReferenceEquals(input, _heldInput))
            return;
        _heldInput?.SetMovementSuppressed(this, false);
        _heldInput = input;
        input?.SetMovementSuppressed(this, true);
    }

    // flight lasts while the controller's own flight states play on the wearer's machine, and not while they are away
    // or held by a seat -xlinka
    private void HoldFlight(UnityAnimatorRuntime runtime, bool owner)
    {
        var root = owner ? _wearer.Current : null;
        // nobody else flies the wearer so nobody else looks, and the look is the graphs own, made once off the world
        // thread when the asset loads -xlinka
        if (!_flightRead && root != null)
        {
            _flightRead = true;
            _flightStates = UnityFlightStates.Of(runtime.Graph);
        }
        bool flying = root is { IsDestroyed: false } && _flightStates?.Flying(runtime) == true
            && root.ActiveUser is { IsDestroyed: false } user && user.IsPresent.Value
            && root.Slot.GetComponent<LocomotionController>()?.SeatHoldsCharacter != true;
        _flight.Hold(flying, root);
    }

    public bool HoldsFlight => _flight.Holding;

    public bool HoldsWalk => _heldInput != null;
    public bool InPoseSpace => _inPoseSpace;

    // a pose space held, or one a playing state is about to enter
    public bool HoldsPose
    {
        get
        {
            if (_poseHeld)
                return true;
            foreach (var wait in _poseSpaceWaits)
                if (wait.Space.Enter)
                    return true;
            return false;
        }
    }
    public float3 PoseSpaceShift => _poseSpaceShift;

    private void PlayAudio(UnityAnimatorRuntime runtime, int behaviour, UnityAnimatorGraph.PlayAudio audio, bool enter)
    {
        var settings = audio.Source;
        AudioCuePlayer? cue = null;
        for (int i = 0; i < AudioPaths.Count && i < AudioPlayers.Count; i++)
            if (AudioPaths[i] == audio.Path) { cue = AudioPlayers[i]; break; }
        if (cue == null || cue.IsDestroyed)
            return;
        if (!enter)
        {
            if (settings.StopOnExit) cue.StopCue();
            if (settings.PlayOnExit) cue.Cue(settings.Delay);
            return;
        }
        if (settings.StopOnEnter)
            cue.StopCue();
        bool stopped = !cue.IsCuePlaying;
        bool Applies(int setting) => setting == 0 || setting == 1 && stopped;
        if (Applies(settings.ClipsApply) && settings.Clips.Count > 0)
            cue.CueClip = Pick(runtime, behaviour, audio);
        if (Applies(settings.VolumeApply))
        {
            float volume = Between(settings.Volume);
            cue.CueVolume = cue.Volume.Value > 1e-4f ? volume / cue.Volume.Value : volume;
        }
        if (Applies(settings.PitchApply))
        {
            float pitch = Between(settings.Pitch);
            cue.CuePitch = cue.Pitch.Value > 1e-4f ? pitch / cue.Pitch.Value : pitch;
        }
        if (Applies(settings.LoopApply))
            cue.CueLoop = settings.Loop;
        if (settings.PlayOnEnter)
            cue.Cue(settings.Delay);
    }

    private float Between(float2 range) => range.x + (float)_random.NextDouble() * (range.y - range.x);

    // random, random minus the last, in order, or the one a parameter picks
    private IAssetProvider<AudioClip>? Pick(UnityAnimatorRuntime runtime, int behaviour, UnityAnimatorGraph.PlayAudio audio)
    {
        var clips = audio.Source.Clips;
        int count = clips.Count;
        var (last, next) = _audioPicks.TryGetValue(behaviour, out var known) ? known : (-1, 0);
        int pick = audio.Source.Order switch
        {
            1 when count > 1 && last >= 0 => (last + 1 + _random.Next(count - 1)) % count,
            2 => next % count,
            3 => audio.Parameter >= 0 ? System.Math.Clamp((int)runtime.Values[audio.Parameter], 0, count - 1) : 0,
            _ => _random.Next(count),
        };
        _audioPicks[behaviour] = (pick, (pick + 1) % count);
        var key = UnityAnimatorController.Untag(clips[pick]).Guid;
        for (int i = 0; i < AudioClipKeys.Count && i < AudioClips.Count; i++)
            if (string.Equals(AudioClipKeys[i], key, StringComparison.OrdinalIgnoreCase))
                return AudioClips.GetElement(i).Target;
        return null;
    }

    private void Hold()
    {
        bool eyes = _tracking[8] == 2, mouth = _tracking[9] == 2;
        var within = Root.Target ?? Slot;
        if (eyes || mouth)
        {
            FaceHold.Set(within, this, eyes, mouth);
            _holding = true;
        }
        else if (_holding)
        {
            FaceHold.Release(within, this);
            _holding = false;
        }
    }

    // ---- Output ----

    private bool _restsMoved;
    private bool _targetsMoved;

    // stopped or switched off it stops writing, held values are left for users to change
    private bool IsIdle() => !Enabled.Value || Slot == null || !Slot.IsActive;

    private void OnRestMoved(float4 _) => _restsMoved = true;

    // a target turning up or granted after the bindings were mapped, the pose goes on it then -xlinka
    private void OnTargetMoved(SyncRef<IField> _) => _targetsMoved = true;

    private void OnTargetGranted(IChangeable _) => _targetsMoved = true;

    // user edits to a clip-driven value go in the binding so every machine has them
    // shows at once and stays until the animation next moves the value, like a toggle flipping
    // or a layer parked on one clip takes every edit straight back. with no clip on it the edit is permanent -xlinka
    private static void TakeEdit(ImportedAnimatorBinding binding, object? value)
    {
        float4? rest = value switch
        {
            bool b => new float4(b ? 1f : 0f, 0f, 0f, 0f),
            float f => new float4(f, 0f, 0f, 0f),
            float3 v => new float4(v.x, v.y, v.z, 0f),
            floatQ q => new float4(q.x, q.y, q.z, q.w),
            colorHDR c => new float4(c.r, c.g, c.b, c.a),
            float4 v => v,
            _ => null,
        };
        if (rest is { } taken)
            binding.Rest.Value = taken;
    }

    private void ReadRests()
    {
        _restsMoved = false;
        foreach (var output in _outputs)
        {
            if (output?.Binding is not { IsDestroyed: false } binding || binding.Rest.Value == output.Rest)
                continue;
            output.Rest = binding.Rest.Value;
            if (binding.Target.Field is { } field)
                Put(field, output.Channel, Outgoing(binding, output.Channel, output.Rest));
        }
    }

    private void MapBindings(UnityAnimatorRuntime runtime)
    {
        ReleaseShapes();
        _boundCount = Bindings.Count;
        _outputs = new Output[_boundCount];
        _appliedFrame = new int[_boundCount];
        var index = runtime.Graph.BindingIndex;
        var byProperty = new List<int>?[runtime.Graph.Bindings.Count];
        void Reads(int property, int output)
        {
            if (property >= 0)
                (byProperty[property] ??= new List<int>()).Add(output);
        }
        for (int i = 0; i < _boundCount; i++)
        {
            var binding = Bindings[i];
            var output = new Output { Binding = binding! };
            _outputs[i] = output;
            if (binding == null)
                continue;
            var key = binding.Key;
            output.Channel = binding.Channel.Value;
            output.Rest = binding.Rest.Value;
            binding.Rest.OnChanged -= OnRestMoved;
            binding.Rest.OnChanged += OnRestMoved;
            binding.Target.OnTargetChange -= OnTargetMoved;
            binding.Target.OnTargetChange += OnTargetMoved;
            binding.Target.Changed -= OnTargetGranted;
            binding.Target.Changed += OnTargetGranted;
            binding.Target.Idle ??= IsIdle;
            if (output.Channel is not (ImportedAnimatorChannel.BlendShape or ImportedAnimatorChannel.Material or ImportedAnimatorChannel.ChainSetting))
                binding.Target.TakesEdit ??= value => TakeEdit(binding, value);
            switch (output.Channel)
            {
                case ImportedAnimatorChannel.Color:
                case ImportedAnimatorChannel.Vector:
                    {
                        var channels = new int[4];
                        string[] names = { "r", "g", "b", "a" }, alternate = { "x", "y", "z", "w" };
                        for (int c = 0; c < 4; c++)
                            channels[c] = index.TryGetValue(key with { Attribute = key.Attribute + "." + names[c] }, out int at)
                                || index.TryGetValue(key with { Attribute = key.Attribute + "." + alternate[c] }, out at) ? at : -1;
                        if (channels[0] < 0 && index.TryGetValue(key, out int single))
                            channels[0] = single;
                        output.Channels = channels;
                        foreach (int c in channels) Reads(c, i);
                        break;
                    }
                case ImportedAnimatorChannel.Position:
                case ImportedAnimatorChannel.Scale:
                case ImportedAnimatorChannel.Rotation:
                    output.Property = index.GetValueOrDefault(new UnityBinding(key.Path, 4, output.Channel switch
                    {
                        ImportedAnimatorChannel.Position => "position",
                        ImportedAnimatorChannel.Scale => "scale",
                        _ => "rotation",
                    }, null), -1);
                    Reads(output.Property, i);
                    break;
                case ImportedAnimatorChannel.BlendShape:
                    output.Property = index.GetValueOrDefault(key, -1);
                    output.Renderer = binding.Renderer.Target;
                    output.Shape = (binding.Property.Value ?? "").StartsWith("blendShape.", StringComparison.Ordinal)
                        ? binding.Property.Value!["blendShape.".Length..] : "";
                    Reads(output.Property, i);
                    break;
                default:
                    output.Property = index.GetValueOrDefault(key, -1);
                    Reads(output.Property, i);
                    break;
            }
        }
        _byProperty = byProperty.Select(l => l?.ToArray() ?? Array.Empty<int>()).ToArray();
        _applyAll = true;
    }

    private void Apply(UnityAnimatorRuntime runtime)
    {
        float unit = MathF.Max(1e-6f, MathF.Abs(UnitScale.Value));
        _applyFrame++;
        if (_applyAll)
        {
            _applyAll = false;
            for (int i = 0; i < _outputs.Length; i++)
                ApplyOne(runtime, i, unit);
            return;
        }
        foreach (int property in runtime.Changed)
            foreach (int i in _byProperty[property])
                if (_appliedFrame[i] != _applyFrame)
                    ApplyOne(runtime, i, unit);
        ApplyLive(runtime, unit);
    }

    private void ApplyLive()
    {
        if (_shapesLive.Count == 0 || _runtime == null || _applyAll)
            return;
        _applyFrame++;
        ApplyLive(_runtime, MathF.Max(1e-6f, MathF.Abs(UnitScale.Value)));
    }

    private void ApplyLive(UnityAnimatorRuntime runtime, float unit)
    {
        for (int k = _shapesLive.Count - 1; k >= 0; k--)
        {
            int i = _shapesLive[k];
            if (_appliedFrame[i] == _applyFrame)
                continue;
            // Held partly and unmoved here, only a change underneath moves it
            var output = _outputs[i];
            if (output.Claimed && output.Renderer is { IsDestroyed: false } renderer && output.ShapeIndex >= 0
                && renderer.GetBlendShapeWeight(output.ShapeIndex) == output.Basis)
                continue;
            ApplyOne(runtime, i, unit);
        }
    }

    private void ApplyOne(UnityAnimatorRuntime runtime, int i, float unit)
    {
        _appliedFrame[i] = _applyFrame;
        var output = _outputs[i];
        var binding = output.Binding;
        if (binding == null || binding.IsDestroyed)
            return;
        int b = output.Property;
        var rest = output.Rest;
        float4 value;
        switch (output.Channel)
        {
            case ImportedAnimatorChannel.BlendShape:
                if (b >= 0) Shape(runtime, output, i, b);
                return;
            case ImportedAnimatorChannel.Material:
                if (b >= 0) Material(runtime, output, b);
                return;
            case ImportedAnimatorChannel.Color:
            case ImportedAnimatorChannel.Vector:
                {
                    var channels = output.Channels;
                    if (channels == null)
                        return;
                    value = rest;
                    for (int c = 0; c < 4; c++)
                        if (channels[c] >= 0)
                            value[c] = runtime.Value(channels[c], new float4(rest[c], 0, 0, 0)).x;
                    break;
                }
            case ImportedAnimatorChannel.Position:
                {
                    if (b < 0) return;
                    var v = runtime.Value(b, new float4(-rest.x * unit, rest.y * unit, rest.z * unit, 0));
                    value = new float4(-v.x / unit, v.y / unit, v.z / unit, 0);
                    break;
                }
            case ImportedAnimatorChannel.Rotation:
                {
                    if (b < 0) return;
                    var q = runtime.Rotation(b, new floatQ(rest.x, -rest.y, -rest.z, rest.w));
                    value = new float4(q.x, -q.y, -q.z, q.w);
                    break;
                }
            default:
                if (b < 0) return;
                value = runtime.Value(b, rest);
                break;
        }
        if (value == output.Applied)
            return;
        // applied once the target lands, one still on its way took nothing. a value is only rewritten when it moves
        // a driven value never syncs, without this a bone on another machine keeps the empty pose it arrived with -xlinka
        if (binding.Target.Field is not { } field)
            return;
        output.Applied = value;
        Put(field, output.Channel, Outgoing(binding, output.Channel, value));
    }

    // a chain setting plays in the package's units and lands in the chain's - xlinka
    private float4 Outgoing(ImportedAnimatorBinding binding, ImportedAnimatorChannel channel, in float4 value)
        => channel == ImportedAnimatorChannel.ChainSetting
            ? new float4(UnityAvatarBuilder.ChainSettingValue(binding.Property.Value ?? "", value.x, MathF.Max(1e-6f, MathF.Abs(UnitScale.Value))), 0f, 0f, 0f)
            : value;

    private static void Put(IField field, ImportedAnimatorChannel channel, in float4 value)
    {
        switch (channel)
        {
            case ImportedAnimatorChannel.Boolean: Write(field, value.x > 0.5f); break;
            case ImportedAnimatorChannel.Number:
            case ImportedAnimatorChannel.ChainSetting: Write(field, value.x); break;
            case ImportedAnimatorChannel.Position:
            case ImportedAnimatorChannel.Scale: Write(field, new float3(value.x, value.y, value.z)); break;
            case ImportedAnimatorChannel.Rotation: Write(field, new floatQ(value.x, value.y, value.z, value.w).Normalized); break;
            case ImportedAnimatorChannel.Color: Write(field, new colorHDR(value.x, value.y, value.z, value.w)); break;
            case ImportedAnimatorChannel.Vector: Write(field, value); break;
        }
    }

    private void Shape(UnityAnimatorRuntime runtime, Output output, int i, int b)
    {
        var renderer = output.Renderer;
        bool live = false;
        if (renderer != null && !renderer.IsDestroyed)
        {
            int index = output.ShapeIndex;
            if (index < 0 || renderer.BlendShapeName(index) != output.Shape)
                output.ShapeIndex = index = renderer.GetBlendShapeIndex(output.Shape);
            float amount = runtime.Amount(b);
            bool extra = runtime.HasExtra(b);
            if (index < 0)
                live = true;
            else if (amount == 0f && !extra)
            {
                if (output.Claimed)
                {
                    renderer.ReleaseBlendShape(index, output.Binding);
                    output.Claimed = false;
                }
            }
            else if (!renderer.ClaimBlendShape(index, output.Binding, SkinnedMeshRenderer.BlendShapePriorityGesture))
                live = true;
            else
            {
                output.Claimed = true;
                live = amount < 1f || extra;
                float basis = renderer.GetBlendShapeWeight(index);
                output.Basis = basis;
                // not held to 0..1, a clip that overdrives a shape keeps doing it
                float weight = runtime.Value(b, new float4(basis * 100f, 0, 0, 0)).x / 100f;
                renderer.DriveBlendShapeWeight(index, weight);
            }
        }
        int at = _shapesLive.IndexOf(i);
        if (live && at < 0) _shapesLive.Add(i);
        else if (!live && at >= 0) _shapesLive.RemoveAt(at);
    }

    private void Material(UnityAnimatorRuntime runtime, Output output, int b)
    {
        var binding = output.Binding;
        int reference = runtime.Reference(b);
        if (output.Applied.x == reference)
            return;
        IAssetProvider<MaterialAsset>? material = null;
        if (reference >= 0 && reference < runtime.Graph.References.Count && runtime.Graph.References[reference].Guid is { } guid)
            for (int k = 0; k < binding.MaterialKeys.Count && k < binding.Materials.Count; k++)
                if (string.Equals(binding.MaterialKeys[k], guid, StringComparison.OrdinalIgnoreCase))
                {
                    material = binding.Materials.GetElement(k).Target;
                    break;
                }
        if (reference < 0 || material == null)
            material = binding.Materials.Count > 0 ? binding.Materials.GetElement(0).Target : null;
        output.Applied = new float4(reference, 0, 0, 0);
        binding.MaterialSlot.LocalValueOnly = true;
        binding.MaterialSlot.SetValue(material!);
    }

    private static void Write<T>(IField field, T value)
    {
        if (field is SyncField<T> target) target.SetDrivenValueLocal(value);
    }

    private void ReleaseShapes()
    {
        foreach (var output in _outputs)
        {
            if (output == null)
                continue;
            if (output.Claimed && output.Renderer is { IsDestroyed: false } renderer && output.ShapeIndex >= 0)
                renderer.ReleaseBlendShape(output.ShapeIndex, output.Binding);
            output.Claimed = false;
            output.Applied = new float4(float.NaN, float.NaN, float.NaN, float.NaN);
        }
        _shapesLive.Clear();
        _applyAll = true;
    }

    private void Stop()
    {
        _running = false;
        _walkHeld = false;
        HoldWalk(false);
        _flight.LetGo();
        _poseSpaceWaits.Clear();
        _poseHeld = false;
        LeavePoseSpace();
        if (_boundCount < 0 && !_holding)
            return;
        ReleaseShapes();
        if (_holding)
        {
            FaceHold.Release(Root.Target ?? Slot, this);
            _holding = false;
        }
        Array.Clear(_tracking);
        _boundCount = -1;
    }

    private void OnSlotActiveChanged(Slot slot) { if (!slot.IsActive) Stop(); }
    public override void OnChanges()
    {
        base.OnChanges();
        if (!Enabled.Value)
            Stop();
        for (int i = 0; i < Bindings.Count; i++)
        {
            if (Bindings[i] is { } binding)
                binding.Target.Idle ??= IsIdle;
        }
    }

    public override void OnDestroy()
    {
        Slot.ActiveChanged -= OnSlotActiveChanged;
        Slot.ParentChanged -= OnLodMoved;
        Slot.ActiveUserRootChanged -= OnLodMoved;
        Stop();
        Unwatch();
        base.OnDestroy();
    }
}
