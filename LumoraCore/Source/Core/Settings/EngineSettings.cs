// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Media;

namespace Lumora.Core;

public static class EngineSettings
{
    public static event Action? Changed;

    private static bool _dirty;
    private static bool _loaded;
    private static int _changeBatchDepth;
    private static bool _changeBatchPending;

    // INPUT

    private static float _mouseSensitivity = 1f;
    public static float MouseSensitivity
    {
        get => _mouseSensitivity;
        set => SetValue(ref _mouseSensitivity, SettingsCatalog.MouseSensitivity.Clamp(value));
    }

    private static float _mouseSmoothing;
    public static float MouseSmoothing
    {
        get => _mouseSmoothing;
        set => SetValue(ref _mouseSmoothing, SettingsCatalog.MouseSmoothing.Clamp(value));
    }

    // gamepad look stick speed on a screen, multiplier on the stock StickLook pace
    private static float _stickLookSpeed = 1f;
    public static float StickLookSpeed
    {
        get => _stickLookSpeed;
        set => SetValue(ref _stickLookSpeed, SettingsCatalog.StickLookSpeed.Clamp(value));
    }

    private static bool _invertStickLook;
    public static bool InvertStickLook
    {
        get => _invertStickLook;
        set => SetValue(ref _invertStickLook, value);
    }

    // VR laser aim smoothing, 0 = raw controller ray. read live by the laser
    private static float _laserSmoothing = 0.5f;
    public static float LaserSmoothing
    {
        get => _laserSmoothing;
        set => SetValue(ref _laserSmoothing, SettingsCatalog.LaserSmoothing.Clamp(value));
    }

    // how much this machine steadies the tracked poses it solves bodies from, per part, 0 for the raw pose
    // machine-local and tied to its trackers so it stays off the account. hips and feet keep their existing steadying -xlinka
    private static float _trackerSmoothingHands;
    public static float TrackerSmoothingHands
    {
        get => _trackerSmoothingHands;
        set => SetValue(ref _trackerSmoothingHands, SettingsCatalog.TrackerSmoothing.Clamp(value));
    }

    private static float _trackerSmoothingHips = 0.2f;
    public static float TrackerSmoothingHips
    {
        get => _trackerSmoothingHips;
        set => SetValue(ref _trackerSmoothingHips, SettingsCatalog.TrackerSmoothing.Clamp(value));
    }

    private static float _trackerSmoothingFeet = 0.2f;
    public static float TrackerSmoothingFeet
    {
        get => _trackerSmoothingFeet;
        set => SetValue(ref _trackerSmoothingFeet, SettingsCatalog.TrackerSmoothing.Clamp(value));
    }

    // chest, elbows and knees
    private static float _trackerSmoothingOther;
    public static float TrackerSmoothingOther
    {
        get => _trackerSmoothingOther;
        set => SetValue(ref _trackerSmoothingOther, SettingsCatalog.TrackerSmoothing.Clamp(value));
    }

    // scales all controller vibration, 0 = off
    private static float _hapticsStrength = 1f;
    public static float HapticsStrength
    {
        get => _hapticsStrength;
        set => SetValue(ref _hapticsStrength, SettingsCatalog.HapticsStrength.Clamp(value));
    }

    // how far a grip closes before it grabs, squeeze force on a force sensing grip and the pull everywhere else -xlinka
    private static float _gripPressure = Input.VRController.GripPressThreshold;
    public static float GripPressure
    {
        get => _gripPressure;
        set => SetValue(ref _gripPressure, SettingsCatalog.GripPressure.Clamp(value));
    }

    // hand calibration offset, metres and degrees. read live by the hand socket and the OffsetMiddleMan.
    // machine-local like tracker smoothing (not in AccountKeys): tied to this headset/controllers -lillypk
    private static bool _handOffsetOn;
    public static bool HandOffsetOn
    {
        get => _handOffsetOn;
        set => SetValue(ref _handOffsetOn, value);
    }

    private static float _handOffsetPosX, _handOffsetPosY, _handOffsetPosZ;
    public static float HandOffsetPosX
    {
        get => _handOffsetPosX;
        set => SetValue(ref _handOffsetPosX, SettingsCatalog.HandOffsetPosition.Clamp(value));
    }

    public static float HandOffsetPosY
    {
        get => _handOffsetPosY;
        set => SetValue(ref _handOffsetPosY, SettingsCatalog.HandOffsetPosition.Clamp(value));
    }

    public static float HandOffsetPosZ
    {
        get => _handOffsetPosZ;
        set => SetValue(ref _handOffsetPosZ, SettingsCatalog.HandOffsetPosition.Clamp(value));
    }

    private static float _handOffsetPitch, _handOffsetYaw, _handOffsetRoll;
    public static float HandOffsetPitch
    {
        get => _handOffsetPitch;
        set => SetValue(ref _handOffsetPitch, SettingsCatalog.HandOffsetRotation.Clamp(value));
    }

    public static float HandOffsetYaw
    {
        get => _handOffsetYaw;
        set => SetValue(ref _handOffsetYaw, SettingsCatalog.HandOffsetRotation.Clamp(value));
    }

    public static float HandOffsetRoll
    {
        get => _handOffsetRoll;
        set => SetValue(ref _handOffsetRoll, SettingsCatalog.HandOffsetRotation.Clamp(value));
    }

    // laser calibration offset on top of the hand offset, applied at the beam anchor only -lillypk
    private static bool _laserOffsetOn;
    public static bool LaserOffsetOn
    {
        get => _laserOffsetOn;
        set => SetValue(ref _laserOffsetOn, value);
    }

    private static float _laserOffsetPosX, _laserOffsetPosY, _laserOffsetPosZ;
    public static float LaserOffsetPosX
    {
        get => _laserOffsetPosX;
        set => SetValue(ref _laserOffsetPosX, SettingsCatalog.LaserOffsetPosition.Clamp(value));
    }

    public static float LaserOffsetPosY
    {
        get => _laserOffsetPosY;
        set => SetValue(ref _laserOffsetPosY, SettingsCatalog.LaserOffsetPosition.Clamp(value));
    }

    public static float LaserOffsetPosZ
    {
        get => _laserOffsetPosZ;
        set => SetValue(ref _laserOffsetPosZ, SettingsCatalog.LaserOffsetPosition.Clamp(value));
    }

    private static float _laserOffsetPitch, _laserOffsetYaw, _laserOffsetRoll;
    public static float LaserOffsetPitch
    {
        get => _laserOffsetPitch;
        set => SetValue(ref _laserOffsetPitch, SettingsCatalog.LaserOffsetRotation.Clamp(value));
    }

    public static float LaserOffsetYaw
    {
        get => _laserOffsetYaw;
        set => SetValue(ref _laserOffsetYaw, SettingsCatalog.LaserOffsetRotation.Clamp(value));
    }

    public static float LaserOffsetRoll
    {
        get => _laserOffsetRoll;
        set => SetValue(ref _laserOffsetRoll, SettingsCatalog.LaserOffsetRotation.Clamp(value));
    }

    // m/s, noclip module only
    private static float _noclipSpeed = 6f;
    public static float NoclipSpeed
    {
        get => _noclipSpeed;
        set => SetValue(ref _noclipSpeed, SettingsCatalog.NoclipSpeed.Clamp(value));
    }

    private static string _preferredLocomotion = string.Empty;
    public static string PreferredLocomotion
    {
        get => _preferredLocomotion;
        set => SetValue(ref _preferredLocomotion, value ?? string.Empty);
    }

    // PHOTOS

    public static readonly (int Width, int Height)[] PhotoSizes = { (1920, 1080), (2560, 1440), (3840, 2160) };
    private static int _photoSize;
    public static int PhotoSize
    {
        get => _photoSize;
        set => SetValue(ref _photoSize, System.Math.Clamp(value, 0, PhotoSizes.Length - 1));
    }

    private static Assets.ImageEncoding _photoEncoding = Assets.ImageEncoding.Webp;
    public static Assets.ImageEncoding PhotoEncoding
    {
        get => _photoEncoding;
        set => SetEnum(ref _photoEncoding, value);
    }

    private static float _photoTimerSeconds = 5f;
    public static float PhotoTimerSeconds
    {
        get => _photoTimerSeconds;
        set => SetValue(ref _photoTimerSeconds, SettingsCatalog.PhotoTimerSeconds.Clamp(value));
    }

    // left hand L gesture opens a viewfinder
    private static bool _handFrame = true;
    public static bool HandFrame
    {
        get => _handFrame;
        set => SetValue(ref _handFrame, value);
    }

    // every photo also lands in the inventory's Photos folder
    private static bool _photosToInventory = true;
    public static bool PhotosToInventory
    {
        get => _photosToInventory;
        set => SetValue(ref _photosToInventory, value);
    }

    private static bool _showCapture = true;
    public static bool ShowCapture
    {
        get => _showCapture;
        set => SetValue(ref _showCapture, value);
    }

    private static Input.Chirality _primaryHand = Input.Chirality.Right;
    public static Input.Chirality PrimaryHand
    {
        get => _primaryHand;
        set => SetEnum(ref _primaryHand, value == Input.Chirality.Left ? Input.Chirality.Left : Input.Chirality.Right);
    }

    // AVATAR

    // calibrated standing eye height in metres. drives avatar auto-rescale, AvatarIK reads InputInterface.UserHeight
    // which is kept in sync with this -xlinka
    private static float _userHeight = 1.75f;
    public static float UserHeight
    {
        get => _userHeight;
        set => SetValue(ref _userHeight, SettingsCatalog.UserHeight.Clamp(value));
    }

    // first-run height question answered or skipped. follows the account so a second computer doesn't ask again
    private static bool _heightAsked;
    public static bool HeightAsked
    {
        get => _heightAsked;
        set => SetValue(ref _heightAsked, value);
    }

    // SeatedHeadHeight = metres over the play-space floor when turned on, 0 until measured
    // both per machine not per account, chair and floor calibration belong to this rig
    private static bool _seatedMode;
    public static bool SeatedMode
    {
        get => _seatedMode;
        set => SetValue(ref _seatedMode, value);
    }

    private static float _seatedHeadHeight;
    public static float SeatedHeadHeight
    {
        get => _seatedHeadHeight;
        set => SetValue(ref _seatedHeadHeight, SettingsCatalog.SeatedHeadHeight.Clamp(value));
    }

    // max arm stretch past its own length to keep the hand on the controller, for short-armed avatars
    private static float _armReach = 1.08f;
    public static float ArmReach
    {
        get => _armReach;
        set => SetValue(ref _armReach, SettingsCatalog.ArmReach.Clamp(value));
    }

    // degrees the arms hang out from the body and tracked elbows swing out, for wide or round avatars
    private static float _handSpacing;
    public static float HandSpacing
    {
        get => _handSpacing;
        set => SetValue(ref _handSpacing, SettingsCatalog.HandSpacing.Clamp(value));
    }

    private static bool _avatarArrival = true;
    public static bool AvatarArrival
    {
        get => _avatarArrival;
        set => SetValue(ref _avatarArrival, value);
    }

    // FACE TRACKING
    // one switch per driver, each read every frame so a flip from this page or the account applies next frame
    // off until seen or asked, these open a port or start a runtime that can ask for admin rights
    private static bool _babbleTracking = false;
    public static bool BabbleTracking
    {
        get => _babbleTracking;
        set => SetValue(ref _babbleTracking, value);
    }

    // machine-local, a port is only free or taken on its own machine
    private static int _babblePort = SettingsCatalog.DefaultBabblePort;
    public static int BabblePort
    {
        get => _babblePort;
        set => SetValue(ref _babblePort, SettingsCatalog.BabblePort.ClampInt(value));
    }

    private static bool _steamLinkFace = false;
    public static bool SteamLinkFace
    {
        get => _steamLinkFace;
        set => SetValue(ref _steamLinkFace, value);
    }

    // headset eye tracker through OpenXR, on by default
    private static bool _headsetEyeTracking = true;
    public static bool HeadsetEyeTracking
    {
        get => _headsetEyeTracking;
        set => SetValue(ref _headsetEyeTracking, value);
    }

    // only reads what the Virtual Desktop Streamer shares, so on by default
    private static bool _virtualDesktopFace = true;
    public static bool VirtualDesktopFace
    {
        get => _virtualDesktopFace;
        set => SetValue(ref _virtualDesktopFace, value);
    }

    // machine-local like the Babble port
    private static int _steamLinkPort = SettingsCatalog.DefaultSteamLinkPort;
    public static int SteamLinkPort
    {
        get => _steamLinkPort;
        set => SetValue(ref _steamLinkPort, SettingsCatalog.SteamLinkPort.ClampInt(value));
    }

    private static bool _vrcFaceTracking = false;
    public static bool VrcFaceTracking
    {
        get => _vrcFaceTracking;
        set => SetValue(ref _vrcFaceTracking, value);
    }

    private static int _vrcFaceTrackingPort = SettingsCatalog.DefaultVrcFaceTrackingPort;
    public static int VrcFaceTrackingPort
    {
        get => _vrcFaceTrackingPort;
        set => SetValue(ref _vrcFaceTrackingPort, SettingsCatalog.VrcFaceTrackingPort.ClampInt(value));
    }

    public enum PimaxEyeSource
    {
        Off,
        PimaxPlay,
        DreamAirTracking,
    }

    private static PimaxEyeSource _pimaxEyes;
    public static PimaxEyeSource PimaxEyes
    {
        get => _pimaxEyes;
        set => SetEnum(ref _pimaxEyes, Enum.IsDefined(value) ? value : PimaxEyeSource.Off);
    }

    // zero follows the selected sender's default port
    private static int _pimaxEyePort;
    public static int PimaxEyePort
    {
        get => _pimaxEyePort;
        set => SetValue(ref _pimaxEyePort, value == 0 ? 0 : SettingsCatalog.PimaxEyePort.ClampInt(value));
    }

    private static bool _slimeVrTrackingEnabled;
    public static bool SlimeVrTrackingEnabled
    {
        get => _slimeVrTrackingEnabled;
        set => SetValue(ref _slimeVrTrackingEnabled, value);
    }

    private static string _slimeVrServerAddress = SettingsCatalog.DefaultSlimeVrServerAddress;
    public static string SlimeVrServerAddress
    {
        get => _slimeVrServerAddress;
        set => SetValue(ref _slimeVrServerAddress, (value ?? string.Empty).Trim());
    }

    private static int _slimeVrListenPort = SettingsCatalog.DefaultSlimeVrListenPort;
    public static int SlimeVrListenPort
    {
        get => _slimeVrListenPort;
        set => SetValue(ref _slimeVrListenPort, SettingsCatalog.SlimeVrPort.ClampInt(value));
    }

    private static int _slimeVrServerPort = SettingsCatalog.DefaultSlimeVrServerPort;
    public static int SlimeVrServerPort
    {
        get => _slimeVrServerPort;
        set => SetValue(ref _slimeVrServerPort, SettingsCatalog.SlimeVrPort.ClampInt(value));
    }

    private static bool _picoMotionTrackingEnabled;
    public static bool PicoMotionTrackingEnabled
    {
        get => _picoMotionTrackingEnabled;
        set => SetValue(ref _picoMotionTrackingEnabled, value);
    }

    private static bool _sranipalTracking = false;
    public static bool SRanipalTracking
    {
        get => _sranipalTracking;
        set => SetValue(ref _sranipalTracking, value);
    }

    // eye and lid follow speed, 1 = as the tracker sends. applied at the head device before sending, so other users
    // see the same speed
    private static float _eyeSpeed = 1f;
    public static float EyeSpeed
    {
        get => _eyeSpeed;
        set => SetValue(ref _eyeSpeed, SettingsCatalog.EyeSpeed.Clamp(value));
    }

    private static float _blinkSpeed = 1f;
    public static float BlinkSpeed
    {
        get => _blinkSpeed;
        set => SetValue(ref _blinkSpeed, SettingsCatalog.BlinkSpeed.Clamp(value));
    }

    // a tracker seen on this machine turns on by itself until the user has chosen. only a choice is stored, off stays
    // off and a machine without that tracker stays as it was
    // true when this turned it on -xlinka
    public static bool BabbleSeen() => TrackerSeen(ref _babbleTracking, KeyBabbleTracking);

    public static bool SteamLinkFaceSeen() => TrackerSeen(ref _steamLinkFace, KeySteamLinkFace);

    public static bool SRanipalSeen() => TrackerSeen(ref _sranipalTracking, KeySRanipalTracking);

    public static bool FaceTrackersUndecided
        => (!_babbleTracking && !Settings.HasValue(KeyBabbleTracking))
           || (!_sranipalTracking && !Settings.HasValue(KeySRanipalTracking));

    private static bool TrackerSeen(ref bool field, string key)
    {
        if (!_loaded || field || Settings.HasValue(key))
            return false;
        field = true;
        _stored[key] = Text(true);
        Changed?.Invoke();
        return true;
    }

    public enum NameplateVisibilityMode
    {
        ShowAll,
        HideAll,
        HideFriends,
        HideNonFriends,
    }

    private static NameplateVisibilityMode _nameplates = NameplateVisibilityMode.ShowAll;
    public static NameplateVisibilityMode Nameplates
    {
        get => _nameplates;
        set => SetEnum(ref _nameplates, Enum.IsDefined(value) ? value : NameplateVisibilityMode.ShowAll);
    }

    // the big dash or the quick menu. nobody who never picked gets moved off the big one - xlinka
    public enum InterfaceMode
    {
        Advanced,
        Simple,
    }

    private static InterfaceMode _uiMode = InterfaceMode.Advanced;
    public static InterfaceMode UiMode
    {
        get => _uiMode;
        set => SetEnum(ref _uiMode, Enum.IsDefined(value) ? value : InterfaceMode.Advanced);
    }

    // on from the first height question till a mode is picked, so a quit in between asks again next start - xlinka
    private static bool _uiModeDue;
    public static bool UiModeDue
    {
        get => _uiModeDue;
        set => SetValue(ref _uiModeDue, value);
    }

    // CHAT

    private static bool _showChatBubbles = true;
    public static bool ShowChatBubbles
    {
        get => _showChatBubbles;
        set => SetValue(ref _showChatBubbles, value);
    }

    // desktop shows the last few chat lines bottom left for a while after each new one. off = the box only shows while typing
    private static bool _showDesktopChat = true;
    public static bool ShowDesktopChat
    {
        get => _showDesktopChat;
        set => SetValue(ref _showDesktopChat, value);
    }

    // programs on this machine chat as you over OSC and hear your own lines. off till asked, it holds a port open
    private static bool _chatOsc = false;
    public static bool ChatOsc
    {
        get => _chatOsc;
        set => SetValue(ref _chatOsc, value);
    }

    // machine-local like the face tracker ports
    private static int _chatOscPort = SettingsCatalog.DefaultChatOscPort;
    public static int ChatOscPort
    {
        get => _chatOscPort;
        set => SetValue(ref _chatOscPort, SettingsCatalog.ChatOscPort.ClampInt(value));
    }

    private static int _chatOscReplyPort = SettingsCatalog.DefaultChatOscReplyPort;
    public static int ChatOscReplyPort
    {
        get => _chatOscReplyPort;
        set => SetValue(ref _chatOscReplyPort, SettingsCatalog.ChatOscPort.ClampInt(value));
    }

