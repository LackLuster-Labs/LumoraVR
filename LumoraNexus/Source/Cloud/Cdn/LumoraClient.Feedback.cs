// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// bugs, ideas and security problems to the team. the account service posts the public ones as issues itself, the
// game never talks to the issue tracker
public sealed partial class LumoraClient
{
    private static readonly TimeSpan FeedbackPollGap = TimeSpan.FromSeconds(3);
    private const int FeedbackPolls = 10;

    private static string FeedbackRoot => $"{ServiceConfig.Current.ApiBase}/api/feedback";

    private readonly object _feedbackGate = new();
    private FeedbackForms? _feedbackForms;
    // the session the forms were read under, the window and the held flag are that account's
    private Session? _feedbackFormsFor;

    public async Task<ApiResponse<FeedbackForms>> GetFeedbackForms(bool refresh = false, CancellationToken ct = default)
    {
        var session = _session;
        if (session == null || !IsAuthenticated)
            return ApiResponse<FeedbackForms>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");
        lock (_feedbackGate)
        {
            if (!refresh && _feedbackForms != null && ReferenceEquals(_feedbackFormsFor, session))
                return ApiResponse<FeedbackForms>.Ok(_feedbackForms);
        }
        var answer = await SendAsync<FeedbackForms>(_api, HttpMethod.Get, $"{FeedbackRoot}/forms", null, auth: true, ct).ConfigureAwait(false);
        if (answer.Success && answer.Data != null)
        {
            lock (_feedbackGate)
            {
                if (ReferenceEquals(_session, session))
                {
                    _feedbackForms = answer.Data;
                    _feedbackFormsFor = session;
                }
            }
        }
        return answer;
    }

    public void ForgetFeedbackForms()
    {
        lock (_feedbackGate)
        {
            _feedbackForms = null;
            _feedbackFormsFor = null;
        }
    }

