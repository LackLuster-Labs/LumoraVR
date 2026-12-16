// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;
using Lumora.Source.Input;
using Lumora.Source.Godot.Bootstrap;
using System.Numerics;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;
using Vector2 = System.Numerics.Vector2;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

public class GodotVRDriver : IVRDriver, IInputDriver
{
    public int UpdateOrder => 0;

    public bool IsRuntimeInitialized => _xrInterface != null && _xrInterface.IsInitialized();
    public bool IsVRActive => _modeActive && IsRuntimeInitialized;
    public bool IsPlatformDashboardOpen => IsVRActive && _dashboardState.IsOpen;
    public string VRSystemName => ReadSystemInfo(_xrInterface, "OpenXRSystemName") is { Length: > 0 } name ? name : _xrInterface?.GetName() ?? "None";
    public VRPlatform Platform => DetectPlatform();
    public string RuntimeName => GetRuntimeName();
    public string LeftInteractionProfile  => GetTrackerInteractionProfile(LeftHandTrackerName);
    public string RightInteractionProfile => GetTrackerInteractionProfile(RightHandTrackerName);

    private XRInterface _xrInterface = null!;
    private InputInterface _inputInterface = null!;
    private bool _modeActive;
    private bool _trackerSignalsConnected;
    private readonly OpenXRDashboardState _dashboardState = new();

    private XRCamera3D _xrCamera = null!;
    private XRController3D _leftController = null!;
    private XRController3D _rightController = null!;
    private XROrigin3D _xrOrigin = null!;

    private TrackedObject _headTrackedObject = null!;
    private TrackedObject _leftControllerTrackedObject = null!;
    private TrackedObject _rightControllerTrackedObject = null!;
    private TrackedObject _leftHandTrackedObject = null!;
    private TrackedObject _rightHandTrackedObject = null!;

    // godot makes trackers for unbound role paths too, because of course it does, so devices only get made on a
    // profile change or a streamed pose and get looked at again once unbound
    // UniqueID is the OpenXR role path not a serial, never send it off machine as is - xlinka
    private sealed class TrackerEntry
    {
        public string Name = string.Empty;
        public StringName? Id;
        public XRPositionalTracker Tracker = null!;
        public XRPose? Pose;
        public TrackerDevice? Device;
        public bool Live;
        public bool WantsLive;
        public bool PoseSubscribed;
        public XRPositionalTracker.ProfileChangedEventHandler ProfileHandler = null!;
        public XRPositionalTracker.PoseChangedEventHandler PoseHandler = null!;
    }

    private const string TrackerRolePathPrefix = "/user/vive_tracker_htcx/role/";

    // below head and controllers at 100 so a puck mapped onto one of their nodes never wins it
    // above the controller hand estimate at 50 since a puck is a measurement not a guess
    // the finger skeletons 120 doesnt matter, a puck cant map to a finger -xlinka
    private const int TrackerPriority = 90;

    private static readonly StringName DefaultPoseName = new StringName("default");

    private readonly Dictionary<string, TrackerEntry> _trackerCandidates = new();
    private readonly List<TrackerEntry> _liveTrackers = new();

    // InputInterface cant unregister a device, annoyingly, so a puck that leaves and comes back gets its old device
    // back not a second one with the same id
    private readonly Dictionary<string, TrackerDevice> _trackerDevices = new();

    // the tracker a body tracker device reads, so the view can move what hangs off it at the headsets rate
    internal Func<ITrackedDevice, StringName?>? AdditionalTrackerOf { get; set; }

    private StringName? TrackerOf(ITrackedDevice device)
    {
        foreach (var entry in _liveTrackers)
        {
            if (entry.Device != null && ReferenceEquals(entry.Device, device) && entry.Tracker != null)
                return entry.Id ??= new StringName(entry.Name);
        }
        return AdditionalTrackerOf?.Invoke(device);
    }

    public void InitializeVR()
    {
        _dashboardState.Reset();
        OpenXREyeGaze.Reset();
        Lumora.Godot.Hooks.ViewLatch.TrackerOf = TrackerOf;
        _xrInterface = XRServer.PrimaryInterface;

        if (_xrInterface != null && _xrInterface.IsInitialized())
        {
            _modeActive = true;
            LumoraLogger.Log($"GodotVRDriver: VR active - interface: {_xrInterface.GetName()}");

            LumoraLogger.Log($"GodotVRDriver: Platform={Platform}, Runtime='{RuntimeName}', System='{VRSystemName}', Family={HeadsetOf(_xrInterface)}, " +
                     $"LeftProfile='{LeftInteractionProfile}', RightProfile='{RightInteractionProfile}'");

            if (!_trackerSignalsConnected)
            {
                XRServer.TrackerAdded += OnTrackerAdded;
                XRServer.TrackerRemoved += OnTrackerRemoved;
                _trackerSignalsConnected = true;
            }

            ReadLayers();
            DiscoverTrackers();

            // the runtimes own list of pucks, so a tracker missing in game says whether it lacks a role or the runtime
            // shares none at all
            ViveTrackerSurvey.Run(log: true);
            TrackerSupply.Refresh = RefreshTrackerSurvey;
        }
        else
        {
            _modeActive = false;
            LumoraLogger.Log("GodotVRDriver: No VR interface active - running in desktop mode");
        }
    }

    private static long _lastTrackerSurveyMs;

    // the calibration asks on every press, the runtime gets asked at most every 2 s
    private static void RefreshTrackerSurvey()
    {
        long now = System.Environment.TickCount64;
        if (now - System.Threading.Interlocked.Read(ref _lastTrackerSurveyMs) < 2000)
            return;
        System.Threading.Interlocked.Exchange(ref _lastTrackerSurveyMs, now);
        ViveTrackerSurvey.Run(log: false);
    }

    public void SetModeActive(bool active)
    {
        var newActive = active && IsRuntimeInitialized;
        if (_modeActive != newActive)
            LumoraLogger.Debug($"GodotVRDriver: Mode active = {newActive} (runtime initialized: {IsRuntimeInitialized})");

        _modeActive = newActive;

        if (!_modeActive)
            ClearTrackingState();
    }

    public void LogRuntimeDiagnostics()
    {
        LumoraLogger.Debug($"GodotVRDriver: Runtime='{RuntimeName}', System='{VRSystemName}', Platform={Platform}, Active={IsVRActive}");
        LumoraLogger.Log($"GodotVRDriver: HMD='{GetTrackerDescription("head")}', Left='{GetTrackerDescription("left_hand")}', Right='{GetTrackerDescription("right_hand")}'");
        LumoraLogger.Debug($"GodotVRDriver: Profiles Left='{LeftInteractionProfile}', Right='{RightInteractionProfile}'");
    }

    private void OnTrackerAdded(StringName trackerName, long type)
    {
        var tracker = XRServer.GetTracker(trackerName);
        if (tracker == null) return;

        string desc = tracker is XRPositionalTracker pt ? pt.Description : tracker.Name.ToString();
        LumoraLogger.Debug($"GodotVRDriver: Tracker connected [{(XRServer.TrackerType)type}] '{trackerName}' - {desc}");

        if ((XRServer.TrackerType)type == XRServer.TrackerType.Camera)
            LumoraLogger.Debug($"GodotVRDriver: HMD device: {desc}");

        if ((XRServer.TrackerType)type == XRServer.TrackerType.Hand)
            RefreshHandSkeletonTrackers();

        if (tracker is XRPositionalTracker positional)
            TrackCandidate(positional);
    }

