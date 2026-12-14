// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Localization;

namespace Lumora.Core.Assets;

internal sealed class TextureSourceEdit
{
    private bool _running;

    public void Start(Component owner, Sync<Uri> url, Sync<string> status, SyncRef<User> editor, int maxSize,
        Sync<bool>? normalMap = null, bool cubemap = false)
    {
        if (owner.IsDestroyed || owner.World == null || _running || !url.IsWriteAllowed() || url.IsConfigLocked) return;
        if (editor.Target is { IsDestroyed: false } other && other != owner.World.LocalUser) return;
        if (url.IsBlockedByDrive || url.Value == null)
        {
            status.Value = "Texture.Resize.NoSource".AsLocale("Set an editable texture URL first.").Resolve();
            return;
        }
        if (maxSize < 1 || maxSize > 32768)
        {
            status.Value = "Texture.Resize.InvalidSize".AsLocale("Choose a maximum dimension from 1 to 32768 pixels.").Resolve();
            return;
        }
        _running = true;
        var source = url.Value;
        bool normal = normalMap?.Value ?? false;
        editor.Target = owner.World.LocalUser;
        status.Value = "Texture.Resize.Running".AsLocale("Resizing source texture...").Resolve();
        owner.StartTask(Run);

        async Task Run()
        {
            string message;
            try
            {
                var result = await TextureSourceResizer.ResizeAsync(source, maxSize, normal, cubemap: cubemap).ConfigureAwait(false);
                await WorldContext.ToWorld();
                if (url.Value != source || (normalMap?.Value ?? false) != normal)
                    message = "Texture.Resize.Changed".AsLocale("The texture changed while resizing; the result was not applied.").Resolve();
                else if (!url.IsWriteAllowed() || url.IsBlockedByDrive || url.IsConfigLocked)
                    message = "Texture.Resize.Denied".AsLocale("The texture is no longer editable.").Resolve();
                else if (!result.Changed)
                    message = "Texture.Resize.SmallEnough".AsLocale("The source is already within that size.").Resolve();
                else
                {
                    url.Value = result.Url;
                    if (url.Value != result.Url) throw new InvalidOperationException("The resized texture could not be assigned.");
                    InspectorUndo.Record(owner, new FieldEditUndoBatch(url, source, result.Url,
                        "Texture.Resize.Undo".AsLocale("Resize texture"), mergeable: false));
                    message = LocaleText.Keyed("Texture.Resize.Done", "Saved {0} x {1} ({2}).", result.Width, result.Height,
                        InspectorStats.Bytes(result.StoredBytes)).Resolve();
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { message = ex.Message; }
            try { await WorldContext.ToWorld(); }
            catch (OperationCanceledException) { return; }
            status.Value = message;
            editor.Target = null!;
            _running = false;
        }
    }
}
