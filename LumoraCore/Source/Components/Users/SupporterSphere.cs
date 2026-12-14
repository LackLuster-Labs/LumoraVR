// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components;

// local slots never synced or saved, the servers ordering keeps every peer laid out the same
[ComponentCategory("Users")]
public sealed class SupporterSphere : Component
{
    private const int CardsPerUpdate = 16;
    private const double CheckSeconds = 600.0;
    private const double RetrySeconds = 30.0;
    private const double PollSeconds = 0.5;
    private const int PictureSize = 256;
    // a frame sheet packs every frame under one cap so 256 leaves 30ish px a frame, 512 keeps them readable on a card
    private const int SheetSize = 512;
    // a sheet that never comes back as a new asset shows what it has instead of waiting on the blank forever
    private const double SheetWaitSeconds = 5.0;
    // the card graph compiles a frame or two after the world lands, cards wait for it so none draws without its shader
    private const int CompileWaitUpdates = 600;
    private const int MaxNameChars = 26;
    private const float AnimatedScale = 1.25f;
    private const string AnimatedStyle = "Animated";
    // names grow with the dome so the far rows still read from the middle, capped before neighbours collide
    private const float NameSize = 0.075f;
    private const float NameSizeCap = 0.12f;
    private const float ThinRim = 0.022f;
    private const float ThickRim = 0.034f;
    // the card graph cuts its disc and ring out of a quad this size
    private const float CardSize = 0.62f;

    // the properties the card graph has to declare, by these names
    private static readonly string RingUniform = Lumora.Shading.GlslNames.FromText("Card Ring", "card_ring");
    private static readonly string LookUniform = Lumora.Shading.GlslNames.FromText("Card Look", "card_look");
    private static readonly string FitUniform = Lumora.Shading.GlslNames.FromText("Card Fit", "card_fit");
    private static readonly string SheetUniform = Lumora.Shading.GlslNames.FromText("Card Sheet", "card_sheet");
    private static readonly string PictureUniform = Lumora.Shading.GlslNames.FromText("Card Picture", "card_picture");

    // the world's own card graph, saved with it. every card material wears it
    public readonly SyncRef<ShaderGraphSource> CardGraph = new();

    private sealed class Card
    {
        public required Slot Slot;
        public required CustomShaderMaterial Material;
        public required ImageProvider Provider;
        public required string Name;
        public required bool Animated;
        public TextureAsset? FirstLoad;
        public double SheetAskedAt;
    }

    private Slot? _cards;
    private Slot? _shared;
    private QuadMesh? _quad;
    private ShaderGraphSource? _cardGraph;
    private TextMaterial? _nameStyle;
    private readonly Dictionary<color, TextMaterial> _shimmerStyles = new();
    private readonly List<Card> _pending = new();
    private float _nameSize = NameSize;
    private string? _signature;
    private int _generation;
    private bool _fetching;
    private double _nextCheck;
    private double _nextPoll;

    public override void OnStart()
    {
        base.OnStart();
        Check();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        double now = World.Time.TotalTime;
        // a graph set or swapped after the dome went up gets a new dome
        if (_signature != null && !ReferenceEquals(CardGraph.Target, _cardGraph))
        {
            _signature = null;
            _nextCheck = now;
        }
        if (!_fetching && now >= _nextCheck)
            Check();
        if (_pending.Count > 0 && now >= _nextPoll)
        {
            _nextPoll = now + PollSeconds;
            Poll();
        }
    }

    public override void OnDestroy()
    {
        _generation++;
        _pending.Clear();
        DropCards();
        if (_shared != null && !_shared.IsDestroyed)
            _shared.Destroy();
        _shared = null;
        base.OnDestroy();
    }

    private void DropCards()
    {
        var cards = _cards;
        _cards = null;
        if (cards != null && !cards.IsDestroyed)
            cards.Destroy();
    }

    private void Check()
    {
        _fetching = true;
        var task = Supporters.GetAsync();
        if (task.IsCompleted)
        {
            Landed(task.Result);
            return;
        }
        var world = World;
        task.ContinueWith(done => world.RunSynchronously(() => Landed(done.Result)), TaskScheduler.Default);
    }

    private void Landed(IReadOnlyList<SupporterInfo> list)
    {
        _fetching = false;
        if (IsDestroyed || World == null)
            return;
        double now = World.Time.TotalTime;
        string signature = Signature(list);
        if (signature != _signature)
        {
            if (NameplateTheme.For(World)?.Font == null)
            {
                _nextCheck = now + RetrySeconds;
                return;
            }
            Rebuild(list, signature);
        }
        _nextCheck = now + (list.Count > 0 ? CheckSeconds : RetrySeconds);
    }