    private void OnTrackerRemoved(StringName trackerName, long type)
    {
        if (trackerName.ToString() == OpenXREyeGaze.TrackerName)
            OpenXREyeGaze.Reset();

        if ((XRServer.TrackerType)type == XRServer.TrackerType.Hand)
            RefreshHandSkeletonTrackers();

        if (!_trackerCandidates.Remove(trackerName.ToString(), out var entry))
            return;

        bool wasLive = entry.Live;
        DetachCandidate(entry);
        if (wasLive)
            LumoraLogger.Debug($"GodotVRDriver: body tracker {entry.Device?.Name} removed");
    }

    // Vive pucks arrive typed Controller with the role path as name, for fucks sake, so only the name separates them
    // from hands
    private static bool IsBodyTracker(XRTracker tracker, string name)
    {
        if (tracker is not XRPositionalTracker)
            return false;

        switch (tracker.Type)
        {
            case XRServer.TrackerType.Camera:
            case XRServer.TrackerType.Hand:
            case XRServer.TrackerType.Body:
            case XRServer.TrackerType.Face:
            case XRServer.TrackerType.Anchor:
            case XRServer.TrackerType.Basestation:
                return false;
        }

        // runtimes that keep pucks as their own devices list them under /user/xdev/, a head one stays the headsets
        // job - xlinka
        return name.StartsWith(TrackerRolePathPrefix, StringComparison.Ordinal)
            || (XDevTrackerName.IsXDev(name) && !XDevTrackerName.IsHead(((XRPositionalTracker)tracker).Description));
    }

    private void DiscoverTrackers()
    {
        if (!IsRuntimeInitialized)
            return;

        RefreshHandSkeletonTrackers();

        using var trackers = XRServer.GetTrackers((int)XRServer.TrackerType.Any);
        foreach (var pair in trackers)
        {
            if (pair.Value.AsGodotObject() is XRPositionalTracker tracker)
                TrackCandidate(tracker);
        }
    }

    private void TrackCandidate(XRPositionalTracker tracker)
    {
        string name = tracker.Name.ToString();
        if (!IsBodyTracker(tracker, name) || _trackerCandidates.ContainsKey(name))
            return;

        var entry = new TrackerEntry { Name = name, Tracker = tracker };
        entry.ProfileHandler = profile => OnTrackerProfileChanged(entry, profile);
        entry.PoseHandler = pose => OnTrackerPoseChanged(entry, pose);
        tracker.ProfileChanged += entry.ProfileHandler;
        tracker.PoseChanged += entry.PoseHandler;
        entry.PoseSubscribed = true;
        _trackerCandidates[name] = entry;

        LumoraLogger.Debug($"GodotVRDriver: tracker candidate '{name}' profile='{tracker.Profile}'");

        // a profile is no puck, every role starts on the none placeholder and some runtimes name the tracker profile
        // on every role. live once the runtime has located it - xlinka
        TryGoLive(entry, tracker.GetPose(DefaultPoseName));
    }

    private void OnTrackerProfileChanged(TrackerEntry entry, string profile)
    {
        if (!TrackerLiveness.ProfileBound(profile))
        {
            SetTrackerLive(entry, false);
            return;
        }
        TryGoLive(entry, entry.Tracker?.GetPose(DefaultPoseName));
    }

    // runtimes that never bind a profile to the puck still stream poses, the first real pose counts as the connect
    private void OnTrackerPoseChanged(TrackerEntry entry, XRPose pose) => TryGoLive(entry, pose);

    // the runtime hands over a pose for every tracker role it knows, worn or not, for fucks sake. only a tracked one
    // off the origin is a puck
    private void TryGoLive(TrackerEntry entry, XRPose? pose)
    {
        if (entry.Live || !IsRealPose(pose))
            return;

        entry.Pose = pose;
        SetTrackerLive(entry, true);
    }

    private static bool IsRealPose(XRPose? pose)
    {
        if (pose == null || pose.Name != DefaultPoseName)
            return false;
        var origin = pose.Transform.Origin;
        return TrackerLiveness.PoseIsReal(pose.HasTrackingData, pose.TrackingConfidence == XRPose.TrackingConfidenceEnum.High,
            origin.X, origin.Y, origin.Z);
    }

    private void SetTrackerLive(TrackerEntry entry, bool live)
    {
        if (live)
        {
            if (entry.Live)
                return;

            if (_inputInterface == null)
            {
                entry.WantsLive = true;
                return;
            }

            entry.Device ??= AcquireTrackerDevice(entry.Name, entry.Tracker.Description);
            entry.Device.IsDeviceActive = true;
            entry.Live = true;
            entry.WantsLive = false;
            _liveTrackers.Add(entry);

            // frame loop reads the pose from here on, the signal would be a second copy per frame
            if (entry.PoseSubscribed)
            {
                entry.Tracker.PoseChanged -= entry.PoseHandler;
                entry.PoseSubscribed = false;
            }

            LumoraLogger.Log($"GodotVRDriver: body tracker {entry.Device.Name} online, suggested role {entry.Device.SuggestedRole}");
            RefreshTrackerSurvey();
            return;
        }

        entry.WantsLive = false;
        if (!entry.Live)
            return;

        entry.Live = false;
        entry.Pose = null;
        _liveTrackers.Remove(entry);
        entry.Device?.SetOffline();

        if (!entry.PoseSubscribed && GodotObject.IsInstanceValid(entry.Tracker))
        {
            entry.Tracker.PoseChanged += entry.PoseHandler;
            entry.PoseSubscribed = true;
        }

        LumoraLogger.Log($"GodotVRDriver: body tracker {entry.Device?.Name} offline");
    }

    private TrackerDevice AcquireTrackerDevice(string uniqueId, string? description)
    {
        if (_trackerDevices.TryGetValue(uniqueId, out var existing))
        {
            TrackerMappingStore.TryApply(existing);
            return existing;
        }

        var device = new TrackerDevice();
        device.SetIdentity(uniqueId);
        device.SuggestedRole = XDevTrackerName.IsXDev(uniqueId)
            ? XDevTrackerName.Role(description)
            : TrackerRoles.FromRolePath(uniqueId);
        if (XDevTrackerName.IsXDev(uniqueId))
            device.Model = WornNames.TrackerModel(description);

        // never mapped from the role, an uncalibrated puck drives nothing. set before registering, which applies the
        // saved mapping on top -xlinka
        device.CorrespondingBodyNode = BodyNode.NONE;
        device.Priority = TrackerPriority;

        string publicId = device.PublicID;
        string shortId = publicId.Length > 12 ? publicId.Substring(0, 12) : publicId;
        _inputInterface.RegisterInputDevice(device, "VR_Tracker_" + shortId);

        _trackerDevices[uniqueId] = device;
        return device;
    }

    // candidates that went live before RegisterInputs gave us an InputInterface
    private void ActivatePendingTrackers()
    {
        if (_trackerCandidates.Count == 0)
            return;

        foreach (var entry in _trackerCandidates.Values)
        {
            if (entry.WantsLive)
                SetTrackerLive(entry, true);
        }
    }

    private void DetachCandidate(TrackerEntry entry)
    {
        if (entry.Live)
        {
            entry.Live = false;
            _liveTrackers.Remove(entry);
        }

        entry.WantsLive = false;
        entry.Pose = null;
        entry.Device?.SetOffline();

        if (GodotObject.IsInstanceValid(entry.Tracker))
        {
            entry.Tracker.ProfileChanged -= entry.ProfileHandler;
            if (entry.PoseSubscribed)
                entry.Tracker.PoseChanged -= entry.PoseHandler;
        }

        entry.PoseSubscribed = false;
        entry.Tracker = null!;
    }

