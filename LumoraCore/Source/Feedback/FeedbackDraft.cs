// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Feedback;

public enum FeedbackProblemKind
{
    NoTitle,
    TitleTooLong,
    Required,
    TooLong,
    // a pick the form doesn't offer, like a label staff hid since the form opened
    NotAnOption,
}

// FieldId null = the title
public sealed record FeedbackProblem(FeedbackProblemKind Kind, string? FieldId);

// what's typed into the feedback form, kept per kind so switching kinds loses nothing. memory only, never written
// anywhere, gone when its window closes. the same checks the service makes, so a refusal there is rare -xlinka
public sealed class FeedbackDraft
{
    private sealed class KindDraft
    {
        public string Title = string.Empty;
        public readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> Picks = new(StringComparer.Ordinal);
        public bool Filled;
    }

    private readonly Dictionary<string, KindDraft> _kinds = new(StringComparer.Ordinal);

    public FeedbackDraft(string kind = FeedbackKinds.Bug)
    {
        Kind = kind;
        SendPreviousLog = FeedbackLogs.LastRunUnclean;
    }

    public string Kind { get; set; }

    public FeedbackPictures Pictures { get; } = new();

    public bool SendSessionLog { get; set; } = true;

    // only offered when the last run didn't close cleanly, on by default then
    public bool SendPreviousLog { get; set; }

    public string Title
    {
        get => Of(Kind).Title;
        set => Of(Kind).Title = value ?? string.Empty;
    }

    public string Text(string fieldId) => Of(Kind).Texts.TryGetValue(fieldId, out var text) ? text : string.Empty;

    public void SetText(string fieldId, string? text) => Of(Kind).Texts[fieldId] = text ?? string.Empty;

    public IReadOnlyList<string> Picks(string fieldId)
        => Of(Kind).Picks.TryGetValue(fieldId, out var picks) ? picks : Array.Empty<string>();

    public bool IsPicked(string fieldId, string option) => Picks(fieldId).Contains(option, StringComparer.Ordinal);

    // a chip or tick pressed. one-choice dropdowns swap to it, or clear when it was already the one
    public void Toggle(FeedbackField field, string option)
    {
        var options = field.Options ?? new List<string>();
        if (!options.Contains(option, StringComparer.Ordinal))
            return;
        var draft = Of(Kind);
        if (!draft.Picks.TryGetValue(field.Id, out var picks))
            draft.Picks[field.Id] = picks = new List<string>();
        bool multiple = field.Multiple || field.Type == FeedbackFieldTypes.Checkboxes;
        if (picks.Remove(option))
            return;
        if (!multiple)
            picks.Clear();
        picks.Add(option);
        picks.Sort((a, b) => options.IndexOf(a).CompareTo(options.IndexOf(b)));
    }

    // the game's own answers where the form asks: the version and this machine's platform. once per kind, after that
    // what's there is the person's
    public void Prefill(FeedbackKind form)
    {
        var draft = Of(form.Id);
        if (draft.Filled)
            return;
        draft.Filled = true;
        foreach (var field in form.Fields)
        {
            if (field.Fill == FeedbackFills.Version && string.IsNullOrWhiteSpace(TextOf(draft, field.Id)))
                draft.Texts[field.Id] = FeedbackFacts.VersionField;
            else if (field.Fill == FeedbackFills.Platforms && !draft.Picks.ContainsKey(field.Id)
                     && FeedbackFacts.PlatformOption(field.Options) is { } platform)
                draft.Picks[field.Id] = new List<string> { platform };
        }
    }

