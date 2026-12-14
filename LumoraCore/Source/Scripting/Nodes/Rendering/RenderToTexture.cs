// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Script;
using Lumora.Warden;

namespace Lumora.Core.Scripting;

// a single still, not a live feed. drawn and stored on the machine whose flow runs this, everyone else loads it like a
// photo -xlinka
[Node("Rendering/Render To Texture", Capability.WorldStructure, Description = "Films one picture through a camera (or takes what a render texture shows) and puts it on a slot as a texture of its own. Continues at once and reports the picture or why there is none.",
    Keywords = "snapshot, capture camera, still, screenshot, bake picture, freeze frame, render texture")]
[Answers("rendered", "failed")]
public sealed class RenderToTexture : AwaitNode<TextureAttached>
{
    public static void Start(ScriptContext ctx, AwaitTicket<TextureAttached> ticket, Component? camera, Slot? slot)
    {
        if (camera == null || !ScriptReads.Visible(ctx, camera))
        {
            ticket.Answer("failed", new TextureAttached(null, "there is no camera or render texture the script can see"));
            return;
        }
        var texture = camera switch
        {
            Camera lens => lens.TargetTexture.Asset,
            RenderTextureProvider provider => provider.Asset,
            _ => null,
        };
        if (texture == null)
        {
            ticket.Answer("failed", new TextureAttached(null, camera is Camera or RenderTextureProvider
                ? "it films into no texture yet" : "that is neither a camera nor a render texture"));
            return;
        }
        if (!ScriptReads.Visible(ctx, slot))
        {
            ticket.Answer("failed", new TextureAttached(null, "there is no slot the script can see to put the picture on"));
            return;
        }
        try
        {
            ScriptAttach.CheckPlace(ctx, slot!);
        }
        catch (UnauthorizedAccessException refused)
        {
            ticket.Answer("failed", new TextureAttached(null, refused.Message));
            throw;
        }
        ScriptRates.Count(ctx, ScriptWarning.Attaches, ScriptAttach.WarnPerMinute, 60.0, "assets attached");
        var capture = texture.CaptureAsync(ImageEncoding.Png, 1f);
        ctx.World.StartCoroutine(AfterCapture(ctx, ticket, slot!, capture));
    }

    private static IEnumerator AfterCapture(ScriptContext ctx, AwaitTicket<TextureAttached> ticket, Slot slot, Task<byte[]?> capture)
    {
        yield return capture;
        if (ticket.Cancelled.IsCancellationRequested)
        {
            ticket.Abandon();
            yield break;
        }
        var image = capture.IsCompletedSuccessfully ? capture.Result : null;
        if (image == null || image.Length == 0)
        {
            ticket.Answer("failed", new TextureAttached(null, "nothing was drawn: the camera is off, or this machine draws no pictures"));
            yield break;
        }
        var db = Engine.Current?.LocalDB;
        if (db == null)
        {
            ticket.Answer("failed", new TextureAttached(null, "there is nowhere on this machine to keep the picture"));
            yield break;
        }
        var saving = db.SaveAssetAsync(image, ImageEncoding.Png.Extension());
        yield return saving;
        if (ticket.Cancelled.IsCancellationRequested)
        {
            ticket.Abandon();
            yield break;
        }
        if (!saving.IsCompletedSuccessfully || string.IsNullOrEmpty(saving.Result) || !Uri.TryCreate(saving.Result, UriKind.Absolute, out var address))
        {
            ticket.Answer("failed", new TextureAttached(null, "the picture could not be kept"));
            yield break;
        }
        var world = ctx.World;
        if (world.IsDisposed || world.IsDestroyed || PermissionEngine.IsGateOpenOnThisThread || WorldConfigEdit.IsOpen)
        {
            ticket.Abandon();
            yield break;
        }
        using (world.DataModelPermissions?.EnterActor(ctx.Actor))
        {
            try
            {
                if (!ScriptReads.Visible(ctx, slot))
                    throw new UnauthorizedAccessException("the slot is gone");
                ScriptAttach.CheckPlace(ctx, slot);
                ticket.Answer("rendered", new TextureAttached(AttachTextureFrom.Picture(ctx, slot, address, reuse: false), string.Empty));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
            {
                ticket.Answer("failed", new TextureAttached(null, ex.Message));
            }
        }
    }
}