    private void UpdateTrackerPoses()
    {
        int count = _liveTrackers.Count;
        if (count == 0)
            return;

        var space = _inputInterface.GlobalTrackingSpace;
        for (int i = 0; i < count; i++)
        {
            var entry = _liveTrackers[i];
            var device = entry.Device!;
            device.TrackingSpace = space;
            device.IsDeviceActive = true;

            var pose = entry.Pose ??= entry.Tracker.GetPose(DefaultPoseName);
            if (pose == null || !pose.HasTrackingData)
            {
                device.SetUntracked();
                continue;
            }

            var confidence = pose.TrackingConfidence;
            if (confidence == XRPose.TrackingConfidenceEnum.None)
            {
                device.SetUntracked();
                continue;
            }

            var transform = pose.Transform;
            var origin = transform.Origin;
            var quat = transform.Basis.GetRotationQuaternion();
            device.SetPose(
                new float3(origin.X, origin.Y, origin.Z),
                new floatQ(quat.X, quat.Y, quat.Z, quat.W),
                confidence == XRPose.TrackingConfidenceEnum.High ? 1f : 0.5f);
        }
    }

    private string GetRuntimeName() => ReadSystemInfo(_xrInterface, "XRRuntimeName");

    // runtime info keys = XRRuntimeName, OpenXRSystemName, OpenXRVendorID. empty till the interface is up
    public static string ReadSystemInfo(XRInterface? xr, string key)
    {
        if (xr == null || !xr.IsInitialized()) return string.Empty;
        return xr.GetSystemInfo().TryGetValue(key, out var value) ? value.AsString() : string.Empty;
    }

    public static HeadsetFamily HeadsetOf(XRInterface? xr)
    {
        if (xr == null || !xr.IsInitialized())
            return HeadsetFamily.Unknown;
        var info = xr.GetSystemInfo();
        var name = info.TryGetValue("OpenXRSystemName", out var system) ? system.AsString() : string.Empty;
        long vendor = info.TryGetValue("OpenXRVendorID", out var id) ? id.AsInt64() : 0;
        var family = HeadsetIdentity.Classify(name, vendor);
        if (family == HeadsetFamily.Unknown && info.TryGetValue("XRRuntimeName", out var runtime)
            && runtime.AsString().Contains("pimax", StringComparison.OrdinalIgnoreCase))
            return HeadsetFamily.Pimax;
        return family;
    }

    private static readonly StringName LeftHandTrackerName = new StringName("left_hand");
    private static readonly StringName RightHandTrackerName = new StringName("right_hand");

    private static string GetTrackerInteractionProfile(StringName trackerName)
    {
        var tracker = XRServer.GetTracker(trackerName);
        if (tracker is not XRPositionalTracker pt) return string.Empty;
        var profile = pt.Profile;
        return string.IsNullOrEmpty(profile) ? string.Empty : profile;
    }

    private static bool ProfileHasFaceButtons(string profile)
        => profile.Contains("touch_controller")
           || profile.Contains("pico")
           || profile.Contains("index_controller")
           || profile.Contains("frame_controller_valve")
           || profile.Contains("hp/mixed_reality_controller")
           || profile.Contains("cosmos")
           || profile.Contains("focus3");

    // a trackpad beside the stick and no face buttons means its press is free for the tap, see
    // VRController.HasSparePad
    private static bool ProfileHasSparePad(string profile)
        => profile.Contains("microsoft/motion_controller")
           || profile.Contains("samsung/odyssey_controller");

    private static bool ProfileHasGripForce(string profile)
        => profile.Contains("index_controller");

    // profiles whose trigger has its own click path. the rest bind trigger_click to the value, leaving the depth to
    // the runtime
    private static bool ProfileHasTriggerClick(string profile)
        => profile.Contains("htc/vive_controller")
           || profile.Contains("index_controller")
           || profile.Contains("frame_controller_valve")
           || profile.Contains("cosmos")
           || profile.Contains("focus3")
           || profile.Contains("huawei/controller");

    private static bool ProfileIsHandTracking(string profile)
        => profile.Contains("hand_interaction");

    private static string GetTrackerDescription(string trackerName)
    {
        var tracker = XRServer.GetTracker(trackerName);
        if (tracker == null) return "none";
        if (tracker is XRPositionalTracker positional && !string.IsNullOrWhiteSpace(positional.Description))
            return positional.Description;
        var name = tracker.Name.ToString();
        return string.IsNullOrWhiteSpace(name) ? trackerName : name;
    }

    private VRPlatform DetectPlatform()
    {
        if (!IsVRActive) return VRPlatform.None;
        if (HeadsetDeviceMode.IsSteamFrame) return VRPlatform.SteamFrameStandalone;

        // PC OpenXR runtimes share the desktop bucket, mobile/standalone is what changes rendering and feature
        // defaults
        if (!OS.HasFeature("android")) return VRPlatform.DesktopOpenXR;

        var runtime = GetRuntimeName().ToLowerInvariant();
        if (runtime.Contains("oculus") || runtime.Contains("meta"))     return VRPlatform.MetaQuestStandalone;
        if (runtime.Contains("pico")   || runtime.Contains("bytedance")) return VRPlatform.PicoStandalone;
        if (runtime.Contains("vive")   || runtime.Contains("htc")
                                       || runtime.Contains("focus"))    return VRPlatform.ViveFocusStandalone;

        // fall back to sniffing interaction profiles if the runtime name gave nothing,
        // some early standalone runtimes report generic strings until the first controller binds
        var profiles = (LeftInteractionProfile + "|" + RightInteractionProfile).ToLowerInvariant();
        if (profiles.Contains("oculus"))                                return VRPlatform.MetaQuestStandalone;
        if (profiles.Contains("bytedance") || profiles.Contains("pico")) return VRPlatform.PicoStandalone;
        if (profiles.Contains("htc")       || profiles.Contains("focus3")) return VRPlatform.ViveFocusStandalone;

        return VRPlatform.DesktopOpenXR;
    }

    // XRController3D nodes MUST exist or godot wont track controllers through OpenXR, dont fucking ask
    public void FindXRNodes(Node? sceneRoot)
    {
        if (sceneRoot == null) return;

        _xrOrigin = FindNodeOfType<XROrigin3D>(sceneRoot);
        _xrCamera = FindNodeOfType<XRCamera3D>(sceneRoot);

        foreach (var node in GetAllNodes(sceneRoot))
        {
            if (node is XRController3D controller)
            {
                var trackerStr = controller.Tracker.ToString();
                LumoraLogger.Debug($"GodotVRDriver: Found XRController3D '{controller.Name}' with tracker '{trackerStr}'");

                if (trackerStr.Contains("left") || trackerStr == "left_hand")
                    _leftController = controller;
                else if (trackerStr.Contains("right") || trackerStr == "right_hand")
                    _rightController = controller;
            }
        }

        if (_xrOrigin == null || _leftController == null || _rightController == null)
        {
            LumoraLogger.Debug("GodotVRDriver: XR nodes not found, creating them...");
            CreateXRNodes(sceneRoot);
        }

        LumoraLogger.Debug($"GodotVRDriver: XR nodes ready - Origin:{_xrOrigin != null}, Camera:{_xrCamera != null}, Left:{_leftController != null}, Right:{_rightController != null}");
    }

    private void CreateXRNodes(Node sceneRoot)
    {
        if (_xrOrigin == null)
        {
            _xrOrigin = new XROrigin3D();
            _xrOrigin.Name = "XROrigin3D";
            sceneRoot.AddChild(_xrOrigin);
            LumoraLogger.Debug("GodotVRDriver: Created XROrigin3D");
        }

        if (_xrCamera == null)
        {
            _xrCamera = new XRCamera3D();
            _xrCamera.Name = "XRCamera3D";
            _xrOrigin.AddChild(_xrCamera);
            LumoraLogger.Debug("GodotVRDriver: Created XRCamera3D");
        }

        if (_leftController == null)
        {
            _leftController = new XRController3D();
            _leftController.Name = "LeftController";
            _leftController.Tracker = new StringName("left_hand");
            _xrOrigin.AddChild(_leftController);
            LumoraLogger.Debug("GodotVRDriver: Created LeftController (left_hand)");
        }

        if (_rightController == null)
        {
            _rightController = new XRController3D();
            _rightController.Name = "RightController";
            _rightController.Tracker = new StringName("right_hand");
            _xrOrigin.AddChild(_rightController);
            LumoraLogger.Debug("GodotVRDriver: Created RightController (right_hand)");
        }
    }

