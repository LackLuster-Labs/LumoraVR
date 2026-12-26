// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Files;
using Lumora.Core.Feedback;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Feedback;

// bugs, ideas and security problems to the team from in game. userspace and this machine only, what's typed lives in
// the draft till the panel closes and is never written anywhere. the form comes from the service, so a template change
// shows up without a game update
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class FeedbackPanel : Component, IKeepsTextFocus
{
    private const string SlotName = "Feedback Panel";
    private const float PanelScale = 0.0009f;
    private const float Width = 640f;
    private const float MostHeight = 820f;
    private const float Pad = FilePanelKit.Pad;
    private const float Inner = Width - 16f - Pad * 2f;
    // shell title bar plus its padding above and below the content
    private const float ShellChrome = 68f;
    private const float HeadTall = 72f;
    private const float StripTall = 50f;
    private const float FootTall = 70f;

    private enum Step
    {
        Reading,
        Unread,
        SignedOut,
        Unverified,
        Refused,
        Write,
        Extras,
        Sending,
        Sent,
        Log,
        Pick,
    }

    // a log as read for this panel, with the words the panel shows for it. what the view shows is what goes
    private sealed record LogView(FeedbackLog Log, string Name, long Bytes);

    private static FeedbackPanel? _current;

    private PanelShell? _shell;
    private Slot? _content;
    private Slot? _view;
    private IAssetProvider<FontSet>? _regular, _strong, _mono;
    private readonly SettingsRowFit _fit = new();
    private FeedbackDraft _draft = new();
    private FeedbackForms? _forms;
    private Step _step = Step.Reading;
    private Step _before = Step.Extras;
    private LogView? _sessionLog, _previousLog;
    private bool _showPrevious;
    private string _notice = string.Empty;
    private color _noticeTint = DashTheme.TextDim;
    private string _refusal = string.Empty;
    private float _progress;
    private FeedbackReceipt? _receipt;
    private FeedbackTicket? _ticketState;
    private bool _copied;
    private int _remaining = FeedbackLimits.PerWindow;
    private DateTime? _resetAt;
    private int _ticket;
    private int _pictureRevision = -1;
    private bool _relayout;
    private CancellationTokenSource? _stop;
    // taken pictures shown from the local store, by the picture they belong to
    private readonly Dictionary<FeedbackPicture, ImageProvider> _previews = new();

    public static FeedbackPanel? Current => _current is { IsDestroyed: false } panel ? panel : null;

    // kind is one of FeedbackKinds. afterCrash ticks the last session's log, for the prompt after an unclean close
    public static void Open(string kind = FeedbackKinds.Bug, bool afterCrash = false)
    {
        var root = Templates.Userspace.LocalRoot;
        if (root == null || root.IsDestroyed)
            return;
        root.World.RunInUpdates(1, () =>
        {
            if (root.IsDestroyed)
                return;
            var panel = Current ?? root.AddSlot(SlotName).AttachComponent<FeedbackPanel>();
            _current = panel;
            panel.Begin(FeedbackKinds.IsKind(kind) ? kind : FeedbackKinds.Bug, afterCrash);
            panel.PlaceInFront();
        });
    }

    private void Begin(string kind, bool afterCrash)
    {
        bool fresh = _shell == null;
        if (fresh)
        {
            Build();
            _draft = new FeedbackDraft(kind);
        }
        Collect();
        _draft.Kind = kind;
        if (afterCrash)
            _draft.SendPreviousLog = true;
        if (_step is Step.Sent or Step.Log or Step.Pick)
            _step = Step.Write;
        if (fresh || _forms == null)
            Read();
        else
        {
            Prefill();
            Show();
        }
    }

    private void Build()
    {
        Slot.Persistent.Value = false;
        var dash = UserspaceDashboard.LocalInstance;
        var fonts = Slot.AddSlot("Fonts");
        _regular = dash?.Font.Target ?? FilePanelKit.Font(fonts, DashTheme.FontRegular);
        _strong = dash?.FontSemibold.Target ?? FilePanelKit.Font(fonts, DashTheme.FontSemibold);
        _mono = dash?.FontMono.Target ?? FilePanelKit.Font(fonts, DashTheme.FontMono);
        _shell = Slot.AttachComponent<PanelShell>();
        _shell.Size.Value = new float2(Width, 480f);
        _shell.Font.Target = _strong;
        _shell.SetTitle(FeedbackLocale.Title);
        _shell.DrawOverWorld();
        _content = _shell.ContentSlot;
        if (_content?.GetComponentInParents<Canvas>() is { } canvas)
        {
            canvas.TopOverlay = true;
            canvas.SortingOrder.Value = UserspaceRenderBands.PanelSortingOrder;
        }
        // measured once here so the first real change seen later is the fonts arriving
        _fit.Update(Inner);
    }

    private void PlaceInFront()
    {
        if (!PanelPlacement.TryHeadFrame(out var eyes, out var yaw))
            return;
        float scale = PanelPlacement.UserspaceScale();
        Slot.GlobalPosition = eyes + yaw * new float3(0f, -0.06f, -0.8f) * scale;
        Slot.GlobalRotation = yaw;
        Slot.GlobalScale = float3.One * (PanelScale * scale);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _scrollbar?.Refresh();
        _logScrollbar?.Refresh();
        // chips and notes were laid out with guessed widths till the fonts came in. a fallback font turning up while
        // someone types in another script moves them too, and building the view then would yank the field mid word,
        // so it waits till nobody's typing. pictures landing wait the same way
        if (_fit.Update(Inner))
            _relayout = true;
        int pictures = _draft.Pictures.Revision;
        if (pictures != _pictureRevision)
        {
            _pictureRevision = pictures;
            if (_step is Step.Write or Step.Extras)
                _relayout = true;
        }
        if (_relayout && _shell != null && !Typing)
        {
            _relayout = false;
            Show();
        }
    }

    private bool Typing => _inputs.Any(field => !field.Input.IsDestroyed && field.Input.IsFocused);

    public override void OnDestroy()
    {
        _stop?.Cancel();
        _stop?.Dispose();
        _stop = null;
        _ticket++;
        _draft.Pictures.Clear();
        DropPreviews();
        _sessionLog = _previousLog = null;
        if (ReferenceEquals(_current, this))
            _current = null;
        base.OnDestroy();
    }

    // READING

    private void Read()
    {
        var client = Engine.Current?.CDNClient;
        if (client == null || !client.IsAuthenticated)
        {
            _step = Step.SignedOut;
            Show();
            return;
        }
        if (AccountEmail.Known && !AccountEmail.Verified)
        {
            _step = Step.Unverified;
            Show();
            return;
        }
        _step = Step.Reading;
        Show();
        int ticket = ++_ticket;
        var ui = World;
        _ = Task.Run(async () =>
        {
            ApiResponse<FeedbackForms>? answer = null;
            try
            {
                answer = await client.GetFeedbackForms().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Warn($"Feedback: the form didn't load: {ex.Message}");
            }
            ui.RunSynchronously(() =>
            {
                if (IsDestroyed || ticket != _ticket)
                    return;
                if (answer is not { Success: true, Data: { } forms })
                {
                    _step = Step.Unread;
                    Show();
                    return;
                }
                Take(forms);
            });
        });
    }

    private void Take(FeedbackForms forms)
    {
        _forms = forms;
        _remaining = forms.Limits.Remaining;
        _resetAt = forms.Limits.ResetAt;
        _draft.Pictures.Max = forms.Pictures.Max;
        Prefill();
        _step = Step.Write;
        Show();
        ReadLogs(forms.Logs);
    }

    private void Prefill()
    {
        if (Kind is { } form)
            _draft.Prefill(form);
    }

    // the names to blank come off the live user lists here, the reading and blanking happen on a worker
    private void ReadLogs(FeedbackLogRules rules)
    {
        bool previous = FeedbackLogs.LastRunUnclean;
        if (!FeedbackLogs.HasSessionLog && !previous)
            return;
        var blanker = FeedbackLogs.Blanker();
        string sessionName = Path.GetFileName(Logger.LogFile ?? string.Empty);
        string previousName = Path.GetFileName(PreviousRun.UncleanLog ?? string.Empty);
        int ticket = _ticket;
        var ui = World;
        _ = Task.Run(async () =>
        {
            var read = new List<LogView>(2);
            try
            {
                foreach (var log in await FeedbackLogs.ReadAsync(blanker, session: true, previous: previous, rules).ConfigureAwait(false))
                {
                    bool last = log.FileName == FeedbackLimits.PreviousLogName;
                    read.Add(new LogView(log, last ? previousName : sessionName, Encoding.UTF8.GetByteCount(log.Text)));
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Feedback: the logs couldn't be read: {ex.Message}");
            }
            ui.RunSynchronously(() =>
            {
                if (IsDestroyed || ticket != _ticket)
                    return;
                _sessionLog = read.FirstOrDefault(view => view.Log.FileName == FeedbackLimits.SessionLogName);
                _previousLog = read.FirstOrDefault(view => view.Log.FileName == FeedbackLimits.PreviousLogName);
                if (_step is Step.Write or Step.Extras)
                    _relayout = true;
            });
        });
    }

    private FeedbackKind? Kind => _forms?.Kind(_draft.Kind);

    private FeedbackField? FieldWith(string fill)
        => Kind?.Fields.FirstOrDefault(field => field.Fill == fill);

    private bool IsSecurity => _draft.Kind == FeedbackKinds.Security;

    // a field step one asks for. dropdowns, ticks and everything the game fills wait for step two
    private static bool Written(FeedbackField field)
        => field.Fill == null && field.Type is FeedbackFieldTypes.Textarea or FeedbackFieldTypes.Input or FeedbackFieldTypes.Markdown;

    private bool HasStepTwo => !IsSecurity;

    private bool Limited => _remaining <= 0 && _resetAt is { } at && at > DateTime.UtcNow;

    private int PerWindow => _forms?.Limits.PerWindow ?? FeedbackLimits.PerWindow;

    private int WindowMinutes => _forms?.Limits.WindowMinutes ?? FeedbackLimits.WindowMinutes;

    private int MostPictures => _draft.Pictures.Max;

    private bool OffersLogs => IsSecurity || FieldWith(FeedbackFills.Logs) != null;

    private bool OffersCredit => FieldWith(FeedbackFills.Credits) != null;

    private bool Queued => _forms?.Posting == FeedbackPosting.Queued;

    private string Who()
    {
        var engine = Engine.Current;
        if (engine?.LocalAccount?.Username is { Length: > 0 } account)
            return account;
        return engine?.LocalUserName is { Length: > 0 } name ? name : World.LocalUser?.UserName.Value ?? string.Empty;
    }

    // MOVING

    private void SwitchKind(string kind)
    {
        if (kind == _draft.Kind || _step is Step.Sending)
            return;
        Collect();
        _draft.Kind = kind;
        Prefill();
        _notice = string.Empty;
        if (_step == Step.Extras && !HasStepTwo)
            _step = Step.Write;
        Show();
    }

    private void Go(Step step)
    {
        Collect();
        _notice = string.Empty;
        _step = step;
        Show();
    }

    private void NextPressed()
    {
        Collect();
        if (Problem(writtenOnly: true) is { } problem)
        {
            Say(problem, DashTheme.Warning);
            return;
        }
        Go(Step.Extras);
    }

    private void SeeLogs()
    {
        _before = _step;
        _showPrevious = !_draft.SendSessionLog && _draft.SendPreviousLog;
        Go(Step.Log);
    }

    private void Say(string text, in color tint)
    {
        _notice = text;
        _noticeTint = tint;
        Show();
    }

    // the draft's own checks, the same the service makes, in words. step one only looks at what step one asks
    private string? Problem(bool writtenOnly)
    {
        if (Kind is not { } form)
            return null;
        foreach (var problem in _draft.Check(form))
        {
            var field = problem.FieldId == null ? null : form.Fields.FirstOrDefault(f => f.Id == problem.FieldId);
            if (writtenOnly && field != null && !Written(field))
                continue;
            string label = field == null ? FeedbackLocale.TitleLabel.Resolve() : FeedbackLocale.FieldLabel(_draft.Kind, field);
            bool choice = field?.Type is FeedbackFieldTypes.Dropdown or FeedbackFieldTypes.Checkboxes;
            return (problem.Kind switch
            {
                FeedbackProblemKind.NoTitle => FeedbackLocale.NeedTitle,
                FeedbackProblemKind.TitleTooLong => FeedbackLocale.TitleTooLong(FeedbackLimits.TitleMax),
                FeedbackProblemKind.TooLong => FeedbackLocale.TooLong(label, FeedbackLimits.FieldMax),
                FeedbackProblemKind.NotAnOption => FeedbackLocale.PickAgain(label),
                _ => choice ? FeedbackLocale.NeedPick(label) : FeedbackLocale.NeedText(label),
            }).Resolve();
        }
        return null;
    }

    // SENDING

    private void SendPressed()
    {
        Collect();
        var client = Engine.Current?.CDNClient;
        if (client == null || Kind is not { } form || Limited || _step == Step.Sending || _draft.Pictures.Busy)
            return;
        if (Problem(writtenOnly: false) is { } problem)
        {
            Say(problem, DashTheme.Warning);
            return;
        }
        var logs = new List<FeedbackLog>(2);
        if (OffersLogs && _sessionLog != null)
            logs.Add(_sessionLog.Log);
        if (OffersLogs && _previousLog != null)
            logs.Add(_previousLog.Log);
        if (!OffersCredit)
            _draft.Credit = false;
        var submission = _draft.Build(form, FeedbackFacts.Gather(), logs);
        _stop?.Cancel();
        _stop?.Dispose();
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _before = _step;
        _progress = 0f;
        _notice = string.Empty;
        _step = Step.Sending;
        Show();
        int ticket = ++_ticket;
        var ui = World;
        var progress = new Progress<float>(share => ui.RunSynchronously(() =>
        {
            if (!IsDestroyed && ticket == _ticket && _step == Step.Sending)
                ShowProgress(share);
        }));
        _ = Task.Run(async () =>
        {
            FeedbackSendResult result;
            try
            {
                result = await client.SubmitFeedback(submission, progress, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = new FeedbackSendResult { Refusal = FeedbackRefusal.Failed };
            }
            catch (Exception ex)
            {
                Logger.Warn($"Feedback: sending failed: {ex.Message}");
                result = new FeedbackSendResult { Refusal = FeedbackRefusal.Failed };
            }
            ui.RunSynchronously(() =>
            {
                if (!IsDestroyed && ticket == _ticket)
                    Answered(result, token.IsCancellationRequested);
            });
        });
    }

    private void Answered(FeedbackSendResult result, bool cancelled)
    {
        if (result.Sent && result.Receipt is { } receipt)
        {
            _receipt = receipt;
            _ticketState = null;
            _remaining = receipt.Remaining;
            _resetAt = receipt.ResetAt;
            _copied = false;
            _step = Step.Sent;
            Show();
            // the words and pictures went, the sent view keeps what it needs
            _draft.Sent(_draft.Kind);
            _pictureRevision = _draft.Pictures.Revision;
            DropPreviews();
            if (FeedbackKinds.IsPublic(_draft.Kind) && !Queued)
                WaitForLink(receipt.Id);
            return;
        }
        _step = _before;
        switch (result.Refusal)
        {
            case FeedbackRefusal.SignedOut:
                _step = Step.SignedOut;
                Show();
                return;
            case FeedbackRefusal.Unverified:
                _step = Step.Unverified;
                Show();
                return;
            case FeedbackRefusal.Sanctioned or FeedbackRefusal.Blocked or FeedbackRefusal.Forbidden:
                _refusal = (result.Refusal == FeedbackRefusal.Sanctioned ? FeedbackLocale.Sanctioned : FeedbackLocale.Blocked).Resolve();
                _step = Step.Refused;
                Show();
                return;
            case FeedbackRefusal.TooMany:
                _remaining = 0;
                _resetAt = result.RetryAt ?? DateTime.UtcNow.AddMinutes(WindowMinutes);
                Show();
                return;
        }
        if (cancelled)
        {
            Show();
            return;
        }
        Logger.Warn($"Feedback: refused {result.Refusal} ({(int)result.Status}) {result.Code} {result.Field}: {result.Message}");
        Say((result.Refusal switch
        {
            FeedbackRefusal.Invalid => FeedbackLocale.Refused,
            FeedbackRefusal.TooLarge => FeedbackLocale.TooLarge,
            FeedbackRefusal.Offline => FeedbackLocale.Offline,
            _ => FeedbackLocale.Failed,
        }).Resolve(), DashTheme.Negative);
    }

    private void WaitForLink(string id)
    {
        var client = Engine.Current?.CDNClient;
        var token = _stop?.Token ?? CancellationToken.None;
        if (client == null)
            return;
        var ui = World;
        _ = Task.Run(async () =>
        {
            var seen = await client.WaitForFeedbackLink(id, token).ConfigureAwait(false);
            ui.RunSynchronously(() =>
            {
                if (IsDestroyed || seen == null || _receipt?.Id != id)
                    return;
                _ticketState = seen;
                if (_step == Step.Sent)
                    Show();
            });
        });
    }

    private void CancelSending()
    {
        _stop?.Cancel();
        _ticket++;
        _step = _before;
        Show();
    }

    private void Retry()
    {
        _forms = null;
        Read();
    }

    // PICTURES

    private void TakePicture()
    {
        if (_draft.Pictures.Full)
            return;
        Collect();
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        var ui = World;
        _ = Task.Run(async () =>
        {
            var result = await _draft.Pictures.TakeAsync(world).ConfigureAwait(false);
            ui.RunSynchronously(() => Landed(result));
        });
    }

    private void AddPhoto(string hash)
    {
        var ui = World;
        _ = Task.Run(async () =>
        {
            var result = await _draft.Pictures.AddPhotoAsync(hash).ConfigureAwait(false);
            ui.RunSynchronously(() => Landed(result));
        });
    }

    private void Landed(FeedbackPictureResult result)
    {
        if (IsDestroyed || result is FeedbackPictureResult.Added or FeedbackPictureResult.Dropped)
            return;
        _notice = (result == FeedbackPictureResult.AlreadyIn ? FeedbackLocale.PictureAlreadyIn : FeedbackLocale.PictureFailed).Resolve();
        _noticeTint = DashTheme.Warning;
        _relayout = true;
    }

    private void RemovePicture(FeedbackPicture picture)
    {
        if (_step == Step.Sending || !_draft.Pictures.Remove(picture))
            return;
        if (_previews.Remove(picture, out var preview) && !preview.IsDestroyed)
            preview.Slot.Destroy();
        Show();
    }

    // a taken one from the local store, the only place an image provider reads bytes made on this machine. a picked
    // photo from the picture cache by its hash
    private IAssetProvider<TextureAsset>? Preview(FeedbackPicture picture)
    {
        if (picture.PhotoHash != null)
            return PhotoCache.Get(picture.PhotoHash);
        if (_previews.TryGetValue(picture, out var known))
            return known.IsDestroyed ? null : known;
        if (picture.PreviewAddress == null || !Uri.TryCreate(picture.PreviewAddress, UriKind.Absolute, out var url))
            return null;
        var preview = Slot.AddSlot("Picture").AttachComponent<ImageProvider>();
        preview.GenerateMipmaps.Value = false;
        preview.URL.Value = url;
        _previews[picture] = preview;
        return preview;
    }

    private void DropPreviews()
    {
        foreach (var preview in _previews.Values)
        {
            if (!preview.IsDestroyed)
                preview.Slot.Destroy();
        }
        _previews.Clear();
    }

    private void CopyLink()
    {
        var url = _ticketState?.IssueUrl;
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (string.IsNullOrEmpty(url) || clipboard == null)
            return;
        try
        {
            clipboard.SetText(url);
            _copied = true;
            Show();
        }
        catch (Exception ex)
        {
            Logger.Warn($"Feedback: the link could not be copied: {ex.GetType().Name}");
        }
    }
}
