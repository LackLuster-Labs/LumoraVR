// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// the effect components on this slot laid over its renderers only, an avatar or a prop graded on its own. it changes
// only the item's own nearest surfaces as they show, nothing spreads past its outline and see-through parts are left
// as they are, then the world's look lands on top. grading, colour tables, film grain and colour fringes work per
// item, the rest are for the whole view. someone's own draws nothing while the world turns people's effects off, and
// nobody's draws for a viewer with World Post Processing off - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class ItemPostProcessing : ImplementableComponent, ICustomInspectorUI
{
    // on, renderers on child slots take it as well, unless a nearer ItemPostProcessing has them
    public readonly Sync<bool> IncludeChildren;

    public ItemPostProcessing()
    {
        IncludeChildren = new Sync<bool>(this, true);
    }

    public void Contribute(PostLookLayer layer) => PostLookResolver.CollectEffects(Slot, layer);

    public static bool WorksPerItem(IPostLookEffect effect)
        => effect is ColorAdjust or WhiteBalance or LiftGammaGain or ChannelMixer or ColorLookup or FilmGrain or ChromaticAberration;

    // the one that reaches a renderer on this slot: its own, else the nearest one above that takes children. a switched
    // off one reaches nothing
    public static ItemPostProcessing? Covering(Slot? slot)
    {
        for (var at = slot; at != null && !at.IsDestroyed; at = at.Parent)
        {
            var item = at.GetComponent<ItemPostProcessing>();
            if (item != null && !item.IsDestroyed && item.Enabled && (ReferenceEquals(at, slot) || item.IncludeChildren.Value))
                return item;
        }
        return null;
    }

    private static readonly List<PostLookResolver.Zone> NoZones = new();

    // what this one grades with, false when nothing on its slot works per item. layer is scratch
    public bool Look(PostLook into, PostLookLayer layer)
    {
        layer.Clear();
        Contribute(layer);
        PostLookResolver.Resolve(into, layer, NoZones);
        return ItemLookShader.StepsOf(into) != ItemLookShader.Steps.None;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        bool grades = Look(new PostLook(), new PostLookLayer());
        LocaleText draws = !grades ? RenderingLocale.ItemNothingPerItem
            : !WorldEffectRules.Draws(this) ? RenderingLocale.ItemPeoplesOff
            : !EngineSettings.WorldPostProcessing ? RenderingLocale.PostOffInSettings
            : RenderingLocale.Yes;
        InspectorStats.AddRow(ui, RenderingLocale.PostDraws, draws);

        var skipped = new StringBuilder();
        var components = Slot?.Components;
        if (components == null)
            return;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is IPostLookEffect effect && !WorksPerItem(effect))
            {
                if (skipped.Length > 0)
                    skipped.Append(", ");
                skipped.Append(components[i].GetType().Name);
            }
        }
        if (skipped.Length > 0)
            InspectorStats.AddRow(ui, RenderingLocale.ItemNotPerItem, LocaleText.Plain(skipped.ToString()));
    }
}
