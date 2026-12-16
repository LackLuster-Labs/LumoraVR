// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Lumora.Core.Input;
using Lumora.Source.Godot.Bootstrap;
using LumoraLogger = Lumora.Core.Logging.Logger;
using SR = Lumora.Source.Godot.Input.Drivers.SRanipalNative;

namespace Lumora.Source.Godot.Input.Drivers;

// UpdateOrder 100 so it lands after OpenXREyeGaze and wins where both are live -xlinka
public sealed class SRanipalDriver : IInputDriver, IFaceSource
{
    // after the VR driver, which owns the head pose and the OpenXR gaze this replaces
    public int UpdateOrder => 100;

    // true while this holds the head device's eyes, only one source can. highest rank, a face tracker or headset gaze
    // takes them back once this lets go
    public static bool EyesLive { get; private set; }

    private const string ForceFlag = "--sranipal";
    private const string DisableFlag = "--no-sranipal";

    // pupils run about 2 mm in bright light to 8 mm dark-adapted, PupilDilation is 0..1 so the mm map across that span
    private const float MinPupilMm = 2.0f;
    private const float MaxPupilMm = 8.0f;

    // sanity bounds on the IPD from the two gaze origins. outside these the cameras lost an eye and the number is noise
    private const float MinIpd = 0.045f;
    private const float MaxIpd = 0.085f;

    private InputInterface _input = null!;
    private Thread? _worker;
    private readonly AutoResetEvent _pollSignal = new(false);
    // pre-poll waits sleep on this, not _pollSignal, which the frame thread sets every frame once either module is up
    private readonly ManualResetEventSlim _stopSignal = new(false);
    private readonly object _dataLock = new();

    // worker polls while the frame thread can release a module on shutdown, SRanipal may not survive that, fragile
    // shit
    // apart from _dataLock, the frame thread takes that every frame and must not wait on a native call
    private readonly object _apiLock = new();

    private volatile bool _eyeReady;
    private volatile bool _lipReady;
    private volatile bool _stopping;
    private bool _closed;
    private volatile bool _unusable;
    private bool _lipsFed;

    // the native call the worker is inside and since when, 0 when none. the frame reads it, never waits on it
    private long _callSinceMs;
    private volatile string? _callName;
    private bool _stuckLogged;
    private float _holderCheckIn;

    private SR.EyeDataV2 _eyeScratch;
    private SR.LipDataV2 _lipScratch;
    private SR.EyeDataV2 _eyeLatest;
    private SR.LipDataV2 _lipLatest;
    private SR.SRError _eyeResult = SR.SRError.NotInitial;
    private SR.SRError _lipResult = SR.SRError.NotInitial;

    private bool _eyeAnnounced;
    private bool _lipAnnounced;
    private bool _calibrationChecked;

    // no eye cameras or tracking off and the module repeats one frame with validity bits set, cheers, which would
    // freeze the eyes
    // bit-identical for this long means stale, vendor path stands down and procedural gaze takes over -xlinka
    private const long StaleAfterMs = 750;
    private SR.EyeDataV2 _lastEyeSample;
    private bool _haveEyeSample;
    private bool _eyeSampleMoved;
    private long _lastEyeMoveMs;
    private bool _eyeStaleLogged;

    // last reading per channel, held through a frame that can't read it
    private EyeReading _reading = EyeReading.Open;
    private long _eyesSeenMs;
    private int _lastSequence;
    private long _sequenceMovedMs;

    // a frame with no eye at all after live eyes = a blink the cameras lost, shut for this long. past it the headset
    // is off or the eyes are out of view
    private const long NoEyesHoldMs = 1000;

    // eyes that never came up log nothing on their own so one line per reason with what the module sent, and again 10 s in
    private const int MaxEyeReasonLines = 12;
    private const long EyeReportAfterMs = 10000;
    private string? _eyeReason;
    private int _eyeReasonLines;
    private long _eyeReportAtMs;
    private volatile bool _wantCalibrationCheck;

    // a module the runtime lost gets Initial again while the runtime runs, Initial would start it and thats an admin
    // prompt out of nowhere
    private const long ModuleRetryMs = 5000;
    private const int MaxModuleRetries = 12;
    private long _eyeRetryAtMs;
    private long _lipRetryAtMs;
    private int _moduleRetries;

    // Registration runs once at startup, before VR may start. Gate on hardware rather than current VR state or the active OpenXR registry entry. - xlinka
    public static bool ShouldRegister()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        if (LaunchArgs.HasFlag(DisableFlag))
        {
            LumoraLogger.Log($"SRanipal: disabled by {DisableFlag}.");
            return false;
        }

        // before anything of ours loads the library. the force flag does not override this, two clients freeze.
        // HTC's facial layer offers its own tracking through OpenXR, so that one gets read instead - xlinka
        if (SR.OtherClientModule() is { } holder)
        {
            StandDown(holder);
            _layerMode = SR.IsFacialLayer(holder);
            return _layerMode;
        }