    // anything a card draws, so a rename or a new picture rebuilds and nothing else does
    private static string Signature(IReadOnlyList<SupporterInfo> list)
    {
        var text = new StringBuilder();
        foreach (var entry in list)
        {
            text.Append(entry.Id).Append('|').Append(entry.Username).Append('|').Append(entry.AvatarHash).Append('|')
                .Append(entry.TierName).Append('|').Append(entry.TierColor).Append('|').Append(entry.TierStyle).Append('|')
                .Append(entry.AnimatedPictures ? '1' : '0').Append('\n');
        }
        return text.ToString();
    }

    // whole slot goes and a new one comes, single cards never get pulled out from under the aligner
    private void Rebuild(IReadOnlyList<SupporterInfo> list, string signature)
    {
        _signature = signature;
        _generation++;
        _pending.Clear();
        DropCards();
        _cardGraph = CardGraph.Target;
        if (list.Count == 0)
            return;

        EnsureShared();
        var cards = Slot.AddLocalSlot("Cards");
        cards.Persistent.Value = false;
        var aligner = cards.AttachComponent<ArrangeOnSphere>();
        float radius = System.Math.Clamp(0.41f * MathF.Sqrt(list.Count), 4f, 14f);
        aligner.Radius.Value = radius;
        _nameSize = MathF.Min(NameSizeCap, NameSize * MathF.Max(1f, radius / 4f));
        aligner.FaceOutward.Value = true;
        // facing points +Z out of the sphere and the readable side is +Z, half a turn aims every card at the middle
        aligner.RotationOffset.Value = floatQ.AxisAngleRad(float3.Up, MathF.PI);
        aligner.Start.Value = 0.45f;
        aligner.End.Value = 0.925f;
        aligner.AutoAddChildren.Value = true;
        _cards = cards;
        int generation = _generation;
        WaitForGraph(list, generation, 0);
    }

    private void WaitForGraph(IReadOnlyList<SupporterInfo> list, int generation, int waited)
    {
        if (generation != _generation || IsDestroyed)
            return;
        bool ready = _cardGraph is { IsDestroyed: false, WornProgram.Succeeded: true };
        if (!ready && waited < CompileWaitUpdates)
        {
            World.RunInUpdates(1, () => WaitForGraph(list, generation, waited + 1));
            return;
        }
        World.RunInUpdates(1, () => BuildFrom(list, 0, generation));
    }

    private void BuildFrom(IReadOnlyList<SupporterInfo> list, int start, int generation)
    {
        var cards = _cards;
        if (generation != _generation || IsDestroyed || cards == null || cards.IsDestroyed)
            return;
        var theme = NameplateTheme.For(World);
        if (theme?.Font == null)
        {
            // half a dome, forget the list so the next check builds it whole
            _signature = null;
            _nextCheck = World.Time.TotalTime + RetrySeconds;
            return;
        }
        int end = System.Math.Min(list.Count, start + CardsPerUpdate);
        for (int i = start; i < end; i++)
            BuildCard(cards, list[i], theme);
        if (end < list.Count)
            World.RunInUpdates(1, () => BuildFrom(list, end, generation));
        else
            World.RunInUpdates(3, () => Settle(cards, generation));
    }

    // stop layout only after every card reaches the dome because queued arrivals may join in this frame - xlinka
    private void Settle(Slot cards, int generation)
    {
        if (generation != _generation || cards.IsDestroyed)
            return;
        if (cards.GetComponent<ArrangeOnSphere>() is not { } aligner)
            return;
        if (aligner.ItemCount >= cards.ChildCount && AllPlaced(cards))
            aligner.Enabled.Value = false;
        else
            World.RunInUpdates(1, () => Settle(cards, generation));
    }

    private static bool AllPlaced(Slot cards)
    {
        foreach (var card in cards.Children)
        {
            if (card.LocalPosition.Value.LengthSquared < 1e-6f)
                return false;
        }
        return true;
    }

    // one quad and the name styles for the whole dome
    private void EnsureShared()
    {
        if (_shared != null && !_shared.IsDestroyed)
            return;
        _shimmerStyles.Clear();
        var shared = Slot.AddLocalSlot("Shared");
        shared.Persistent.Value = false;

        _quad = shared.AttachComponent<QuadMesh>();
        _quad.Size.Value = new float2(CardSize, CardSize);

        // one sided text, every name has a twin facing out so the dome reads from the shore too
        _nameStyle = TextStyle(shared, 0f, colorHDR.White);
        _shared = shared;
    }

    private static TextMaterial TextStyle(Slot shared, float shimmer, colorHDR shimmerColor)
    {
        var style = shared.AttachComponent<TextMaterial>();
        style.Culling.Value = Culling.Back;
        style.OutlineColor.Value = new colorHDR(NameplateTheme.NameOutline.r, NameplateTheme.NameOutline.g,
            NameplateTheme.NameOutline.b, NameplateTheme.NameOutline.a);
        style.OutlineWidth.Value = 0.6f;
        style.Shimmer.Value = shimmer;
        style.ShimmerColor.Value = shimmerColor;
        return style;
    }

