// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components;

// access follows the share, an open link lets anyone in and any other link needs access already
// link fields sync, the visuals and button actions stay local to whoever pressed
[ComponentCategory("Interaction/Grabbables")]
public sealed class ShareCard : Component, IHeldActivatable
{
    public const float PixelSize = 0.0008f;
    private const float Width = 340f;
    private const float Height = 196f;
    private const float Inset = 18f;
    private const float Art = 92f;
    private const string VisualName = "Card Visual";

    // inventory link text: lumora-inventory:{owner}/{folder|item}/{id}
    public readonly Sync<string> Address;
    public readonly Sync<string> Title;
    public readonly Sync<string> OwnerName;
    // "Folder" or the item kind: Object, Avatar, Image, World
    public readonly Sync<string> ItemKind;
    // picture content hash, empty for a folder or an item without one
    public readonly Sync<string> PictureHash;

    private Slot? _visual;
    private Text? _title;
    private Text? _owner;
    private Text? _status;
    private Chip? _chip;
    private ArtBlock? _art;
    private Slot? _folderArt;
    private ImageProvider? _picture;
    private string? _appliedTitle;
    private string? _appliedOwner;
    private string? _appliedKind;
    private string? _appliedPicture;
    private bool _busy;

    public ShareCard()
    {
        Address = new Sync<string>(this, string.Empty);
        Title = new Sync<string>(this, string.Empty);
        OwnerName = new Sync<string>(this, string.Empty);
        ItemKind = new Sync<string>(this, "Folder");
        PictureHash = new Sync<string>(this, string.Empty);
    }

    public bool IsFolder => string.Equals(ItemKind.Value, "Folder", StringComparison.OrdinalIgnoreCase);

    // SPAWN

    // caller can be on any thread, the card is made on the world's. placed hears the card there, or null when the
    // user had gone by then
    public static bool Spawn(World world, InventoryEntry entry, string ownerName, out string? refusal, Action<Slot?>? placed = null)
    {
        refusal = null;
        if (!WorldLink.CanSpawnIn(world, out var reason))
        {
            refusal = reason ?? InteractionLocale.NoBringing.Resolve();
            return false;
        }
        var link = Inventory.LinkText(entry);
        if (link == null)
        {
            refusal = InteractionLocale.StillSigningIn.Resolve();
            return false;
        }
        string kind = entry.IsFolder ? "Folder" : entry.Kind == InventoryEntryKind.World ? Inventory.WorldKind
            : entry.ItemKind.Length > 0 ? entry.ItemKind : Inventory.ObjectKind;
        string name = entry.Name;
        string picture = entry.IsFolder ? string.Empty : entry.ThumbnailHash ?? string.Empty;
        world.RunSynchronously(() =>
        {
            var root = world.LocalUser?.Root;
            if (world.IsDestroyed || root?.HeadSlot == null)
            {
                placed?.Invoke(null);
                return;
            }
            using var own = world.EnterSpawnAllocation();
            var slot = world.RootSlot.AddSlot("Link to " + name);
            // where panels and nodes go, at the users size, readable face (+Z) to the eyes
            InspectorSpawnPose.PlaceInFront(slot, world, 1f);
            var card = slot.AttachComponent<ShareCard>();
            card.Address.Value = link;
            card.Title.Value = name;
            card.OwnerName.Value = ownerName;
            card.ItemKind.Value = kind;
            card.PictureHash.Value = picture;
            placed?.Invoke(slot);
        });
        return true;
    }

    // BUILD

    public override void OnAttach()
    {
        base.OnAttach();
        BuildInteraction();
        BuildVisual();
    }

    public override void OnStart()
    {
        base.OnStart();
        // loaded or replicated cards never ran OnAttach here, the replicated parts came with the slot and the visual
        // is built per peer
        if (World?.IsAuthority == true)
            BuildInteraction();
        BuildVisual();
    }