        if (LaunchArgs.HasFlag(ForceFlag))
        {
            LumoraLogger.Log($"SRanipal: forced on by {ForceFlag}.");
            _mayStartRuntime = true;
            return true;
        }

        // Wine looks like Windows but SRanipal is a Windows service talking to USB cameras, under Proton the probe
        // just burns seconds for fuck all -xlinka
        if (Lumora.Core.WinePlatform.IsWine)
        {
            LumoraLogger.Log($"SRanipal: skipped, running under {Lumora.Core.WinePlatform.Describe()} " +
                             "and the SRanipal service lives outside the prefix.");
            return false;
        }

        if (SR.IsRuntimeRunning())
        {
            LumoraLogger.Log("SRanipal: attaching to the running service.");
            return true;
        }

        var runtimeExe = SR.FindRuntimeExecutable();
        if (runtimeExe != null)
        {
            _mayStartRuntime = SR.IsVendorDevicePresent();
            LumoraLogger.Log(_mayStartRuntime
                ? $"SRanipal: runtime found at '{runtimeExe}', and tracking hardware is plugged in."
                : $"SRanipal: runtime found at '{runtimeExe}'. No tracking hardware is plugged in, so it is used " +
                  $"once the SRanipal runtime is running (start it, or pass {ForceFlag} to start it from here).");
            return true;
        }

        bool? proEye = SR.ProbeViveProEye(ProbeWaitMs);
        if (proEye == null)
        {
            LumoraLogger.Warn($"SRanipal: the headset check did not answer within {ProbeWaitMs} ms, eye and lip tracking stay off.");
            return false;
        }
        if (proEye == true)
        {
            LumoraLogger.Log("SRanipal: no runtime install found, but the headset reports itself as a Vive Pro Eye.");
            _mayStartRuntime = true;
            return true;
        }