    private T FindNodeOfType<T>(Node node) where T : Node
    {
        if (node is T result)
            return result;
        foreach (var child in node.GetChildren())
        {
            var found = FindNodeOfType<T>(child);
            if (found != null)
                return found;
        }
        return null!;
    }

    private System.Collections.Generic.IEnumerable<Node> GetAllNodes(Node node)
    {
        yield return node;
        foreach (var child in node.GetChildren())
        {
            foreach (var descendant in GetAllNodes(child))
                yield return descendant;
        }
    }

    public void RegisterInputs(InputInterface inputInterface)
    {
        _inputInterface = inputInterface;

        _headTrackedObject = inputInterface.CreateDevice<TrackedObject>("VR_Head");
        _headTrackedObject.CorrespondingBodyNode = BodyNode.Head;
        _headTrackedObject.Priority = 100;

        _leftControllerTrackedObject = inputInterface.CreateDevice<TrackedObject>("VR_LeftController");
        _leftControllerTrackedObject.CorrespondingBodyNode = BodyNode.LeftController;
        _leftControllerTrackedObject.Priority = 100;

        _rightControllerTrackedObject = inputInterface.CreateDevice<TrackedObject>("VR_RightController");
        _rightControllerTrackedObject.CorrespondingBodyNode = BodyNode.RightController;
        _rightControllerTrackedObject.Priority = 100;

        // hand body node follows the controller pose, the finger devices below hang off it
        _leftHandTrackedObject = inputInterface.CreateDevice<TrackedObject>("VR_LeftHand");
        _leftHandTrackedObject.CorrespondingBodyNode = BodyNode.LeftHand;
        _leftHandTrackedObject.Priority = 50; // Lower priority than controller

        _rightHandTrackedObject = inputInterface.CreateDevice<TrackedObject>("VR_RightHand");
        _rightHandTrackedObject.CorrespondingBodyNode = BodyNode.RightHand;
        _rightHandTrackedObject.Priority = 50;

        _leftHand = new HandDevice(inputInterface, Chirality.Left, _leftHandTrackedObject);
        _rightHand = new HandDevice(inputInterface, Chirality.Right, _rightHandTrackedObject);

        DiscoverTrackers();
        ActivatePendingTrackers();

        Lumora.Core.Logging.Logger.Log($"GodotVRDriver: Registered VR tracked devices - Head:{_headTrackedObject?.Name}, LeftController:{_leftControllerTrackedObject?.Name}, RightController:{_rightControllerTrackedObject?.Name}");
    }

    private int _debugLogCounter = 0;

    public void UpdateInputs(float deltaTime)
    {
        if (_inputInterface == null)
            return;

        if (!IsVRActive)
        {
            ClearTrackingState();
            _bindWatch.Reset();
            return;
        }

        if (_xrInterface is OpenXRInterface openXR)
            _dashboardState.Update(openXR.GetSessionState(), openXR.IsUserPresenceSupported() ? openXR.IsUserPresent() : null);
        else
            _dashboardState.Reset();

        NameHeadset();
        UpdateHeadTracking();

        UpdateControllerTracking(_leftControllerTrackedObject, _leftHandTrackedObject, Chirality.Left);
        UpdateControllerTracking(_rightControllerTrackedObject, _rightHandTrackedObject, Chirality.Right);

        UpdateTrackerPoses();

        if (_inputInterface.LeftController != null)
            UpdateControllerInputs(_inputInterface.LeftController);
        if (_inputInterface.RightController != null)
            UpdateControllerInputs(_inputInterface.RightController);

        UpdateHand(Chirality.Left, deltaTime);
        UpdateHand(Chirality.Right, deltaTime);

        WatchControllerBinding(deltaTime);

        _debugLogCounter++;
        if (_debugLogCounter >= 60)
        {
            _debugLogCounter = 0;
            var leftPos = _leftControllerTrackedObject?.RawPosition ?? Lumora.Core.Math.float3.Zero;
            var rightPos = _rightControllerTrackedObject?.RawPosition ?? Lumora.Core.Math.float3.Zero;
            var leftTrack = _leftControllerTrackedObject?.IsTracking ?? false;
            var rightTrack = _rightControllerTrackedObject?.IsTracking ?? false;
            var leftThumb = _inputInterface.LeftController?.ThumbstickPosition ?? default;
        }
    }

    // CONTROLLERS THAT NEVER BIND
    // a runtime, or something layered on it, that refuses our bindings leaves both hands on no profile for good. the
    // player is told in front of the eyes, the desktop window shows that eye so it is there too, and the log gets
    // what the runtime said plus every implicit layer on the machine - xlinka
    private readonly ControllerBindWatch _bindWatch = new();
    private Task<IReadOnlyList<OpenXRRuntimeReport.ApiLayer>>? _layerRead;

    private void WatchControllerBinding(float deltaTime)
    {
        // VR can start after launch, the first VR frame reads the layers if startup did not
        ReadLayers();
        // UpdateControllerInputs already read both profiles this frame
        string left = _inputInterface.LeftController != null ? _leftInputProfile : LeftInteractionProfile;
        string right = _inputInterface.RightController != null ? _rightInputProfile : RightInteractionProfile;
        bool handsTracked = (_leftControllerTrackedObject?.IsTracking ?? false) || (_rightControllerTrackedObject?.IsTracking ?? false);
        bool due = _bindWatch.Step(deltaTime, IsVRActive, _inputInterface.IsHeadsetFocused, left, right, handsTracked);

        if (_bindWatch.UnboundFor <= 0.0)
        {
            _unboundLogged = false;
        }
        else if (!_unboundLogged && _bindWatch.UnboundFor >= ControllerBindWatch.LogAfter)
        {
            _unboundLogged = true;
            LumoraLogger.Warn($"GodotVRDriver: both controllers still unbound {ControllerBindWatch.LogAfter:0} s into focus, left '{left}', " +
                $"right '{right}', runtime '{RuntimeName}'. 'failed to suggest bindings' at the top of this log means the runtime " +
                "or an API layer refused them.");
        }

        if (due)
            TellControllersUnbound(left, right);
    }

    private bool _unboundLogged;

    // the implicit layer list goes in the log the moment the registry read is done, whatever the controllers do. one
    // player's game froze before the notice came and took the list with it. reg.exe, so never on the frame - xlinka
    private void ReadLayers()
    {
        if (_layerRead != null || !OperatingSystem.IsWindows())
            return;
        _layerRead = Task.Run(OpenXRRuntimeReport.ImplicitLayers);
        _layerRead.ContinueWith(done =>
        {
            if (done.IsCompletedSuccessfully)
                LumoraLogger.Log("GodotVRDriver: implicit OpenXR API layers: " + OpenXRRuntimeReport.DescribeLayers(done.Result));
        }, TaskScheduler.Default);
    }

