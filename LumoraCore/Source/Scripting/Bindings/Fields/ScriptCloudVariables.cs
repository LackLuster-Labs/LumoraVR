// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// cloud calls use the executing machine's account; an omitted owner selects that account
// refuse inaccessible owners before making a call - xlinka
internal static class ScriptCloudVariables
{
    public static CloudVariableEntry? Open(string? path, string? owner, out string why)
    {
        why = string.Empty;
        var cache = CloudVariables.Cache;
        if (cache == null)
        {
            why = "cloud variables are not available on this machine";
            return null;
        }
        string? who = string.IsNullOrEmpty(owner) ? CloudVariables.Account : owner;
        if (string.IsNullOrEmpty(who))
        {
            why = "not signed in";
            return null;
        }
        if (!CloudVariablePath.TrySplit(path, out _, out _))
        {
            why = "not a cloud variable path";
            return null;
        }
        if (!CloudVariablePath.IsOwner(who))
        {
            why = "the owner is not an account or group id";
            return null;
        }
        var entry = cache.Get(who, path!);
        if (entry == null)
            why = "not a cloud variable path";
        return entry;
    }

    // completes the ticket once the variable is fetched or newer here, on whatever thread that lands on
    // judge returns the failure reason, null for done
    public static void Answer<TAnswer>(AwaitTicket<TAnswer> ticket, CloudVariableEntry entry, System.Func<CloudVariableView, string?> judge,
        System.Func<string, TAnswer> answer) where TAnswer : struct
    {
        var cache = CloudVariables.Cache!;
        cache.Refresh(entry).ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                return;
            }
            string? code = done.IsCompletedSuccessfully ? done.Result : CloudVariableCache.Unreachable;
            string? why = code != null ? Reason(code) : judge(cache.View(entry));
            ticket.Answer(why == null ? "done" : "failed", answer(why ?? string.Empty));
        }, TaskScheduler.Default);
    }

    public static string? ReadRefusal(in CloudVariableView view, bool privateSpace)
    {
        if (!view.Known)
            return Reason(view.Error ?? "no_definition");
        if (CloudVariables.CanRead(view, privateSpace))
            return null;
        return view.Access.Read ? "only readable from your own space, not from a world" : Reason("read_denied");
    }

    public static string? WriteRefusal(in CloudVariableView view, bool privateSpace)
    {
        if (!view.Known)
            return Reason(view.Error ?? "no_definition");
        if (CloudVariables.CanWrite(view, privateSpace))
            return null;
        return view.Access.Write ? "only writable from your own space, not from a world" : Reason("write_denied");
    }

    public static string Reason(string code) => code switch
    {
        "no_definition" => "no such cloud variable",
        "unknown_owner" => "no account or group has that id",
        "bad_owner" => "the owner is not an account or group id",
        "bad_path" => "not a cloud variable path",
        "read_denied" => "this account may not read it",
        "write_denied" => "this account may not write it",
        "bad_value" => "the value does not fit the variable",
        "value_limit" => "the owner holds too many cloud variables",
        "email_not_verified" => "the account's email is not verified",
        CloudVariableCache.SignedOut => "not signed in",
        CloudVariableCache.RateLimited => "too many cloud variable requests, try again shortly",
        CloudVariableCache.Unreachable => "the account service could not be reached",
        _ => "refused: " + code,
    };
}