        return false;
    }

    // no SRanipal call ever waits on the frame. the startup check gets this long, a start or poll stuck longer than
    // CallStuckMs gets one log line from the frame, which never waits on it - xlinka
    private const int ProbeWaitMs = 1500;
    private const long CallStuckMs = 15000;
    private static bool _standDownLogged;

    // HTC's facial tracking layer loads into every OpenXR app and runs its own SRanipal client there, two clients in
    // one process freeze each other. ours stays out of its way for the whole run and the face comes through the layer
    // instead, see ViveLayerFace. any other SRanipal client in the process just means ours stays off - xlinka
    private static bool _layerMode;
    private ViveLayerFace? _layerFace;

    private static void StandDown(string holder)
    {
        Lumora.Core.Input.FaceTrackingHolder.SRanipal = holder;
        if (_standDownLogged)
            return;
        _standDownLogged = true;
        LumoraLogger.Log(SR.IsFacialLayer(holder)
            ? $"SRanipal: {holder} is loaded in the game, HTC's facial tracking layer runs its own SRanipal client here, " +
              "so eye and lip come through the layer instead of a second client."
            : $"SRanipal: ours stays off, {holder} is loaded in the game and two SRanipal clients in one process freeze each other.");
    }

    // Initial() starts sr_runtime.exe if its not running and the manifest elevates, so an admin prompt and 3 min to
    // InitialFailed, bloody joke. only call Initial while it runs, except once with hardware plugged in or the force
    // flag, else the worker waits - xlinka
    private static bool _mayStartRuntime;
    private bool _startSpent;
    private bool _waitLogged;
    private const int RuntimePollMs = 2000;
    private const int RuntimeSettleMs = 3000;
    private const int RetryDelayMs = 2000;

    public FaceSourceKind Kind => FaceSourceKind.Vive;
    public int Port => 0;

    public FaceSourceState State
    {
        get
        {
            if (!Lumora.Core.EngineSettings.SRanipalTracking)
                return FaceSourceState.Off;
            if (_input?.HeadDevice?.OwnsEyes(this) == true || _input?.MouthDevice?.OwnsMouth(this) == true)
                return FaceSourceState.Receiving;
            return _unusable && !_layerMode ? FaceSourceState.Unavailable : FaceSourceState.Waiting;
        }
    }

    public void RegisterInputs(InputInterface inputInterface)
    {
        _input = inputInterface;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
    }

    // Initial() talks to the SRanipal service and can block for seconds while the service starts or a camera
    // enumerates, so never on the frame thread
    private void StartWorker()
    {
        if (_closed || _unusable || _worker is { IsAlive: true })
            return;

        _stopping = false;
        _stopSignal.Reset();
        lock (_dataLock)
        {
            _eyeResult = SR.SRError.NotInitial;
            _lipResult = SR.SRError.NotInitial;
        }
        _haveEyeSample = false;
        _eyeSampleMoved = false;
        _eyeAnnounced = false;
        _lipAnnounced = false;
        _eyeStaleLogged = false;
        _eyeReason = null;
        _eyeReportAtMs = 0;
        _waitLogged = false;

        _worker = new Thread(Worker)
        {
            Name = "SRanipal",
            Priority = ThreadPriority.BelowNormal,
            IsBackground = true,
        };
        _worker.Start();
    }

    // off in Settings. the worker releases the modules on its own thread since it can sit in a native call for bloody
    // minutes and the frame must not wait. the face rests now
    private void TurnOff() => StopFor("SRanipal: off in settings, letting go of the modules.");

    private void StopFor(string why)
    {
        _stopping = true;
        _stopSignal.Set();
        _pollSignal.Set();
        EyesLive = false;
        _reading = EyeReading.Open;
        _input?.HeadDevice?.ReleaseEyes(this);
        DropLips();
        LumoraLogger.Log(why);
    }

    private void BeginCall(string name)
    {
        _callName = name;
        Interlocked.Exchange(ref _callSinceMs, Environment.TickCount64);
    }

    private void EndCall() => Interlocked.Exchange(ref _callSinceMs, 0);

    // quit never waits on the service for long. the worker can hold _apiLock inside a module start for minutes and a
    // release can sit in the service too, one player's every exit hung right here until it was killed. the release
    // runs on a thread of its own and quit gives it this long, a module left open goes with the process - xlinka
    private const int ReleaseWaitMs = 1500;

    public void Shutdown()
    {
        if (_closed)
            return;
        _closed = true;
        _stopping = true;
        _stopSignal.Set();
        _pollSignal.Set();
        EyesLive = false;
        _layerFace?.Stop(null);
        _layerFace = null;

        var release = new Thread(ReleaseModules)
        {
            Name = "SRanipal release",
            IsBackground = true,
        };
        release.Start();
        if (!release.Join(ReleaseWaitMs))
            LumoraLogger.Warn($"SRanipal: letting go of the modules took over {ReleaseWaitMs} ms, quitting without waiting for it.");
    }

    private void ReleaseModules()
    {
        try
        {
            lock (_apiLock)
            {
                if (_eyeReady)
                    SR.Release(SR.AnipalTypeEye);
                if (_lipReady)
                    SR.Release(SR.AnipalTypeLip);
                _eyeReady = false;
                _lipReady = false;
            }
        }
        catch (Exception ex)
        {
            _eyeReady = false;
            _lipReady = false;
            LumoraLogger.Warn($"SRanipal: release failed ({ex.Message}).");
        }
    }

    // THE WORKER
    // polls once per frame, frame thread signals after taking the last sample and this wakes and fetches
    private void Worker()
    {
        try
        {
            RunWorker();
        }
        catch (Exception ex)
        {
            _unusable = true;
            LumoraLogger.Error($"SRanipal: stopping tracking after a driver error. {ex}");
        }
        finally
        {
            // stopped or a native call threw, release everything. the frame thread has to stop reading this snapshot
            // and signalling a dead thread
            ReleaseModules();
            EyesLive = false;
        }
    }

    private void RunWorker()
    {
        if (!AwaitRuntime())
            return;

        // the first load and the first call happen here, off the frame, and never beside another client
        if (SR.OtherClientModule() is { } holder)
        {
            StandDown(holder);
            _unusable = true;
            return;
        }
        LumoraLogger.StartupCheckpoint("SRanipal: loading the direct client.");
        BeginCall("the headset check");
        bool usable, proEye;
        try { usable = SR.TryDetectHeadset(out proEye); }
        finally { EndCall(); }
        if (!usable)
        {
            _unusable = true;
            LumoraLogger.Warn("SRanipal: the runtime is installed but SRanipal.dll could not be loaded; " +
                              "eye and lip tracking stay off.");
            return;
        }

        if (!proEye)
            LumoraLogger.Log("SRanipal: no Vive Pro Eye detected, skipping the eye camera.");
        InitializeModules(proEye);
        if (_stopping)
            return;

        if (!_eyeReady && !_lipReady)
        {
            LumoraLogger.Log("SRanipal: neither eye nor lip tracking came up; the driver is idle.");
            return;
        }

        _pollSignal.Set();

        while (!_stopping)
        {
            _pollSignal.WaitOne();
            if (_stopping)
                break;

            if (_eyeReady)
            {
                SR.SRError result;
                BeginCall("the eye poll");
                try { lock (_apiLock) result = SR.GetEyeDataV2(ref _eyeScratch); }
                catch (Exception ex) { LumoraLogger.Warn($"SRanipal: eye poll threw ({ex.Message})."); break; }
                finally { EndCall(); }

                lock (_dataLock)
                {
                    _eyeResult = result;
                    if (result == SR.SRError.Work)
                        _eyeLatest = _eyeScratch;
                }
                if (ModuleGone(result))
                    BringBack(SR.AnipalTypeEye, ref _eyeRetryAtMs);
            }

            if (_lipReady)
            {
                SR.SRError result;
                BeginCall("the lip poll");
                try { lock (_apiLock) result = SR.GetLipDataV2(ref _lipScratch); }
                catch (Exception ex) { LumoraLogger.Warn($"SRanipal: lip poll threw ({ex.Message})."); break; }
                finally { EndCall(); }

                lock (_dataLock)
                {
                    _lipResult = result;
                    if (result == SR.SRError.Work)
                        _lipLatest = _lipScratch;
                }
                if (ModuleGone(result))
                    BringBack(SR.AnipalTypeLip, ref _lipRetryAtMs);
            }

            if (_wantCalibrationCheck)
            {
                _wantCalibrationCheck = false;
                CheckCalibration();
            }
        }
    }

    private static bool ModuleGone(SR.SRError result) => result is SR.SRError.NotInitial or SR.SRError.UnknownModule;

    private void BringBack(int anipalType, ref long retryAtMs)
    {
        long now = Environment.TickCount64;
        if (now < retryAtMs || _moduleRetries >= MaxModuleRetries || !SR.IsRuntimeRunning())
            return;
        retryAtMs = now + ModuleRetryMs;
        _moduleRetries++;
        TryInitialize(anipalType, 1, last: false);
    }

    private void InitializeModules(bool proEye)
    {
        const int MaxAttempts = 6;
        bool eyeSettled = !proEye;
        bool lipSettled = false;

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            bool last = attempt == MaxAttempts;
            // RunWorker already took the one permitted service start for the first attempt.
            if (_stopping || (attempt > 1 && !AwaitRuntime()))
                return;
            if (!eyeSettled)
            {
                eyeSettled = TryInitialize(SR.AnipalTypeEye, attempt, last);
                if (!lipSettled && !AwaitRuntime())
                    return;
            }
            if (!lipSettled)
                lipSettled = TryInitialize(SR.AnipalTypeLip, attempt, last);
            if ((eyeSettled && lipSettled) || last)
                return;
            if (_stopSignal.Wait(RetryDelayMs))
                return;
        }
    }

    // false when shutting down
    private bool AwaitRuntime()
    {
        if (_stopping)
            return false;
        if (SR.IsRuntimeRunning())
            return true;
        if (_mayStartRuntime && !_startSpent)
        {
            _startSpent = true;
            LumoraLogger.Log("SRanipal: the runtime is not running; starting it (it may ask for administrator rights).");
            return true;
        }

        if (!_waitLogged)
        {
            _waitLogged = true;
            LumoraLogger.Log("SRanipal: waiting for the SRanipal runtime to be started; eye and lip tracking attach when it is.");
        }
        while (!_stopSignal.Wait(RuntimePollMs))
        {
            if (SR.IsRuntimeRunning())
            {
                // a process that just appeared is still bringing up cameras and ports, an early result can settle a
                // module for the whole session
                LumoraLogger.Log("SRanipal: the runtime is running.");
                return !_stopSignal.Wait(RuntimeSettleMs);
            }
            // hardware plugged in after launch gets the same one start it would have had at launch
            if (!_startSpent && SR.IsVendorDevicePresent())
            {
                _startSpent = true;
                LumoraLogger.Log("SRanipal: tracking hardware was plugged in; starting the runtime (it may ask for administrator rights).");
                return true;
            }
        }
        return false;
    }

    private bool TryInitialize(int anipalType, int attempt, bool last)
    {
        bool isLip = anipalType == SR.AnipalTypeLip;
        string label = isLip ? "lip" : "eye";

        SR.SRError result;
        if (attempt == 1)
            LumoraLogger.StartupCheckpoint($"SRanipal: opening the {label} tracker.");
        BeginCall($"the {label} module start");
        try
        {
            lock (_apiLock)
                result = SR.Initial(anipalType, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"SRanipal: {label} init threw ({ex.Message}).");
            return true;
        }
        finally
        {
            EndCall();
        }

        if (result == SR.SRError.Work)
        {
            if (isLip) _lipReady = true; else _eyeReady = true;
            LumoraLogger.Log($"SRanipal: {label} tracking initialized.");
            return true;
        }

        if (result is SR.SRError.UnknownModule or SR.SRError.DeviceNotFound or SR.SRError.ServiceNotFound
                   or SR.SRError.DisabledByUser or SR.SRError.NotSupportEyeTracking)
        {
            LumoraLogger.Log($"SRanipal: no {label} tracking device ({result}).");
            return true;
        }

        if (result is SR.SRError.RuntimeNotFound or SR.SRError.NotImplemented)
        {
            LumoraLogger.Log($"SRanipal: {label} tracking unavailable ({result}).");
            return true;
        }

        if (last)
            LumoraLogger.Warn($"SRanipal: {label} tracking gave up after {attempt} attempts (last: {result}).");
        return last;
    }

    public void UpdateInputs(float deltaTime)
    {
        if (_layerMode)
        {
            UpdateThroughLayer();
            return;
        }

        // the worker ending or shutdown clears the flag off this thread, so the eyes are released here
        if (!EyesLive)
            _input?.HeadDevice?.ReleaseEyes(this);
        // and the lip module going the same way, or its last frame holds the mouth for good
        if (!_lipReady && _lipsFed)
            DropLips();

        long callSince = Interlocked.Read(ref _callSinceMs);
        if (callSince != 0 && !_stuckLogged && Environment.TickCount64 - callSince > CallStuckMs)
        {
            _stuckLogged = true;
            LumoraLogger.Warn($"SRanipal: {_callName} has not returned in {CallStuckMs / 1000} s. The frame does not wait on it, " +
                              "eye and lip stay as they are until it does.");
        }

        // VR started after ours came up and brought HTC's facial layer with it, ours gets out of the way
        _holderCheckIn -= deltaTime;
        if (_holderCheckIn <= 0f && _worker != null && !_stopping)
        {
            _holderCheckIn = 2f;
            if (SR.OtherClientModule() is { } holder)
            {
                StandDown(holder);
                _unusable = true;
                _layerMode = SR.IsFacialLayer(holder);
                StopFor($"SRanipal: {holder} loaded while ours ran, letting go of the modules.");
                return;
            }
        }

        if (!Lumora.Core.EngineSettings.SRanipalTracking)
        {
            if (_worker != null && !_stopping)
                TurnOff();
            return;
        }

        // off then on again waits here for the last worker to finish, without blocking the frame
        if (_worker == null || _stopping)
        {
            StartWorker();
            return;
        }

        if (!_eyeReady && !_lipReady)
            return;

        SR.EyeDataV2 eye = default;
        SR.LipDataV2 lip = default;
        SR.SRError eyeResult, lipResult;

        lock (_dataLock)
        {
            eyeResult = _eyeResult;
            lipResult = _lipResult;
            if (_eyeReady) eye = _eyeLatest;
            if (_lipReady) lip = _lipLatest;
        }

        if (_eyeReady)
            ApplyEyes(in eye, eyeResult);
        if (_lipReady)
            ApplyLips(in lip, lipResult);

        _pollSignal.Set();
    }

    // the setting still decides, the layer runs whatever the game does
    private void UpdateThroughLayer()
    {
        if (!Lumora.Core.EngineSettings.SRanipalTracking || _closed)
        {
            _layerFace?.Stop(_input);
            _layerFace = null;
            return;
        }
        _layerFace ??= new ViveLayerFace(this);
        _layerFace.Update(_input);
    }

    private void ApplyEyes(in SR.EyeDataV2 data, SR.SRError result)
    {
        var head = _input?.HeadDevice;
        if (head == null)
            return;

        // no_user decides nothing, a set flag must not cost a working tracker its eyes. off a face the frames carry
        // no valid gaze and the checks below hand the avatar back
        if (result != SR.SRError.Work)
        {
            DropEyes(head);
            SayWhyNoEyes($"the module answers {result}", in data);
            return;
        }

        ref readonly var verbose = ref data.Verbose;
        bool leftOk = IsUsable(in verbose.Left);
        bool rightOk = IsUsable(in verbose.Right);
        bool combinedOk = IsUsable(in verbose.Combined.EyeData);
        bool leftLid = verbose.Left.IsValid(SR.EyeValidity.EyeOpenness);
        bool rightLid = verbose.Right.IsValid(SR.EyeValidity.EyeOpenness);
        long now = Environment.TickCount64;
        if (data.FrameSequence != _lastSequence)
        {
            _lastSequence = data.FrameSequence;
            _sequenceMovedMs = now;
        }

        // the last gaze holds while the eyelid data is live. with no gaze or lids closed eyes hold briefly and let go on
        // stale frames or a gap past the blink window - xlinka
        if (!combinedOk && !leftOk && !rightOk)
        {
            bool shut = leftLid || rightLid;
            bool held = EyesLive && (shut || now - _eyesSeenMs <= NoEyesHoldMs) && now - _sequenceMovedMs <= StaleAfterMs;
            if (!held)
            {
                DropEyes(head);
                SayWhyNoEyes("no gaze in its frames", in data);
                return;
            }
            if (shut)
                _eyesSeenMs = now;
            _reading.LeftOpenness = leftLid ? Clamp01(verbose.Left.EyeOpenness) : 0f;
            _reading.RightOpenness = rightLid ? Clamp01(verbose.Right.EyeOpenness) : 0f;
            head.WriteEyes(this, in _reading);
            return;
        }
        _eyesSeenMs = now;

        if (!_haveEyeSample)
        {
            _haveEyeSample = true;
            _lastEyeSample = data;
            _lastEyeMoveMs = now;
        }
        else if (!SameEyeSample(in data, in _lastEyeSample))
        {
            _lastEyeSample = data;
            _eyeSampleMoved = true;
            _lastEyeMoveMs = now;
        }
        if (!_eyeSampleMoved || now - _lastEyeMoveMs > StaleAfterMs)
        {
            DropEyes(head);
            if (!_eyeStaleLogged && now - _lastEyeMoveMs > StaleAfterMs)
            {
                _eyeStaleLogged = true;
                LumoraLogger.Log("SRanipal: the eye module is up but its data never changes (no eye tracker is feeding it); the procedural gaze stays in charge.");
            }
            return;
        }

        if (!head.TakeEyes(this, HeadDevice.RankEyeTracker))
            return;

        if (combinedOk)
            _reading.CombinedGaze = ToHeadLocal(verbose.Combined.EyeData.GazeDirectionNormalized);
        if (leftOk)
            _reading.LeftGaze = ToHeadLocal(verbose.Left.GazeDirectionNormalized);
        if (rightOk)
            _reading.RightGaze = ToHeadLocal(verbose.Right.GazeDirectionNormalized);
        // the tracker's own vergence distance when it has one, else the eye rays are crossed downstream
        _reading.FocusDistance = verbose.Combined.ConvergenceDistanceValidity != 0 && verbose.Combined.ConvergenceDistanceMm > 0f
            ? verbose.Combined.ConvergenceDistanceMm * 0.001f : 0f;

        // combined ray only goes missing when one eye is lost, average what's left instead of leaving the shared gaze
        // on a stale frame
        if (!combinedOk && leftOk && rightOk)
        {
            var mid = _reading.LeftGaze + _reading.RightGaze;
            if (mid.LengthSquared() > 1e-6f)
                _reading.CombinedGaze = System.Numerics.Vector3.Normalize(mid);
        }

        if (leftLid)
            _reading.LeftOpenness = Clamp01(verbose.Left.EyeOpenness);
        if (rightLid)
            _reading.RightOpenness = Clamp01(verbose.Right.EyeOpenness);

        ApplyPupil(ref _reading, in verbose);
        ApplyIpd(head, in verbose, leftOk, rightOk);

        ref readonly var expr = ref data.Expression;
        _reading.LeftWiden = Clamp01(expr.Left.EyeWide);
        _reading.RightWiden = Clamp01(expr.Right.EyeWide);
        _reading.LeftSqueeze = Clamp01(expr.Left.EyeSqueeze);
        _reading.RightSqueeze = Clamp01(expr.Right.EyeSqueeze);
        _reading.LeftFrown = Clamp01(expr.Left.EyeFrown);
        _reading.RightFrown = Clamp01(expr.Right.EyeFrown);

        head.WriteEyes(this, in _reading);
        EyesLive = true;
        _eyeReason = null;

        if (!_eyeAnnounced)
        {
            _eyeAnnounced = true;
            LumoraLogger.Log("SRanipal: eye tracking live (per-eye direction, openness, pupil, expression).");
            _wantCalibrationCheck = true;
        }
    }

    private void SayWhyNoEyes(string reason, in SR.EyeDataV2 data)
    {
        long now = Environment.TickCount64;
        bool newReason = reason != _eyeReason;
        bool stillDown = !_eyeAnnounced && _eyeReportAtMs != 0 && now >= _eyeReportAtMs;
        if (_eyeReportAtMs == 0)
            _eyeReportAtMs = now + EyeReportAfterMs;
        if ((!newReason && !stillDown) || _eyeReasonLines >= MaxEyeReasonLines)
            return;

        if (stillDown)
            _eyeReportAtMs = long.MaxValue;
        _eyeReason = reason;
        _eyeReasonLines++;
        ref readonly var verbose = ref data.Verbose;
        LumoraLogger.Log($"SRanipal: eyes not in use, {reason}: frame {data.FrameSequence}, no_user {data.NoUser}, " +
                         $"valid bits left {verbose.Left.ValidityBitMask} right {verbose.Right.ValidityBitMask} combined {verbose.Combined.EyeData.ValidityBitMask}.");
        _wantCalibrationCheck = true;
    }

    private static void ApplyPupil(ref EyeReading reading, in SR.VerboseData verbose)
    {
        float sum = 0f;
        int count = 0;
        if (verbose.Left.IsValid(SR.EyeValidity.PupilDiameter) && verbose.Left.PupilDiameterMm > 0f)
        {
            sum += verbose.Left.PupilDiameterMm;
            count++;
        }
        if (verbose.Right.IsValid(SR.EyeValidity.PupilDiameter) && verbose.Right.PupilDiameterMm > 0f)
        {
            sum += verbose.Right.PupilDiameterMm;
            count++;
        }
        if (count == 0)
            return;

        float mm = sum / count;
        reading.PupilDilation = Clamp01((mm - MinPupilMm) / (MaxPupilMm - MinPupilMm));
    }

    // gaze origins are the eyeballs so the distance is the wearers real IPD, nothing else in the engine measures it
    // headsets reported value is the dialled-in lens separation, a different number entirely
    private static void ApplyIpd(HeadDevice head, in SR.VerboseData verbose, bool leftOk, bool rightOk)
    {
        if (!leftOk || !rightOk)
            return;
        if (!verbose.Left.IsValid(SR.EyeValidity.GazeOrigin) || !verbose.Right.IsValid(SR.EyeValidity.GazeOrigin))
            return;

        var left = verbose.Left.GazeOriginMm;
        var right = verbose.Right.GazeOriginMm;
        float dx = left.X - right.X;
        float dy = left.Y - right.Y;
        float dz = left.Z - right.Z;
        float metres = MathF.Sqrt(dx * dx + dy * dy + dz * dz) * 0.001f;

        if (metres >= MinIpd && metres <= MaxIpd)
            head.IPD = metres;
    }

    private void CheckCalibration()
    {
        if (_calibrationChecked)
            return;
        _calibrationChecked = true;

        try
        {
            byte need = 0;
            lock (_apiLock)
                SR.IsUserNeedCalibration(ref need);
            if (need != 0)
                LumoraLogger.Warn("SRanipal: this user has not calibrated their eyes. Gaze will be off until " +
                                  "the Vive eye calibration is run from the SteamVR dashboard.");
        }
        catch
        {
            // older runtimes dont export it, nothing depends on the result
        }
    }

    private void DropEyes(HeadDevice head)
    {
        _reading = EyeReading.Open;
        if (!EyesLive)
            return;
        EyesLive = false;
        head.ReleaseEyes(this);
    }

    // exact compare on purpose, a repeated or synthesized frame is bit-identical and a measured one never is
    private static bool SameEyeSample(in SR.EyeDataV2 a, in SR.EyeDataV2 b)
        => SameEye(in a.Verbose.Combined.EyeData, in b.Verbose.Combined.EyeData)
        && SameEye(in a.Verbose.Left, in b.Verbose.Left)
        && SameEye(in a.Verbose.Right, in b.Verbose.Right);

    private static bool SameEye(in SR.SingleEyeData a, in SR.SingleEyeData b)
        => a.GazeDirectionNormalized.X == b.GazeDirectionNormalized.X
        && a.GazeDirectionNormalized.Y == b.GazeDirectionNormalized.Y
        && a.GazeDirectionNormalized.Z == b.GazeDirectionNormalized.Z
        && a.EyeOpenness == b.EyeOpenness
        && a.PupilDiameterMm == b.PupilDiameterMm;

    private static bool IsUsable(in SR.SingleEyeData eye)
    {
        if (!eye.IsValid(SR.EyeValidity.GazeDirection))
            return false;
        var d = eye.GazeDirectionNormalized;
        if (!float.IsFinite(d.X) || !float.IsFinite(d.Y) || !float.IsFinite(d.Z))
            return false;
        return d.X * d.X + d.Y * d.Y + d.Z * d.Z > 0.25f;
    }

    // SRanipal is right-handed, +X LEFT, +Y up, +Z FORWARD, cursed. to Godot = half turn about up, negate X and Z
    // negating X alone mirrors every gaze. results are head-local -xlinka
    private static System.Numerics.Vector3 ToHeadLocal(in SR.SRVector3 v)
        => new(-v.X, v.Y, -v.Z);

    private static float Clamp01(float value)
    {
        if (float.IsNaN(value))
            return 0f;
        return value < 0f ? 0f : value > 1f ? 1f : value;
    }

    // THE MOUTH
    // rests it only while this still owns it, another source that took it keeps what it wrote
    private void DropLips()
    {
        _lipsFed = false;
        _input?.MouthDevice?.ReleaseMouth(this);
    }

    private void ApplyLips(in SR.LipDataV2 data, SR.SRError result)
    {
        var mouth = _input?.MouthDevice;
        if (mouth == null)
            return;

        if (result != SR.SRError.Work || !mouth.TakeMouth(this, MouthDevice.RankHeadsetRuntime))
        {
            DropLips();
            return;
        }

        var prediction = data.Prediction;
        WriteLipShapes(mouth, prediction.BlendShapeWeight);

        mouth.IsTracking = true;
        mouth.IsWorn = true;
        _lipsFed = true;

        if (!_lipAnnounced)
        {
            _lipAnnounced = true;
            LumoraLogger.Log("SRanipal: lip tracking live.");
        }
    }

    // SRanipal's lip order, which XR_HTC_facial_tracking's lip expressions keep too
    internal static void WriteLipShapes(MouthDevice mouth, ReadOnlySpan<float> w)
    {
        mouth.SetWeight(MouthShape.JawOpen, Clamp01(w[SR.LipJawOpen]));
        mouth.SetWeight(MouthShape.JawLeft, Clamp01(w[SR.LipJawLeft]));
        mouth.SetWeight(MouthShape.JawRight, Clamp01(w[SR.LipJawRight]));
        mouth.SetWeight(MouthShape.JawForward, Clamp01(w[SR.LipJawForward]));
        mouth.SetWeight(MouthShape.MouthPucker, Clamp01(w[SR.LipMouthPout]));
        mouth.SetWeight(MouthShape.SmileLeft, Clamp01(w[SR.LipMouthSmileLeft]));
        mouth.SetWeight(MouthShape.SmileRight, Clamp01(w[SR.LipMouthSmileRight]));
        mouth.SetWeight(MouthShape.FrownLeft, Clamp01(w[SR.LipMouthSadLeft]));
        mouth.SetWeight(MouthShape.FrownRight, Clamp01(w[SR.LipMouthSadRight]));
        mouth.SetWeight(MouthShape.UpperUp, Clamp01((w[SR.LipMouthUpperUpLeft] + w[SR.LipMouthUpperUpRight]) * 0.5f));
        mouth.SetWeight(MouthShape.LowerDown, Clamp01((w[SR.LipMouthLowerDownLeft] + w[SR.LipMouthLowerDownRight]) * 0.5f));
        mouth.SetWeight(MouthShape.CheekPuff, Clamp01((w[SR.LipCheekPuffLeft] + w[SR.LipCheekPuffRight]) * 0.5f));
        mouth.SetWeight(MouthShape.TongueOut, Clamp01(w[SR.LipTongueLongStep1]));

        mouth.SetWeight(MouthShape.UpperUpLeft, Clamp01(w[SR.LipMouthUpperUpLeft]));
        mouth.SetWeight(MouthShape.UpperUpRight, Clamp01(w[SR.LipMouthUpperUpRight]));
        mouth.SetWeight(MouthShape.LowerDownLeft, Clamp01(w[SR.LipMouthLowerDownLeft]));
        mouth.SetWeight(MouthShape.LowerDownRight, Clamp01(w[SR.LipMouthLowerDownRight]));
        mouth.SetWeight(MouthShape.CheekPuffLeft, Clamp01(w[SR.LipCheekPuffLeft]));
        mouth.SetWeight(MouthShape.CheekPuffRight, Clamp01(w[SR.LipCheekPuffRight]));
        mouth.SetWeight(MouthShape.CheekSuck, Clamp01(w[SR.LipCheekSuck]));
        mouth.SetWeight(MouthShape.UpperLipLeft, Clamp01(w[SR.LipMouthUpperLeft]));
        mouth.SetWeight(MouthShape.UpperLipRight, Clamp01(w[SR.LipMouthUpperRight]));
        mouth.SetWeight(MouthShape.LowerLipLeft, Clamp01(w[SR.LipMouthLowerLeft]));
        mouth.SetWeight(MouthShape.LowerLipRight, Clamp01(w[SR.LipMouthLowerRight]));
        mouth.SetWeight(MouthShape.UpperLipOverturn, Clamp01(w[SR.LipMouthUpperOverturn]));
        mouth.SetWeight(MouthShape.LowerLipOverturn, Clamp01(w[SR.LipMouthLowerOverturn]));
        mouth.SetWeight(MouthShape.UpperLipInside, Clamp01(w[SR.LipMouthUpperInside]));
        mouth.SetWeight(MouthShape.LowerLipInside, Clamp01(w[SR.LipMouthLowerInside]));
        mouth.SetWeight(MouthShape.LowerLipOverlay, Clamp01(w[SR.LipMouthLowerOverlay]));
        mouth.SetWeight(MouthShape.TongueExtend, Clamp01(w[SR.LipTongueLongStep2]));
        mouth.SetWeight(MouthShape.TongueUp, Clamp01(w[SR.LipTongueUp]));
        mouth.SetWeight(MouthShape.TongueDown, Clamp01(w[SR.LipTongueDown]));
        mouth.SetWeight(MouthShape.TongueLeft, Clamp01(w[SR.LipTongueLeft]));
        mouth.SetWeight(MouthShape.TongueRight, Clamp01(w[SR.LipTongueRight]));
        mouth.SetWeight(MouthShape.TongueRoll, Clamp01(w[SR.LipTongueRoll]));
        mouth.SetWeight(MouthShape.TongueUpLeft, Clamp01(w[SR.LipTongueUpLeft]));
        mouth.SetWeight(MouthShape.TongueUpRight, Clamp01(w[SR.LipTongueUpRight]));
        mouth.SetWeight(MouthShape.TongueDownLeft, Clamp01(w[SR.LipTongueDownLeft]));
        mouth.SetWeight(MouthShape.TongueDownRight, Clamp01(w[SR.LipTongueDownRight]));

        // MouthWide stays at rest, its a lip-corner STRETCH with no SRanipal shape and the smile pair would
        // double-count
        // CheekPuff cant go negative so cheek suck reads as no puff
    }
}