    private void TellControllersUnbound(string left, string right)
    {
        var layers = _layerRead is { IsCompletedSuccessfully: true } read ? read.Result : null;
        var layersOn = new List<string>();
        if (layers != null)
        {
            foreach (var layer in layers)
            {
                if (layer.Kept)
                    layersOn.Add(OpenXRRuntimeReport.ShortName(layer));
            }
        }

        string runtime = RuntimeName;
        if (_bindWatch.Shown == 1)
        {
            LumoraLogger.Warn($"GodotVRDriver: no controller has bound after {ControllerBindWatch.FirstAfter:0} s with the headset on, " +
                $"left '{left}', right '{right}', runtime '{runtime}', system '{VRSystemName}'. A runtime or API layer that refuses the " +
                "bindings logs 'failed to suggest bindings' at the top of this log. Implicit OpenXR API layers: " +
                (layers != null ? OpenXRRuntimeReport.DescribeLayers(layers) : "logged on their own line once read"));
        }
        else
        {
            LumoraLogger.Warn($"GodotVRDriver: controllers still unbound, notice {_bindWatch.Shown} of {ControllerBindWatch.MostTimes}");
        }

        string? logFolder = null;
        try { logFolder = System.IO.Path.GetDirectoryName(LumoraLogger.LogFile); }
        catch { }

        string title = ControllerBindWatch.Title();
        string text = ControllerBindWatch.Body(runtime, layersOn, logFolder, HeadsetOf(_xrInterface));
        var world = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;
        if (world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() => Lumora.Core.Components.Interaction.ToolNotice.Say(world, title, text,
            Lumora.Core.Components.UI.DashTheme.Warning, ControllerBindWatch.NoticeSeconds));
    }

    // HANDS -xlinka
    private HandDevice _leftHand = null!;
    private HandDevice _rightHand = null!;
    private XRHandTracker? _leftHandTracker;
    private XRHandTracker? _rightHandTracker;
    private readonly HandJointSample[] _jointSamples = new HandJointSample[(int)HandJoint.Count];
    private string _leftFeedLogged = string.Empty;
    private string _rightFeedLogged = string.Empty;

    private static readonly StringName LeftHandSkeletonTrackerName = new StringName("/user/hand_tracker/left");
    private static readonly StringName RightHandSkeletonTrackerName = new StringName("/user/hand_tracker/right");

    private void RefreshHandSkeletonTrackers()
    {
        _leftHandTracker = XRServer.GetTracker(LeftHandSkeletonTrackerName) as XRHandTracker;
        _rightHandTracker = XRServer.GetTracker(RightHandSkeletonTrackerName) as XRHandTracker;
    }

    private void UpdateHand(Chirality side, float deltaTime)
    {
        bool left = side == Chirality.Left;
        var hand = left ? _leftHand : _rightHand;
        if (hand == null)
            return;

        var controllerObj = left ? _leftControllerTrackedObject : _rightControllerTrackedObject;
        var handObj = left ? _leftHandTrackedObject : _rightHandTrackedObject;
        var tracker = left ? _leftHandTracker : _rightHandTracker;

        hand.SetTrackingSpace(_inputInterface.GlobalTrackingSpace);
        hand.SetDeviceActive(true);

        bool controllerTracking = controllerObj != null && controllerObj.IsTracking;

        if (tracker != null && GodotObject.IsInstanceValid(tracker) && tracker.HasTrackingData && ReadSkeleton(tracker))
        {
            float3 rootPosition;
            floatQ rootRotation;
            if (controllerTracking)
            {
                rootPosition = controllerObj!.RawPosition;
                rootRotation = controllerObj.RawRotation;
            }
            else
            {
                // no controller to hang the hand off so put the root where a controller would sit for this palm, the
                // synth models palm offset solved backwards
                // the skeleton then re-expresses against that root like the controller estimate does -xlinka
                ref readonly var palm = ref _jointSamples[(int)HandJoint.Palm];
                rootRotation = (palm.Rotation * HandPoseSynth.PalmRotation(side).Inverse).Normalized;
                rootPosition = palm.Position - rootRotation * HandPoseSynth.PalmPosition(side);
                StandInForController(controllerObj, handObj, rootPosition, rootRotation);
            }

            bool inHand = controllerTracking && ControllerIsInHand(side, tracker, controllerObj!);
            // an optically tracked hand near the controller may take the controller's wrist, never its fingers
            bool cameraHand = tracker.HandTrackingSource == XRHandTracker.HandTrackingSourceEnum.Unobstructed;
            hand.ApplySkeleton(_jointSamples, rootPosition, rootRotation, inHand, !ControlsPressed(side), deltaTime, cameraHand);
            if (LumoraLogger.EnableDebug)
                NoteHandFeed(side, $"runtime hand skeleton, data source {tracker.HandTrackingSource}, root = "
                                  + (controllerTracking ? "controller pose" : "derived from the palm (no controller)"));
            return;
        }

        if (!controllerTracking)
        {
            hand.SetTracking(false);
            return;
        }

        var inputs = ReadControllerHandInputs(side);
        hand.ApplySynthesized(in inputs, controllerObj!.RawPosition, controllerObj.RawRotation);
        NoteHandFeed(side, "controller inputs (synthesized)");
    }

    // controller-built skeleton always counts as held. camera skeleton only with the wrist at the handle cos
    // controllers left on a table keep tracking
    // hand interaction profile = controller pose comes off the hand. two distances so a wrist at the edge doesnt flap
    // -xlinka
    private const float HandTakesControllerAt = 0.24f;
    private const float HandLeavesControllerAt = 0.32f;
    private readonly bool[] _handOnController = new bool[2];

    private bool ControllerIsInHand(Chirality side, XRHandTracker tracker, TrackedObject controllerObj)
    {
        int index = side == Chirality.Left ? 0 : 1;
        var controller = side == Chirality.Left ? _inputInterface.LeftController : _inputInterface.RightController;
        if (controller?.TriggerIsPinch == true)
        {
            _handOnController[index] = false;
            return false;
        }
        if (tracker.HandTrackingSource == XRHandTracker.HandTrackingSourceEnum.Controller)
        {
            _handOnController[index] = true;
            return true;
        }
        float distance = float3.Distance(_jointSamples[(int)HandJoint.Wrist].Position, controllerObj.RawPosition);
        _handOnController[index] = distance < (_handOnController[index] ? HandLeavesControllerAt : HandTakesControllerAt);
        return _handOnController[index];
    }

    private const float TriggerPressedFloor = 0.03f;

    private bool ControlsPressed(Chirality side)
    {
        var c = side == Chirality.Left ? _inputInterface.LeftController : _inputInterface.RightController;
        return c != null && (c.TriggerValue > TriggerPressedFloor || c.GripPressed || c.PrimaryButtonPressed
            || c.SecondaryButtonPressed || c.MenuButtonPressed || c.ThumbstickPressed || c.TouchpadPressed
            || c.FaceLeftPressed || c.FaceUpPressed || c.ShoulderPressed);
    }

    // all 26 joints into the sample buffer, rotated back from godots humanoid bone frames to the OpenXR ones the
    // device expects
    // false when the runtime has no usable root joint this frame
    private bool ReadSkeleton(XRHandTracker tracker)
    {
        for (int j = 0; j < _jointSamples.Length; j++)
        {
            var joint = (XRHandTracker.HandJoint)j;
            var flags = tracker.GetHandJointFlags(joint);
            var transform = tracker.GetHandJointTransform(joint);
            var origin = transform.Origin;
            var quat = transform.Basis.GetRotationQuaternion();

            ref var sample = ref _jointSamples[j];
            sample.Position = new float3(origin.X, origin.Y, origin.Z);
            sample.Rotation = HandJointConventions.FromGodotHumanoidFrame(new floatQ(quat.X, quat.Y, quat.Z, quat.W));
            sample.Radius = tracker.GetHandJointRadius(joint);
            sample.PositionValid = (flags & XRHandTracker.HandJointFlags.PositionValid) != 0;
            sample.OrientationValid = (flags & XRHandTracker.HandJointFlags.OrientationValid) != 0;
            sample.PositionTracked = (flags & XRHandTracker.HandJointFlags.PositionTracked) != 0;
            sample.OrientationTracked = (flags & XRHandTracker.HandJointFlags.OrientationTracked) != 0;
        }

        ref readonly var palm = ref _jointSamples[(int)HandJoint.Palm];
        ref readonly var wrist = ref _jointSamples[(int)HandJoint.Wrist];
        return palm.PositionValid && palm.OrientationValid && wrist.PositionValid && wrist.OrientationValid;
    }