    // a style carries the shimmer too, so the animated tier gets one per glint colour
    private TextMaterial Style(in color tint, bool shimmer)
    {
        if (!shimmer)
            return _nameStyle!;
        if (_shimmerStyles.TryGetValue(tint, out var style) && !style.IsDestroyed)
            return style;
        style = TextStyle(_shared!, 1f, Glint(tint));
        _shimmerStyles[tint] = style;
        return style;
    }

    // ring, disc and picture are one renderer on the card itself, the graph cuts them out of one quad
    private void BuildCard(Slot cards, SupporterInfo info, NameplateTheme theme)
    {
        bool animatedTier = string.Equals(info.TierStyle, AnimatedStyle, StringComparison.OrdinalIgnoreCase);
        var tint = TierColor(info.TierColor);
        string name = info.Username ?? string.Empty;

        var card = cards.AddSlot("Card");
        if (animatedTier)
            card.LocalScale.Value = float3.One * AnimatedScale;

        var material = card.AttachComponent<CustomShaderMaterial>();
        if (_cardGraph != null)
            material.Shader.Target = _cardGraph;
        SetParam(material, RingUniform, new float4(tint.r, tint.g, tint.b, animatedTier ? ThickRim : ThinRim));
        SetParam(material, LookUniform, float4.Zero);
        SetParam(material, FitUniform, new float4(1f, 1f, 0f, 0f));
        SetParam(material, SheetUniform, new float4(1f, 1f, 1f, 0f));
        var renderer = card.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _quad!;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;

        var provider = PeopleFormat.IsHash(info.AvatarHash) ? Picture(card, info.AvatarHash!) : null;
        if (provider != null)
        {
            SetTexture(material, provider);
            _pending.Add(new Card
            {
                Slot = card,
                Material = material,
                Provider = provider,
                Name = name,
                Animated = info.AnimatedPictures,
            });
        }
        else
        {
            AddInitials(card, name, _nameStyle!, theme);
        }

        var style = Style(tint, animatedTier);
        float below = -(0.30f + _nameSize * 0.6f);
        Label(card, "Name", Clip(name), _nameSize, tint, below, style, theme, outward: false);
        Label(card, "Name Out", Clip(name), _nameSize, tint, below, style, theme, outward: true);
    }

    // the host would add these when the shader lands, a guest never does for a local material, so every machine
    // adds its own by the name and type the graph declares and the host keeps them by name -xlinka
    private static ShaderUniformParam Param(CustomShaderMaterial material, string name, ShaderUniformType type)
    {
        foreach (var param in material.Parameters)
        {
            if (param.Name.Value == name)
            {
                if (param.Type.Value != type)
                    param.Type.Value = type;
                return param;
            }
        }
        var added = material.Parameters.Add();
        added.Name.Value = name;
        added.Type.Value = type;
        return added;
    }

    private static void SetParam(CustomShaderMaterial material, string name, in float4 value)
    {
        var param = Param(material, name, ShaderUniformType.Vec4);
        if (param.Value.Value != value)
            param.Value.Value = value;
    }

    private static void SetTexture(CustomShaderMaterial material, IAssetProvider<TextureAsset> texture)
        => Param(material, PictureUniform, ShaderUniformType.Texture2D).Texture.Target = texture;

    private static TextRenderer Label(Slot parent, string slotName, string content, float size, in color tint, float y,
        TextMaterial style, NameplateTheme theme, bool outward)
    {
        var slot = parent.AddSlot(slotName);
        slot.LocalPosition.Value = new float3(0f, y, 0f);
        var text = slot.AttachComponent<TextRenderer>();
        text.Font.Target = theme.Font!;
        text.Text.Value = content;
        text.Size.Value = size;
        text.Color.Value = tint;
        text.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        text.VerticalAlign.Value = TextVerticalAlignment.Middle;
        text.RichText.Value = false;
        text.Style.Target = style;
        text.FaceBackward.Value = outward;
        return text;
    }

    private static ImageProvider? Picture(Slot card, string hash)
    {
        Uri url;
        try
        {
            url = new Uri(ServiceConfig.Current.GetContentUrl(hash));
        }
        catch (UriFormatException)
        {
            return null;
        }
        var provider = card.AttachComponent<ImageProvider>();
        provider.MaxSizeOverride.Value = PictureSize;
        provider.GenerateMipmaps.Value = true;
        provider.URL.Value = url;
        return provider;
    }

