// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Audio;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// VOICE MESSAGES
// hold the mic to record, let go to send. voice chat on the same microphone goes quiet meanwhile via VoiceRecorder,
// the chat going away before the button is let go drops the recording, nothing goes out that wasnt let go of -xlinka
public sealed partial class PeopleScreen
{
    private const float MicWidth = 36f;
    private const double LoadWaitSeconds = 12.0;
    private const double DotBeatSeconds = 0.6;
    // the mixer marks a cue finished from its own thread and an output it never reads, culled or no device, never
    // bloody finishes, so the row also lets go once the clips own length has gone by -xlinka
    private const double EndSlackSeconds = 0.3;

    private Slot? _voiceField;
    private Slot? _voiceStrip;
    private RoundedPanel? _voiceDot;
    private Text? _voiceLabel;
    private ColorDriver? _micFill;

    private VoiceRecorder? _voiceRecorder;
    private string _voiceFor = string.Empty;
    private double _voiceStopAt = double.NaN;
    private bool _voiceFinishing;

    private Slot? _voicePlayerSlot;
    private StaticAudioClip? _voiceClip;
    private AudioCuePlayer? _voiceCue;
    private string? _voicePlaying;
    private string? _voicePlayingHash;
    private bool _voiceBusy;
    private double _voiceSince;
    private double _voiceEndsAt = double.PositiveInfinity;
    // lengths read off the sound itself by hash, a fetched or sent one knows its own -xlinka
    private readonly Dictionary<string, double> _voiceSeconds = new(StringComparer.Ordinal);
    private readonly List<PeopleVoiceTemplate> _voiceTemplates = new();

    // the mic sits between the field and Send, the strip takes the field's place while it listens -xlinka
    private void BuildVoice(Slot compose, Slot field)
    {
        _voiceField = field;
        var cell = SettingsUI.Child(compose, "Voice", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(SendWidth + 12f + MicWidth), -17f), new float2(-(SendWidth + 12f), 17f));
        var plate = SettingsUI.Panel(cell, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var button = cell.AttachComponent<Button>();
        // a hold control, the press lasts until the trigger is let go not until it eases off a deep click -xlinka
        button.KeepPressUntilRelease.Value = true;
        LocaleTextRegistry.Bind(button.Tip, PeopleLocale.VoiceHold);
        button.Pressed += _ => StartVoice();
        button.Released += _ => ReleaseVoice();
        _micFill = button.AddColorDriver(plate.Color, color.Transparent, InteractionColorMode.Direct);
        PaintMic(false);
        var glyph = SettingsUI.Child(cell, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-9f, -9f), new float2(9f, 9f));
        var image = glyph.AttachComponent<Image>();
        if (_dashboard != null)
            image.Texture.Target = _dashboard.IconProvider("mic");
        image.PreserveAspect.Value = true;
        image.InteractionTarget.Value = false;
        image.Tint.Value = DashTheme.Text;