    private void StandInForController(TrackedObject? controllerObj, TrackedObject? handObj, float3 position, floatQ rotation)
    {
        var space = _inputInterface?.GlobalTrackingSpace!;
        if (controllerObj != null)
        {
            controllerObj.RawPosition = position;
            controllerObj.RawRotation = rotation;
            controllerObj.IsTracking = true;
            controllerObj.IsDeviceActive = true;
            controllerObj.TrackingSpace = space;
        }
        if (handObj != null)
        {
            handObj.RawPosition = position;
            handObj.RawRotation = rotation;
            handObj.IsTracking = true;
            handObj.IsDeviceActive = true;
            handObj.TrackingSpace = space;
        }
    }

    private ControllerHandInputs ReadControllerHandInputs(Chirality side)
    {
        bool left = side == Chirality.Left;
        var vrController = left ? _inputInterface?.LeftController : _inputInterface?.RightController;
        var xrController = left ? _leftController : _rightController;

        var inputs = new ControllerHandInputs();
        if (vrController != null)
        {
            inputs.Trigger = vrController.TriggerValue;
            inputs.Grip = MathF.Max(vrController.GripValue, vrController.GripForce);
            inputs.StickX = vrController.ThumbstickPosition.X;
            inputs.ThumbTouched = vrController.ThumbstickTouched || vrController.TouchpadTouched;
        }

        if (xrController != null && GodotObject.IsInstanceValid(xrController))
        {
            inputs.TriggerTouched = ReadBoolAction(xrController, "trigger_touch");
            inputs.ThumbTouched = inputs.ThumbTouched
                || ReadBoolAction(xrController, "ax_touch")
                || ReadBoolAction(xrController, "by_touch")
                || ReadBoolAction(xrController, "face_left_touch")
                || ReadBoolAction(xrController, "face_up_touch")
                || ReadBoolAction(xrController, "primary_touch")
                || ReadBoolAction(xrController, "secondary_touch");
        }

        if (inputs.ThumbTouched)
            _thumbSensed[left ? 0 : 1] = true;
        inputs.SensesThumb = _thumbSensed[left ? 0 : 1];
        return inputs;
    }

    private readonly bool[] _thumbSensed = new bool[2];

    private void NoteHandFeed(Chirality side, string feed)
    {
        ref string logged = ref (side == Chirality.Left ? ref _leftFeedLogged : ref _rightFeedLogged);
        if (logged == feed)
            return;
        logged = feed;
        LumoraLogger.Debug($"GodotVRDriver: {side} hand fingers fed by {feed}");
    }

    private static float ReadFloatAction(XRController3D controller, string action)
    {
        if (controller == null || !GodotObject.IsInstanceValid(controller))
            return 0f;

        float value = controller.GetFloat(action);
        return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
    }

    // GetInput, NOT Get. Get() is GodotObject's PROPERTY lookup and XRController3D has no property called "ax_button"
    // so it reads Nil while GetFloat works
    // thats how grip, trigger and stick work and no face or menu button ever does. godot naming at its fucking finest
    // -xlinka
    private static bool ReadBoolAction(XRController3D controller, string action)
    {
        if (controller == null || !GodotObject.IsInstanceValid(controller))
            return false;

        Variant value = controller.GetInput(action);
        return value.VariantType switch
        {
            Variant.Type.Bool => value.AsBool(),
            Variant.Type.Float => value.AsSingle() > 0.5f,
            Variant.Type.Int => value.AsInt32() > 0,
            _ => controller.GetFloat(action) > 0.5f
        };
    }

    // XR server poses update before callbacks, camera/controller nodes can be a frame stale - xlinka
    // raw poses stay in real metres, remove world scale from HMD/node transforms to avoid scaling twice - xlinka
    private static float WorldScale()
    {
        double scale = XRServer.WorldScale;
        return scale > 1e-6 && double.IsFinite(scale) ? (float)scale : 1f;
    }

    private string _headsetName = string.Empty;
    private string _headsetRuntime = string.Empty;

    // asked once the runtime is up and kept, the answer does not change while it runs
    private void NameHeadset()
    {
        var head = _inputInterface.HeadDevice;
        if (head == null)
            return;
        if (_headsetName.Length == 0)
        {
            _headsetName = VRSystemName;
            _headsetRuntime = RuntimeName;
        }
        if (!ReferenceEquals(head.DeviceName, _headsetName))
            head.DeviceName = _headsetName;
        if (!ReferenceEquals(head.RuntimeName, _headsetRuntime))
            head.RuntimeName = _headsetRuntime;
    }

    private void UpdateHeadTracking()
    {
        if (_headTrackedObject == null)
            return;

        bool isTracking = false;
        float3 position = new float3(0, 1.7f, 0);
        floatQ rotation = floatQ.Identity;

        if (IsVRActive)
        {
            Transform3D headTransform = XRServer.GetHmdTransform();

            if (headTransform != Transform3D.Identity)
            {
                var pos = headTransform.Origin / WorldScale();
                position = new float3(pos.X, pos.Y, pos.Z);

                var quat = headTransform.Basis.GetRotationQuaternion();
                rotation = new floatQ(quat.X, quat.Y, quat.Z, quat.W);
                isTracking = true;
            }
            // fall back to the camera node, playspace-relative, same space
            else if (_xrCamera != null && GodotObject.IsInstanceValid(_xrCamera))
            {
                var pos = _xrCamera.Position / WorldScale();
                var quat = _xrCamera.Quaternion;

                position = new float3(pos.X, pos.Y, pos.Z);
                rotation = new floatQ(quat.X, quat.Y, quat.Z, quat.W);
                isTracking = true;
            }
        }

        _headTrackedObject.RawPosition = position;
        _headTrackedObject.RawRotation = rotation;
        _headTrackedObject.IsTracking = isTracking;
        _headTrackedObject.IsDeviceActive = isTracking;
        _headTrackedObject.TrackingSpace = _inputInterface?.GlobalTrackingSpace!;
    }

    // XRController3D node transform is only a fallback, can be a frame stale, see UpdateHeadTracking
    private void UpdateControllerTracking(TrackedObject controllerObj, TrackedObject handObj, Chirality side)
    {
        if (controllerObj == null)
            return;

        bool isTracking = false;
        float3 position = float3.Zero;
        floatQ rotation = floatQ.Identity;

        var xrController = side == Chirality.Left ? _leftController : _rightController;

        if (IsVRActive)
        {
            // godot 4 tracker names. /user/hand/left is an OpenXR action path not a tracker name and never resolves,
            // ffs
            var trackerName = new StringName(side == Chirality.Left ? "left_hand" : "right_hand");
            if (XRServer.GetTracker(trackerName) is XRPositionalTracker positionalTracker)
            {
                // query the same pose the controller node renders with so the hand offset doesn't shift, then fall
                // through grip/aim/default
                XRPose? pose = null;
                if (xrController != null && GodotObject.IsInstanceValid(xrController) && !xrController.Pose.IsEmpty)
                    pose = positionalTracker.GetPose(xrController.Pose);
                if (pose == null || !pose.HasTrackingData)
                    pose = positionalTracker.GetPose(new StringName("grip"));
                if (pose == null || !pose.HasTrackingData)
                    pose = positionalTracker.GetPose(new StringName("aim"));
                if (pose == null || !pose.HasTrackingData)
                    pose = positionalTracker.GetPose(new StringName("default"));

                if (pose != null && pose.HasTrackingData && pose.Transform != Transform3D.Identity)
                {
                    var transform = pose.Transform;
                    position = new float3(transform.Origin.X, transform.Origin.Y, transform.Origin.Z);

                    var quat = transform.Basis.GetRotationQuaternion();
                    rotation = new floatQ(quat.X, quat.Y, quat.Z, quat.W);
                    isTracking = true;
                }
            }
        }

        // fall back to the controller node transform, playspace-relative
        if (!isTracking && xrController != null && GodotObject.IsInstanceValid(xrController) && xrController.GetIsActive())
        {
            var pos = xrController.Position / WorldScale();
            var quat = xrController.Quaternion;

            position = new float3(pos.X, pos.Y, pos.Z);
            rotation = new floatQ(quat.X, quat.Y, quat.Z, quat.W);
            isTracking = true;
        }

        controllerObj.RawPosition = position;
        controllerObj.RawRotation = rotation;
        controllerObj.IsTracking = isTracking;
        controllerObj.IsDeviceActive = isTracking;
        controllerObj.TrackingSpace = _inputInterface?.GlobalTrackingSpace!;

        // hands take the controller pose here, no separate hand-tracking source
        if (handObj != null)
        {
            handObj.RawPosition = position;
            handObj.RawRotation = rotation;
            handObj.IsTracking = isTracking;
            handObj.IsDeviceActive = isTracking;
            handObj.TrackingSpace = _inputInterface?.GlobalTrackingSpace!;
        }
    }