    // NOTIFICATIONS
    // corner notices beside messages and invites, one switch each for users joining or leaving your world and friends coming online

    private static bool _noticeJoins = true;
    public static bool NoticeJoins
    {
        get => _noticeJoins;
        set => SetValue(ref _noticeJoins, value);
    }

    private static bool _noticeLeaves = true;
    public static bool NoticeLeaves
    {
        get => _noticeLeaves;
        set => SetValue(ref _noticeLeaves, value);
    }

    private static bool _noticeFriendsOnline = true;
    public static bool NoticeFriendsOnline
    {
        get => _noticeFriendsOnline;
        set => SetValue(ref _noticeFriendsOnline, value);
    }

    // notices when a friend asks to be let in. off, friends arent even offered the ask (PresenceReporter) - xlinka
    private static bool _noticeJoinAsks = true;
    public static bool NoticeJoinAsks
    {
        get => _noticeJoinAsks;
        set => SetValue(ref _noticeJoinAsks, value);
    }

    // a short corner notice when the mute key flips the mic, a screen only -xlinka
    private static bool _noticeMute = true;
    public static bool NoticeMute
    {
        get => _noticeMute;
        set => SetValue(ref _noticeMute, value);
    }

    // shown once when a worn device drops to 15 percent, only for hardware that reports a level
    private static bool _noticeLowBattery = true;
    public static bool NoticeLowBattery
    {
        get => _noticeLowBattery;
        set => SetValue(ref _noticeLowBattery, value);
    }

    // a short chime as each kind of notice shows, on the UI volume -xlinka
    private static bool _noticeSoundMessages = true;
    public static bool NoticeSoundMessages
    {
        get => _noticeSoundMessages;
        set => SetValue(ref _noticeSoundMessages, value);
    }

    private static bool _noticeSoundInvites = true;
    public static bool NoticeSoundInvites
    {
        get => _noticeSoundInvites;
        set => SetValue(ref _noticeSoundInvites, value);
    }

    private static bool _noticeSoundJoins = true;
    public static bool NoticeSoundJoins
    {
        get => _noticeSoundJoins;
        set => SetValue(ref _noticeSoundJoins, value);
    }

    private static bool _noticeSoundOnline = true;
    public static bool NoticeSoundOnline
    {
        get => _noticeSoundOnline;
        set => SetValue(ref _noticeSoundOnline, value);
    }

    private static bool _noticeSoundMute = true;
    public static bool NoticeSoundMute
    {
        get => _noticeSoundMute;
        set => SetValue(ref _noticeSoundMute, value);
    }

    // the screen corner desktop notices stack in, a headset shows them in front of you instead
    public enum ScreenCorner
    {
        BottomRight,
        BottomLeft,
        TopRight,
        TopLeft,
    }

    private static ScreenCorner _noticeCorner = ScreenCorner.BottomRight;
    public static ScreenCorner NoticeCorner
    {
        get => _noticeCorner;
        set => SetEnum(ref _noticeCorner, SettingsCatalog.NoticeCorner.Clamp(value));
    }

    // AUDIO

    private static float _masterVolume = 1f;
    public static float MasterVolume
    {
        get => _masterVolume;
        set => SetValue(ref _masterVolume, SettingsCatalog.MasterVolume.Clamp(value));
    }

    private static float _soundEffectVolume = 1f;
    public static float SoundEffectVolume
    {
        get => _soundEffectVolume;
        set => SetValue(ref _soundEffectVolume, SettingsCatalog.SoundEffectVolume.Clamp(value));
    }

    private static float _multimediaVolume = 1f;
    public static float MultimediaVolume
    {
        get => _multimediaVolume;
        set => SetValue(ref _multimediaVolume, SettingsCatalog.MultimediaVolume.Clamp(value));
    }

    private static float _voiceVolume = 1f;
    public static float VoiceVolume
    {
        get => _voiceVolume;
        set => SetValue(ref _voiceVolume, SettingsCatalog.VoiceVolume.Clamp(value));
    }

    private static float _voiceDirectionality = 1f;
    public static float VoiceDirectionality
    {
        get => _voiceDirectionality;
        set => SetValue(ref _voiceDirectionality, SettingsCatalog.VoiceDirectionality.Clamp(value));
    }

    private static float _voiceFalloff = 0.75f;
    public static float VoiceFalloff
    {
        get => _voiceFalloff;
        set => SetValue(ref _voiceFalloff, SettingsCatalog.VoiceFalloff.Clamp(value));
    }

    private static float _voiceHearingRange = 25f;
    public static float VoiceHearingRange
    {
        get => _voiceHearingRange;
        set => SetValue(ref _voiceHearingRange, SettingsCatalog.VoiceHearingRange.Clamp(value));
    }

    private static float _uiVolume = 1f;
    public static float UIVolume
    {
        get => _uiVolume;
        set => SetValue(ref _uiVolume, SettingsCatalog.UIVolume.Clamp(value));
    }

    // a mute keeps the level its slider is at, unmuting brings the same level back -xlinka
    private static bool _masterMuted;
    public static bool MasterMuted
    {
        get => _masterMuted;
        set => SetValue(ref _masterMuted, value);
    }

    private static bool _soundEffectMuted;
    public static bool SoundEffectMuted
    {
        get => _soundEffectMuted;
        set => SetValue(ref _soundEffectMuted, value);
    }

    private static bool _multimediaMuted;
    public static bool MultimediaMuted
    {
        get => _multimediaMuted;
        set => SetValue(ref _multimediaMuted, value);
    }

    private static bool _voiceMuted;
    public static bool VoiceMuted
    {
        get => _voiceMuted;
        set => SetValue(ref _voiceMuted, value);
    }

    private static bool _uiMuted;
    public static bool UIMuted
    {
        get => _uiMuted;
        set => SetValue(ref _uiMuted, value);
    }

    private static float _whisperAttenuationVolume = 0.5f;
    public static float WhisperAttenuationVolume
    {
        get => _whisperAttenuationVolume;
        set => SetValue(ref _whisperAttenuationVolume, SettingsCatalog.WhisperAttenuationVolume.Clamp(value));
    }

    // DEVICES
    // a name the machine lacks falls back to the system default at apply time -xlinka
    private static string _audioInputDevice = string.Empty;
    public static string AudioInputDevice
    {
        get => _audioInputDevice;
        set => SetValue(ref _audioInputDevice, value ?? string.Empty);
    }

    private static string _audioOutputDevice = string.Empty;
    public static string AudioOutputDevice
    {
        get => _audioOutputDevice;
        set => SetValue(ref _audioOutputDevice, value ?? string.Empty);
    }

    // speaker layout the output device feeds, Auto uses the device's own setup. machine-local like the device
    private static Lumora.Audio.AudioSpeakerSetup _speakerLayout = Lumora.Audio.AudioSpeakerSetup.Auto;
    public static Lumora.Audio.AudioSpeakerSetup SpeakerLayout
    {
        get => _speakerLayout;
        set => SetEnum(ref _speakerLayout, value);
    }

    // starting bitrate for an in-world audio stream, kbit/s. voice has its own much lower one, this is a device
    // streamed into the world, usually stereo music
    private static int _defaultStreamBitrateKbps = 128;
    public static int DefaultStreamBitrateKbps
    {
        get => _defaultStreamBitrateKbps;
        set => SetValue(ref _defaultStreamBitrateKbps, SettingsCatalog.DefaultStreamBitrateKbps.ClampInt(value));
    }

    // last stream's device id so the picker opens on it next time. empty = first entry, system audio where the
    // machine has it
    private static string _streamDevice = string.Empty;
    public static string StreamDevice
    {
        get => _streamDevice;
        set => SetValue(ref _streamDevice, value ?? string.Empty);
    }

    // output device id for a stream's sound, usually a virtual cable a streaming program listens to. empty = nowhere
    private static string _streamOutputDevice = string.Empty;
    public static string StreamOutputDevice
    {
        get => _streamOutputDevice;
        set => SetValue(ref _streamOutputDevice, value ?? string.Empty);
    }

    // DESKTOP
    // monitor is DesktopDisplay.Key, empty for the main one
    private static string _desktopMonitor = string.Empty;
    public static string DesktopMonitor
    {
        get => _desktopMonitor;
        set => SetValue(ref _desktopMonitor, value ?? string.Empty);
    }

    private static bool _desktopFollowCursor;
    public static bool DesktopFollowCursor
    {
        get => _desktopFollowCursor;
        set => SetValue(ref _desktopFollowCursor, value);
    }

    private static float _desktopBrightness = 1f;
    public static float DesktopBrightness
    {
        get => _desktopBrightness;
        set => SetValue(ref _desktopBrightness, SettingsCatalog.DesktopBrightness.Clamp(value));
    }

    // picture size and rate a screen share into a session starts at, the bitrate under it follows the link
    private static Casting.ScreenCastQuality _screenShareQuality = Casting.ScreenCastQuality.Hd1080p30;
    public static Casting.ScreenCastQuality ScreenShareQuality
    {
        get => _screenShareQuality;
        set => SetEnum(ref _screenShareQuality, value);
    }