        var rect = SettingsUI.Rect(field);
        _voiceStrip = SettingsUI.Child(compose, "Recording", rect.AnchorMin.Value, rect.AnchorMax.Value, rect.OffsetMin.Value, rect.OffsetMax.Value);
        SettingsUI.Panel(_voiceStrip, DashTheme.Field, DashTheme.Negative.WithAlpha(0.55f), DashTheme.RadiusControl);
        var dot = SettingsUI.Child(_voiceStrip, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(12f, -5f), new float2(22f, 5f));
        _voiceDot = SettingsUI.Panel(dot, DashTheme.Negative, color.Transparent, 5f);
        _voiceLabel = SettingsUI.Label(_voiceStrip, "Text", _fonts.Body, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(32f, 0f), new float2(-10f, 0f));
        _voiceStrip.ActiveSelf.Value = false;
    }

    private void PaintMic(bool recording)
    {
        var fill = _micFill;
        if (fill == null || fill.IsDestroyed)
            return;
        var rest = recording ? DashTheme.Negative : color.Transparent;
        fill.NormalColor.Value = rest;
        fill.HighlightColor.Value = recording ? DashTheme.NegativeHover : DashTheme.GlassCardHover;
        fill.PressedColor.Value = recording ? DashTheme.Negative : DashTheme.GlassCardPressed;
        fill.DisabledColor.Value = rest;
        fill.Apply();
    }

    private void ShowRecording(bool recording)
    {
        PeopleShow.Set(_voiceStrip, recording);
        PeopleShow.Set(_voiceField, !recording);
        PaintMic(recording);
        if (recording)
            PaintRecording();
    }

    private void PaintRecording()
    {
        var recorder = _voiceRecorder;
        if (recorder == null)
            return;
        if (_voiceLabel != null && !_voiceLabel.IsDestroyed)
            ListingStyle.SetText(_voiceLabel, PeopleLocale.VoiceRecording(VoiceMessages.Elapsed(recorder.Seconds)).Resolve());
        if (_voiceDot != null && !_voiceDot.IsDestroyed)
        {
            bool lit = ((long)(Clock / DotBeatSeconds) & 1) == 0;
            SettingsUI.SetFill(_voiceDot, lit ? DashTheme.Negative : DashTheme.Negative.WithAlpha(0.3f));
        }
    }

    // RECORDING

    private void StartVoice()
    {
        if (_voiceRecorder != null || _voiceFinishing || IsDestroyed)
            return;
        string person = _personId;
        if (person.Length == 0 || !ComposeShown() || Social == null || !SignedIn)
            return;
        var input = Engine.Current?.AudioSystem?.DefaultAudioInput;
        // the sound goes up to the content store, which takes nothing new from an unverified account -xlinka
        string? refusal = input == null ? PeopleLocale.VoiceNoMic.Resolve() : AccountEmail.SavesHeld ? PeopleLocale.VoiceVerify.Resolve() : null;
        if (input == null || refusal != null)
        {
            _paneError = refusal;
            _paneNotice = null;
            _paneDirty = true;
            return;
        }
        // a message playing out of the speakers would end up in its own reply -xlinka
        StopVoicePlayback();
        var recorder = new VoiceRecorder(input, raw: false, keepStereo: false, VoiceMessages.MaxSeconds, VoiceMessages.StartThreshold, isMessage: true);
        try
        {
            recorder.Start();
        }
        catch (Exception ex)
        {
            recorder.Dispose();
            _paneError = PeopleLocale.VoiceFailed(ex.Message).Resolve();
            _paneDirty = true;
            return;
        }
        _voiceRecorder = recorder;
        _voiceFor = person;
        _voiceStopAt = double.NaN;
        if (_composeInput != null && _composeInput.IsFocused)
            _composeInput.Unfocus();
        if (_paneError != null || _paneNotice != null)
        {
            _paneError = null;
            _paneNotice = null;
            _paneDirty = true;
        }
        ShowRecording(true);
    }

    // the last word is still on its way through the voice chain, so the recorder runs on a moment -xlinka
    private void ReleaseVoice()
    {
        if (_voiceRecorder == null || !double.IsNaN(_voiceStopAt))
            return;
        _voiceStopAt = Clock + VoiceMessages.TailSeconds;
        ShowRecording(false);
    }

    private void CancelVoice()
    {
        var recorder = _voiceRecorder;
        _voiceRecorder = null;
        _voiceFor = string.Empty;
        _voiceStopAt = double.NaN;
        recorder?.Dispose();
        ShowRecording(false);
    }

    private void TickVoice()
    {
        var recorder = _voiceRecorder;
        if (recorder != null)
        {
            if (!_chatVisible || _pane != PaneView.Person || _tab != PersonTab.Chat
                || !string.Equals(_voiceFor, _personId, StringComparison.Ordinal) || RelationOf(_voiceFor) != SocialRelations.Friend)
                CancelVoice();
            else if (!double.IsNaN(_voiceStopAt) ? Clock >= _voiceStopAt : recorder.LimitReached)
                FinishVoice();
            else if (double.IsNaN(_voiceStopAt))
                PaintRecording();
        }
        TickPlayback();
    }

    private void FinishVoice()
    {
        var recorder = _voiceRecorder;
        if (recorder == null)
            return;
        _voiceRecorder = null;
        string person = _voiceFor;
        _voiceFor = string.Empty;
        _voiceStopAt = double.NaN;
        bool limit = recorder.LimitReached;
        recorder.Stop();
        ShowRecording(false);
        _voiceFinishing = true;
        var world = World;
        _ = Task.Run(() =>
        {
            byte[]? bytes = null;
            double seconds = 0.0;
            string? problem = null;
            try
            {
                var clip = recorder.Finish();
                if (clip != null)
                {
                    seconds = clip.Duration;
                    bytes = VoiceRecorder.Encode(clip, RecordingFormat.Opus, voice: true).Bytes;
                }
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            finally
            {
                recorder.Dispose();
            }
            OnUi(world, () => VoiceReady(person, bytes, seconds, problem, limit));
        });
    }

    private void VoiceReady(string person, byte[]? bytes, double seconds, string? problem, bool limit)
    {
        _voiceFinishing = false;
        if (IsDestroyed)
            return;
        if (bytes == null)
        {
            if (problem != null)
                _paneError = PeopleLocale.VoiceFailed(problem).Resolve();
            else
                _paneNotice = PeopleLocale.VoiceNothing.Resolve();
            _paneDirty = true;
            return;
        }
        if (person.Length == 0 || RelationOf(person) != SocialRelations.Friend)
            return;
        string hash = VoiceMessages.HashOf(bytes);
        _voiceSeconds[hash] = seconds;
        // kept here as well, so playing your own back needs nothing from the service -xlinka
        var db = Engine.Current?.LocalDB;
        if (db != null)
            _ = db.SaveAssetAsync(bytes, VoiceMessages.Extension);
        var item = new ChatItemInfo
        {
            Name = VoiceMessages.NameFor(seconds),
            Kind = VoiceMessages.Kind,
            FileHash = hash,
            FileBytes = bytes.LongLength,
        };
        Queue(person, new ChatMessageInfo { Kind = "Item", Item = item }, bytes, seconds);
        if (limit)
        {
            _paneNotice = PeopleLocale.VoiceLimit((int)(VoiceMessages.MaxSeconds / 60.0)).Resolve();
            _paneDirty = true;
        }
    }

    // PLAYING

    private PeopleVoiceItem VoiceItem(ChatMessageInfo message, bool mine, string meta, bool sending, bool failed)
    {
        var item = message.Item!;
        double seconds = _voiceSeconds.TryGetValue(item.FileHash, out var known) ? known : VoiceMessages.SecondsIn(item.Name);
        bool expired = message.ClaimableUntil is DateTime until && until < DateTime.UtcNow;
        bool here = Engine.Current?.LocalDB?.UriForHash(item.FileHash) != null;
        return new PeopleVoiceItem("msg." + message.Id)
        {
            Message = message,
            Mine = mine,
            Meta = meta,
            Seconds = seconds,
            Gone = expired && !here,
            Sending = sending,
            Failed = failed,
        };
    }

    private void ToggleVoice(PeopleVoiceItem voice)
    {
        string id = voice.Message.Id;
        if (string.Equals(_voicePlaying, id, StringComparison.Ordinal))
        {
            StopVoicePlayback();
            return;
        }
        StopVoicePlayback();
        var item = voice.Message.Item;
        if (voice.Gone || item == null || !VoiceMessages.IsContentHash(item.FileHash) || _voiceRecorder != null)
            return;
        string hash = item.FileHash;
        _voicePlaying = id;
        _voicePlayingHash = hash;
        _voiceBusy = true;
        _voiceSince = Clock;
        var db = Engine.Current?.LocalDB;
        if (db?.UriForHash(hash) is { } local)
        {
            LoadVoice(local);
            return;
        }
        var social = Social;
        if (social == null || db == null)
        {
            VoiceUnavailable(id, null);
            return;
        }
        var world = World;
        _ = Task.Run(async () =>
        {
            string? url = null;
            string? problem = null;
            try
            {
                var fetched = await social.FetchVoiceAsync(hash).ConfigureAwait(false);
                if (fetched.Success && fetched.Data != null)
                    url = await db.SaveAssetAsync(fetched.Data, VoiceMessages.Extension, received: true).ConfigureAwait(false);
                else
                    problem = fetched.Message;
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            OnUi(world, () =>
            {
                if (IsDestroyed || !string.Equals(_voicePlaying, id, StringComparison.Ordinal))
                    return;
                if (string.IsNullOrEmpty(url))
                    VoiceUnavailable(id, problem);
                else
                    LoadVoice(url!);
            });
        });
    }

    // another message gets a fresh clip, the old one stays ready until the new address loads and would play instead -xlinka
    private void LoadVoice(string url)
    {
        EnsureVoicePlayer();
        if (_voiceClip == null || _voiceCue == null || _voicePlayerSlot == null)
            return;
        Uri uri;
        try
        {
            uri = new Uri(url);
        }
        catch (UriFormatException)
        {
            VoiceUnavailable(_voicePlaying, null);
            return;
        }
        if (!string.Equals(_voiceClip.URL.Value?.OriginalString, uri.OriginalString, StringComparison.Ordinal))
        {
            if (_voiceClip.URL.Value != null)
            {
                _voiceClip.Destroy();
                _voiceClip = _voicePlayerSlot.AttachComponent<StaticAudioClip>();
                _voiceCue.Clip.Target = _voiceClip;
            }
            _voiceClip.URL.Value = uri;
        }
        _voiceSince = Clock;
    }

    // local only, one player for the whole chat, not replicated or saved -xlinka
    private void EnsureVoicePlayer()
    {
        if (_voiceCue is { IsDestroyed: false } || Slot == null)
            return;
        _voicePlayerSlot = Slot.AddLocalSlot("Voice Player");
        _voicePlayerSlot.Persistent.Value = false;
        _voiceClip = _voicePlayerSlot.AttachComponent<StaticAudioClip>();
        _voiceCue = _voicePlayerSlot.AttachComponent<AudioCuePlayer>();
        _voiceCue.PlayOnEnable.Value = false;
        _voiceCue.Clip.Target = _voiceClip;
        var output = _voicePlayerSlot.AttachComponent<AudioOutput>();
        output.Source.Target = _voiceCue;
        output.Global.Value = true;
        output.SpatialBlend.Value = 0f;
        output.Spatialize.Value = false;
        output.DopplerLevel.Value = 0f;
        output.IgnoreAudioEffects.Value = true;
        output.AudioTypeGroup.Value = AudioTypeGroup.Voice;
    }

    private void TickPlayback()
    {
        string? playing = _voicePlaying;
        float progress = 0f;
        double elapsed = 0.0;
        if (playing != null)
        {
            var cue = _voiceCue;
            var asset = _voiceClip?.Asset;
            if (_voiceBusy)
            {
                if (asset is { IsReady: true } && cue != null && !cue.IsDestroyed && _voiceClip!.URL.Value != null)
                {
                    if (_voicePlayingHash != null && asset.Duration > 0.0)
                        _voiceSeconds[_voicePlayingHash] = asset.Duration;
                    _voiceBusy = false;
                    cue.Cue();
                    _voiceEndsAt = Clock + System.Math.Max(0.0, asset.Duration) + EndSlackSeconds;
                    _paneDirty = true;
                }
                else if (asset?.FailureReason is { } failure && _voiceClip!.URL.Value != null)
                {
                    VoiceUnavailable(playing, failure);
                    playing = null;
                }
                else if (Clock - _voiceSince > LoadWaitSeconds)
                {
                    VoiceUnavailable(playing, null);
                    playing = null;
                }
            }
            else if (cue == null || cue.IsDestroyed || cue.IsFinished || !cue.IsCuePlaying || Clock >= _voiceEndsAt)
            {
                StopVoicePlayback();
                playing = null;
            }
            else
            {
                elapsed = cue.Position;
                double length = cue.ClipLength;
                progress = length > 0.0 ? (float)(elapsed / length) : 0f;
            }
        }
        for (int i = 0; i < _voiceTemplates.Count; i++)
            _voiceTemplates[i].Show(playing, playing != null && _voiceBusy, playing != null && !_voiceBusy, progress, elapsed);
    }

    private void StopVoicePlayback()
    {
        if (_voicePlaying == null)
            return;
        _voicePlaying = null;
        _voicePlayingHash = null;
        _voiceBusy = false;
        _voiceEndsAt = double.PositiveInfinity;
        if (_voiceCue is { IsDestroyed: false } cue)
            cue.StopCue();
    }

    private void VoiceUnavailable(string? id, string? why)
    {
        if (id != null && !string.Equals(_voicePlaying, id, StringComparison.Ordinal))
            return;
        StopVoicePlayback();
        _paneError = string.IsNullOrWhiteSpace(why) ? PeopleLocale.VoiceGone.Resolve() : PeopleLocale.VoiceGoneWhy(why!).Resolve();
        _paneNotice = null;
        _paneDirty = true;
    }

    // what a voice message reads as wherever it is named in a line of text -xlinka
    internal static string VoiceQuote(ChatMessageInfo message)
    {
        double seconds = VoiceMessages.SecondsIn(message.Item?.Name);
        return seconds > 0.0 ? PeopleLocale.VoiceQuote(VoiceMessages.Length(seconds)).Resolve() : PeopleLocale.VoiceLabel.Resolve();
    }

    private void DropVoice()
    {
        CancelVoice();
        StopVoicePlayback();
    }
}