    // legacy compatibility with old IVRDriver interface
    public void UpdateVRDevices(VRController leftController, VRController rightController, HeadDevice headDevice)
    {
        if (!IsVRActive)
        {
            ClearLegacyDevice(headDevice);
            OpenXREyeGaze.Release(headDevice);
            ClearLegacyDevice(leftController);
            ClearLegacyDevice(rightController);
            ClearTrackingState();
            return;
        }

        UpdateHeadDevice(headDevice);
        UpdateController(leftController, Chirality.Left);
        UpdateController(rightController, Chirality.Right);
    }

    private void ClearTrackingState()
    {
        _dashboardState.Reset();
        ClearTrackedObject(_headTrackedObject);
        ClearTrackedObject(_leftControllerTrackedObject);
        ClearTrackedObject(_rightControllerTrackedObject);
        ClearTrackedObject(_leftHandTrackedObject);
        ClearTrackedObject(_rightHandTrackedObject);

        _leftHand?.SetTracking(false);
        _rightHand?.SetTracking(false);
        _leftFeedLogged = string.Empty;
        _rightFeedLogged = string.Empty;

        if (_trackerDevices.Count > 0)
        {
            foreach (var device in _trackerDevices.Values)
                device.SetOffline();
        }
    }

    private static void ClearTrackedObject(TrackedObject tracked)
    {
        if (tracked == null)
            return;

        tracked.RawPosition = float3.Zero;
        tracked.RawRotation = floatQ.Identity;
        tracked.IsTracking = false;
        tracked.IsDeviceActive = false;
        tracked.TrackingSpace = null!;
    }

    private static void ClearLegacyDevice(HeadDevice headDevice)
    {
        if (headDevice == null)
            return;

        headDevice.Position = Vector3.Zero;
        headDevice.Rotation = Quaternion.Identity;
        headDevice.IsTracked = false;
        headDevice.IsWorn = false;
        headDevice.TrackingConfidence = 0f;
        headDevice.IsDeviceActive = false;
    }

    private static void ClearLegacyDevice(VRController controller)
    {
        if (controller == null)
            return;

        controller.Position = Vector3.Zero;
        controller.Rotation = Quaternion.Identity;
        controller.IsTracked = false;
        controller.IsDeviceActive = false;
        controller.ThumbstickPosition = Vector2.Zero;
        controller.TriggerValue = 0f;
        controller.TriggerClick = false;
        controller.GripValue = 0f;
        controller.GripForce = 0f;
        controller.PrimaryButtonPressed = false;
        controller.SecondaryButtonPressed = false;
        controller.MenuButtonPressed = false;
        controller.ThumbstickPressed = false;
        controller.ThumbstickTouched = false;
        controller.TouchpadPosition = Vector2.Zero;
        controller.TouchpadPressed = false;
        controller.TouchpadTouched = false;
        controller.TriggerTouched = false;
        controller.PrimaryButtonTouched = false;
        controller.SecondaryButtonTouched = false;
        controller.FaceLeftPressed = false;
        controller.FaceUpPressed = false;
        controller.ShoulderPressed = false;
        controller.FaceLeftTouched = false;
        controller.FaceUpTouched = false;
        controller.ShoulderTouched = false;
        controller.ResetLatches();
    }

    private void UpdateHeadDevice(HeadDevice headDevice)
    {
        if (headDevice == null)
            return;

        if (_headTrackedObject != null)
        {
            headDevice.Position = new Vector3(_headTrackedObject.RawPosition.x, _headTrackedObject.RawPosition.y, _headTrackedObject.RawPosition.z);
            headDevice.Rotation = new Quaternion(_headTrackedObject.RawRotation.x, _headTrackedObject.RawRotation.y, _headTrackedObject.RawRotation.z, _headTrackedObject.RawRotation.w);
            headDevice.IsTracked = _headTrackedObject.IsTracking;
            headDevice.IsWorn = _headTrackedObject.IsTracking;
            headDevice.TrackingConfidence = _headTrackedObject.IsTracking ? 1.0f : 0f;
            headDevice.IsDeviceActive = _headTrackedObject.IsDeviceActive;
        }

        OpenXREyeGaze.Update(headDevice);
    }

    private void UpdateController(VRController controller, Chirality side)
    {
        if (controller == null)
            return;

        var trackedObj = side == Chirality.Left ? _leftControllerTrackedObject : _rightControllerTrackedObject;
        if (trackedObj != null)
        {
            controller.Position = new Vector3(trackedObj.RawPosition.x, trackedObj.RawPosition.y, trackedObj.RawPosition.z);
            controller.Rotation = new Quaternion(trackedObj.RawRotation.x, trackedObj.RawRotation.y, trackedObj.RawRotation.z, trackedObj.RawRotation.w);
            controller.IsTracked = trackedObj.IsTracking;
            controller.IsDeviceActive = trackedObj.IsDeviceActive;
        }

        UpdateControllerInputs(controller);
    }