    // Wayland tokens are single-use. Persist each replacement on arrival, including off-thread arrivals,
    // or an exit without saving leaves a spent token and prompts again - xlinka
    private static string _desktopPortalToken = string.Empty;
    public static string DesktopPortalToken
    {
        get => System.Threading.Volatile.Read(ref _desktopPortalToken);
        set
        {
            value ??= string.Empty;
            System.Threading.Volatile.Write(ref _desktopPortalToken, value);
            try
            {
                // sealed at rest, it lets a screen share skip the prompt
                Settings.WriteSecret(KeyDesktopPortalToken, value);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"EngineSettings: failed to keep the screen-share token: {ex.Message}");
            }
        }
    }

    // VOICE
    // local only, nothing replicates. host silencing is User.IsSilenced
    // no noise suppression setting, theres no managed denoiser so the gate only cuts the room between words -xlinka
    private static bool _microphoneMuted;
    public static bool MicrophoneMuted
    {
        get => _microphoneMuted;
        set => SetValue(ref _microphoneMuted, value);
    }

    // this machine only like mute, the talk control it waits on is bound per machine
    // put on the mute once a launch like a press of its key, so a reload for the account after reads the same
    private static Audio.MicStart _micStart = Audio.MicStart.Remember;
    private static bool _micStartDone;
    public static Audio.MicStart MicStart
    {
        get => _micStart;
        set => SetEnum(ref _micStart, value);
    }

    private static Audio.MicMode _micMode = Audio.MicMode.Open;
    public static Audio.MicMode MicMode
    {
        get => _micMode;
        set => SetEnum(ref _micMode, value);
    }

    private static bool _voiceNormalization = true;
    public static bool VoiceNormalization
    {
        get => _voiceNormalization;
        set => SetValue(ref _voiceNormalization, value);
    }

    private static bool _noiseSuppression = true;
    public static bool NoiseSuppression
    {
        get => _noiseSuppression;
        set => SetValue(ref _noiseSuppression, value);
    }

    // THE GATE, RETUNED TO THE BAND IT ACTUALLY WORKS IN. -xlinka
    private static float _noiseGateThreshold = 0.015f;
    public static float NoiseGateThreshold
    {
        get => _noiseGateThreshold;
        set => SetValue(ref _noiseGateThreshold, SettingsCatalog.NoiseGateThreshold.Clamp(value));
    }

    // seconds to open. too long and the first consonant of every word is gone
    private static float _noiseGateAttack = 0.02f;
    public static float NoiseGateAttack
    {
        get => _noiseGateAttack;
        set => SetValue(ref _noiseGateAttack, SettingsCatalog.NoiseGateAttack.Clamp(value));
    }

    // seconds held open after the last loud frame, so pauses between words don't cut out
    private static float _noiseGateHold = 0.2f;
    public static float NoiseGateHold
    {
        get => _noiseGateHold;
        set => SetValue(ref _noiseGateHold, SettingsCatalog.NoiseGateHold.Clamp(value));
    }

    private static float _noiseGateRelease = 0.02f;
    public static float NoiseGateRelease
    {
        get => _noiseGateRelease;
        set => SetValue(ref _noiseGateRelease, SettingsCatalog.NoiseGateRelease.Clamp(value));
    }

    // nothing reads this, the leveller uses VoiceTargetLevel. kept so the saved key stays
    private static float _normalizationThreshold = 0.05f;
    public static float NormalizationThreshold
    {
        get => _normalizationThreshold;
        set => SetValue(ref _normalizationThreshold, SettingsCatalog.NormalizationThreshold.Clamp(value));
    }

    // voiced speech target, RMS dBFS. new key not a new default since installs already store the old peak target -xlinka
    private static float _voiceTargetLevel = -18.5f;
    public static float VoiceTargetLevel
    {
        get => _voiceTargetLevel;
        set => SetValue(ref _voiceTargetLevel, SettingsCatalog.VoiceTargetLevel.Clamp(value));
    }

    // dB, ahead of gate and leveller
    private static float _microphoneGain;
    public static float MicrophoneGain
    {
        get => _microphoneGain;
        set => SetValue(ref _microphoneGain, SettingsCatalog.MicrophoneGain.Clamp(value));
    }

    // dB per device id, machine local, written on device close, not on Commit. NaN for an unseen device -xlinka
    public static float MicrophoneGainSeed(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
            return float.NaN;
        try
        {
            return Settings.ReadValue(KeyMicrophoneGainSeedPrefix + deviceId, float.NaN);
        }
        catch
        {
            return float.NaN;
        }
    }

    public static void SetMicrophoneGainSeed(string deviceId, float gainDb)
    {
        if (string.IsNullOrEmpty(deviceId) || !float.IsFinite(gainDb))
            return;
        gainDb = MathF.Round(gainDb, 1);
        // within half a dB is the same mic, not worth a store write
        if (MathF.Abs(MicrophoneGainSeed(deviceId) - gainDb) < 0.5f)
            return;
        try
        {
            Settings.WriteValue(KeyMicrophoneGainSeedPrefix + deviceId, gainDb);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"EngineSettings: failed to keep the microphone gain: {ex.Message}");
        }
    }

    // MEDIA PLAYBACK

    // default None, nothing read till explicitly picked since it hands over a logged-in session
    private static CookiesBrowser _videoCookiesBrowser = CookiesBrowser.None;
    public static CookiesBrowser VideoCookiesBrowser
    {
        get => _videoCookiesBrowser;
        set => SetEnum(ref _videoCookiesBrowser, value);
    }

    private static int _videoMaxHeight = 1080;
    public static int VideoMaxHeight
    {
        get => _videoMaxHeight;
        set => SetValue(ref _videoMaxHeight, SettingsCatalog.VideoMaxHeight.ClampInt(value));
    }

    // STORAGE

    // over limit evicts oldest requested. zero until set = platform default
    private static int _assetCacheGigabytes;
    public static int AssetCacheGigabytes
    {
        get => _assetCacheGigabytes > 0 ? _assetCacheGigabytes : DefaultAssetCacheGigabytes;
        set => SetValue(ref _assetCacheGigabytes, SettingsCatalog.AssetCacheGigabytes.ClampInt(value));
    }

    // standalone headsets and phones share a small disk with everything else
    public static int DefaultAssetCacheGigabytes => Engine.UseConstrainedResources ? 4 : 10;

    private static bool _createCloudVariablesOnImport = true;
    public static bool CreateCloudVariablesOnImport
    {
        get => _createCloudVariablesOnImport;
        set => SetValue(ref _createCloudVariablesOnImport, value);
    }

    // NETWORK
    // stays with this machine, not the account. transport reads NetworkOptions, kept in step by setters and Load -xlinka

    // NAT node id from the official node list, empty = nearest by round trip
    private static string _natNode = string.Empty;
    public static string NatNode
    {
        get => _natNode;
        set
        {
            SetValue(ref _natNode, value?.Trim() ?? string.Empty);
            Lumora.Nexus.Transport.NetworkOptions.PreferredNode = _natNode;
        }
    }

    // joining through a node punches a direct path first and relays through the node if that fails
    private static bool _natPunch = true;
    public static bool NatPunch
    {
        get => _natPunch;
        set
        {
            SetValue(ref _natPunch, value);
            Lumora.Nexus.Transport.NetworkOptions.AllowPunch = value;
        }
    }

    private static bool _natRelay = true;
    public static bool NatRelay
    {
        get => _natRelay;
        set
        {
            SetValue(ref _natRelay, value);
            Lumora.Nexus.Transport.NetworkOptions.AllowRelay = value;
        }
    }

    // TCP once every UDP path failed, direct to the host or through its node's gate
    private static bool _tcpFallback = true;
    public static bool TcpFallback
    {
        get => _tcpFallback;
        set
        {
            SetValue(ref _tcpFallback, value);
            Lumora.Nexus.Transport.NetworkOptions.AllowTcp = value;
        }
    }

    // try QUIC to the host before LNL, where this machine has QUIC
    private static bool _preferQuic;
    public static bool PreferQuic
    {
        get => _preferQuic;
        set
        {
            SetValue(ref _preferQuic, value);
            Lumora.Nexus.Transport.NetworkOptions.PreferQuic = value;
        }
    }

    public enum SteamJoin
    {
        Fallback,
        Prefer,
        Off,
    }

    private static SteamJoin _steamJoin = SteamJoin.Fallback;
    public static SteamJoin SteamConnections
    {
        get => _steamJoin;
        set => SetEnum(ref _steamJoin, value);
    }

    private static bool _ipv6 = true;
    public static bool Ipv6
    {
        get => _ipv6;
        set
        {
            SetValue(ref _ipv6, value);
            Lumora.Nexus.Transport.NetworkOptions.AllowIpv6 = value;
        }
    }

    // forward a listed worlds hosting port on the router with PCP, NAT-PMP or UPnP while its hosted
    private static bool _portForwarding = true;
    public static bool PortForwarding
    {
        get => _portForwarding;
        set => SetValue(ref _portForwarding, value);
    }

    private static bool _lanDiscovery = true;
    public static bool LanDiscovery
    {
        get => _lanDiscovery;
        set => SetValue(ref _lanDiscovery, value);
    }

    // UDP port for hosted worlds, each further world takes the next free one up, 0 = any free port
    // read straight from the store before Load, the home is hosted before settings are read
    private static int _hostingPort;
    public static int HostingPort
    {
        get => _loaded ? _hostingPort : SettingsCatalog.HostingPort.ClampOptionalInt(Settings.ReadValue(KeyHostingPort, 0));
        set => SetValue(ref _hostingPort, SettingsCatalog.HostingPort.ClampOptionalInt(value));
    }

    // the home stays private regardless
    private static World.WorldAccessLevel _defaultJoinLevel = SettingsCatalog.DefaultJoinLevel.Default;
    public static World.WorldAccessLevel DefaultJoinLevel
    {
        get => _defaultJoinLevel;
        set => SetEnum(ref _defaultJoinLevel, SettingsCatalog.DefaultJoinLevel.Clamp(value));
    }

    private static void PushNetworkOptions()
    {
        Lumora.Nexus.Transport.NetworkOptions.PreferredNode = _natNode;
        Lumora.Nexus.Transport.NetworkOptions.AllowPunch = _natPunch;
        Lumora.Nexus.Transport.NetworkOptions.AllowRelay = _natRelay;
        Lumora.Nexus.Transport.NetworkOptions.AllowIpv6 = _ipv6;
        Lumora.Nexus.Transport.NetworkOptions.AllowTcp = _tcpFallback;
        Lumora.Nexus.Transport.NetworkOptions.PreferQuic = _preferQuic;
    }

    // VIDEO

    private static bool _vsync = true;
    public static bool VSync
    {
        get => _vsync;
        set => SetValue(ref _vsync, value);
    }

    private static int _maxFps;
    public static int MaxFps
    {
        get => _maxFps;
        set => SetValue(ref _maxFps, SettingsCatalog.MaxFps.ClampOptionalInt(value));
    }

    // fps cap while unfocused or minimized, 0 = no throttle. stops the loop free running when the compositor stops
    // blocking the swap
    // ignored in VR since the headset compositor owns timing, never goes above MaxFps
    private static int _backgroundFps = 30;
    public static int BackgroundFps
    {
        get => _backgroundFps;
        set => SetValue(ref _backgroundFps, SettingsCatalog.BackgroundFps.ClampOptionalInt(value));
    }

    private static bool _fullscreen;
    public static bool Fullscreen
    {
        get => _fullscreen;
        set => SetValue(ref _fullscreen, value);
    }

    // vertical fov in degrees. 90 is about 120 across a 16:9 window and shrinks everything in front of the user, the
    // radial menu reads far away -xlinka
    private static float _fieldOfView = 75f;
    public static float FieldOfView
    {
        get => _fieldOfView;
        set => SetValue(ref _fieldOfView, SettingsCatalog.FieldOfView.Clamp(value));
    }

    // screen view zoom as a magnification, 2 shows things twice as big. each press of the zoom key starts here, the
    // wheel moves it while zoomed, least and most are where the wheel stops - xlinka
    private static float _viewZoom = 3f;
    public static float ViewZoom
    {
        get => _viewZoom;
        set => SetValue(ref _viewZoom, System.Math.Clamp(SettingsCatalog.ViewZoom.Clamp(value), _viewZoomMin, _viewZoomMax));
    }

    // under 1x so scrolling out while zoomed goes wider than the field of view - xlinka
    private static float _viewZoomMin = 0.5f;
    public static float ViewZoomMin
    {
        get => _viewZoomMin;
        set
        {
            float min = SettingsCatalog.ViewZoom.Clamp(value);
            SetValue(ref _viewZoomMin, min);
            if (_viewZoomMax < min)
                SetValue(ref _viewZoomMax, min);
            if (_viewZoom < min)
                SetValue(ref _viewZoom, min);
        }
    }

    private static float _viewZoomMax = 10f;
    public static float ViewZoomMax
    {
        get => _viewZoomMax;
        set
        {
            float max = SettingsCatalog.ViewZoom.Clamp(value);
            SetValue(ref _viewZoomMax, max);
            if (_viewZoomMin > max)
                SetValue(ref _viewZoomMin, max);
            if (_viewZoom > max)
                SetValue(ref _viewZoom, max);
        }
    }

    // the zoom key zooms until it is pressed again instead of while it is held - xlinka
    private static bool _viewZoomToggles;
    public static bool ViewZoomToggles
    {
        get => _viewZoomToggles;
        set => SetValue(ref _viewZoomToggles, value);
    }

    // the wheel's zoom becomes the Zoom setting when the zoom ends, so the next press starts there - xlinka
    private static bool _viewZoomKeeps;
    public static bool ViewZoomKeeps
    {
        get => _viewZoomKeeps;
        set => SetValue(ref _viewZoomKeeps, value);
    }

    // the free look key turns the head until it is pressed again instead of while it is held - xlinka
    private static bool _freeLookToggles;
    public static bool FreeLookToggles
    {
        get => _freeLookToggles;
        set => SetValue(ref _freeLookToggles, value);
    }

    private static float _renderScale = 1f;
    public static float RenderScale
    {
        get => GraphicsPolicy.LimitRenderScale(_renderScale);
        set => SetValue(ref _renderScale, SettingsCatalog.RenderScale.Clamp(value));
    }

    private static bool _dynamicResolution = false;
    public static bool DynamicResolution
    {
        get => _dynamicResolution;
        set => SetValue(ref _dynamicResolution, value);
    }

    // 0 bilinear, 1 FSR 1, 2 FSR 2, desktop Forward+ only since mobile rendering has neither upscaler
    // XR stays bilinear, no temporal upscaling there. only kicks in below 1.0 scale - xlinka
    private static int _upscaler;
    public static int Upscaler
    {
        get => GraphicsPolicy.AllowsUpscaling ? _upscaler : 0;
        set => SetValue(ref _upscaler, SettingsCatalog.Upscaler.ClampInt(value));
    }

    public static string DescribeUpscaler(int value) => value switch
    {
        1 => "FSR 1",
        2 => "FSR 2",
        _ => Localization.LocaleText.Keyed("Settings.Graphics.Upscaler.Bilinear", "Bilinear").Resolve()
    };

    public static readonly int[] ResolutionHeightOptions = { 0, 2160, 1440, 1080, 900, 720 };

    private static int _resolutionHeight;
    public static int ResolutionHeight
    {
        get => _resolutionHeight;
        set => SetValue(ref _resolutionHeight, value < 0 ? 0 : value);
    }

    public static string DescribeResolutionHeight(int value)
        => value <= 0 ? Localization.LocaleText.Keyed("Settings.Graphics.Resolution.Native", "Native").Resolve() : $"{value}p";

    public static readonly int[] TextureSizeOptions = { 0, 2048, 1024, 512, 256 };

    // pixels, longest edge, 0 = source resolution
    // snapped to a generated bucket, an ungenerated cap silently falls back to source resolution
    private static int _maxTextureSize;
    public static int MaxTextureSize
    {
        get => GraphicsPolicy.LimitTextureSize(_maxTextureSize);
        set => SetValue(ref _maxTextureSize, SnapTextureSize(value));
    }

    // 2048 on standalone, shared memory so it keeps a big worlds compressed textures inside a Quest 2's share of 6 GB
    public static int DefaultMaxTextureSize => Engine.UseConstrainedResources || SteamDeckPlatform.IsSteamDeck ? 2048 : 0;

    public static int SnapTextureSize(int value)
    {
        if (value <= 0)
            return 0;
        int best = 0;
        foreach (int option in TextureSizeOptions)
        {
            if (option > 0 && option <= value && option > best)
                best = option;
        }
        return best == 0 ? 256 : best;
    }

    public static Localization.LocaleText TextureSizeText(int value)
        => value <= 0 ? Localization.LocaleText.Keyed("Settings.Graphics.TextureSize.Original", "Original") : Localization.LocaleText.Plain($"{value} px");

    public static string DescribeTextureSize(int value) => TextureSizeText(value).Resolve();

    // off keeps probes as data but drops the renderer node, glossy surfaces fall back to the sky
    // big frame-time lever, an Always mode probe re-renders the scene from six directions
    private static bool _reflectionsEnabled = true;
    public static bool ReflectionsEnabled
    {
        get => GraphicsPolicy.AllowsReflectionProbes && _reflectionsEnabled;
        set => SetValue(ref _reflectionsEnabled, value);
    }

    // reflection atlas resolution is fixed at renderer startup and has no runtime setter - xlinka

    // threaded rendering needs a restart because the renderer selects it before managed startup.
    // on by default, desktop and headset, on engine builds with the handle fixes, see RenderThreadModel. fluids only draw
    // while it is on, their device work is recorded on main. stored per machine - xlinka
    private static bool _separateRenderThread = true;
    public static bool SeparateRenderThread
    {
        get => _separateRenderThread;
        set => SetValue(ref _separateRenderThread, value);
    }

    // multiplier on every LOD switch distance. >1 keeps detail further out, prettier and heavier, <1 drops to cheap
    // levels sooner. the LOD hooks apply it on change not per frame
    private static float _lodBias = 1f;
    public static float LodBias
    {
        get => GraphicsPolicy.LimitLodBias(_lodBias);
        set => SetValue(ref _lodBias, SettingsCatalog.LodBias.Clamp(value));
    }

    // pixels of screen-space error. 0 pins every mesh to full detail -xlinka
    private static float _meshLodThreshold = 2f;
    public static float MeshLodThreshold
    {
        get => GraphicsPolicy.LimitMeshLodThreshold(_meshLodThreshold);
        set => SetValue(ref _meshLodThreshold, SettingsCatalog.MeshLodThreshold.ClampOptional(value));
    }

    public static string DescribeMeshLodThreshold(float value) =>
        value <= 0f ? Localization.LocaleText.Keyed("Settings.Graphics.MeshDetail.Full", "Full").Resolve() : $"{value:0.#} px";

    // no network tick rate here on purpose, sync rate belongs to the SESSION. a guest turning it down doesnt make
    // the host send less, it just desyncs that guest
    // it lives on WorldSettings, host only, edited from the Session screen -xlinka


    public enum TurnStyle
    {
        Snap,
        Smooth,
    }

    // read live by TurnStep, every smooth locomotion module has one
    private static TurnStyle _turnMode = TurnStyle.Snap;
    public static TurnStyle TurnMode
    {
        get => _turnMode;
        set => SetEnum(ref _turnMode, value);
    }

    // degrees per snap. small = smoother but more flicks, large = the comfort option
    private static float _snapTurnAngle = 45f;
    public static float SnapTurnAngle
    {
        get => _snapTurnAngle;
        set => SetValue(ref _snapTurnAngle, SettingsCatalog.SnapTurnAngle.Clamp(value));
    }

    // degrees/s while the stick is held, Smooth mode
    private static float _smoothTurnSpeed = 90f;
    public static float SmoothTurnSpeed
    {
        get => _smoothTurnSpeed;
        set => SetValue(ref _smoothTurnSpeed, SettingsCatalog.SmoothTurnSpeed.Clamp(value));
    }

    // forward source for VR smooth movement, read live by locomotion. desktop always walks where the view faces
    private static bool _freeHandTankControls;
    public static bool FreeHandTankControls
    {
        get => _freeHandTankControls;
        set => SetValue(ref _freeHandTankControls, value);
    }

    // read live by the input map, both hands busy with a laser hold or a tool and neither stick moves you
    private static bool _stillWithBothHandsBusy;
    public static bool StillWithBothHandsBusy
    {
        get => _stillWithBothHandsBusy;
        set => SetValue(ref _stillWithBothHandsBusy, value);
    }

    private static MovementDirection _movementDirection = MovementDirection.Head;
    public static MovementDirection MovementDirection
    {
        get => _movementDirection;
        set => SetEnum(ref _movementDirection, value);
    }

    // what a VR hand grab takes, read by each hand as the grip closes. the laser grab ignores it
    private static HandGrabMode _handGrabMode = HandGrabMode.Palm;
    public static HandGrabMode HandGrabMode
    {
        get => _handGrabMode;
        set => SetEnum(ref _handGrabMode, value);
    }

    // off = hand poses on items are ignored and this user's hand stays where it is tracked, for everyone who sees it
    private static bool _handPosesOnItems = true;
    public static bool HandPosesOnItems
    {
        get => _handPosesOnItems;
        set => SetValue(ref _handPosesOnItems, value);
    }

    // on = this user's grabs of a body that can be pulled are held by physics, see PhysicsGrab
    private static bool _physicsGrab;
    public static bool PhysicsGrab
    {
        get => _physicsGrab;
        set => SetValue(ref _physicsGrab, value);
    }

    public enum GizmoControlStyle
    {
        ContextMenu,
        Cubes,
        AllGizmo,
    }

    private static GizmoControlStyle _gizmoControls = GizmoControlStyle.ContextMenu;
    public static GizmoControlStyle GizmoControls
    {
        get => _gizmoControls;
        set => SetEnum(ref _gizmoControls, Enum.IsDefined(value) ? value : GizmoControlStyle.ContextMenu);
    }

    public enum HotbarEdge
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    public enum HotbarAlignment
    {
        Start,
        Center,
        End,
    }

    private static HotbarEdge _hotbarPosition = HotbarEdge.Left;
    public static HotbarEdge HotbarPosition
    {
        get => _hotbarPosition;
        set => SetEnum(ref _hotbarPosition, Enum.IsDefined(value) ? value : HotbarEdge.Left);
    }

    private static HotbarAlignment _hotbarAlign = HotbarAlignment.Center;
    public static HotbarAlignment HotbarAlign
    {
        get => _hotbarAlign;
        set => SetEnum(ref _hotbarAlign, Enum.IsDefined(value) ? value : HotbarAlignment.Center);
    }

    private static float _hotbarSpacing = SettingsCatalog.DefaultHotbarSpacing;
    public static float HotbarSpacing
    {
        get => _hotbarSpacing;
        set => SetValue(ref _hotbarSpacing, ClampHotbarSpacing(value));
    }

    private static float ClampHotbarSpacing(float value)
        => float.IsFinite(value) ? SettingsCatalog.HotbarSpacing.Clamp(value) : SettingsCatalog.DefaultHotbarSpacing;

    public enum ReticleShape
    {
        Ring,
        Dot,
        Crosshair,
        Off,
    }

    private static ReticleShape _reticleStyle = ReticleShape.Ring;
    public static ReticleShape ReticleStyle
    {
        get => _reticleStyle;
        set => SetEnum(ref _reticleStyle, value);
    }

    private static float _reticleSize = 12f;
    public static float ReticleSize
    {
        get => _reticleSize;
        set => SetValue(ref _reticleSize, SettingsCatalog.ReticleSize.Clamp(value));
    }

    private static float _reticleThickness = 2f;
    public static float ReticleThickness
    {
        get => _reticleThickness;
        set => SetValue(ref _reticleThickness, SettingsCatalog.ReticleThickness.Clamp(value));
    }

    // display only, lengths are always stored in metres so flipping this never changes a value
    private static bool _imperialUnits;
    public static bool ImperialUnits
    {
        get => _imperialUnits;
        set
        {
            if (_imperialUnits != value)
                UnitsVersion++;
            SetValue(ref _imperialUnits, value);
        }
    }

    public static int UnitsVersion { get; private set; }

    // pointer tooltip, shows after hovering TooltipDelay seconds
    private static bool _tooltips = true;
    public static bool Tooltips
    {
        get => _tooltips;
        set => SetValue(ref _tooltips, value);
    }

    private static float _tooltipDelay = 0.6f;
    public static float TooltipDelay
    {
        get => _tooltipDelay;
        set => SetValue(ref _tooltipDelay, SettingsCatalog.TooltipDelay.Clamp(value));
    }

    // wheel, stick and touchpad steps on every UI scroll, 1 is stock -xlinka
    private static float _scrollSpeed = 1f;
    public static float ScrollSpeed
    {
        get => _scrollSpeed;
        set => SetValue(ref _scrollSpeed, SettingsCatalog.ScrollSpeed.Clamp(value));
    }

    // where the headset dash opens in the users own metres at any size, distance ahead of the eyes, height against
    // them and size vs stock
    // set by grabbing and moving or stretching the dash, never a slider. 0.85 m ahead puts the stock 1 m panel at
    // about 60 degrees tall which keeps text readable in a headset -xlinka
    private static float _dashDistance = 0.85f;
    public static float DashDistance
    {
        get => _dashDistance;
        set => SetValue(ref _dashDistance, SettingsCatalog.DashDistance.Clamp(value));
    }

    private static float _dashHeight = -0.05f;
    public static float DashHeight
    {
        get => _dashHeight;
        set => SetValue(ref _dashHeight, SettingsCatalog.DashHeight.Clamp(value));
    }

    private static float _dashSize = 1f;
    public static float DashSize
    {
        get => _dashSize;
        set => SetValue(ref _dashSize, SettingsCatalog.DashSize.Clamp(value));
    }

    // how the headset dash leans. upright never pitches, follow head leans it to face the eyes as you look up or lie
    // back, by hand keeps the lean it was let go at - xlinka
    public enum DashLean
    {
        Upright,
        FollowHead,
        ByHand,
    }

    private static DashLean _dashTilt = DashLean.Upright;
    public static DashLean DashTilt
    {
        get => _dashTilt;
        set => SetEnum(ref _dashTilt, Enum.IsDefined(value) ? value : DashLean.Upright);
    }

    // degrees up from level, by hand only - xlinka
    private static float _dashPitch;
    public static float DashPitch
    {
        get => _dashPitch;
        set => SetValue(ref _dashPitch, SettingsCatalog.DashPitch.Clamp(value));
    }

    // where the small menu stands in a headset. on the hand whose button opened it, or in front like the big one - xlinka
    public enum MenuPlace
    {
        OnHand,
        InFront,
    }

    private static MenuPlace _smallMenuPlace = MenuPlace.OnHand;
    public static MenuPlace SmallMenuPlace
    {
        get => _smallMenuPlace;
        set => SetEnum(ref _smallMenuPlace, Enum.IsDefined(value) ? value : MenuPlace.OnHand);
    }

    private static float _smallMenuSize = 1f;
    public static float SmallMenuSize
    {
        get => _smallMenuSize;
        set => SetValue(ref _smallMenuSize, SettingsCatalog.SmallMenuSize.Clamp(value));
    }

    // the simple menu in front of somebody, from the eyes to the middle of it along the floor and up. set by moving or
    // stretching it, the dash never reads these and the menu never reads the dashs
    public const float DefaultMenuDistance = 0.65f;
    public const float DefaultMenuHeight = -0.19f;

    private static float _menuDistance = DefaultMenuDistance;
    public static float MenuDistance
    {
        get => _menuDistance;
        set => SetValue(ref _menuDistance, SettingsCatalog.MenuDistance.Clamp(value));
    }

    private static float _menuHeight = DefaultMenuHeight;
    public static float MenuHeight
    {
        get => _menuHeight;
        set => SetValue(ref _menuHeight, SettingsCatalog.MenuHeight.Clamp(value));
    }

    private static float _menuTurn;
    public static float MenuTurn
    {
        get => _menuTurn;
        set => SetValue(ref _menuTurn, SettingsCatalog.MenuTurn.Clamp(value));
    }

    private static float _menuSize = 1f;
    public static float MenuSize
    {
        get => _menuSize;
        set => SetValue(ref _menuSize, SettingsCatalog.MenuSize.Clamp(value));
    }

    public static bool MenuMoved => _menuDistance != DefaultMenuDistance || _menuHeight != DefaultMenuHeight || _menuTurn != 0f || _menuSize != 1f;

    public static void PutMenuBack()
    {
        MenuDistance = DefaultMenuDistance;
        MenuHeight = DefaultMenuHeight;
        MenuTurn = 0f;
        MenuSize = 1f;
    }

    // context menu size against the stock ring, on a screen and in a headset, 1 is the size it always had. the screen
    // one is that at the stock 75 degree view and keeps its share of the window at any other. both start a little up
    // since the stock ring read small, its smallest words under 10 px on a 1080p window. the headset one less so, its
    // slices have to stay in reach of the hand - xlinka
    private static float _contextMenuSize = 1.25f;
    public static float ContextMenuSize
    {
        get => _contextMenuSize;
        set => SetValue(ref _contextMenuSize, SettingsCatalog.ContextMenuSize.Clamp(value));
    }

    private static float _contextMenuSizeVR = 1.1f;
    public static float ContextMenuSizeVR
    {
        get => _contextMenuSizeVR;
        set => SetValue(ref _contextMenuSizeVR, SettingsCatalog.ContextMenuSize.Clamp(value));
    }

    // most slices on one ring before the page splits into windows. eight ways are easy to tell apart with a stick
    // and leave each slice room to say what it is - xlinka
    private static int _contextMenuItems = 8;
    public static int ContextMenuItems
    {
        get => _contextMenuItems;
        set => SetValue(ref _contextMenuItems, SettingsCatalog.ContextMenuItems.ClampInt(value));
    }

    // the dash on a screen against the size that screen opens it at, 1 everywhere, so a phone starts at its own size
    // from its density and a monitor at the design. a machine key like the ports, screens differ per device so the
    // account never carries it. a machine that never had one starts from what the account held - xlinka
    private static float _uiSize = 1f;
    public static float UiSize
    {
        get => _uiSize;
        set => SetValue(ref _uiSize, SettingsCatalog.UiSize.Clamp(value));
    }

    // POST PROCESSING -xlinka

    // glow intensity. 0 turns the whole glow pass off, not run at zero strength, so the cost goes away
    private static float _bloom = 0.5f;
    public static float Bloom
    {
        get => GraphicsPolicy.AllowsScreenEffects ? _bloom : 0f;
        set => SetValue(ref _bloom, SettingsCatalog.Bloom.Clamp(value));
    }

    // a world's own grade and its effects over the view, PostProcessing and PostProcessingEffect. off, every world draws
    // with the plain stack above - xlinka
    private static bool _worldPostProcessing = true;
    public static bool WorldPostProcessing
    {
        get => _worldPostProcessing;
        set => SetValue(ref _worldPostProcessing, value);
    }

    private static float _ambientOcclusion = 1f;
    public static float AmbientOcclusion
    {
        get => GraphicsPolicy.AllowsScreenEffects ? _ambientOcclusion : 0f;
        set => SetValue(ref _ambientOcclusion, SettingsCatalog.AmbientOcclusion.Clamp(value));
    }

    // off by default, a full ray march per pixel and only glossy floors show it
    private static bool _screenSpaceReflections;
    public static bool ScreenSpaceReflections
    {
        get => GraphicsPolicy.AllowsScreenEffects && _screenSpaceReflections;
        set => SetValue(ref _screenSpaceReflections, value);
    }

    // SSIL, diffuse bounce between nearby surfaces plus occlusion of the sky light. on by default, at High it added
    // about 0.5 ms at 1440p on a 3080 Ti over the occlusion alone - xlinka
    private static bool _screenSpaceIndirectLighting = true;
    public static bool ScreenSpaceIndirectLighting
    {
        get => GraphicsPolicy.AllowsScreenEffects && _screenSpaceIndirectLighting;
        set => SetValue(ref _screenSpaceIndirectLighting, value);
    }

    // occlusion and indirect samples: 0 low, 1 medium, 2 high. The renderer shares this setting across all views - xlinka
    public static string[] EffectQualityOptions => new[]
    {
        Localization.LocaleText.Keyed("Settings.Graphics.EffectQuality.Low", "Low").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.EffectQuality.Medium", "Medium").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.EffectQuality.High", "High").Resolve(),
    };

    private static int _ambientOcclusionQuality = 2;
    public static int AmbientOcclusionQuality
    {
        get => _ambientOcclusionQuality;
        set => SetValue(ref _ambientOcclusionQuality, System.Math.Clamp(value, 0, 2));
    }

    private static int _indirectLightingQuality = 2;
    public static int IndirectLightingQuality
    {
        get => _indirectLightingQuality;
        set => SetValue(ref _indirectLightingQuality, System.Math.Clamp(value, 0, 2));
    }

    // the eyes of a headset on this pc take these four, the window keeps the rows above. a choice made before the
    // headset had its own rows carries over once, see Load
    // indirect lighting at Medium in the eyes, within a level or two of High for two thirds of the cost at headset
    // size - xlinka
    private static float _ambientOcclusionVR = 1f;
    public static float AmbientOcclusionVR
    {
        get => GraphicsPolicy.AllowsScreenEffects ? _ambientOcclusionVR : 0f;
        set => SetValue(ref _ambientOcclusionVR, SettingsCatalog.AmbientOcclusion.Clamp(value));
    }

    private static int _ambientOcclusionQualityVR = 2;
    public static int AmbientOcclusionQualityVR
    {
        get => _ambientOcclusionQualityVR;
        set => SetValue(ref _ambientOcclusionQualityVR, System.Math.Clamp(value, 0, 2));
    }

    private static bool _screenSpaceIndirectLightingVR = true;
    public static bool ScreenSpaceIndirectLightingVR
    {
        get => GraphicsPolicy.AllowsScreenEffects && _screenSpaceIndirectLightingVR;
        set => SetValue(ref _screenSpaceIndirectLightingVR, value);
    }

    private static int _indirectLightingQualityVR = 1;
    public static int IndirectLightingQualityVR
    {
        get => _indirectLightingQualityVR;
        set => SetValue(ref _indirectLightingQualityVR, System.Math.Clamp(value, 0, 2));
    }

    // headset anti-aliasing, same values as the desktop one. 2x MSAA is what the eyes always had
    private static int _headsetAntiAliasing = 2;
    public static int HeadsetAntiAliasing
    {
        get => GraphicsPolicy.LimitAntiAliasing(_headsetAntiAliasing);
        set
        {
            SetValue(ref _headsetAntiAliasing, SnapAntiAliasing(value));
            ApplyScreenEffectsFault(true);
        }
    }

    // PC-headset foveation levels 0..3 require variable shading support - xlinka
    public static string[] FoveatedRenderingOptions => new[]
    {
        Localization.LocaleText.Keyed("Settings.Graphics.FoveatedRendering.Off", "Off").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.FoveatedRendering.Light", "Light").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.FoveatedRendering.Medium", "Medium").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.FoveatedRendering.Strong", "Strong").Resolve(),
    };

    private static int _foveatedRendering;
    public static int FoveatedRendering
    {
        get => GraphicsPolicy.AllowsFoveation ? _foveatedRendering : 0;
        set => SetValue(ref _foveatedRendering, System.Math.Clamp(value, 0, 3));
    }

    // labels in this machine's language, the settings screen rebuilds on a language switch
    public static string[] ShadowQualityOptions => new[]
    {
        Localization.LocaleText.Keyed("Settings.Graphics.ShadowQuality.Hard", "Hard").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.ShadowQuality.SoftLow", "Soft Low").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.ShadowQuality.SoftMedium", "Soft Medium").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.ShadowQuality.SoftHigh", "Soft High").Resolve(),
    };

    // renderer soft shadow filter, unset its the platform default on every world. one of the biggest shadow cost
    // levers, same geometry measured a 2.1x swing across this range, bloody shadows -xlinka
    private static int _shadowQuality = 1;
    public static int ShadowQuality
    {
        get => GraphicsPolicy.LimitShadowQuality(_shadowQuality);
        set => SetValue(ref _shadowQuality, System.Math.Clamp(value, 0, ShadowQualityOptions.Length - 1));
    }

    public static string DescribeShadowQuality(int value)
        => value >= 0 && value < ShadowQualityOptions.Length ? ShadowQualityOptions[value] : ShadowQualityOptions[1];

    public static readonly int[] AntiAliasingOptions = { 0, 1, 2, 4, 8 };

    // desktop 0 off, 1 FXAA, 2/4/8 MSAA samples. 2x default since FXAA eats small panel text for breakfast
    // 4x cost a sixth of the frame with a toon shaded avatar up close. headset has its own quality profile
    private static int _antiAliasing = 2;
    public static int AntiAliasing
    {
        get => GraphicsPolicy.LimitAntiAliasing(_antiAliasing);
        set
        {
            SetValue(ref _antiAliasing, SnapAntiAliasing(value));
            ApplyScreenEffectsFault(true);
        }
    }

    public static int SnapAntiAliasing(int value)
    {
        int best = 0;
        foreach (int option in AntiAliasingOptions)
        {
            if (option <= value && option > best)
                best = option;
        }
        return best;
    }

    public static string DescribeAntiAliasing(int value) => SnapAntiAliasing(value) switch
    {
        0 => Localization.LocaleText.Keyed("Settings.Graphics.AntiAliasing.Off", "Off").Resolve(),
        1 => "FXAA",
        int samples => $"{samples}x MSAA",
    };

    private static float _shadowDistanceScale = 1f;
    public static float ShadowDistanceScale
    {
        get => GraphicsPolicy.LimitShadowDistanceScale(_shadowDistanceScale);
        set => SetValue(ref _shadowDistanceScale, SettingsCatalog.ShadowDistanceScale.Clamp(value));
    }

    private static int _shadowedLights = 4;
    public static int ShadowedLights
    {
        get => GraphicsPolicy.LimitShadowedLights(_shadowedLights);
        set => SetValue(ref _shadowedLights, SettingsCatalog.ShadowedLights.ClampInt(value));
    }

    private static int _shadowedLightsVR = 2;
    public static int ShadowedLightsVR
    {
        get => GraphicsPolicy.LimitShadowedLights(_shadowedLightsVR);
        set => SetValue(ref _shadowedLightsVR, SettingsCatalog.ShadowedLights.ClampInt(value));
    }

    // per second, 0 = every frame. avatars and held items never slowed -xlinka
    private static int _movingShadowRate = 15;
    public static int MovingShadowRate
    {
        get => _movingShadowRate;
        set => SetValue(ref _movingShadowRate, SettingsCatalog.MovingShadowRate.ClampOptionalInt(value));
    }

    private static bool _reduceDistantAvatars = true;
    public static bool ReduceDistantAvatars
    {
        get => _reduceDistantAvatars;
        set => SetValue(ref _reduceDistantAvatars, value);
    }

    // metres past which other avatars lose shadows and drawing. 0 = never. shadows double a crowds triangles -xlinka
    private static float _avatarShadowDistance = 15f;
    public static float AvatarShadowDistance
    {
        get => _avatarShadowDistance;
        set => SetValue(ref _avatarShadowDistance, SettingsCatalog.AvatarShadowDistance.ClampOptional(value));
    }

    private static float _avatarDrawDistance = 80f;
    public static float AvatarDrawDistance
    {
        get => _avatarDrawDistance;
        set => SetValue(ref _avatarDrawDistance, SettingsCatalog.AvatarDrawDistance.ClampOptional(value));
    }

    // metres. 0 = never -xlinka
    private static float _avatarStandInDistance = 25f;
    public static float AvatarStandInDistance
    {
        get => _avatarStandInDistance;
        set => SetValue(ref _avatarStandInDistance, SettingsCatalog.AvatarStandInDistance.ClampOptional(value));
    }

    private static int _avatarFullDetailCount = 16;
    public static int AvatarFullDetailCount
    {
        get => _avatarFullDetailCount;
        set => SetValue(ref _avatarFullDetailCount, SettingsCatalog.AvatarFullDetailCount.ClampOptionalInt(value));
    }

    // bodies drawn at all, nearest first. past it only the nameplate stays and pictures and meshes are released
    // 0 = everyone and is the default, then only the draw distance hides anyone -xlinka
    private static int _avatarsDrawn;
    public static int AvatarsDrawn
    {
        get => _avatarsDrawn;
        set => SetValue(ref _avatarsDrawn, SettingsCatalog.AvatarsDrawn.ClampOptionalInt(value));
    }

    // megabytes one avatar can hold at full detail by AvatarMemory's figure, over it its simplified. 0 is none,
    // nothing steps in by itself when the machine runs short. a toon avatar is mostly its shaders, 7 sources come to
    // about 1.8 GB and 13 to 3.2 GB, absolute pigs -xlinka
    private static int _avatarMemoryLimit;
    public static int AvatarMemoryLimit
    {
        get => _avatarMemoryLimit;
        set => SetValue(ref _avatarMemoryLimit, SettingsCatalog.AvatarMemoryLimit.ClampOptionalInt(value));
    }

    // megabytes all full detail avatars together can hold, AvatarBudget. 0 is no cap
    private static int _avatarFullMemory;
    public static int AvatarFullMemory
    {
        get => _avatarFullMemory;
        set => SetValue(ref _avatarFullMemory, SettingsCatalog.AvatarFullMemory.ClampOptionalInt(value));
    }

    // megabytes the simplified ones together may hold before the farthest get parked, 0 is no cap
    private static int _avatarLightMemory;
    public static int AvatarLightMemory
    {
        get => _avatarLightMemory;
        set => SetValue(ref _avatarLightMemory, SettingsCatalog.AvatarFullMemory.ClampOptionalInt(value));
    }

    public const int OverLimitSimplified = 0;
    public const int OverLimitFriends = 1;
    public const int OverLimitFull = 2;
    public static string[] OverLimitAvatarOptions => new[]
    {
        Localization.LocaleText.Keyed("Settings.Graphics.OverLimitAvatars.Simplified", "Simplified").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.OverLimitAvatars.FullForFriends", "Full for Friends").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.OverLimitAvatars.Full", "Full").Resolve(),
    };
    private static int _overLimitAvatars = OverLimitSimplified;
    public static int OverLimitAvatars
    {
        get => _overLimitAvatars;
        set => SetValue(ref _overLimitAvatars, System.Math.Clamp(value, 0, OverLimitAvatarOptions.Length - 1));
    }

    public const int OthersShadersFull = 0;
    public const int OthersShadersFriends = 1;
    public const int OthersShadersSimple = 2;
    public static string[] OthersAvatarShaderOptions => new[]
    {
        Localization.LocaleText.Keyed("Settings.Graphics.OthersAvatarShaders.Full", "Full").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.OthersAvatarShaders.FullForFriends", "Full for Friends").Resolve(),
        Localization.LocaleText.Keyed("Settings.Graphics.OthersAvatarShaders.Simple", "Simple").Resolve(),
    };
    private static int _othersAvatarShaders = OthersShadersFull;
    public static int OthersAvatarShaders
    {
        get => _othersAvatarShaders;
        set => SetValue(ref _othersAvatarShaders, System.Math.Clamp(value, 0, OthersAvatarShaderOptions.Length - 1));
    }

    // PERSISTENCE
    // values apply live, Commit writes them to the settings store Settings -> config.dat, SaveIfDue runs it a
    // moment after the last change

    private const string KeyMouseSensitivity = "Engine.Input.MouseSensitivity";
    private const string KeyMouseSmoothing = "Engine.Input.MouseSmoothing";
    private const string KeyStickLookSpeed = "Engine.Input.StickLookSpeed";
    private const string KeyInvertStickLook = "Engine.Input.InvertStickLook";
    private const string KeyLaserSmoothing = "Engine.Input.LaserSmoothing";
    private const string KeyTrackerSmoothingHands = "Engine.Tracking.SmoothingHands";
    private const string KeyTrackerSmoothingHips = "Engine.Tracking.SmoothingHips";
    private const string KeyTrackerSmoothingFeet = "Engine.Tracking.SmoothingFeet";
    private const string KeyTrackerSmoothingOther = "Engine.Tracking.SmoothingOther";
    private const string KeyHapticsStrength = "Engine.Input.HapticsStrength";
    private const string KeyGripPressure = "Engine.Input.GripPressure";
    private const string KeyHandOffsetOn = "Engine.Input.HandOffsetOn";
    private const string KeyHandOffsetPosX = "Engine.Input.HandOffsetPosX";
    private const string KeyHandOffsetPosY = "Engine.Input.HandOffsetPosY";
    private const string KeyHandOffsetPosZ = "Engine.Input.HandOffsetPosZ";
    private const string KeyHandOffsetPitch = "Engine.Input.HandOffsetPitch";
    private const string KeyHandOffsetYaw = "Engine.Input.HandOffsetYaw";
    private const string KeyHandOffsetRoll = "Engine.Input.HandOffsetRoll";
    private const string KeyLaserOffsetOn = "Engine.Input.LaserOffsetOn";
    private const string KeyLaserOffsetPosX = "Engine.Input.LaserOffsetPosX";
    private const string KeyLaserOffsetPosY = "Engine.Input.LaserOffsetPosY";
    private const string KeyLaserOffsetPosZ = "Engine.Input.LaserOffsetPosZ";
    private const string KeyLaserOffsetPitch = "Engine.Input.LaserOffsetPitch";
    private const string KeyLaserOffsetYaw = "Engine.Input.LaserOffsetYaw";
    private const string KeyLaserOffsetRoll = "Engine.Input.LaserOffsetRoll";
    private const string KeyNoclipSpeed = "Engine.Input.NoclipSpeed";
    private const string KeyPreferredLocomotion = "Engine.Input.PreferredLocomotion";
    private const string KeyPrimaryHand = "Engine.Input.PrimaryHand";
    private const string KeyPhotoSize = "Engine.Photos.Size";
    private const string KeyPhotoEncoding = "Engine.Photos.Encoding";
    private const string KeyPhotoTimerSeconds = "Engine.Photos.TimerSeconds";
    private const string KeyHandFrame = "Engine.Photos.HandFrame";
    private const string KeyPhotosToInventory = "Engine.Photos.ToInventory";
    private const string KeyShowCapture = "Engine.Photos.ShowCapture";
    private const string KeyUserHeight = "Engine.Avatar.UserHeight";
    private const string KeyHeightAsked = "Engine.Avatar.HeightAsked";
    private const string KeyArmReach = "Engine.Avatar.ArmReach";
    private const string KeyHandSpacing = "Engine.Avatar.HandSpacing";
    private const string KeySeatedMode = "Engine.Avatar.SeatedMode";
    private const string KeySeatedHeadHeight = "Engine.Avatar.SeatedHeadHeight";
    private const string KeyAvatarArrival = "Engine.Avatar.Arrival";
    private const string KeyBabbleTracking = "Engine.Avatar.BabbleTracking";
    private const string KeyBabblePort = "Engine.Avatar.BabblePort";
    private const string KeySteamLinkFace = "Engine.Avatar.SteamLinkFace";
    private const string KeySteamLinkPort = "Engine.Avatar.SteamLinkPort";
    private const string KeyVrcFaceTracking = "Engine.Avatar.VrcFaceTracking";
    private const string KeyVrcFaceTrackingPort = "Engine.Avatar.VrcFaceTrackingPort";
    private const string KeyPimaxEyes = "Engine.Avatar.PimaxEyes";
    private const string KeyPimaxEyePort = "Engine.Avatar.PimaxEyePort";
    private const string KeySlimeVrTrackingEnabled = "Engine.Tracking.SlimeVrEnabled";
    private const string KeySlimeVrServerAddress = "Engine.Tracking.SlimeVrServerAddress";
    private const string KeySlimeVrListenPort = "Engine.Tracking.SlimeVrListenPort";
    private const string KeySlimeVrServerPort = "Engine.Tracking.SlimeVrServerPort";
    private const string KeyPicoMotionTrackingEnabled = "Engine.Tracking.PicoMotionEnabled";
    // new key, offs saved under the old Engine.Avatar.HeadsetEyeGaze switch are ignored and stay that way -xlinka
    private const string KeyHeadsetEyeTracking = "Engine.Avatar.HeadsetEyeTracking";
    private const string KeyVirtualDesktopFace = "Engine.Avatar.VirtualDesktopFace";
    private const string KeySRanipalTracking = "Engine.Avatar.SRanipalTracking";
    private const string KeyEyeSpeed = "Engine.Avatar.EyeSpeed";
    private const string KeyBlinkSpeed = "Engine.Avatar.BlinkSpeed";
    private const string KeyNameplates = "Engine.Interface.Nameplates";
    private const string KeyUiMode = "Engine.Interface.Mode";
    private const string KeyUiModeDue = "Engine.Interface.ModeDue";
    private const string KeyChatBubbles = "Engine.Interface.ChatBubbles";
    private const string KeyDesktopChat = "Engine.Interface.DesktopChat";
    private const string KeyChatOsc = "Engine.Interface.ChatOsc";
    private const string KeyChatOscPort = "Engine.Interface.ChatOscPort";
    private const string KeyChatOscReplyPort = "Engine.Interface.ChatOscReplyPort";
    private const string KeyNoticeJoins = "Engine.Interface.NoticeJoins";
    private const string KeyNoticeLeaves = "Engine.Interface.NoticeLeaves";
    private const string KeyNoticeFriendsOnline = "Engine.Interface.NoticeFriendsOnline";
    private const string KeyNoticeJoinAsks = "Engine.Interface.NoticeJoinAsks";
    private const string KeyNoticeCorner = "Engine.Interface.NoticeCorner";
    private const string KeyNoticeSoundMessages = "Engine.Interface.NoticeSoundMessages";
    private const string KeyNoticeSoundInvites = "Engine.Interface.NoticeSoundInvites";
    private const string KeyNoticeSoundJoins = "Engine.Interface.NoticeSoundJoins";
    private const string KeyNoticeSoundOnline = "Engine.Interface.NoticeSoundOnline";
    private const string KeyNoticeMute = "Engine.Interface.NoticeMute";
    private const string KeyNoticeLowBattery = "Engine.Interface.NoticeLowBattery";
    private const string KeyNoticeSoundMute = "Engine.Interface.NoticeSoundMute";
    private const string KeyMasterVolume = "Engine.Audio.MasterVolume";
    private const string KeySoundEffectVolume = "Engine.Audio.SoundEffectVolume";
    private const string KeyMultimediaVolume = "Engine.Audio.MultimediaVolume";
    private const string KeyVoiceVolume = "Engine.Audio.VoiceVolume";
    private const string KeyVoiceDirectionality = "Engine.Audio.VoiceDirectionality";
    private const string KeyVoiceFalloff = "Engine.Audio.VoiceFalloff";
    private const string KeyVoiceHearingRange = "Engine.Audio.VoiceHearingRange";
    private const string KeyUIVolume = "Engine.Audio.UIVolume";
    private const string KeyWhisperAttenuationVolume = "Engine.Audio.WhisperAttenuationVolume";
    private const string KeyDefaultStreamBitrateKbps = "Engine.Audio.DefaultStreamBitrateKbps";
    private const string KeyAudioInputDevice = "Engine.Audio.InputDevice";
    private const string KeyAudioOutputDevice = "Engine.Audio.OutputDevice";
    private const string KeySpeakerLayout = "Engine.Audio.SpeakerLayout";
    private const string KeyStreamDevice = "Engine.Audio.StreamDevice";
    private const string KeyStreamOutputDevice = "Engine.Audio.StreamOutputDevice";
    public const string CameraKeyPrefix = "Engine.Camera.";
    private const string KeyDesktopMonitor = "Engine.Desktop.Monitor";
    private const string KeyDesktopFollowCursor = "Engine.Desktop.FollowCursor";
    private const string KeyDesktopBrightness = "Engine.Desktop.Brightness";
    private const string KeyScreenShareQuality = "Engine.Desktop.ShareQuality";
    private const string KeyDesktopPortalToken = "Engine.Desktop.PortalToken";
    private const string KeyMicrophoneMuted = "Engine.Audio.MicrophoneMuted";
    private const string KeyMicMode = "Engine.Audio.MicMode";
    private const string KeyMicStart = "Engine.Audio.MicStart";
    private const string KeyVoiceNormalization = "Engine.Audio.VoiceNormalization";
    private const string KeyNoiseSuppression = "Engine.Audio.NoiseSuppression";
    private const string KeyNoiseGateThreshold = "Engine.Audio.NoiseGateThreshold";
    private const string KeyNoiseGateAttack = "Engine.Audio.NoiseGateAttack";
    private const string KeyNoiseGateHold = "Engine.Audio.NoiseGateHold";
    private const string KeyNoiseGateRelease = "Engine.Audio.NoiseGateRelease";
    private const string KeyNormalizationThreshold = "Engine.Audio.NormalizationThreshold";
    private const string KeyVoiceTargetLevel = "Engine.Audio.VoiceTargetLevel";
    private const string KeyMicrophoneGain = "Engine.Audio.MicrophoneGain";
    private const string KeyMicrophoneGainSeedPrefix = "Engine.Audio.MicrophoneGainSeed.";
    private const string KeyVideoCookiesBrowser = "Engine.Media.VideoCookiesBrowser";
    private const string KeyVideoMaxHeight = "Engine.Media.VideoMaxHeight";
    private const string KeyAssetCacheGigabytes = "Engine.Storage.AssetCacheGigabytes";
    private const string KeyCreateCloudVariablesOnImport = "Engine.Import.CreateCloudVariables";
    private const string KeyNatNode = "Engine.Network.NatNode";
    private const string KeyIpv6 = "Engine.Network.Ipv6";
    private const string KeyPortForwarding = "Engine.Network.PortForwarding";
    private const string KeyNatPunch = "Engine.Network.NatPunch";
    private const string KeyNatRelay = "Engine.Network.NatRelay";
    private const string KeyTcpFallback = "Engine.Network.TcpFallback";
    private const string KeyPreferQuic = "Engine.Network.PreferQuic";
    private const string KeySteamConnections = "Engine.Network.SteamConnections";
    private const string KeyLanDiscovery = "Engine.Network.LanDiscovery";
    private const string KeyHostingPort = "Engine.Network.HostingPort";
    private const string KeyDefaultJoinLevel = "Engine.Worlds.DefaultJoinLevel";
    private const string KeyVSync = "Engine.Video.VSync";
    private const string KeyMaxFps = "Engine.Video.MaxFps";
    private const string KeyBackgroundFps = "Engine.Video.BackgroundFps";
    private const string KeyFullscreen = "Engine.Video.Fullscreen";
    private const string KeyRenderScale = "Engine.Video.RenderScale";
    private const string KeyDynamicResolution = "Engine.Video.DynamicResolution";
    private const string KeyUpscaler = "Engine.Video.Upscaler";
    private const string KeyResolutionHeight = "Engine.Video.ResolutionHeight";
    private const string KeyFieldOfView = "Engine.Video.FieldOfView";
    // Engine.Video.ViewZoom held wherever the wheel last stopped, not a zoom anyone picked, so the start reads fresh
    // - xlinka
    private const string KeyViewZoom = "Engine.Video.ViewZoomStart";
    private const string KeyViewZoomMin = "Engine.Video.ViewZoomMin";
    private const string KeyViewZoomMax = "Engine.Video.ViewZoomMax";
    private const string KeyViewZoomToggles = "Engine.Input.ViewZoomToggles";
    private const string KeyViewZoomKeeps = "Engine.Input.ViewZoomKeeps";
    private const string KeyFreeLookToggles = "Engine.Input.FreeLookToggles";
    private const string KeyMaxTextureSize = "Engine.Video.MaxTextureSize";
    private const string KeyMobileTextureCeiling = "Engine.Video.MobileTextureCeiling";
    private const string KeySharpPanelDefaults = "Engine.Video.SharpPanelDefaults";
    private const string KeyMsaaTwoDefault = "Engine.Video.MsaaTwoDefault";
    private const string KeyReflectionsEnabled = "Engine.Video.ReflectionsEnabled";
    private const string KeySeparateRenderThread = "Engine.Video.SeparateRenderThread";
    private const string KeyLodBias = "Engine.Video.LodBias";
    private const string KeyMeshLodThreshold = "Engine.Video.MeshLodThreshold";
    private const string KeyShadowDistanceScale = "Engine.Video.ShadowDistanceScale";
    private const string KeyShadowedLights = "Engine.Video.ShadowedLights";
    private const string KeyShadowedLightsVR = "Engine.Video.ShadowedLightsVR";
    private const string KeyMovingShadowRate = "Engine.Video.MovingShadowRate";
    private const string KeyReduceDistantAvatars = "Engine.Video.ReduceDistantAvatars";
    private const string KeyAvatarShadowDistance = "Engine.Video.AvatarShadowDistance";
    private const string KeyAvatarDrawDistance = "Engine.Video.AvatarDrawDistance";
    private const string KeyAvatarStandInDistance = "Engine.Video.AvatarStandInDistance";
    private const string KeyAvatarFullDetailCount = "Engine.Video.AvatarFullDetailCount";
    private const string KeyOthersAvatarShaders = "Engine.Video.OthersAvatarShaders";
    private const string KeyAvatarsDrawn = "Engine.Avatar.AvatarsDrawn";
    private const string KeyAvatarMemoryLimit = "Engine.Avatar.MemoryLimit";
    private const string KeyOverLimitAvatars = "Engine.Avatar.OverLimit";
    private const string KeyAvatarFullMemory = "Engine.Avatar.FullMemory";
    private const string KeyAvatarLightMemory = "Engine.Avatar.LightMemory";
    private const string KeyBloom = "Engine.Video.Bloom";
    private const string KeyWorldPostProcessing = "Engine.Video.WorldPostProcessing";
    private const string KeyAmbientOcclusion = "Engine.Video.AmbientOcclusion";
    private const string KeyScreenSpaceReflections = "Engine.Video.ScreenSpaceReflections";
    private const string KeyScreenSpaceIndirectLighting = "Engine.Video.ScreenSpaceIndirectLighting";
    private const string KeyAntiAliasing = "Engine.Video.AntiAliasing";
    private const string KeyShadowQuality = "Engine.Video.ShadowQuality";
    private const string KeyAmbientOcclusionQuality = "Engine.Video.AmbientOcclusionQuality";
    private const string KeyIndirectLightingQuality = "Engine.Video.IndirectLightingQuality";
    private const string KeyAmbientOcclusionVR = "Engine.Video.AmbientOcclusionVR";
    private const string KeyAmbientOcclusionQualityVR = "Engine.Video.AmbientOcclusionQualityVR";
    private const string KeyScreenSpaceIndirectLightingVR = "Engine.Video.ScreenSpaceIndirectLightingVR";
    private const string KeyIndirectLightingQualityVR = "Engine.Video.IndirectLightingQualityVR";
    private const string KeyHeadsetEffectsSplit = "Engine.Video.HeadsetEffectsSplit";
    private const string KeyHeadsetAntiAliasing = "Engine.Video.HeadsetAntiAliasing";
    private const string KeyFoveatedRendering = "Engine.Video.FoveatedRendering";
    private const string KeyTurnMode = "Engine.Comfort.TurnMode";
    private const string KeySnapTurnAngle = "Engine.Comfort.SnapTurnAngle";
    private const string KeySmoothTurnSpeed = "Engine.Comfort.SmoothTurnSpeed";
    private const string KeyFreeHandTankControls = "Engine.Comfort.FreeHandTankControls";
    private const string KeyStillWithBothHandsBusy = "Engine.Comfort.StillWithBothHandsBusy";
    private const string KeyMovementDirection = "Engine.Comfort.MovementDirection";
    private const string KeyHandGrabMode = "Engine.Input.HandGrabMode";
    private const string KeyPhysicsGrab = "Engine.Input.PhysicsGrab";
    private const string KeyHandPosesOnItems = "Engine.Input.HandPosesOnItems";
    private const string KeyReticleStyle = "Engine.Interface.ReticleStyle";
    private const string KeyGizmoControls = "Engine.Interface.GizmoControls";
    private const string KeyHotbarPosition = "Engine.Interface.HotbarPosition";
    private const string KeyHotbarAlign = "Engine.Interface.HotbarAlign";
    private const string KeyHotbarSpacing = "Engine.Interface.HotbarSpacing";
    private const string KeyReticleSize = "Engine.Interface.ReticleSize";
    private const string KeyReticleThickness = "Engine.Interface.ReticleThickness";
    private const string KeyImperialUnits = "Engine.Interface.ImperialUnits";
    private const string KeyTooltips = "Engine.Interface.Tooltips";
    private const string KeyTooltipDelay = "Engine.Interface.TooltipDelay";
    private const string KeyScrollSpeed = "Engine.Interface.ScrollSpeed";
    private const string KeyDashDistance = "Engine.Interface.DashDistance";
    private const string KeyDashHeight = "Engine.Interface.DashHeight";
    private const string KeyDashSize = "Engine.Interface.DashSize";
    private const string KeyDashTilt = "Engine.Interface.DashTilt";
    private const string KeyDashPitch = "Engine.Interface.DashPitch";
    private const string KeyMasterMuted = "Engine.Audio.MasterMuted";
    private const string KeySoundEffectMuted = "Engine.Audio.SoundEffectMuted";
    private const string KeyMultimediaMuted = "Engine.Audio.MultimediaMuted";
    private const string KeyVoiceMuted = "Engine.Audio.VoiceMuted";
    private const string KeyUIMuted = "Engine.Audio.UIMuted";
    private const string KeySmallMenuPlace = "Engine.Interface.SmallMenuPlace";
    private const string KeySmallMenuSize = "Engine.Interface.SmallMenuSize";
    private const string KeyMenuDistance = "Engine.Interface.MenuDistance";
    private const string KeyMenuHeight = "Engine.Interface.MenuHeight";
    private const string KeyMenuTurn = "Engine.Interface.MenuTurn";
    private const string KeyMenuSize = "Engine.Interface.MenuSize";
    private const string KeyContextMenuSize = "Engine.Interface.ContextMenuSize";
    private const string KeyContextMenuSizeVR = "Engine.Interface.ContextMenuSizeVR";
    private const string KeyContextMenuItems = "Engine.Interface.ContextMenuItems";
    private const string KeyDeviceUiSize = "Engine.Interface.DeviceUiSize";
    // set once this machine took its start from the account, a reset that drops the size then stays reset
    internal const string KeyDeviceUiSizeTaken = "Engine.Interface.DeviceUiSize.Taken";
    // where older builds kept it, both in the account. read once for the start, never written again
    private const string KeyUiSize = "Engine.Interface.UiSize";
    private const string KeyUiSizeDevicePrefix = "Engine.Interface.UiSize.Device.";

    // the account key the last builds kept this device's size under, a short hash of the machine identity. only once
    // the data folder is known, before that the identity would load from the wrong place - xlinka
    private static string? _uiSizeKey;
    private static bool _uiSizeKeyTried;
    private static string? OldDeviceUiSizeKey
    {
        get
        {
            if (_uiSizeKey == null && !_uiSizeKeyTried && Persistence.PathResolver.IsInitialized)
            {
                _uiSizeKeyTried = true;
                _uiSizeKey = DeviceKey(KeyUiSizeDevicePrefix);
            }
            return _uiSizeKey;
        }
    }

    // this device's own key from the last builds, else the one size every device shared. kept on the machine the
    // first time there is one to take, a load before the data folder is known waits for the next one
    private static float TakeAccountUiSize(float live)
    {
        if (!Persistence.PathResolver.IsInitialized || Settings.ReadValue(KeyDeviceUiSizeTaken, false))
            return live;
        string? own = OldDeviceUiSizeKey;
        string? from = own != null && Settings.HasValue(own) ? own : Settings.HasValue(KeyUiSize) ? KeyUiSize : null;
        if (from == null)
            return live;
        float size = SettingsCatalog.UiSize.Clamp(Settings.ReadValue(from, live));
        Settings.WriteValue(KeyDeviceUiSize, Text(size));
        Settings.WriteValue(KeyDeviceUiSizeTaken, Text(true));
        return size;
    }

    private static string? DeviceKey(string prefix)
    {
        try
        {
            var id = Security.MachineIdentity.Local.MachineId;
            if (string.IsNullOrEmpty(id))
                return null;
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("ui-size:" + id));
            return prefix + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"EngineSettings: no device key, the ui size stays account wide: {ex.Message}");
            return null;
        }
    }

    // main thread only, listeners touch windowing and rendering. Save pending local changes before loading account values - xlinka
    public static void Reload()
    {
        if (_dirty)
            Commit();
        _loaded = false;
        Load();
    }

    // after the store swapped accounts. an account key the new account never set reads as this builds default,
    // a plain reload would keep the last accounts live value. the caller commits before the swap
    public static void ReloadForAccount()
    {
        if (_defaults.Count == 0)
        {
            Reload();
            return;
        }
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in _defaults)
        {
            if (FollowsAccount(key))
                defaults[key] = value;
        }
        _loaded = false;
        Settings.ReadWithDefaults(defaults, Load);
    }

    private static readonly HashSet<string> AccountKeys = new(StringComparer.Ordinal)
    {
        KeyMouseSensitivity, KeyMouseSmoothing, KeyStickLookSpeed, KeyInvertStickLook, KeyNoclipSpeed, KeyPreferredLocomotion, KeyPrimaryHand,
        KeyLaserSmoothing, KeyHapticsStrength, KeyGripPressure,
        KeyPhotoSize, KeyPhotoEncoding, KeyPhotoTimerSeconds, KeyHandFrame, KeyPhotosToInventory, KeyShowCapture,
        KeyUserHeight, KeyHeightAsked, KeyArmReach, KeyHandSpacing, KeyAvatarArrival, KeyNameplates, KeyChatBubbles, KeyDesktopChat, KeyChatOsc,
        KeyUiMode, KeyUiModeDue,
        KeyNoticeJoins, KeyNoticeLeaves, KeyNoticeFriendsOnline, KeyNoticeJoinAsks, KeyNoticeCorner,
        KeyNoticeSoundMessages, KeyNoticeSoundInvites, KeyNoticeSoundJoins, KeyNoticeSoundOnline, KeyNoticeMute, KeyNoticeSoundMute, KeyNoticeLowBattery,
        KeyBabbleTracking, KeySteamLinkFace, KeyVrcFaceTracking, KeyPimaxEyes, KeySRanipalTracking, KeyHeadsetEyeTracking, KeyVirtualDesktopFace, KeyEyeSpeed, KeyBlinkSpeed,
        KeySlimeVrTrackingEnabled, KeyPicoMotionTrackingEnabled,
        KeySoundEffectVolume, KeyMultimediaVolume, KeyVoiceVolume, KeyVoiceDirectionality, KeyVoiceFalloff, KeyVoiceHearingRange, KeyUIVolume, KeyWhisperAttenuationVolume,
        KeySoundEffectMuted, KeyMultimediaMuted, KeyVoiceMuted, KeyUIMuted, KeyMicStart,
        KeyDefaultStreamBitrateKbps,
        KeyVideoMaxHeight, KeyCreateCloudVariablesOnImport,
        KeyDesktopFollowCursor, KeyDesktopBrightness, KeyScreenShareQuality,
        KeyViewZoom, KeyViewZoomMin, KeyViewZoomMax, KeyViewZoomToggles, KeyViewZoomKeeps, KeyFreeLookToggles,
        KeyTurnMode, KeySnapTurnAngle, KeySmoothTurnSpeed, KeyFreeHandTankControls, KeyStillWithBothHandsBusy, KeyMovementDirection, KeyHandGrabMode, KeyHandPosesOnItems, KeyPhysicsGrab,
        KeyReticleStyle, KeyGizmoControls, KeyReticleSize, KeyReticleThickness,
        KeyHotbarPosition, KeyHotbarAlign, KeyHotbarSpacing,
        KeyImperialUnits, KeyTooltips, KeyTooltipDelay, KeyScrollSpeed, KeyDashDistance, KeyDashHeight, KeyDashSize, KeyDashTilt, KeyDashPitch,
        KeySmallMenuPlace, KeySmallMenuSize, KeyMenuDistance, KeyMenuHeight, KeyMenuTurn, KeyMenuSize,
        KeyContextMenuSize, KeyContextMenuSizeVR, KeyContextMenuItems, KeyUiSize,
        KeyAvatarsDrawn, KeyAvatarMemoryLimit, KeyOverLimitAvatars, KeyAvatarFullMemory, KeyAvatarLightMemory,
        KeyDefaultJoinLevel,
    };

    public static bool FollowsAccount(string key)
        => AccountKeys.Contains(key) || key.StartsWith(CameraKeyPrefix, StringComparison.Ordinal)
           || key.StartsWith(KeyUiSizeDevicePrefix, StringComparison.Ordinal);

    // Deck defaults load as fallbacks, stored values win and nothing is written so a later build can move a default
    // this machines keys only, account synced values would push handheld choices to a desktop
    // fullscreen 1280x800 or gamescope letterboxes like shit. friend-only avatar shaders since toon up close is 8x
    // plain per pixel
    private static void UseDeckDefaults()
    {
        _fullscreen = true;
        _fieldOfView = 70f;
        _shadowQuality = 0;
        _shadowDistanceScale = 0.6f;
        _shadowedLights = 2;
        _ambientOcclusion = 0f;
        _screenSpaceIndirectLighting = false;
        _lodBias = 0.75f;
        _avatarDrawDistance = 40f;
        _avatarShadowDistance = 8f;
        _avatarStandInDistance = 15f;
        _avatarFullDetailCount = 8;
        _avatarsDrawn = 0;
        _othersAvatarShaders = OthersShadersFriends;
    }

    // set by the platform layer before the first Load on a card whose driver breaks the occlusion and indirect lighting
    // passes, but only together with multisampling - xlinka
    public static bool ScreenEffectsDriverFault { get; set; }

    // on such a card a mode's untouched occlusion and indirect lighting rows read off while that mode multisamples, and
    // go back to the build default when it stops. a stored choice or one waiting to save always wins, and these are never
    // written - xlinka
    private static void ApplyScreenEffectsFault(bool live)
    {
        if (!ScreenEffectsDriverFault || !_loaded)
            return;
        bool desktop = _antiAliasing >= 2;
        bool headset = _headsetAntiAliasing >= 2;
        bool changed = FaultFallback(KeyAmbientOcclusion, ref _ambientOcclusion, desktop ? 0f : DefaultOf(KeyAmbientOcclusion, 1f));
        changed |= FaultFallback(KeyScreenSpaceIndirectLighting, ref _screenSpaceIndirectLighting, !desktop && DefaultOf(KeyScreenSpaceIndirectLighting, true));
        changed |= FaultFallback(KeyAmbientOcclusionVR, ref _ambientOcclusionVR, headset ? 0f : DefaultOf(KeyAmbientOcclusionVR, 1f));
        changed |= FaultFallback(KeyScreenSpaceIndirectLightingVR, ref _screenSpaceIndirectLightingVR, !headset && DefaultOf(KeyScreenSpaceIndirectLightingVR, true));
        if (changed && live)
            NotifyChanged();
    }

    private static bool FaultFallback<T>(string key, ref T field, T value) where T : IEquatable<T>
    {
        if (Settings.HasValue(key) || field.Equals(value))
            return false;
        if (_stored.TryGetValue(key, out var stored) && stored != Text(field))
            return false;
        field = value;
        _stored[key] = Text(value);
        return true;
    }

    private static T DefaultOf<T>(string key, T fallback)
    {
        try
        {
            return _defaults.TryGetValue(key, out var text) ? (T)Convert.ChangeType(text, typeof(T), CultureInfo.InvariantCulture) : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public static void Load()
    {
        if (_loaded)
            return;
        _loaded = true;

        try
        {
            if (SteamDeckPlatform.IsSteamDeck)
                UseDeckDefaults();
            // before the first read the fields still hold this build's starting values
            if (_defaults.Count == 0)
            {
                foreach (var (key, value) in Current())
                    _defaults[key] = value;
            }
            Assets.FontFallback.LoadPreferences();
            _mouseSensitivity = SettingsCatalog.MouseSensitivity.Clamp(Settings.ReadValue(KeyMouseSensitivity, _mouseSensitivity));
            _mouseSmoothing = SettingsCatalog.MouseSmoothing.Clamp(Settings.ReadValue(KeyMouseSmoothing, _mouseSmoothing));
            _stickLookSpeed = SettingsCatalog.StickLookSpeed.Clamp(Settings.ReadValue(KeyStickLookSpeed, _stickLookSpeed));
            _invertStickLook = Settings.ReadValue(KeyInvertStickLook, _invertStickLook);
            _laserSmoothing = SettingsCatalog.LaserSmoothing.Clamp(Settings.ReadValue(KeyLaserSmoothing, _laserSmoothing));
            _trackerSmoothingHands = SettingsCatalog.TrackerSmoothing.Clamp(Settings.ReadValue(KeyTrackerSmoothingHands, _trackerSmoothingHands));
            _trackerSmoothingHips = SettingsCatalog.TrackerSmoothing.Clamp(Settings.ReadValue(KeyTrackerSmoothingHips, _trackerSmoothingHips));
            _trackerSmoothingFeet = SettingsCatalog.TrackerSmoothing.Clamp(Settings.ReadValue(KeyTrackerSmoothingFeet, _trackerSmoothingFeet));
            _trackerSmoothingOther = SettingsCatalog.TrackerSmoothing.Clamp(Settings.ReadValue(KeyTrackerSmoothingOther, _trackerSmoothingOther));
            _hapticsStrength = SettingsCatalog.HapticsStrength.Clamp(Settings.ReadValue(KeyHapticsStrength, _hapticsStrength));
            _gripPressure = SettingsCatalog.GripPressure.Clamp(Settings.ReadValue(KeyGripPressure, _gripPressure));
            _handOffsetOn = Settings.ReadValue(KeyHandOffsetOn, _handOffsetOn);
            _handOffsetPosX = SettingsCatalog.HandOffsetPosition.Clamp(Settings.ReadValue(KeyHandOffsetPosX, _handOffsetPosX));
            _handOffsetPosY = SettingsCatalog.HandOffsetPosition.Clamp(Settings.ReadValue(KeyHandOffsetPosY, _handOffsetPosY));
            _handOffsetPosZ = SettingsCatalog.HandOffsetPosition.Clamp(Settings.ReadValue(KeyHandOffsetPosZ, _handOffsetPosZ));
            _handOffsetPitch = SettingsCatalog.HandOffsetRotation.Clamp(Settings.ReadValue(KeyHandOffsetPitch, _handOffsetPitch));
            _handOffsetYaw = SettingsCatalog.HandOffsetRotation.Clamp(Settings.ReadValue(KeyHandOffsetYaw, _handOffsetYaw));
            _handOffsetRoll = SettingsCatalog.HandOffsetRotation.Clamp(Settings.ReadValue(KeyHandOffsetRoll, _handOffsetRoll));
            _laserOffsetOn = Settings.ReadValue(KeyLaserOffsetOn, _laserOffsetOn);
            _laserOffsetPosX = SettingsCatalog.LaserOffsetPosition.Clamp(Settings.ReadValue(KeyLaserOffsetPosX, _laserOffsetPosX));
            _laserOffsetPosY = SettingsCatalog.LaserOffsetPosition.Clamp(Settings.ReadValue(KeyLaserOffsetPosY, _laserOffsetPosY));
            _laserOffsetPosZ = SettingsCatalog.LaserOffsetPosition.Clamp(Settings.ReadValue(KeyLaserOffsetPosZ, _laserOffsetPosZ));
            _laserOffsetPitch = SettingsCatalog.LaserOffsetRotation.Clamp(Settings.ReadValue(KeyLaserOffsetPitch, _laserOffsetPitch));
            _laserOffsetYaw = SettingsCatalog.LaserOffsetRotation.Clamp(Settings.ReadValue(KeyLaserOffsetYaw, _laserOffsetYaw));
            _laserOffsetRoll = SettingsCatalog.LaserOffsetRotation.Clamp(Settings.ReadValue(KeyLaserOffsetRoll, _laserOffsetRoll));
            _noclipSpeed = SettingsCatalog.NoclipSpeed.Clamp(Settings.ReadValue(KeyNoclipSpeed, _noclipSpeed));
            _preferredLocomotion = Settings.ReadValue(KeyPreferredLocomotion, _preferredLocomotion) ?? string.Empty;
            _primaryHand = ReadEnum(KeyPrimaryHand, _primaryHand) == Input.Chirality.Left ? Input.Chirality.Left : Input.Chirality.Right;
            _photoSize = System.Math.Clamp(Settings.ReadValue(KeyPhotoSize, _photoSize), 0, PhotoSizes.Length - 1);
            _photoEncoding = ReadEnum(KeyPhotoEncoding, _photoEncoding);
            _photoTimerSeconds = SettingsCatalog.PhotoTimerSeconds.Clamp(Settings.ReadValue(KeyPhotoTimerSeconds, _photoTimerSeconds));
            _handFrame = Settings.ReadValue(KeyHandFrame, _handFrame);
            _photosToInventory = Settings.ReadValue(KeyPhotosToInventory, _photosToInventory);
            _showCapture = Settings.ReadValue(KeyShowCapture, _showCapture);
            _userHeight = SettingsCatalog.UserHeight.Clamp(Settings.ReadValue(KeyUserHeight, _userHeight));
            _heightAsked = Settings.ReadValue(KeyHeightAsked, _heightAsked);
            _armReach = SettingsCatalog.ArmReach.Clamp(Settings.ReadValue(KeyArmReach, _armReach));
            _handSpacing = SettingsCatalog.HandSpacing.Clamp(Settings.ReadValue(KeyHandSpacing, _handSpacing));
            _seatedMode = Settings.ReadValue(KeySeatedMode, _seatedMode);
            _seatedHeadHeight = SettingsCatalog.SeatedHeadHeight.Clamp(Settings.ReadValue(KeySeatedHeadHeight, _seatedHeadHeight));
            _avatarArrival = Settings.ReadValue(KeyAvatarArrival, _avatarArrival);
            _babbleTracking = Settings.ReadValue(KeyBabbleTracking, _babbleTracking);
            _babblePort = SettingsCatalog.BabblePort.ClampInt(Settings.ReadValue(KeyBabblePort, _babblePort));
            _steamLinkFace = Settings.ReadValue(KeySteamLinkFace, _steamLinkFace);
            _steamLinkPort = SettingsCatalog.SteamLinkPort.ClampInt(Settings.ReadValue(KeySteamLinkPort, _steamLinkPort));
            _vrcFaceTracking = Settings.ReadValue(KeyVrcFaceTracking, _vrcFaceTracking);
            _vrcFaceTrackingPort = SettingsCatalog.VrcFaceTrackingPort.ClampInt(Settings.ReadValue(KeyVrcFaceTrackingPort, _vrcFaceTrackingPort));
            _pimaxEyes = ReadEnum(KeyPimaxEyes, PimaxEyeSource.Off);
            if (!Enum.IsDefined(_pimaxEyes)) _pimaxEyes = PimaxEyeSource.Off;
            _pimaxEyePort = Settings.ReadValue(KeyPimaxEyePort, 0);
            if (_pimaxEyePort != 0) _pimaxEyePort = SettingsCatalog.PimaxEyePort.ClampInt(_pimaxEyePort);
            _slimeVrTrackingEnabled = Settings.ReadValue(KeySlimeVrTrackingEnabled, _slimeVrTrackingEnabled);
            _slimeVrServerAddress = (Settings.ReadValue(KeySlimeVrServerAddress, _slimeVrServerAddress) ?? string.Empty).Trim();
            _slimeVrListenPort = SettingsCatalog.SlimeVrPort.ClampInt(Settings.ReadValue(KeySlimeVrListenPort, _slimeVrListenPort));
            _slimeVrServerPort = SettingsCatalog.SlimeVrPort.ClampInt(Settings.ReadValue(KeySlimeVrServerPort, _slimeVrServerPort));
            _picoMotionTrackingEnabled = Settings.ReadValue(KeyPicoMotionTrackingEnabled, _picoMotionTrackingEnabled);
            _headsetEyeTracking = Settings.ReadValue(KeyHeadsetEyeTracking, _headsetEyeTracking);
            _virtualDesktopFace = Settings.ReadValue(KeyVirtualDesktopFace, _virtualDesktopFace);
            _sranipalTracking = Settings.ReadValue(KeySRanipalTracking, _sranipalTracking);
            _eyeSpeed = SettingsCatalog.EyeSpeed.Clamp(Settings.ReadValue(KeyEyeSpeed, _eyeSpeed));
            _blinkSpeed = SettingsCatalog.BlinkSpeed.Clamp(Settings.ReadValue(KeyBlinkSpeed, _blinkSpeed));
            _nameplates = ReadEnum(KeyNameplates, NameplateVisibilityMode.ShowAll);
            if (!Enum.IsDefined(_nameplates)) _nameplates = NameplateVisibilityMode.ShowAll;
            _uiMode = ReadEnum(KeyUiMode, InterfaceMode.Advanced);
            if (!Enum.IsDefined(_uiMode)) _uiMode = InterfaceMode.Advanced;
            _uiModeDue = Settings.ReadValue(KeyUiModeDue, _uiModeDue);
            _showChatBubbles = Settings.ReadValue(KeyChatBubbles, _showChatBubbles);
            _showDesktopChat = Settings.ReadValue(KeyDesktopChat, _showDesktopChat);
            _chatOsc = Settings.ReadValue(KeyChatOsc, _chatOsc);
            _chatOscPort = SettingsCatalog.ChatOscPort.ClampInt(Settings.ReadValue(KeyChatOscPort, _chatOscPort));
            _chatOscReplyPort = SettingsCatalog.ChatOscPort.ClampInt(Settings.ReadValue(KeyChatOscReplyPort, _chatOscReplyPort));
            _noticeJoins = Settings.ReadValue(KeyNoticeJoins, _noticeJoins);
            _noticeLeaves = Settings.ReadValue(KeyNoticeLeaves, _noticeLeaves);
            _noticeFriendsOnline = Settings.ReadValue(KeyNoticeFriendsOnline, _noticeFriendsOnline);
            _noticeJoinAsks = Settings.ReadValue(KeyNoticeJoinAsks, _noticeJoinAsks);
            _noticeCorner = SettingsCatalog.NoticeCorner.Clamp(ReadEnum(KeyNoticeCorner, SettingsCatalog.NoticeCorner.Default));
            _noticeSoundMessages = Settings.ReadValue(KeyNoticeSoundMessages, _noticeSoundMessages);
            _noticeSoundInvites = Settings.ReadValue(KeyNoticeSoundInvites, _noticeSoundInvites);
            _noticeSoundJoins = Settings.ReadValue(KeyNoticeSoundJoins, _noticeSoundJoins);
            _noticeSoundOnline = Settings.ReadValue(KeyNoticeSoundOnline, _noticeSoundOnline);
            _noticeMute = Settings.ReadValue(KeyNoticeMute, _noticeMute);
            _noticeLowBattery = Settings.ReadValue(KeyNoticeLowBattery, _noticeLowBattery);
            _noticeSoundMute = Settings.ReadValue(KeyNoticeSoundMute, _noticeSoundMute);
            _masterVolume = SettingsCatalog.MasterVolume.Clamp(Settings.ReadValue(KeyMasterVolume, _masterVolume));
            _soundEffectVolume = SettingsCatalog.SoundEffectVolume.Clamp(Settings.ReadValue(KeySoundEffectVolume, _soundEffectVolume));
            _multimediaVolume = SettingsCatalog.MultimediaVolume.Clamp(Settings.ReadValue(KeyMultimediaVolume, _multimediaVolume));
            _voiceVolume = SettingsCatalog.VoiceVolume.Clamp(Settings.ReadValue(KeyVoiceVolume, _voiceVolume));
            _voiceDirectionality = SettingsCatalog.VoiceDirectionality.Clamp(Settings.ReadValue(KeyVoiceDirectionality, _voiceDirectionality));
            _voiceFalloff = SettingsCatalog.VoiceFalloff.Clamp(Settings.ReadValue(KeyVoiceFalloff, _voiceFalloff));
            _voiceHearingRange = SettingsCatalog.VoiceHearingRange.Clamp(Settings.ReadValue(KeyVoiceHearingRange, _voiceHearingRange));
            _uiVolume = SettingsCatalog.UIVolume.Clamp(Settings.ReadValue(KeyUIVolume, _uiVolume));
            _masterMuted = Settings.ReadValue(KeyMasterMuted, _masterMuted);
            _soundEffectMuted = Settings.ReadValue(KeySoundEffectMuted, _soundEffectMuted);
            _multimediaMuted = Settings.ReadValue(KeyMultimediaMuted, _multimediaMuted);
            _voiceMuted = Settings.ReadValue(KeyVoiceMuted, _voiceMuted);
            _uiMuted = Settings.ReadValue(KeyUIMuted, _uiMuted);
            _whisperAttenuationVolume = SettingsCatalog.WhisperAttenuationVolume.Clamp(Settings.ReadValue(KeyWhisperAttenuationVolume, _whisperAttenuationVolume));
            _defaultStreamBitrateKbps = SettingsCatalog.DefaultStreamBitrateKbps.ClampInt(Settings.ReadValue(KeyDefaultStreamBitrateKbps, _defaultStreamBitrateKbps));
            _audioInputDevice = Settings.ReadValue(KeyAudioInputDevice, _audioInputDevice) ?? string.Empty;
            _audioOutputDevice = Settings.ReadValue(KeyAudioOutputDevice, _audioOutputDevice) ?? string.Empty;
            _speakerLayout = ReadEnum(KeySpeakerLayout, _speakerLayout);
            _streamDevice = Settings.ReadValue(KeyStreamDevice, _streamDevice) ?? string.Empty;
            _streamOutputDevice = Settings.ReadValue(KeyStreamOutputDevice, _streamOutputDevice) ?? string.Empty;
            _desktopMonitor = Settings.ReadValue(KeyDesktopMonitor, _desktopMonitor) ?? string.Empty;
            _desktopFollowCursor = Settings.ReadValue(KeyDesktopFollowCursor, _desktopFollowCursor);
            _desktopBrightness = SettingsCatalog.DesktopBrightness.Clamp(Settings.ReadValue(KeyDesktopBrightness, _desktopBrightness));
            _screenShareQuality = ReadEnum(KeyScreenShareQuality, _screenShareQuality);
            if (!Enum.IsDefined(_screenShareQuality)) _screenShareQuality = Casting.ScreenCastQuality.Hd1080p30;
            // a plain token an older build left gets sealed here
            if (Settings.HasValue(KeyDesktopPortalToken))
                _desktopPortalToken = Settings.ReadSecret(KeyDesktopPortalToken);
            _microphoneMuted = Settings.ReadValue(KeyMicrophoneMuted, _microphoneMuted);
            _micMode = ReadEnum(KeyMicMode, _micMode);
            if (!Enum.IsDefined(_micMode)) _micMode = Audio.MicMode.Open;
            _micStart = ReadEnum(KeyMicStart, _micStart);
            if (!Enum.IsDefined(_micStart)) _micStart = Audio.MicStart.Remember;
            _voiceNormalization = Settings.ReadValue(KeyVoiceNormalization, _voiceNormalization);
            _noiseSuppression = Settings.ReadValue(KeyNoiseSuppression, _noiseSuppression);
            _noiseGateThreshold = SettingsCatalog.NoiseGateThreshold.Clamp(Settings.ReadValue(KeyNoiseGateThreshold, _noiseGateThreshold));
            _noiseGateAttack = SettingsCatalog.NoiseGateAttack.Clamp(Settings.ReadValue(KeyNoiseGateAttack, _noiseGateAttack));
            _noiseGateHold = SettingsCatalog.NoiseGateHold.Clamp(Settings.ReadValue(KeyNoiseGateHold, _noiseGateHold));
            _noiseGateRelease = SettingsCatalog.NoiseGateRelease.Clamp(Settings.ReadValue(KeyNoiseGateRelease, _noiseGateRelease));
            _normalizationThreshold = SettingsCatalog.NormalizationThreshold.Clamp(Settings.ReadValue(KeyNormalizationThreshold, _normalizationThreshold));
            _voiceTargetLevel = SettingsCatalog.VoiceTargetLevel.Clamp(Settings.ReadValue(KeyVoiceTargetLevel, _voiceTargetLevel));
            _microphoneGain = SettingsCatalog.MicrophoneGain.Clamp(Settings.ReadValue(KeyMicrophoneGain, _microphoneGain));
            _videoCookiesBrowser = ReadEnum(KeyVideoCookiesBrowser, _videoCookiesBrowser);
            _videoMaxHeight = SettingsCatalog.VideoMaxHeight.ClampInt(Settings.ReadValue(KeyVideoMaxHeight, _videoMaxHeight));
            _createCloudVariablesOnImport = Settings.ReadValue(KeyCreateCloudVariablesOnImport, _createCloudVariablesOnImport);
            int assetCache = Settings.ReadValue(KeyAssetCacheGigabytes, 0);
            _assetCacheGigabytes = assetCache <= 0 ? 0 : SettingsCatalog.AssetCacheGigabytes.ClampInt(assetCache);
            _natNode = (Settings.ReadValue(KeyNatNode, _natNode) ?? string.Empty).Trim();
            _ipv6 = Settings.ReadValue(KeyIpv6, _ipv6);
            _portForwarding = Settings.ReadValue(KeyPortForwarding, _portForwarding);
            _natPunch = Settings.ReadValue(KeyNatPunch, _natPunch);
            _natRelay = Settings.ReadValue(KeyNatRelay, _natRelay);
            _tcpFallback = Settings.ReadValue(KeyTcpFallback, _tcpFallback);
            _preferQuic = Settings.ReadValue(KeyPreferQuic, _preferQuic);
            _steamJoin = ReadEnum(KeySteamConnections, _steamJoin);
            _lanDiscovery = Settings.ReadValue(KeyLanDiscovery, _lanDiscovery);
            _hostingPort = SettingsCatalog.HostingPort.ClampOptionalInt(Settings.ReadValue(KeyHostingPort, _hostingPort));
            _defaultJoinLevel = SettingsCatalog.DefaultJoinLevel.Clamp(ReadEnum(KeyDefaultJoinLevel, _defaultJoinLevel));
            PushNetworkOptions();
            _vsync = Settings.ReadValue(KeyVSync, _vsync);
            int fps = Settings.ReadValue(KeyMaxFps, _maxFps);
            _maxFps = SettingsCatalog.MaxFps.ClampOptionalInt(fps);
            int bgFps = Settings.ReadValue(KeyBackgroundFps, _backgroundFps);
            _backgroundFps = SettingsCatalog.BackgroundFps.ClampOptionalInt(bgFps);
            _fullscreen = Settings.ReadValue(KeyFullscreen, _fullscreen);
            _renderScale = SettingsCatalog.RenderScale.Clamp(Settings.ReadValue(KeyRenderScale, _renderScale));
            _fieldOfView = SettingsCatalog.FieldOfView.Clamp(Settings.ReadValue(KeyFieldOfView, _fieldOfView));
            _viewZoomMin = SettingsCatalog.ViewZoom.Clamp(Settings.ReadValue(KeyViewZoomMin, _viewZoomMin));
            _viewZoomMax = System.Math.Max(_viewZoomMin, SettingsCatalog.ViewZoom.Clamp(Settings.ReadValue(KeyViewZoomMax, _viewZoomMax)));
            _viewZoom = System.Math.Clamp(Settings.ReadValue(KeyViewZoom, _viewZoom), _viewZoomMin, _viewZoomMax);
            _viewZoomToggles = Settings.ReadValue(KeyViewZoomToggles, _viewZoomToggles);
            _viewZoomKeeps = Settings.ReadValue(KeyViewZoomKeeps, _viewZoomKeeps);
            _freeLookToggles = Settings.ReadValue(KeyFreeLookToggles, _freeLookToggles);
            _dynamicResolution = Settings.ReadValue(KeyDynamicResolution, _dynamicResolution);
            _upscaler = SettingsCatalog.Upscaler.ClampInt(Settings.ReadValue(KeyUpscaler, _upscaler));
            _resolutionHeight = System.Math.Max(0, Settings.ReadValue(KeyResolutionHeight, _resolutionHeight));
            _maxTextureSize = SnapTextureSize(Settings.ReadValue(KeyMaxTextureSize, DefaultMaxTextureSize));
            if (Engine.UseConstrainedResources && !Settings.ReadValue(KeyMobileTextureCeiling, false))
            {
                if (_maxTextureSize == 0)
                    _maxTextureSize = DefaultMaxTextureSize;
                Settings.WriteValue(KeyMaxTextureSize, _maxTextureSize);
                Settings.WriteValue(KeyMobileTextureCeiling, true);
            }
            _reflectionsEnabled = Settings.ReadValue(KeyReflectionsEnabled, _reflectionsEnabled);
            _separateRenderThread = Settings.ReadValue(KeySeparateRenderThread, _separateRenderThread);
            _lodBias = SettingsCatalog.LodBias.Clamp(Settings.ReadValue(KeyLodBias, _lodBias));
            float meshLod = Settings.ReadValue(KeyMeshLodThreshold, _meshLodThreshold);
            _meshLodThreshold = SettingsCatalog.MeshLodThreshold.ClampOptional(meshLod);
            _shadowDistanceScale = SettingsCatalog.ShadowDistanceScale.Clamp(Settings.ReadValue(KeyShadowDistanceScale, _shadowDistanceScale));
            _shadowedLights = SettingsCatalog.ShadowedLights.ClampInt(Settings.ReadValue(KeyShadowedLights, _shadowedLights));
            _shadowedLightsVR = SettingsCatalog.ShadowedLights.ClampInt(Settings.ReadValue(KeyShadowedLightsVR, _shadowedLightsVR));
            _movingShadowRate = SettingsCatalog.MovingShadowRate.ClampOptionalInt(Settings.ReadValue(KeyMovingShadowRate, _movingShadowRate));
            _reduceDistantAvatars = Settings.ReadValue(KeyReduceDistantAvatars, _reduceDistantAvatars);
            _avatarShadowDistance = SettingsCatalog.AvatarShadowDistance.ClampOptional(Settings.ReadValue(KeyAvatarShadowDistance, _avatarShadowDistance));
            _avatarDrawDistance = SettingsCatalog.AvatarDrawDistance.ClampOptional(Settings.ReadValue(KeyAvatarDrawDistance, _avatarDrawDistance));
            _avatarStandInDistance = SettingsCatalog.AvatarStandInDistance.ClampOptional(Settings.ReadValue(KeyAvatarStandInDistance, _avatarStandInDistance));
            _avatarFullDetailCount = SettingsCatalog.AvatarFullDetailCount.ClampOptionalInt(Settings.ReadValue(KeyAvatarFullDetailCount, _avatarFullDetailCount));
            _othersAvatarShaders = System.Math.Clamp(Settings.ReadValue(KeyOthersAvatarShaders, _othersAvatarShaders), 0, OthersAvatarShaderOptions.Length - 1);
            _avatarsDrawn = SettingsCatalog.AvatarsDrawn.ClampOptionalInt(Settings.ReadValue(KeyAvatarsDrawn, _avatarsDrawn));
            _avatarMemoryLimit = SettingsCatalog.AvatarMemoryLimit.ClampOptionalInt(Settings.ReadValue(KeyAvatarMemoryLimit, _avatarMemoryLimit));
            _overLimitAvatars = System.Math.Clamp(Settings.ReadValue(KeyOverLimitAvatars, _overLimitAvatars), 0, OverLimitAvatarOptions.Length - 1);
            _avatarFullMemory = SettingsCatalog.AvatarFullMemory.ClampOptionalInt(Settings.ReadValue(KeyAvatarFullMemory, _avatarFullMemory));
            _avatarLightMemory = SettingsCatalog.AvatarFullMemory.ClampOptionalInt(Settings.ReadValue(KeyAvatarLightMemory, _avatarLightMemory));
            _bloom = SettingsCatalog.Bloom.Clamp(Settings.ReadValue(KeyBloom, _bloom));
            _worldPostProcessing = Settings.ReadValue(KeyWorldPostProcessing, _worldPostProcessing);
            _ambientOcclusion = SettingsCatalog.AmbientOcclusion.Clamp(Settings.ReadValue(KeyAmbientOcclusion, _ambientOcclusion));
            _screenSpaceReflections = Settings.ReadValue(KeyScreenSpaceReflections, _screenSpaceReflections);
            _screenSpaceIndirectLighting = Settings.ReadValue(KeyScreenSpaceIndirectLighting, _screenSpaceIndirectLighting);
            _antiAliasing = SnapAntiAliasing(Settings.ReadValue(KeyAntiAliasing, _antiAliasing));
            if (!Settings.ReadValue(KeySharpPanelDefaults, false))
            {
                if (_antiAliasing == 1)
                    _antiAliasing = 2;
                _dynamicResolution = false;
                Settings.WriteValue(KeyAntiAliasing, _antiAliasing);
                Settings.WriteValue(KeyDynamicResolution, _dynamicResolution);
                Settings.WriteValue(KeySharpPanelDefaults, true);
            }
            if (!Settings.ReadValue(KeyMsaaTwoDefault, false))
            {
                if (_antiAliasing == 4)
                    _antiAliasing = 2;
                Settings.WriteValue(KeyAntiAliasing, _antiAliasing);
                Settings.WriteValue(KeyMsaaTwoDefault, true);
            }
            _shadowQuality = System.Math.Clamp(Settings.ReadValue(KeyShadowQuality, _shadowQuality), 0, ShadowQualityOptions.Length - 1);
            _ambientOcclusionQuality = System.Math.Clamp(Settings.ReadValue(KeyAmbientOcclusionQuality, _ambientOcclusionQuality), 0, 2);
            _indirectLightingQuality = System.Math.Clamp(Settings.ReadValue(KeyIndirectLightingQuality, _indirectLightingQuality), 0, 2);
            // the headset rows came out of the shared ones. a value set before then was meant for both modes, so it
            // carries over once and the two go their own way after - xlinka
            if (!Settings.ReadValue(KeyHeadsetEffectsSplit, false))
            {
                CarryToHeadset(KeyAmbientOcclusion, KeyAmbientOcclusionVR, _ambientOcclusion);
                CarryToHeadset(KeyAmbientOcclusionQuality, KeyAmbientOcclusionQualityVR, _ambientOcclusionQuality);
                CarryToHeadset(KeyScreenSpaceIndirectLighting, KeyScreenSpaceIndirectLightingVR, _screenSpaceIndirectLighting);
                CarryToHeadset(KeyIndirectLightingQuality, KeyIndirectLightingQualityVR, _indirectLightingQuality);
                Settings.WriteValue(KeyHeadsetEffectsSplit, true);
            }
            _ambientOcclusionVR = SettingsCatalog.AmbientOcclusion.Clamp(Settings.ReadValue(KeyAmbientOcclusionVR, _ambientOcclusionVR));
            _ambientOcclusionQualityVR = System.Math.Clamp(Settings.ReadValue(KeyAmbientOcclusionQualityVR, _ambientOcclusionQualityVR), 0, 2);
            _screenSpaceIndirectLightingVR = Settings.ReadValue(KeyScreenSpaceIndirectLightingVR, _screenSpaceIndirectLightingVR);
            _indirectLightingQualityVR = System.Math.Clamp(Settings.ReadValue(KeyIndirectLightingQualityVR, _indirectLightingQualityVR), 0, 2);
            _headsetAntiAliasing = SnapAntiAliasing(Settings.ReadValue(KeyHeadsetAntiAliasing, _headsetAntiAliasing));
            _foveatedRendering = System.Math.Clamp(Settings.ReadValue(KeyFoveatedRendering, _foveatedRendering), 0, 3);
            _turnMode = ReadEnum(KeyTurnMode, _turnMode);
            _snapTurnAngle = SettingsCatalog.SnapTurnAngle.Clamp(Settings.ReadValue(KeySnapTurnAngle, _snapTurnAngle));
            _smoothTurnSpeed = SettingsCatalog.SmoothTurnSpeed.Clamp(Settings.ReadValue(KeySmoothTurnSpeed, _smoothTurnSpeed));
            _freeHandTankControls = Settings.ReadValue(KeyFreeHandTankControls, _freeHandTankControls);
            _stillWithBothHandsBusy = Settings.ReadValue(KeyStillWithBothHandsBusy, _stillWithBothHandsBusy);
            _movementDirection = ReadEnum(KeyMovementDirection, _movementDirection);
            _handGrabMode = ReadEnum(KeyHandGrabMode, _handGrabMode);
            if (!Enum.IsDefined(_handGrabMode)) _handGrabMode = HandGrabMode.Palm;
            _physicsGrab = Settings.ReadValue(KeyPhysicsGrab, _physicsGrab);
            _handPosesOnItems = Settings.ReadValue(KeyHandPosesOnItems, _handPosesOnItems);
            _reticleStyle = ReadEnum(KeyReticleStyle, _reticleStyle);
            _gizmoControls = ReadEnum(KeyGizmoControls, GizmoControlStyle.ContextMenu);
            if (!Enum.IsDefined(_gizmoControls)) _gizmoControls = GizmoControlStyle.ContextMenu;
            _hotbarPosition = ReadEnum(KeyHotbarPosition, HotbarEdge.Left);
            if (!Enum.IsDefined(_hotbarPosition)) _hotbarPosition = HotbarEdge.Left;
            _hotbarAlign = ReadEnum(KeyHotbarAlign, HotbarAlignment.Center);
            if (!Enum.IsDefined(_hotbarAlign)) _hotbarAlign = HotbarAlignment.Center;
            _hotbarSpacing = ClampHotbarSpacing(Settings.ReadValue(KeyHotbarSpacing, SettingsCatalog.DefaultHotbarSpacing));
            _reticleSize = SettingsCatalog.ReticleSize.Clamp(Settings.ReadValue(KeyReticleSize, _reticleSize));
            _reticleThickness = SettingsCatalog.ReticleThickness.Clamp(Settings.ReadValue(KeyReticleThickness, _reticleThickness));
            // a reload can bring the other units from the account, that counts as a flip too
            bool imperial = Settings.ReadValue(KeyImperialUnits, _imperialUnits);
            if (imperial != _imperialUnits)
                UnitsVersion++;
            _imperialUnits = imperial;
            _tooltips = Settings.ReadValue(KeyTooltips, _tooltips);
            _tooltipDelay = SettingsCatalog.TooltipDelay.Clamp(Settings.ReadValue(KeyTooltipDelay, _tooltipDelay));
            _scrollSpeed = SettingsCatalog.ScrollSpeed.Clamp(Settings.ReadValue(KeyScrollSpeed, _scrollSpeed));
            _dashDistance = SettingsCatalog.DashDistance.Clamp(Settings.ReadValue(KeyDashDistance, _dashDistance));
            _dashHeight = SettingsCatalog.DashHeight.Clamp(Settings.ReadValue(KeyDashHeight, _dashHeight));
            _dashSize = SettingsCatalog.DashSize.Clamp(Settings.ReadValue(KeyDashSize, _dashSize));
            _dashTilt = ReadEnum(KeyDashTilt, DashLean.Upright);
            if (!Enum.IsDefined(_dashTilt)) _dashTilt = DashLean.Upright;
            _dashPitch = SettingsCatalog.DashPitch.Clamp(Settings.ReadValue(KeyDashPitch, _dashPitch));
            _smallMenuPlace = ReadEnum(KeySmallMenuPlace, MenuPlace.OnHand);
            if (!Enum.IsDefined(_smallMenuPlace)) _smallMenuPlace = MenuPlace.OnHand;
            _smallMenuSize = SettingsCatalog.SmallMenuSize.Clamp(Settings.ReadValue(KeySmallMenuSize, _smallMenuSize));
            _menuDistance = SettingsCatalog.MenuDistance.Clamp(Settings.ReadValue(KeyMenuDistance, _menuDistance));
            _menuHeight = SettingsCatalog.MenuHeight.Clamp(Settings.ReadValue(KeyMenuHeight, _menuHeight));
            _menuTurn = SettingsCatalog.MenuTurn.Clamp(Settings.ReadValue(KeyMenuTurn, _menuTurn));
            _menuSize = SettingsCatalog.MenuSize.Clamp(Settings.ReadValue(KeyMenuSize, _menuSize));
            _contextMenuSize = SettingsCatalog.ContextMenuSize.Clamp(Settings.ReadValue(KeyContextMenuSize, _contextMenuSize));
            _contextMenuSizeVR = SettingsCatalog.ContextMenuSize.Clamp(Settings.ReadValue(KeyContextMenuSizeVR, _contextMenuSizeVR));
            _contextMenuItems = SettingsCatalog.ContextMenuItems.ClampInt(Settings.ReadValue(KeyContextMenuItems, _contextMenuItems));
            _uiSize = SettingsCatalog.UiSize.Clamp(Settings.HasValue(KeyDeviceUiSize) ? Settings.ReadValue(KeyDeviceUiSize, _uiSize)
                : TakeAccountUiSize(_uiSize));
            // after both anti-aliasing rows are read, see ApplyScreenEffectsFault
            ApplyScreenEffectsFault(false);
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"EngineSettings: failed to load: {ex.Message}");
        }

        RememberStored();
        _dirty = false;
        if (!_micStartDone)
        {
            _micStartDone = true;
            if (_micStart != Audio.MicStart.Remember)
                MicrophoneMuted = _micStart == Audio.MicStart.Muted;
        }
    }

    // only diffs from the store are written, an unchanged key stays absent so its default can still move
    // and it never reaches the account as a fresh change beating another computers value
    private const double SaveDelaySeconds = 1.0;

    private static readonly Dictionary<string, string> _stored = new(StringComparer.Ordinal);

    // defaults as stored. load keeps the live value for a missing key so removing a key alone changes fuck all
    // reset writes this, reloads, then removes the key, see SettingsTransfer
    private static readonly Dictionary<string, string> _defaults = new(StringComparer.Ordinal);

    public static bool TryGetDefault(string key, out string value)
    {
        Load();
        return _defaults.TryGetValue(key, out value!);
    }
    private static long _changedAt;

    // every frame from the engine update on the main thread, where the store's listeners expect it
    public static void SaveIfDue()
    {
        if (_dirty && System.Diagnostics.Stopwatch.GetElapsedTime(_changedAt).TotalSeconds >= SaveDelaySeconds)
            Commit();
    }

    public static void Commit()
    {
        // before Load a change cant be told apart from a default, every default would record as a choice
        if (!_loaded)
            return;
        _dirty = false;
        try
        {
            foreach (var (key, value) in Current())
            {
                if (_stored.TryGetValue(key, out var stored) && stored == value)
                    continue;
                Settings.WriteValue(key, value);
                _stored[key] = value;
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"EngineSettings: failed to save: {ex.Message}");
        }
    }

    private static void RememberStored()
    {
        _stored.Clear();
        foreach (var (key, value) in Current())
            _stored[key] = value;
    }

    private static string Text<T>(T value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    private static IEnumerable<(string Key, string Value)> Current()
    {
        yield return (KeyMouseSensitivity, Text(_mouseSensitivity));
        yield return (KeyMouseSmoothing, Text(_mouseSmoothing));
        yield return (KeyStickLookSpeed, Text(_stickLookSpeed));
        yield return (KeyInvertStickLook, Text(_invertStickLook));
        yield return (KeyLaserSmoothing, Text(_laserSmoothing));
        yield return (KeyTrackerSmoothingHands, Text(_trackerSmoothingHands));
        yield return (KeyTrackerSmoothingHips, Text(_trackerSmoothingHips));
        yield return (KeyTrackerSmoothingFeet, Text(_trackerSmoothingFeet));
        yield return (KeyTrackerSmoothingOther, Text(_trackerSmoothingOther));
        yield return (KeyHapticsStrength, Text(_hapticsStrength));
        yield return (KeyGripPressure, Text(_gripPressure));
        yield return (KeyHandOffsetOn, Text(_handOffsetOn));
        yield return (KeyHandOffsetPosX, Text(_handOffsetPosX));
        yield return (KeyHandOffsetPosY, Text(_handOffsetPosY));
        yield return (KeyHandOffsetPosZ, Text(_handOffsetPosZ));
        yield return (KeyHandOffsetPitch, Text(_handOffsetPitch));
        yield return (KeyHandOffsetYaw, Text(_handOffsetYaw));
        yield return (KeyHandOffsetRoll, Text(_handOffsetRoll));
        yield return (KeyLaserOffsetOn, Text(_laserOffsetOn));
        yield return (KeyLaserOffsetPosX, Text(_laserOffsetPosX));
        yield return (KeyLaserOffsetPosY, Text(_laserOffsetPosY));
        yield return (KeyLaserOffsetPosZ, Text(_laserOffsetPosZ));
        yield return (KeyLaserOffsetPitch, Text(_laserOffsetPitch));
        yield return (KeyLaserOffsetYaw, Text(_laserOffsetYaw));
        yield return (KeyLaserOffsetRoll, Text(_laserOffsetRoll));
        yield return (KeyNoclipSpeed, Text(_noclipSpeed));
        yield return (KeyPreferredLocomotion, Text(_preferredLocomotion));
        yield return (KeyPrimaryHand, _primaryHand.ToString());
        yield return (KeyPhotoSize, Text(_photoSize));
        yield return (KeyPhotoEncoding, _photoEncoding.ToString());
        yield return (KeyPhotoTimerSeconds, Text(_photoTimerSeconds));
        yield return (KeyHandFrame, Text(_handFrame));
        yield return (KeyPhotosToInventory, Text(_photosToInventory));
        yield return (KeyShowCapture, Text(_showCapture));
        yield return (KeyUserHeight, Text(_userHeight));
        yield return (KeyHeightAsked, Text(_heightAsked));
        yield return (KeyArmReach, Text(_armReach));
        yield return (KeyHandSpacing, Text(_handSpacing));
        yield return (KeySeatedMode, Text(_seatedMode));
        yield return (KeySeatedHeadHeight, Text(_seatedHeadHeight));
        yield return (KeyAvatarArrival, Text(_avatarArrival));
        yield return (KeyBabbleTracking, Text(_babbleTracking));
        yield return (KeyBabblePort, Text(_babblePort));
        yield return (KeySteamLinkFace, Text(_steamLinkFace));
        yield return (KeySteamLinkPort, Text(_steamLinkPort));
        yield return (KeyVrcFaceTracking, Text(_vrcFaceTracking));
        yield return (KeyVrcFaceTrackingPort, Text(_vrcFaceTrackingPort));
        yield return (KeyPimaxEyes, _pimaxEyes.ToString());
        yield return (KeyPimaxEyePort, Text(_pimaxEyePort));
        yield return (KeySlimeVrTrackingEnabled, Text(_slimeVrTrackingEnabled));
        yield return (KeySlimeVrServerAddress, _slimeVrServerAddress);
        yield return (KeySlimeVrListenPort, Text(_slimeVrListenPort));
        yield return (KeySlimeVrServerPort, Text(_slimeVrServerPort));
        yield return (KeyPicoMotionTrackingEnabled, Text(_picoMotionTrackingEnabled));
        yield return (KeyHeadsetEyeTracking, Text(_headsetEyeTracking));
        yield return (KeyVirtualDesktopFace, Text(_virtualDesktopFace));
        yield return (KeySRanipalTracking, Text(_sranipalTracking));
        yield return (KeyEyeSpeed, Text(_eyeSpeed));
        yield return (KeyBlinkSpeed, Text(_blinkSpeed));
        yield return (KeyNameplates, _nameplates.ToString());
        yield return (KeyUiMode, _uiMode.ToString());
        yield return (KeyUiModeDue, Text(_uiModeDue));
        yield return (KeyChatBubbles, Text(_showChatBubbles));
        yield return (KeyDesktopChat, Text(_showDesktopChat));
        yield return (KeyChatOsc, Text(_chatOsc));
        yield return (KeyChatOscPort, Text(_chatOscPort));
        yield return (KeyChatOscReplyPort, Text(_chatOscReplyPort));
        yield return (KeyNoticeJoins, Text(_noticeJoins));
        yield return (KeyNoticeLeaves, Text(_noticeLeaves));
        yield return (KeyNoticeFriendsOnline, Text(_noticeFriendsOnline));
        yield return (KeyNoticeJoinAsks, Text(_noticeJoinAsks));
        yield return (KeyNoticeCorner, _noticeCorner.ToString());
        yield return (KeyNoticeSoundMessages, Text(_noticeSoundMessages));
        yield return (KeyNoticeSoundInvites, Text(_noticeSoundInvites));
        yield return (KeyNoticeSoundJoins, Text(_noticeSoundJoins));
        yield return (KeyNoticeSoundOnline, Text(_noticeSoundOnline));
        yield return (KeyNoticeMute, Text(_noticeMute));
        yield return (KeyNoticeLowBattery, Text(_noticeLowBattery));
        yield return (KeyNoticeSoundMute, Text(_noticeSoundMute));
        yield return (KeyMasterVolume, Text(_masterVolume));
        yield return (KeySoundEffectVolume, Text(_soundEffectVolume));
        yield return (KeyMultimediaVolume, Text(_multimediaVolume));
        yield return (KeyVoiceVolume, Text(_voiceVolume));
        yield return (KeyVoiceDirectionality, Text(_voiceDirectionality));
        yield return (KeyVoiceFalloff, Text(_voiceFalloff));
        yield return (KeyVoiceHearingRange, Text(_voiceHearingRange));
        yield return (KeyUIVolume, Text(_uiVolume));
        yield return (KeyMasterMuted, Text(_masterMuted));
        yield return (KeySoundEffectMuted, Text(_soundEffectMuted));
        yield return (KeyMultimediaMuted, Text(_multimediaMuted));
        yield return (KeyVoiceMuted, Text(_voiceMuted));
        yield return (KeyUIMuted, Text(_uiMuted));
        yield return (KeyWhisperAttenuationVolume, Text(_whisperAttenuationVolume));
        yield return (KeyDefaultStreamBitrateKbps, Text(_defaultStreamBitrateKbps));
        yield return (KeyAudioInputDevice, Text(_audioInputDevice));
        yield return (KeyAudioOutputDevice, Text(_audioOutputDevice));
        yield return (KeySpeakerLayout, _speakerLayout.ToString());
        yield return (KeyStreamDevice, Text(_streamDevice));
        yield return (KeyStreamOutputDevice, Text(_streamOutputDevice));
        yield return (KeyDesktopMonitor, Text(_desktopMonitor));
        yield return (KeyDesktopFollowCursor, Text(_desktopFollowCursor));
        yield return (KeyDesktopBrightness, Text(_desktopBrightness));
        yield return (KeyScreenShareQuality, _screenShareQuality.ToString());
        yield return (KeyMicrophoneMuted, Text(_microphoneMuted));
        yield return (KeyMicMode, _micMode.ToString());
        yield return (KeyMicStart, _micStart.ToString());
        yield return (KeyVoiceNormalization, Text(_voiceNormalization));
        yield return (KeyNoiseSuppression, Text(_noiseSuppression));
        yield return (KeyNoiseGateThreshold, Text(_noiseGateThreshold));
        yield return (KeyNoiseGateAttack, Text(_noiseGateAttack));
        yield return (KeyNoiseGateHold, Text(_noiseGateHold));
        yield return (KeyNoiseGateRelease, Text(_noiseGateRelease));
        yield return (KeyNormalizationThreshold, Text(_normalizationThreshold));
        yield return (KeyVoiceTargetLevel, Text(_voiceTargetLevel));
        yield return (KeyMicrophoneGain, Text(_microphoneGain));
        yield return (KeyVideoCookiesBrowser, _videoCookiesBrowser.ToString());
        yield return (KeyVideoMaxHeight, Text(_videoMaxHeight));
        yield return (KeyAssetCacheGigabytes, Text(_assetCacheGigabytes));
        yield return (KeyCreateCloudVariablesOnImport, Text(_createCloudVariablesOnImport));
        yield return (KeyNatNode, Text(_natNode));
        yield return (KeyIpv6, Text(_ipv6));
        yield return (KeyPortForwarding, Text(_portForwarding));
        yield return (KeyNatPunch, Text(_natPunch));
        yield return (KeyNatRelay, Text(_natRelay));
        yield return (KeyTcpFallback, Text(_tcpFallback));
        yield return (KeyPreferQuic, Text(_preferQuic));
        yield return (KeySteamConnections, _steamJoin.ToString());
        yield return (KeyLanDiscovery, Text(_lanDiscovery));
        yield return (KeyHostingPort, Text(_hostingPort));
        yield return (KeyDefaultJoinLevel, _defaultJoinLevel.ToString());
        yield return (KeyVSync, Text(_vsync));
        yield return (KeyMaxFps, Text(_maxFps));
        yield return (KeyBackgroundFps, Text(_backgroundFps));
        yield return (KeyFullscreen, Text(_fullscreen));
        yield return (KeyRenderScale, Text(_renderScale));
        yield return (KeyFieldOfView, Text(_fieldOfView));
        yield return (KeyViewZoom, Text(_viewZoom));
        yield return (KeyViewZoomMin, Text(_viewZoomMin));
        yield return (KeyViewZoomMax, Text(_viewZoomMax));
        yield return (KeyViewZoomToggles, Text(_viewZoomToggles));
        yield return (KeyViewZoomKeeps, Text(_viewZoomKeeps));
        yield return (KeyFreeLookToggles, Text(_freeLookToggles));
        yield return (KeyDynamicResolution, Text(_dynamicResolution));
        yield return (KeyUpscaler, Text(_upscaler));
        yield return (KeyResolutionHeight, Text(_resolutionHeight));
        yield return (KeyMaxTextureSize, Text(_maxTextureSize));
        yield return (KeyReflectionsEnabled, Text(_reflectionsEnabled));
        yield return (KeySeparateRenderThread, Text(_separateRenderThread));
        yield return (KeyLodBias, Text(_lodBias));
        yield return (KeyMeshLodThreshold, Text(_meshLodThreshold));
        yield return (KeyShadowDistanceScale, Text(_shadowDistanceScale));
        yield return (KeyShadowedLights, Text(_shadowedLights));
        yield return (KeyShadowedLightsVR, Text(_shadowedLightsVR));
        yield return (KeyMovingShadowRate, Text(_movingShadowRate));
        yield return (KeyReduceDistantAvatars, Text(_reduceDistantAvatars));
        yield return (KeyAvatarShadowDistance, Text(_avatarShadowDistance));
        yield return (KeyAvatarDrawDistance, Text(_avatarDrawDistance));
        yield return (KeyAvatarStandInDistance, Text(_avatarStandInDistance));
        yield return (KeyAvatarFullDetailCount, Text(_avatarFullDetailCount));
        yield return (KeyOthersAvatarShaders, Text(_othersAvatarShaders));
        yield return (KeyAvatarsDrawn, Text(_avatarsDrawn));
        yield return (KeyAvatarMemoryLimit, Text(_avatarMemoryLimit));
        yield return (KeyOverLimitAvatars, Text(_overLimitAvatars));
        yield return (KeyAvatarFullMemory, Text(_avatarFullMemory));
        yield return (KeyAvatarLightMemory, Text(_avatarLightMemory));
        yield return (KeyBloom, Text(_bloom));
        yield return (KeyWorldPostProcessing, Text(_worldPostProcessing));
        yield return (KeyAmbientOcclusion, Text(_ambientOcclusion));
        yield return (KeyScreenSpaceReflections, Text(_screenSpaceReflections));
        yield return (KeyScreenSpaceIndirectLighting, Text(_screenSpaceIndirectLighting));
        yield return (KeyAntiAliasing, Text(_antiAliasing));
        yield return (KeyShadowQuality, Text(_shadowQuality));
        yield return (KeyAmbientOcclusionQuality, Text(_ambientOcclusionQuality));
        yield return (KeyIndirectLightingQuality, Text(_indirectLightingQuality));
        yield return (KeyAmbientOcclusionVR, Text(_ambientOcclusionVR));
        yield return (KeyAmbientOcclusionQualityVR, Text(_ambientOcclusionQualityVR));
        yield return (KeyScreenSpaceIndirectLightingVR, Text(_screenSpaceIndirectLightingVR));
        yield return (KeyIndirectLightingQualityVR, Text(_indirectLightingQualityVR));
        yield return (KeyHeadsetAntiAliasing, Text(_headsetAntiAliasing));
        yield return (KeyFoveatedRendering, Text(_foveatedRendering));
        yield return (KeyTurnMode, _turnMode.ToString());
        yield return (KeySnapTurnAngle, Text(_snapTurnAngle));
        yield return (KeySmoothTurnSpeed, Text(_smoothTurnSpeed));
        yield return (KeyFreeHandTankControls, Text(_freeHandTankControls));
        yield return (KeyStillWithBothHandsBusy, Text(_stillWithBothHandsBusy));
        yield return (KeyMovementDirection, _movementDirection.ToString());
        yield return (KeyHandGrabMode, _handGrabMode.ToString());
        yield return (KeyPhysicsGrab, Text(_physicsGrab));
        yield return (KeyHandPosesOnItems, Text(_handPosesOnItems));
        yield return (KeyReticleStyle, _reticleStyle.ToString());
        yield return (KeyGizmoControls, _gizmoControls.ToString());
        yield return (KeyHotbarPosition, _hotbarPosition.ToString());
        yield return (KeyHotbarAlign, _hotbarAlign.ToString());
        yield return (KeyHotbarSpacing, Text(_hotbarSpacing));
        yield return (KeyReticleSize, Text(_reticleSize));
        yield return (KeyReticleThickness, Text(_reticleThickness));
        yield return (KeyImperialUnits, Text(_imperialUnits));
        yield return (KeyTooltips, Text(_tooltips));
        yield return (KeyTooltipDelay, Text(_tooltipDelay));
        yield return (KeyScrollSpeed, Text(_scrollSpeed));
        yield return (KeyDashDistance, Text(_dashDistance));
        yield return (KeyDashHeight, Text(_dashHeight));
        yield return (KeyDashSize, Text(_dashSize));
        yield return (KeyDashTilt, _dashTilt.ToString());
        yield return (KeyDashPitch, Text(_dashPitch));
        yield return (KeySmallMenuPlace, _smallMenuPlace.ToString());
        yield return (KeySmallMenuSize, Text(_smallMenuSize));
        yield return (KeyMenuDistance, Text(_menuDistance));
        yield return (KeyMenuHeight, Text(_menuHeight));
        yield return (KeyMenuTurn, Text(_menuTurn));
        yield return (KeyMenuSize, Text(_menuSize));
        yield return (KeyContextMenuSize, Text(_contextMenuSize));
        yield return (KeyContextMenuSizeVR, Text(_contextMenuSizeVR));
        yield return (KeyContextMenuItems, Text(_contextMenuItems));
        yield return (KeyDeviceUiSize, Text(_uiSize));
    }

    // enums persist by NAME, an int quietly re-points at another option once a value goes in mid-enum. classic
    private static T ReadEnum<T>(string key, T fallback) where T : struct, Enum
        => Enum.TryParse<T>(Settings.ReadValue(key, fallback.ToString()), ignoreCase: true, out var parsed) ? parsed : fallback;

    // a shared key the store holds gets copied to the headset key, one nobody set stays absent so the headset default
    // applies - xlinka
    private static void CarryToHeadset<T>(string sharedKey, string headsetKey, T shared)
    {
        if (Settings.HasValue(sharedKey) && !Settings.HasValue(headsetKey))
            Settings.WriteValue(headsetKey, Text(shared));
    }

    private static void SetValue<T>(ref T field, T value) where T : IEquatable<T>
    {
        if (field.Equals(value))
            return;
        field = value;
        MarkChanged();
    }

    private static void MarkChanged()
    {
        _dirty = true;
        _changedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        NotifyChanged();
    }

    internal static void ApplyBatch(Action apply)
    {
        _changeBatchDepth++;
        try
        {
            apply();
        }
        finally
        {
            if (--_changeBatchDepth == 0 && _changeBatchPending)
            {
                _changeBatchPending = false;
                Changed?.Invoke();
            }
        }
    }

    private static void NotifyChanged()
    {
        if (_changeBatchDepth > 0)
            _changeBatchPending = true;
        else
            Changed?.Invoke();
    }

    private static void SetEnum<T>(ref T field, T value) where T : struct, Enum
    {
        if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        MarkChanged();
    }
}
