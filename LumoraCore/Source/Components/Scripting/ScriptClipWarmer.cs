// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Components.Scripting;

// added by the authority, never saved -xlinka
[ComponentCategory("Hidden")]
public sealed class ScriptClipWarmer : Component
{
    public readonly SyncAssetList<AudioClip> Clips = new();

    // how many exist on this machine, a group with no clips skips looking for one when this is 0
    private static int _live;

    internal static int Live => System.Threading.Volatile.Read(ref _live);

    public override void OnAwake()
    {
        base.OnAwake();
        System.Threading.Interlocked.Increment(ref _live);
    }

    public override void OnDestroy()
    {
        System.Threading.Interlocked.Decrement(ref _live);
        base.OnDestroy();
    }
}
