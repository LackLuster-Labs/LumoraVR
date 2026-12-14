// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Net;
using System.Threading.Tasks;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Web;
using Lumora.Script;
using Lumora.Warden;

namespace Lumora.Core.Scripting;

// reject root, protected slots and other users' bodies or held items through graph permission checks
// local:// and lumora:/// need no web approval; HTTP(S), including local hosts, requires approval on the executing machine
// refuse malformed addresses and other schemes before prompting; rate excess warns only - xlinka
internal static class ScriptAttach
{
    public const int WarnPerMinute = 60;

    public static void Start<T>(ScriptContext ctx, AwaitTicket<T> ticket, Slot? slot, string? url, Func<Slot, Uri, T> attach,
        Func<string, T> failed) where T : struct
    {
        if (!TryAddress(url, out var address, out var host, out var why))
        {
            ticket.Answer("failed", failed(why));
            return;
        }
        if (!ScriptReads.Visible(ctx, slot))
        {
            ticket.Answer("failed", failed("there is no slot the script can see to attach to"));
            return;
        }
        try
        {
            CheckPlace(ctx, slot!);
        }
        catch (UnauthorizedAccessException refused)
        {
            ticket.Answer("failed", failed(refused.Message));
            throw;
        }
        catch
        {
            ticket.Abandon();
            throw;
        }
        ScriptRates.Count(ctx, ScriptWarning.Attaches, WarnPerMinute, 60.0, "assets attached");

        if (host == null)
        {
            AttachNow(ticket, slot!, address, attach, failed);
            return;
        }
        var access = ScriptWebClient.Shared.Access;
        if (access.TryGetDecision(host, out bool allowed))
        {
            if (allowed)
                AttachNow(ticket, slot!, address, attach, failed);
            else
                ticket.Answer("denied", failed($"web access to {host} was denied"));
            return;
        }
        string reason = "WebAccess.Reason.Asset".AsLocale("A script wants to load a file from here into the world.").Resolve();
        var asking = access.AskAsync(host, "a script", ctx.World.Name, reason, ticket.Cancelled);
        ctx.World.StartCoroutine(AfterAnswer(ctx, ticket, slot!, address, host, asking, attach, failed));
    }

    // inside the nodes call, a refusal counts like any writes and returns failed so the waiting flow carries on -xlinka
    private static void AttachNow<T>(AwaitTicket<T> ticket, Slot slot, Uri address, Func<Slot, Uri, T> attach,
        Func<string, T> failed) where T : struct
    {
        T result;
        try
        {
            result = attach(slot, address);
        }
        catch (UnauthorizedAccessException refused)
        {
            ticket.Answer("failed", failed(refused.Message));
            throw;
        }
        catch
        {
            ticket.Abandon();
            throw;
        }
        ticket.Answer("attached", result);
    }

    // local:// and lumora:/// have no host to check, http and https do. anything else is refused
    public static bool TryAddress(string? text, out Uri address, out string? host, out string why)
    {
        address = null!;
        host = null;
        why = string.Empty;
        var trimmed = text?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
        {
            why = "not an address";
            return false;
        }
        address = parsed;
        if (parsed.Scheme == "local")
            return true;
        // stored file by hash from our content service, no host to check
        if (parsed.Scheme == Persistence.CloudAssetPacker.CloudScheme)
        {
            if (Persistence.CloudAssetPacker.HashOf(parsed.OriginalString) != null)
                return true;
            why = "a lumora address names a stored file by its hash";
            return false;
        }
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            why = "only local, lumora, http and https addresses can be attached";
            return false;
        }
        host = WebAccess.HostKey(parsed);
        if (host == null)
        {
            why = "the address has no host";
            return false;
        }
        if (IPAddress.TryParse(host, out var literal) && !WebAddressFilter.IsReachable(literal))
        {
            why = $"{host} is not an address anything can be fetched from";
            return false;
        }
        return true;
    }

    public static void CheckPlace(ScriptContext ctx, Slot slot)
    {
        if (slot.IsRootSlot || slot.IsProtected)
            throw new UnauthorizedAccessException("scripts cannot attach to the world root or a protected slot");
        if (ScriptWrites.AnotherPersons(ctx, slot))
            throw new UnauthorizedAccessException("scripts cannot attach to anything in someone else's body or hands");
        var world = ctx.World;
        var request = new DataModelPermissionRequest(world, null, slot, slot.Parent, slot,
            DataModelPermissionSurface.Component, DataModelPermissionAction.Create, isNetwork: false);
        if (world.DataModelPermissions is { } permissions && !permissions.Authorize(request, out var reason))
            throw new UnauthorizedAccessException(reason ?? "the permission gate refused the attach");
    }

    // removes the component again if the address didn't take
    public static TProvider Attach<TProvider>(ScriptContext ctx, Slot slot, Func<TProvider> make, Func<TProvider, bool> took)
        where TProvider : Component
    {
        var made = make();
        if (!took(made))
        {
            made.Destroy();
            throw new UnauthorizedAccessException("the permission gate refused the address");
        }
        return made;
    }

    private static IEnumerator AfterAnswer<T>(ScriptContext ctx, AwaitTicket<T> ticket, Slot slot, Uri address, string host,
        Task<WebAccessAnswer> asking, Func<Slot, Uri, T> attach, Func<string, T> failed) where T : struct
    {
        yield return asking;
        if (ticket.Cancelled.IsCancellationRequested || asking.IsCanceled)
        {
            ticket.Abandon();
            yield break;
        }
        var answer = asking.IsFaulted ? WebAccessAnswer.Denied : asking.Result;
        if (answer != WebAccessAnswer.Allowed)
        {
            ticket.Answer("denied", failed(answer == WebAccessAnswer.Denied
                ? $"web access to {host} was denied" : $"web access to {host} was not answered"));
            yield break;
        }
        var world = ctx.World;
        if (world.IsDisposed || world.IsDestroyed || PermissionEngine.IsGateOpenOnThisThread || WorldConfigEdit.IsOpen)
        {
            ticket.Abandon();
            yield break;
        }
        Finish(ctx, ticket, slot, address, attach, failed);
    }

    private static void Finish<T>(ScriptContext ctx, AwaitTicket<T> ticket, Slot slot, Uri address, Func<Slot, Uri, T> attach,
        Func<string, T> failed) where T : struct
    {
        using (ctx.World.DataModelPermissions?.EnterActor(ctx.Actor))
        {
            try
            {
                if (!ScriptReads.Visible(ctx, slot))
                    throw new UnauthorizedAccessException("the slot is gone");
                CheckPlace(ctx, slot);
                ticket.Answer("attached", attach(slot, address));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
            {
                ticket.Answer("failed", failed(ex.Message));
            }
        }
    }
}
