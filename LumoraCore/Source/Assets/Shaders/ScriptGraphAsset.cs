// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Script;

namespace Lumora.Core.Assets;

public sealed class ScriptGraphAsset : LoadableAsset
{
    public const string Extension = ".loomgraph";

    public ScriptGraph? Graph { get; private set; }

    public string? LoadError { get; private set; }

    protected override async Task LoadSelf()
    {
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            LoadError = "no graph data";
            FailLoad(LoadError);
            return;
        }

        try
        {
            Graph = await DecodeOffThread(() => ScriptGraph.Parse(bytes)).ConfigureAwait(false);
            LoadError = null;
        }
        catch (GraphFormatException ex)
        {
            Graph = null;
            LoadError = "it does not parse: " + ex.Message;
            FailLoad(LoadError);
            return;
        }
        Version++;
    }

    public override void Unload()
    {
        Graph = null;
        LoadError = null;
    }
}
