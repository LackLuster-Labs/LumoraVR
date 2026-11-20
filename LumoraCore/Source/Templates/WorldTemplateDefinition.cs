// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Lumora.Core;
using Lumora.Core.Logging;

namespace Lumora.Core.Templates;

public abstract class WorldTemplateDefinition
{
    public string TemplateName { get; }

    protected WorldTemplateDefinition(string templateName)
    {
        TemplateName = templateName ?? throw new ArgumentNullException(nameof(templateName));
    }

    public virtual IReadOnlyList<WorldMode> AllowedModes { get; } = new[]
    {
        WorldMode.Builder,
        WorldMode.Social,
        WorldMode.Event
    };

    public virtual WorldMode DefaultMode => WorldMode.Builder;

    public void Apply(World world)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));

        Logger.Debug($"WorldTemplates: Initializing {TemplateName} world");
        foreach (var step in Steps(world))
            step();
        PostBuild(world);
    }

    // builds into a held world before it runs, as many steps a frame as the worlds staged budget allows, pumped like
    // a saved worlds load
    // whenDone runs after the last step. a step that throws gets logged and the rest still run -xlinka
    public void ApplyStaged(World world, Action? whenDone = null)
    {
        if (world == null) throw new ArgumentNullException(nameof(world));

        Logger.Debug($"WorldTemplates: Initializing {TemplateName} world a step at a time");
        var steps = Steps(world).GetEnumerator();
        world.BeginStagedWork(() =>
        {
            long until = Stopwatch.GetTimestamp() + World.StagedBudgetTicks;
            do
            {
                if (!steps.MoveNext())
                {
                    steps.Dispose();
                    PostBuild(world);
                    whenDone?.Invoke();
                    return true;
                }
                try
                {
                    steps.Current();
                }
                catch (Exception ex)
                {
                    Logger.Error($"WorldTemplates: a step of {TemplateName} failed: {ex}");
                }
                world.CountStagedWork(1);
            }
            while (Stopwatch.GetTimestamp() < until);
            return false;
        });
    }

    // Apply runs all steps, ApplyStaged runs what fits a frame, so a big template never stalls one frame on all of it -xlinka
    protected virtual IEnumerable<Action> Steps(World world)
    {
        yield return () => Build(world);
    }

    protected virtual void Build(World world)
    {
    }

    protected virtual void PostBuild(World world)
    {
        Logger.Debug($"WorldTemplates: {TemplateName} initialized with {world.RootSlot.ChildCount} root slots");
    }
}