    private void UpdateControllerInputs(VRController controller)
    {
        var xrController = controller.Side == VRControllerSide.Left ? _leftController : _rightController;
        string profile = controller.Side == VRControllerSide.Left ? LeftInteractionProfile : RightInteractionProfile;
        ref string previousProfile = ref (controller.Side == VRControllerSide.Left ? ref _leftInputProfile : ref _rightInputProfile);
        if (previousProfile != profile)
        {
            previousProfile = profile;
            controller.Profile = profile;
            controller.Battery = BatteryState.Unknown;
            LumoraLogger.Log($"GodotVRDriver: {controller.Side} controller profile='{profile}'");
            // controllers can be swapped without restarting SteamVR, an Index force sensor seen earlier must not stop
            // a Frame's plain squeeze from grabbing
            if (controller.Side == VRControllerSide.Left) { _leftGripForceSeen = false; _leftTriggerClickSeen = false; }
            else { _rightGripForceSeen = false; _rightTriggerClickSeen = false; }
            _thumbSensed[controller.Side == VRControllerSide.Left ? 0 : 1] = false;
            controller.ResetLatches();
            (controller.Side == VRControllerSide.Left ? _leftHand : _rightHand)?.ForgetHeldWrist();
            controller.DeviceName = profile.Contains("frame_controller_valve") ? "Steam Frame Controller"
                : GetTrackerDescription(controller.Side == VRControllerSide.Left ? "left_hand" : "right_hand");
        }

        global::Godot.Vector2 thumbstick = global::Godot.Vector2.Zero;
        global::Godot.Vector2 touchpad = global::Godot.Vector2.Zero;
        float trigger = 0f;
        bool triggerClick = false;
        float grip = 0f;
        float gripForce = 0f;
        bool primaryButton = false;
        bool secondaryButton = false;
        bool menuPressed = false;
        bool stickPressed = false;
        bool stickTouched = false;
        bool padPressed = false;
        bool padTouched = false;
        bool triggerTouched = false;
        bool primaryTouched = false;
        bool secondaryTouched = false;
        bool faceLeft = false, faceUp = false, shoulder = false;
        bool faceLeftTouch = false, faceUpTouch = false, shoulderTouch = false;

        // method 1: XRController3D, needs action map bindings
        if (xrController != null && GodotObject.IsInstanceValid(xrController))
        {
            thumbstick = xrController.GetVector2("primary");
            touchpad = xrController.GetVector2("secondary");
            trigger = xrController.GetFloat("trigger");
            triggerClick = ReadBoolAction(xrController, "trigger_click");
            grip = xrController.GetFloat("grip");
            // force sensor, where the profile binds one. stays at zero on a relaxed hold while the squeeze value
            // doesn't, so the press comes off it -xlinka
            gripForce = ReadFloatAction(xrController, "grip_force");

            primaryButton = ReadBoolAction(xrController, "ax_button");
            secondaryButton = ReadBoolAction(xrController, "by_button");
            menuPressed = ReadBoolAction(xrController, "menu_button");
            stickPressed = ReadBoolAction(xrController, "primary_click");
            stickTouched = ReadBoolAction(xrController, "primary_touch");
            padPressed = ReadBoolAction(xrController, "secondary_click");
            padTouched = ReadBoolAction(xrController, "secondary_touch");
            triggerTouched = ReadBoolAction(xrController, "trigger_touch");
            primaryTouched = ReadBoolAction(xrController, "ax_touch");
            secondaryTouched = ReadBoolAction(xrController, "by_touch");
            faceLeft = ReadBoolAction(xrController, "face_left_button");
            faceUp = ReadBoolAction(xrController, "face_up_button");
            shoulder = ReadBoolAction(xrController, "shoulder_button");
            faceLeftTouch = ReadBoolAction(xrController, "face_left_touch");
            faceUpTouch = ReadBoolAction(xrController, "face_up_touch");
            shoulderTouch = ReadBoolAction(xrController, "shoulder_touch");
        }

        // an idle XR stick is valid input. joypad indices have nothing to do with XR hands, Steam Input can expose a
        // Frame as ONE gamepad
        // and copying that pad into a hand gives phantom presses, ffs. flat gamepad input belongs to
        // GodotGamepadDriver

        ref bool forceSeen = ref (controller.Side == VRControllerSide.Left ? ref _leftGripForceSeen : ref _rightGripForceSeen);
        if (gripForce > GripForcePresenceFloor)
            forceSeen = true;
        ref bool clickSeen = ref (controller.Side == VRControllerSide.Left ? ref _leftTriggerClickSeen : ref _rightTriggerClickSeen);
        if (triggerClick)
            clickSeen = true;

        controller.ThumbstickPosition = new Vector2(thumbstick.X, thumbstick.Y);
        controller.TouchpadPosition = new Vector2(touchpad.X, touchpad.Y);
        // raw values only. press edges are latched once a frame on the controller since this runs twice a frame, once
        // per interface the driver is registered on -xlinka
        controller.TriggerValue = trigger;
        controller.TriggerClick = triggerClick;
        controller.HasTriggerClick = clickSeen && ProfileHasTriggerClick(profile);
        controller.TriggerIsPinch = ProfileIsHandTracking(profile);
        controller.GripValue = grip;
        controller.GripForce = gripForce;
        controller.HasGripForce = forceSeen || ProfileHasGripForce(profile);
        controller.HasFaceButtons = ProfileHasFaceButtons(profile);
        controller.HasSparePad = ProfileHasSparePad(profile);
        controller.PrimaryButtonPressed = primaryButton;
        controller.SecondaryButtonPressed = secondaryButton;
        controller.MenuButtonPressed = menuPressed;
        controller.ThumbstickPressed = stickPressed;
        controller.ThumbstickTouched = stickTouched;
        controller.TouchpadPressed = padPressed;
        controller.TouchpadTouched = padTouched;
        controller.TriggerTouched = triggerTouched;
        controller.PrimaryButtonTouched = primaryTouched;
        controller.SecondaryButtonTouched = secondaryTouched;
        controller.FaceLeftPressed = faceLeft;
        controller.FaceUpPressed = faceUp;
        controller.ShoulderPressed = shoulder;
        controller.FaceLeftTouched = faceLeftTouch;
        controller.FaceUpTouched = faceUpTouch;
        controller.ShoulderTouched = shoulderTouch;

        NoteFirstPress(controller.Side, "primary", primaryButton);
        NoteFirstPress(controller.Side, "secondary", secondaryButton);
        NoteFirstPress(controller.Side, "menu", menuPressed);
        NoteFirstPress(controller.Side, "trigger", trigger > 0.5f);
        NoteFirstPress(controller.Side, "triggerclick", triggerClick);
        NoteFirstPress(controller.Side, "grip", controller.GripPressed);
        NoteFirstPress(controller.Side, "gripforce", gripForce > GripForcePresenceFloor);
        NoteFirstPress(controller.Side, "stick", thumbstick.LengthSquared() > 0.25f);
        NoteFirstPress(controller.Side, "stickclick", stickPressed);
        NoteFirstPress(controller.Side, "padclick", padPressed);

        DrainHaptics(controller, xrController);
    }

    private readonly HashSet<string> _seenPresses = new();

    // one reading above this = sensor present whatever the profile string says, press stays on force from then on
    private const float GripForcePresenceFloor = 0.05f;
    private bool _leftGripForceSeen;
    private bool _rightGripForceSeen;

    // a profile's trigger click only counts once one has come through, so a runtime that binds it and never sends it
    // still gets the deep level off the value
    private bool _leftTriggerClickSeen;
    private bool _rightTriggerClickSeen;
    private string _leftInputProfile = string.Empty;
    private string _rightInputProfile = string.Empty;

    private void NoteFirstPress(VRControllerSide side, string control, bool pressed)
    {
        if (!pressed || !LumoraLogger.EnableDebug)
            return;
        if (_seenPresses.Add($"{side}/{control}"))
            LumoraLogger.Debug($"GodotVRDriver: first '{control}' press on the {side} controller");
    }

    private static void DrainHaptics(VRController controller, XRController3D? xrController)
    {
        var (amplitude, duration, frequency) = controller.GetPendingHaptic();
        if (amplitude <= 0f || duration <= 0f)
            return;

        if (xrController == null || !GodotObject.IsInstanceValid(xrController))
            return;

        xrController.TriggerHapticPulse(
            HapticActionName,
            frequency > 0f ? frequency : 0.0,
            global::System.Math.Clamp(amplitude, 0f, 1f),
            duration,
            0.0);
    }

    // standard OpenXR output action, the action map binds it on every profile
    private const string HapticActionName = "haptic";

    public void ShutdownVR()
    {
        if (_trackerSignalsConnected)
        {
            XRServer.TrackerAdded -= OnTrackerAdded;
            XRServer.TrackerRemoved -= OnTrackerRemoved;
            _trackerSignalsConnected = false;
        }

        foreach (var entry in _trackerCandidates.Values)
            DetachCandidate(entry);
        _trackerCandidates.Clear();
        _liveTrackers.Clear();

        _modeActive = false;
        ClearTrackingState();
        _xrInterface = null!;
        LumoraLogger.Debug("GodotVRDriver: VR shutdown");
    }
}