    // a hair off the quad on each side, the twin reads from outside
    private static void AddInitials(Slot card, string name, TextMaterial style, NameplateTheme theme)
    {
        if (card.FindChild("Initials", recursive: false) != null)
            return;
        string initials = PeopleFormat.Initials(name);
        var front = Label(card, "Initials", initials, 0.2f, DashTheme.Text, 0f, style, theme, outward: false);
        front.Slot.LocalPosition.Value = new float3(0f, 0f, 0.003f);
        var back = Label(card, "Initials Out", initials, 0.2f, DashTheme.Text, 0f, style, theme, outward: true);
        back.Slot.LocalPosition.Value = new float3(0f, 0f, -0.003f);
    }

    // pending cards only. a still goes on with a cover fit, a frame sheet reloads once at the sheet cap and the graph
    // plays it, an account without animated pictures holds the first frame
    private void Poll()
    {
        NameplateTheme? theme = null;
        double now = World.Time.TotalTime;
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var card = _pending[i];
            if (card.Provider.IsDestroyed || card.Slot.IsDestroyed)
            {
                _pending.RemoveAt(i);
                continue;
            }
            var texture = card.Provider.Asset;
            if (texture != null && texture.Width > 0 && texture.Height > 0)
            {
                if (texture.AnimationFrames > 1 && card.FirstLoad == null && card.Provider.MaxSizeOverride.Value != SheetSize)
                {
                    card.FirstLoad = texture;
                    card.SheetAskedAt = now;
                    card.Provider.GenerateMipmaps.Value = false;
                    card.Provider.MaxSizeOverride.Value = SheetSize;
                    continue;
                }
                // the material follows the provider, so a bigger sheet that lands later still swaps in
                if (ReferenceEquals(texture, card.FirstLoad) && now - card.SheetAskedAt < SheetWaitSeconds)
                    continue;
                ShowPicture(card, texture);
                _pending.RemoveAt(i);
                continue;
            }
            if (card.Provider.LoadFailure != null)
            {
                theme ??= NameplateTheme.For(World);
                if (theme != null && _nameStyle != null)
                    AddInitials(card.Slot, card.Name, _nameStyle, theme);
                _pending.RemoveAt(i);
            }
        }
    }

    // cover fit on the frame, half a texel in from a sheet cell's edges so filtering never bleeds into the next one,
    // and the frame rate from the file's own frame times
    private static void ShowPicture(Card card, TextureAsset texture)
    {
        int frames = System.Math.Max(1, texture.AnimationFrames);
        int columns = frames > 1 ? System.Math.Clamp(texture.AnimationColumns, 1, frames) : 1;
        int rows = (frames + columns - 1) / columns;
        float frameW = frames > 1 ? texture.FrameWidth : texture.Width;
        float frameH = frames > 1 ? texture.FrameHeight : texture.Height;
        float aspect = frameW / MathF.Max(frameH, 1f);
        var cover = aspect > 1f ? new float2(1f / aspect, 1f) : new float2(1f, aspect);
        var inset = frames > 1 ? new float2(0.5f / MathF.Max(frameW, 1f), 0.5f / MathF.Max(frameH, 1f)) : float2.Zero;
        var span = float2.One - inset * 2f;
        var scale = cover * span;
        var offset = inset + (float2.One - cover) * 0.5f * span;
        SetParam(card.Material, FitUniform, new float4(scale.x, scale.y, offset.x, offset.y));
        SetParam(card.Material, SheetUniform, new float4(columns, rows, frames, card.Animated ? FrameRate(texture, frames) : 0f));
        SetParam(card.Material, LookUniform, new float4(1f, 0f, 0f, 0f));
    }

    private static float FrameRate(TextureAsset texture, int frames)
    {
        if (frames <= 1)
            return 0f;
        long total = 0;
        if (texture.AnimationDurationsMs is { } durations)
        {
            foreach (int ms in durations)
                total += System.Math.Max(ms, 0);
        }
        if (total > 0)
            return frames * 1000f / total;
        return texture.AnimationFps > 0f ? texture.AnimationFps : 10f;
    }

    // no colour from the service is the nametag pink so a card matches what people see over heads
    private static color TierColor(string? hex)
        => ColorSwatchStore.TryParseHex(hex, out var parsed) ? parsed.ToLinear() : NameplateTheme.SupporterAccent;

    private static colorHDR Glint(in color tier)
        => new(tier.r + (1f - tier.r) * 0.4f, tier.g + (1f - tier.g) * 0.4f, tier.b + (1f - tier.b) * 0.4f, 1f);

    private static string Clip(string name)
    {
        if (name.Length <= MaxNameChars)
            return name;
        int cut = MaxNameChars - 3;
        if (char.IsHighSurrogate(name[cut - 1]))
            cut--;
        return name.Substring(0, cut).TrimEnd() + "...";
    }
}