    // content client for its long timeout, four pictures and two logs on a slow line outlast the api clients 30 s
    public async Task<FeedbackSendResult> SubmitFeedback(FeedbackSubmission ticket, IProgress<float>? progress = null,
        CancellationToken ct = default)
    {
        if (!IsAuthenticated)
            return new FeedbackSendResult { Refusal = FeedbackRefusal.SignedOut, Status = HttpStatusCode.Unauthorized };

        byte[] body;
        MediaTypeHeaderValue? type;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(ticket.Kind), "kind");
            form.Add(new StringContent(ticket.Title), "title");
            form.Add(new StringContent(JsonSerializer.Serialize(FeedbackFields(ticket), _json)), "fields");
            form.Add(new StringContent(JsonSerializer.Serialize(FeedbackFacts(ticket.Facts), _json)), "facts");
            form.Add(new StringContent(ticket.Credit ? "true" : "false"), "credit");
            foreach (var log in ticket.Logs)
                AddFeedbackFile(form, log, "logs");
            foreach (var picture in ticket.Pictures)
                AddFeedbackFile(form, picture, "pictures");
            type = form.Headers.ContentType;
            body = await form.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }
        var answer = await SendAsync<FeedbackReceipt>(_content, HttpMethod.Post, FeedbackRoot,
            new UploadProgressContent(body, type, progress), auth: true, ct).ConfigureAwait(false);
        // the window moved, or a refusal means the forms changed under us. a timeout may still have landed
        ForgetFeedbackForms();
        return FeedbackResult(answer);
    }

    // own tickets only, 404 for anyone else's
    public Task<ApiResponse<FeedbackTicket>> GetFeedbackTicket(string ticketId, CancellationToken ct = default)
        => SendAsync<FeedbackTicket>(_api, HttpMethod.Get, $"{FeedbackRoot}/{Uri.EscapeDataString(ticketId)}", null, auth: true, ct);

    // every 3 s for 30 s after a send. stops at the link or at a state only staff move on from. null when it never read
    public async Task<FeedbackTicket?> WaitForFeedbackLink(string ticketId, CancellationToken ct = default)
    {
        FeedbackTicket? last = null;
        for (int poll = 0; poll < FeedbackPolls; poll++)
        {
            try
            {
                await Task.Delay(FeedbackPollGap, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            var answer = await GetFeedbackTicket(ticketId, ct).ConfigureAwait(false);
            if (answer.Success && answer.Data != null)
            {
                last = answer.Data;
                if (!string.IsNullOrEmpty(last.IssueUrl) || !FeedbackStates.StillPosting(last.State))
                    break;
            }
            else if (answer.Status is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                break;
            }
            if (ct.IsCancellationRequested)
                break;
        }
        return last;
    }

    private static Dictionary<string, object> FeedbackFields(FeedbackSubmission ticket)
    {
        var fields = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (id, text) in ticket.Texts)
        {
            if (!string.IsNullOrEmpty(id) && text != null)
                fields[id] = text;
        }
        foreach (var (id, picks) in ticket.Picks)
        {
            if (!string.IsNullOrEmpty(id) && picks != null)
                fields[id] = picks.Where(pick => !string.IsNullOrEmpty(pick)).ToList();
        }
        return fields;
    }

    private static Dictionary<string, string> FeedbackFacts(IReadOnlyDictionary<string, string> facts)
    {
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in FeedbackFactKeys.All)
        {
            if (!facts.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                continue;
            value = value.Trim();
            kept[key] = value.Length > FeedbackLimits.FactMax ? value[..FeedbackLimits.FactMax] : value;
        }
        return kept;
    }

    private static void AddFeedbackFile(MultipartFormDataContent form, FeedbackFile file, string name)
    {
        if (file.Bytes is not { Length: > 0 })
            return;
        var part = new ByteArrayContent(file.Bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrEmpty(file.ContentType) ? "application/octet-stream" : file.ContentType);
        form.Add(part, name, string.IsNullOrEmpty(file.FileName) ? name : file.FileName);
    }

    // refusals read { message } or { error } for the words, code on a 403, field on a 400, retryAt on a 429
    private static FeedbackSendResult FeedbackResult(ApiResponse<FeedbackReceipt> answer)
    {
        if (answer.Success && answer.Data != null && !string.IsNullOrEmpty(answer.Data.Id))
            return new FeedbackSendResult { Receipt = answer.Data, Status = answer.Status };

        string? message = answer.Message, code = null, field = null;
        DateTime? retryAt = null;
        var raw = answer.RawBody?.TrimStart();
        if (!string.IsNullOrEmpty(raw) && raw[0] == '{')
        {
            try
            {
                using var document = JsonDocument.Parse(raw);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    message = Text(root, "message") ?? Text(root, "error") ?? message;
                    code = Text(root, "code");
                    field = Text(root, "field");
                    if (Text(root, "retryAt") is { } at && DateTime.TryParse(at, CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when))
                        retryAt = when;
                }
            }
            catch (JsonException)
            {
                // the words stay as SendAsync read them
            }
        }

        var refusal = answer.Status switch
        {
            HttpStatusCode.OK or HttpStatusCode.Created => FeedbackRefusal.Failed,
            HttpStatusCode.Unauthorized => FeedbackRefusal.SignedOut,
            HttpStatusCode.Forbidden => code switch
            {
                FeedbackRefusalCodes.Unverified => FeedbackRefusal.Unverified,
                FeedbackRefusalCodes.Sanctioned => FeedbackRefusal.Sanctioned,
                FeedbackRefusalCodes.Blocked => FeedbackRefusal.Blocked,
                _ => FeedbackRefusal.Forbidden,
            },
            HttpStatusCode.TooManyRequests => FeedbackRefusal.TooMany,
            HttpStatusCode.BadRequest => FeedbackRefusal.Invalid,
            HttpStatusCode.RequestEntityTooLarge => FeedbackRefusal.TooLarge,
            HttpStatusCode.ServiceUnavailable when answer.RawBody == null => FeedbackRefusal.Offline,
            _ => FeedbackRefusal.Failed,
        };
        return new FeedbackSendResult
        {
            Refusal = refusal,
            Status = answer.Status,
            Message = message,
            Code = code,
            Field = field,
            RetryAt = retryAt,
        };

        static string? Text(JsonElement root, string key)
            => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                ? value.GetString()
                : null;
    }
}