    private void BuildInteraction()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        var collider = slot.GetComponent<BoxCollider>() ?? slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(Width * PixelSize, Height * PixelSize, 0.012f);
        collider.Type.Value = ColliderType.Trigger;
        var grab = slot.GetComponent<Grabbable>() ?? slot.AttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;
        var menu = slot.GetComponent<ShareCardContextActions>() ?? slot.AttachComponent<ShareCardContextActions>();
        menu.Card.Target = this;
    }

    private void BuildVisual()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || (_visual != null && !_visual.IsDestroyed))
            return;
        _visual = slot.FindChild(VisualName, recursive: false);
        if (_visual != null && !_visual.IsDestroyed)
            _visual.Destroy();
        _visual = slot.AddLocalSlot(VisualName);
        _visual.Persistent.Value = false;

        var parts = new BrowserParts
        {
            Regular = Font(_visual, "Regular", DashTheme.FontRegular),
            Semibold = Font(_visual, "Semibold", DashTheme.FontSemibold),
            Bold = Font(_visual, "Bold", DashTheme.FontBold),
        };

        var body = _visual.AddSlot("Body");
        body.LocalScale.Value = float3.One * PixelSize;
        var rect = body.AttachComponent<RectTransform>();
        rect.OffsetMin.Value = new float2(-Width * 0.5f, -Height * 0.5f);
        rect.OffsetMax.Value = new float2(Width * 0.5f, Height * 0.5f);
        body.AttachComponent<Canvas>();
        BuildRear();

        var back = BrowserParts.Child(body, "Back");
        BrowserParts.Panel(back, DashTheme.Panel, DashTheme.RadiusPanel, InventoryCard.ShareInk.WithAlpha(0.55f), 2f);
        var band = back.AddSlot("Band");
        BrowserParts.PinTop(band.AttachComponent<RectTransform>(), 0f, 5f, DashTheme.RadiusPanel);
        BrowserParts.Panel(band, InventoryCard.ShareInk.WithAlpha(0.9f), 2.5f);

        var artSlot = back.AddSlot("Art");
        var artRect = artSlot.AttachComponent<RectTransform>();
        artRect.AnchorMin.Value = new float2(0f, 1f);
        artRect.AnchorMax.Value = new float2(0f, 1f);
        artRect.OffsetMin.Value = new float2(Inset, -(22f + Art));
        artRect.OffsetMax.Value = new float2(Inset + Art, -22f);
        _art = new ArtBlock(parts, artSlot, DashTheme.RadiusCard, 34f, 0f);
        _folderArt = FolderArt(artSlot);

        float textLeft = Inset + Art + 14f;
        var title = Pinned(back, "Title", textLeft, 24f, 28f);
        _title = parts.Label(title, string.Empty, DashTheme.FontHeading, DashTheme.Text, BrowserParts.Weight.Bold);
        var owner = Pinned(back, "Owner", textLeft, 54f, 20f);
        _owner = parts.Label(owner, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
        var chipHost = Pinned(back, "ChipHost", textLeft, 82f, DashTheme.ChipHeight);
        _chip = parts.AddChip(chipHost, string.Empty, InventoryCard.ShareInk.WithAlpha(0.85f), DashTheme.TextOnLight, 74f);
        var chipRect = _chip.Root.GetComponent<RectTransform>()!;
        chipRect.AnchorMin.Value = new float2(0f, 0f);
        chipRect.AnchorMax.Value = new float2(0f, 1f);
        chipRect.OffsetMin.Value = float2.Zero;
        chipRect.OffsetMax.Value = new float2(74f, 0f);

        var status = Pinned(back, "Status", Inset, 124f, 18f);
        _status = parts.Label(status, InteractionLocale.PointToOpen.Resolve(), DashTheme.FontLabel, DashTheme.TextDim, BrowserParts.Weight.Regular);

        var open = parts.AddButton(back, InteractionLocale.Open.Resolve(), 0f, DashTheme.ControlHeight, DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed,
            DashTheme.OnAccent, BrowserParts.Weight.Semibold, Open);
        BottomLeft(open.Root, Inset, 120f);
        var keep = parts.AddButton(back, InteractionLocale.AddToInventory.Resolve(), 0f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, InventoryCard.ShareInk, BrowserParts.Weight.Semibold, AddToInventory);
        BottomLeft(keep.Root, Inset + 128f, Width - Inset * 2f - 128f);

        _appliedTitle = _appliedOwner = _appliedKind = _appliedPicture = null;
        Apply();
    }

    // the canvas only draws its front, seen from behind the card was see-through. a solid plate facing the other way
    // with the share stripe across its top - xlinka
    private void BuildRear()
    {
        if (_visual == null || _visual.IsDestroyed)
            return;
        var theme = Avatar.NameplateTheme.For(World);
        var rear = _visual.AddSlot("Rear");
        rear.LocalPosition.Value = new float3(0f, 0f, -0.0015f);
        rear.LocalRotation.Value = floatQ.AxisAngle(float3.Up, MathF.PI);
        RearQuad(rear, "Plate", new float2(Width, Height) * PixelSize, float3.Zero, DashTheme.Panel,
            DashTheme.RadiusPanel * PixelSize, theme);
        RearQuad(rear, "Stripe", new float2(Width - DashTheme.RadiusPanel * 2f, 5f) * PixelSize,
            new float3(0f, (Height * 0.5f - 6f) * PixelSize, 0.0004f), InventoryCard.ShareInk.WithAlpha(0.9f),
            2.5f * PixelSize, theme);
    }

    private static void RearQuad(Slot parent, string name, in float2 size, in float3 at, in color tint, float radius,
        Avatar.NameplateTheme? theme)
    {
        var slot = parent.AddSlot(name);
        slot.LocalPosition.Value = at;
        var mesh = slot.AttachComponent<Meshes.RoundedQuadMesh>();
        mesh.Size.Value = size;
        mesh.CornerRadius.Value = radius;
        mesh.Color = tint;
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        if (theme?.PlateMaterial != null)
            renderer.Material.Target = theme.PlateMaterial;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    private static IAssetProvider<FontSet> Font(Slot visual, string name, Uri url)
    {
        var slot = visual.AddSlot("Font " + name);
        var provider = slot.AttachComponent<FontProvider>();
        provider.URL.Value = url;
        provider.FallbackURLs.Add(url);
        return provider;
    }

    private static Slot Pinned(Slot parent, string name, float left, float top, float height)
    {
        var slot = parent.AddSlot(name);
        var rect = slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(1f, 1f);
        rect.OffsetMin.Value = new float2(left, -(top + height));
        rect.OffsetMax.Value = new float2(-Inset, -top);
        return slot;
    }

    private static void BottomLeft(Slot button, float left, float width)
    {
        var rect = button.GetComponent<RectTransform>()!;
        rect.AnchorMin.Value = new float2(0f, 0f);
        rect.AnchorMax.Value = new float2(0f, 0f);
        rect.OffsetMin.Value = new float2(left, 16f);
        rect.OffsetMax.Value = new float2(left + width, 16f + DashTheme.ControlHeight);
    }

    private static Slot FolderArt(Slot host)
    {
        var art = host.AddSlot("Folder");
        BrowserParts.Fill(art.AttachComponent<RectTransform>());
        BrowserParts.Panel(art, DashTheme.Field, DashTheme.RadiusCard);
        void Piece(string name, float2 min, float2 max, in color fill, float radius)
        {
            var piece = art.AddSlot(name);
            var rect = piece.AttachComponent<RectTransform>();
            rect.AnchorMin.Value = new float2(0.5f, 0.5f);
            rect.AnchorMax.Value = new float2(0.5f, 0.5f);
            rect.OffsetMin.Value = min;
            rect.OffsetMax.Value = max;
            BrowserParts.Panel(piece, fill, radius);
        }
        Piece("Back", new float2(-30f, -20f), new float2(30f, 14f), InventoryCard.ShareInk.WithAlpha(0.5f), 7f);
        Piece("Tab", new float2(-30f, 12f), new float2(-6f, 21f), InventoryCard.ShareInk.WithAlpha(0.5f), 5f);
        Piece("Flap", new float2(-30f, -20f), new float2(30f, 6f), InventoryCard.ShareInk.WithAlpha(0.85f), 7f);
        return art;
    }

    // LIVE

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_visual == null || _visual.IsDestroyed)
            BuildVisual();
        Apply();
    }

    private void Apply()
    {
        string title = Title.Value ?? string.Empty;
        if (_title != null && title != _appliedTitle)
        {
            _appliedTitle = title;
            BrowserParts.SetText(_title, BrowserParts.Truncate(title.Length > 0 ? title : InteractionLocale.Shared.Resolve(), 22));
        }
        string owner = OwnerName.Value ?? string.Empty;
        if (_owner != null && owner != _appliedOwner)
        {
            _appliedOwner = owner;
            BrowserParts.SetText(_owner, (owner.Length > 0 ? InteractionLocale.SharedBy(BrowserParts.Truncate(owner, 22)) : InteractionLocale.Shared).Resolve());
        }
        string kind = ItemKind.Value ?? "Folder";
        string picture = PictureHash.Value ?? string.Empty;
        if (kind == _appliedKind && picture == _appliedPicture)
            return;
        _appliedKind = kind;
        _appliedPicture = picture;
        _chip?.Set(kind.Length > 0 ? kind : "Folder", InventoryCard.ShareInk.WithAlpha(0.85f), DashTheme.TextOnLight);
        bool folder = IsFolder;
        BrowserParts.SetActive(_folderArt, folder);
        if (_art == null)
            return;
        BrowserParts.SetActive(_art.Root, !folder);
        if (folder)
            return;
        _art.SetPlaceholder(null, title);
        if (picture.Length == 64 && _visual != null)
        {
            if (_picture == null || _picture.IsDestroyed)
            {
                _picture = _visual.AddSlot("Picture").AttachComponent<ImageProvider>();
                _picture.GenerateMipmaps.Value = false;
            }
            _picture.URL.Value = new Uri(Nexus.Cloud.Cdn.ServiceConfig.Current.GetContentUrl(picture));
            _art.SetTexture(_picture, whole: !string.Equals(kind, Inventory.WorldKind, StringComparison.OrdinalIgnoreCase));
        }
    }

    // ACTIONS
    // run on the pressers machine, for the pressers account

    public void Open()
    {
        if (_busy)
            return;
        if (!Inventory.TryReadLink(Address.Value, out var owner, out var kind, out var id))
        {
            Say(InteractionLocale.NoLink.Resolve(), true);
            return;
        }
        if (!Inventory.IsSignedIn)
        {
            Say(InteractionLocale.SignInToOpen.Resolve(), true);
            return;
        }
        _busy = true;
        Say(InteractionLocale.Opening.Resolve(), false);
        string name = Title.Value ?? string.Empty;
        string ownerName = OwnerName.Value ?? string.Empty;
        _ = Task.Run(async () =>
        {
            if (kind == "folder")
            {
                var problem = await Inventory.SharedFolderProblemAsync(owner, id).ConfigureAwait(false);
                if (problem == null)
                    Inventory.RequestOpen(new InventoryOpenRequest(owner, ownerName, kind, id, name));
                Done(problem ?? InteractionLocale.OpenInInventory.Resolve(), problem != null);
                return;
            }
            var (entry, why) = await Inventory.SharedItemAsync(owner, id).ConfigureAwait(false);
            if (entry != null)
                Inventory.RequestOpen(new InventoryOpenRequest(owner, ownerName, kind, id, name, entry));
            Done(why ?? (entry!.Value.Kind == InventoryEntryKind.World ? InteractionLocale.OpeningWorld : InteractionLocale.ComingOut).Resolve(), why != null);
        });
    }

    public void AddToInventory()
    {
        if (_busy)
            return;
        if (!Inventory.IsSignedIn)
        {
            Say(InteractionLocale.SignInToKeep.Resolve(), true);
            return;
        }
        if (Inventory.TryReadLink(Address.Value, out var owner, out _, out _) && owner == InventorySync.Account)
        {
            Say(InteractionLocale.YoursAlready.Resolve(), false);
            return;
        }
        _busy = true;
        Say(InteractionLocale.Adding.Resolve(), false);
        string link = Address.Value ?? string.Empty;
        _ = Task.Run(async () =>
        {
            var result = await Inventory.AddLinkAsync(link, Inventory.Root).ConfigureAwait(false);
            Done(result.Ok ? InteractionLocale.AddedAtTop(result.Message).Resolve() : result.Message, !result.Ok);
        });
    }

    public bool OnHeldActivate(Grabber grabber)
    {
        Open();
        return true;
    }

    private void Done(string text, bool problem) => World?.RunSynchronously(() =>
    {
        _busy = false;
        Say(text, problem);
    });

    private void Say(string text, bool problem)
    {
        if (_status == null || _status.IsDestroyed)
            return;
        BrowserParts.SetText(_status, BrowserParts.Truncate(text, 58));
        BrowserParts.SetColor(_status.Color, problem ? DashTheme.Warning : DashTheme.TextDim);
    }
}