    public IReadOnlyList<FeedbackProblem> Check(FeedbackKind form)
    {
        var draft = Of(form.Id);
        var problems = new List<FeedbackProblem>();
        string title = draft.Title.Trim();
        if (title.Length == 0)
            problems.Add(new FeedbackProblem(FeedbackProblemKind.NoTitle, null));
        else if (title.Length > FeedbackLimits.TitleMax)
            problems.Add(new FeedbackProblem(FeedbackProblemKind.TitleTooLong, null));

        foreach (var field in form.Fields)
        {
            if (!Asks(field))
                continue;
            if (IsText(field))
            {
                string text = TextOf(draft, field.Id).Trim();
                // an empty version field gets the version from the facts on the service
                if (text.Length == 0 && field.Required && field.Fill != FeedbackFills.Version)
                    problems.Add(new FeedbackProblem(FeedbackProblemKind.Required, field.Id));
                else if (text.Length > FeedbackLimits.FieldMax)
                    problems.Add(new FeedbackProblem(FeedbackProblemKind.TooLong, field.Id));
            }
            else if (IsChoice(field))
            {
                var picks = draft.Picks.TryGetValue(field.Id, out var list) ? list : new List<string>();
                var options = field.Options ?? new List<string>();
                if (picks.Any(pick => !options.Contains(pick, StringComparer.Ordinal)))
                    problems.Add(new FeedbackProblem(FeedbackProblemKind.NotAnOption, field.Id));
                else if (picks.Count == 0 && field.Required)
                    problems.Add(new FeedbackProblem(FeedbackProblemKind.Required, field.Id));
            }
        }
        return problems;
    }

    // logs are the ones read for this send, each goes only while its switch is on
    public FeedbackSubmission Build(FeedbackKind form, IReadOnlyDictionary<string, string> facts, IReadOnlyList<FeedbackLog>? logs = null)
    {
        var draft = Of(form.Id);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var picks = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var field in form.Fields)
        {
            if (!Asks(field))
                continue;
            if (IsText(field))
            {
                string text = TextOf(draft, field.Id).Trim();
                if (text.Length > 0)
                    texts[field.Id] = text;
            }
            else if (IsChoice(field) && draft.Picks.TryGetValue(field.Id, out var chosen))
            {
                var options = field.Options ?? new List<string>();
                var kept = chosen.Where(pick => options.Contains(pick, StringComparer.Ordinal)).ToList();
                if (kept.Count > 0)
                    picks[field.Id] = kept;
            }
        }

        var files = new List<FeedbackFile>(2);
        foreach (var log in logs ?? Array.Empty<FeedbackLog>())
        {
            bool wanted = log.FileName == FeedbackLimits.SessionLogName ? SendSessionLog
                : log.FileName == FeedbackLimits.PreviousLogName && SendPreviousLog;
            if (wanted && log.Gzip.Length > 0)
                files.Add(log.File);
        }

        return new FeedbackSubmission
        {
            Kind = form.Id,
            Title = draft.Title.Trim(),
            Texts = texts,
            Picks = picks,
            Facts = facts,
            Credit = FeedbackKinds.IsPublic(form.Id) && form.Fields.Any(field => field.Fill == FeedbackFills.Credits),
            Logs = files,
            Pictures = Pictures.Files(),
        };
    }

    // went through: that kind's words and the pictures go, the switches stay as they were
    public void Sent(string kind)
    {
        _kinds.Remove(kind);
        Pictures.Clear();
    }

    private KindDraft Of(string kind)
    {
        if (!_kinds.TryGetValue(kind, out var draft))
            _kinds[kind] = draft = new KindDraft();
        return draft;
    }

    private static string TextOf(KindDraft draft, string fieldId) => draft.Texts.TryGetValue(fieldId, out var text) ? text : string.Empty;

    // notes ask nothing, and the service writes the log and credit fields itself
    private static bool Asks(FeedbackField field)
        => field.Type != FeedbackFieldTypes.Markdown && field.Fill is not (FeedbackFills.Logs or FeedbackFills.Credits);

    private static bool IsText(FeedbackField field) => field.Type is FeedbackFieldTypes.Textarea or FeedbackFieldTypes.Input;

    private static bool IsChoice(FeedbackField field) => field.Type is FeedbackFieldTypes.Dropdown or FeedbackFieldTypes.Checkboxes;
}
