// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Files;

// Fields sync and save; each peer builds local display slots from cleaned values, never raw peer text.
// URLs identify stored bytes, never local paths; presses execute on the pressing peer.
public abstract class CarriedFile : Component
{
    public readonly Sync<Uri> URL;
    public readonly Sync<string> FileName;
    public readonly Sync<string> ContentKind;
    [Quantity(typeof(DataSizeKind))]
    public readonly Sync<long> ByteSize;
    public readonly Sync<string> BroughtBy;

    public static readonly LocaleText SaveLabel = "Files.Save".AsLocale("Save a copy");
    public static readonly LocaleText ImportLabel = "Files.Import".AsLocale("Open here");
    public static readonly LocaleText RunsWarning = "Files.RunsWarning".AsLocale("This kind of file can run programs on a computer.");
    public static readonly LocaleText RefusedTitle = "Files.Refused.Title".AsLocale("You can't take this file");
    public static readonly LocaleText RefusedByRole = "Files.Refused.Role".AsLocale("The host has turned off taking files for your role in this world.");
    public static readonly LocaleText RefusedByMarker = "Files.Refused.Marker".AsLocale("Whoever owns this has marked it as not to be taken.");
    public static readonly LocaleText FromSomeone = "Files.From".AsLocale("From {0}");
    public static readonly LocaleText FromUnknown = "Files.FromUnknown".AsLocale("From someone else");
    public static readonly LocaleText FromYou = "Files.FromYou".AsLocale("Brought in by you");
    public static readonly LocaleText NotOpenable = "Files.NotOpenable".AsLocale("This kind of file doesn't open in a world yet. Saving a copy still works.");
    public static readonly LocaleText Fetching = "Files.Fetching".AsLocale("Fetching {0}%");
    public static readonly LocaleText FetchingPlain = "Files.FetchingPlain".AsLocale("Fetching…");

    protected const float BackingMargin = 0.012f;
    protected const float BackingDepth = 0.004f;
    protected const float ColliderThickness = 0.012f;

    protected Slot? Face;
    private Slot? _backing;
    private bool _heldForWorld;
    private bool _taking;

    protected IAssetProvider<FontSet>? RegularFont { get; private set; }
    protected IAssetProvider<FontSet>? StrongFont { get; private set; }
    protected IAssetProvider<FontSet>? MonoFont { get; private set; }

    public string SafeName => FileNames.Clean(FileName.Value);
    public string KindLabel => FileSniff.Label(ContentKind.Value);
    public string SizeLabel => FileNames.FormatBytes(System.Math.Max(0L, ByteSize.Value));
    public bool RunsPrograms => FileNames.RunsPrograms(FileName.Value) || FileSniff.IsProgram(ContentKind.Value);
    public bool Disguised => FileSniff.IsDisguised(FileName.Value, ContentKind.Value);

    protected CarriedFile()
    {
        URL = new Sync<Uri>(this, null!);
        FileName = new Sync<string>(this, string.Empty);
        ContentKind = new Sync<string>(this, FileSniff.Unknown);
        ByteSize = new Sync<long>(this, 0L);
        BroughtBy = new Sync<string>(this, string.Empty);
    }

    // read off the objects allocation byte while its holder is in the session, the field is only a claim
    // a saved copy or a departed holder falls back on the field
    public string FromLine => FromLineOf(Slot, BroughtBy.Value);

    // same from line for anything else brought in, a link card say
    public static string FromLineOf(Slot slot, string? broughtBy)
    {
        var world = slot.World;
        byte owner = slot.ReferenceID.GetUserByte();
        bool authorityByte = owner == RefIDConstants.AUTHORITY_BYTE;
        var local = world?.LocalUser;
        bool held = local != null && (local.HoldsByte(owner) || (authorityByte && world!.IsAuthority));
        if (held && string.Equals(local!.UserName.Value, broughtBy, StringComparison.Ordinal))
            return FromYou.Resolve();
        if (!held && !authorityByte && world?.GetAllUsers() is { } users)
        {
            foreach (var user in users)
            {
                if (user.HoldsByte(owner))
                    return FromSomeone.WithArgs(user.UserName.Value ?? string.Empty).Resolve();
            }
        }
        return string.IsNullOrWhiteSpace(broughtBy) ? FromUnknown.Resolve() : FromSomeone.WithArgs(FileNames.Clean(broughtBy)).Resolve();
    }

    public override void OnStart()
    {
        base.OnStart();
        if (!IsExecutionAllowed)
            return;
        EnsureFace();
        HoldForWorld();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (Face != null && !Face.IsDestroyed)
            Repaint();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (Face == null)
        {
            if (IsExecutionAllowed)
                EnsureFace();
            return;
        }
        HoldForWorld();
    }

    // authority holds every file under the size limit so a late joiner can still fetch it after the importer leaves
    private void HoldForWorld()
    {
        if (_heldForWorld || World?.IsAuthority != true || URL.Value is not { } url || !StoredFiles.IsStoreAddress(url))
            return;
        _heldForWorld = true;
        if (ByteSize.Value > StoredFiles.HostKeepBytes)
            return;
        _ = Task.Run(async () =>
        {
            try { await StoredFiles.EnsureHeldAsync(url, null, default).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
        });
    }

    protected abstract float2 CanvasSize { get; }
    protected abstract float PanelWidth { get; }

    // face and backing size in slot space, both are local slots so bounds never find them
    public float2 FaceSize => new(PanelWidth + BackingMargin * 2f, CanvasSize.y * (PanelWidth / CanvasSize.x) + BackingMargin * 2f);
    protected abstract void BuildFace(Slot content);
    protected abstract void Repaint();

    private void EnsureFace()
    {
        if (Face != null || Slot == null || Slot.IsDestroyed || World == null)
            return;

        var fonts = Slot.AddLocalSlot("File Fonts");
        RegularFont = Font(fonts, DashTheme.FontRegular);
        StrongFont = Font(fonts, DashTheme.FontSemibold);
        MonoFont = Font(fonts, DashTheme.FontMono);

        float scale = PanelWidth / CanvasSize.x;
        var size = FaceSize;

        // behind the face, a collider level with it would nick the beam from every button
        _backing = Slot.AddLocalSlot("File Backing");
        _backing.LocalPosition.Value = new float3(0f, 0f, -BackingDepth);
        var mesh = _backing.AttachComponent<RoundedQuadMesh>();
        mesh.Size.Value = size;
        mesh.CornerRadius.Value = 0.016f;
        mesh.CornerSegments.Value = 4;
        mesh.DualSided.Value = false;
        var renderer = _backing.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        var glass = DashGlass.Attach(_backing);
        // before the face's backdrop, whose root priority is -1
        glass.RenderQueue.Value = 2872;
        renderer.Material.Target = glass;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        var collider = _backing.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(size.x, size.y, ColliderThickness);
        collider.Offset.Value = new float3(0f, 0f, -ColliderThickness * 0.5f);

        Face = Slot.AddLocalSlot("File Face");
        Face.LocalScale.Value = new float3(scale, scale, scale);
        var rect = Face.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = CanvasSize * -0.5f;
        rect.OffsetMax.Value = CanvasSize * 0.5f;
        var canvas = Face.AttachComponent<Canvas>();
        canvas.MaxViewDistance.Value = 30f;
        var backdrop = SettingsUI.Panel(Face, DashTheme.GlassBackdrop, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        // writes depth, or another sheets text further back draws over this ones
        var depthWall = Face.AttachComponent<UIUnlitMaterial>();
        depthWall.ZWrite.Value = ZWrite.On;
        backdrop.Material.Target = depthWall;

        // its own chunk, or the content batches into the roots and draws under the bloody backdrop
        var content = SettingsUI.Fill(Face, "Content");
        content.AttachComponent<GraphicChunkRoot>();
        BuildFace(content);
        Repaint();
    }

    private static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    // PARTS

    protected static Slot Box(Slot parent, string name, float x, float top, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    protected static Slot BoxFromBottom(Slot parent, string name, float x, float bottom, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 0f), new float2(0f, 0f),
            new float2(x, bottom), new float2(x + width, bottom + height));

    protected static void SetText(Text? text, string content)
    {
        if (text == null || text.IsDestroyed)
            return;
        if (!string.Equals(text.Content.Value, content, StringComparison.Ordinal))
            text.Content.Value = content;
    }

    protected static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    protected Button ActionButton(Slot slot, LocaleText label, Action onClick, bool primary = false)
    {
        var fill = primary ? DashTheme.Accent : DashTheme.Surface;
        var plate = SettingsUI.Panel(slot, fill, DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, context) =>
        {
            if (context.Actor == null || ReferenceEquals(context.Actor, World?.LocalUser))
                onClick();
        };
        var driver = button.AddColorDriver(plate.Color, fill, InteractionColorMode.Direct);
        driver.HighlightColor.Value = primary ? DashTheme.AccentHover : DashTheme.SurfaceHover;
        driver.PressedColor.Value = primary ? DashTheme.AccentPressed : DashTheme.SurfacePressed;
        var text = SettingsUI.FillLabel(slot, "Label", StrongFont, DashTheme.FontSmall, primary ? DashTheme.OnAccent : DashTheme.Text, TextHorizontalAlignment.Center, shrinkToFit: true);
        text.Content.Value = label.Resolve();
        return button;
    }

    // WHAT A PERSON CAN DO WITH IT

    public bool MayTake(out string? refusal)
    {
        if (MayTake(Slot, World?.LocalUser, out refusal, out var reason))
            return true;
        Logging.Logger.Log($"CarriedFile: '{SafeName}' refused here: {reason}");
        return false;
    }

    // the Save a copy rule, for anything else that leaves the world like a file does. reason is the gates raw reason,
    // for the log
    public static bool MayTake(Slot slot, User? actor, out string? refusal, out string? reason)
    {
        if (ItemProtection.AllowsFileTake(slot, actor, out reason))
        {
            refusal = null;
            return true;
        }
        refusal = reason == null || reason.StartsWith("role ", StringComparison.Ordinal) ? RefusedByRole.Resolve()
            : reason.StartsWith("this object is marked", StringComparison.Ordinal) ? RefusedByMarker.Resolve()
            : reason;
        return false;
    }

    public void PressSave() => OpenSavePanel(null);

    public void OpenSavePanel(string? folder)
    {
        if (!MayTake(out var refusal))
        {
            ToolNotice.Say(World, RefusedTitle.Resolve(), refusal ?? string.Empty);
            return;
        }
        FileSavePanel.Open(this, folder);
    }

    public bool CanOpenHere
    {
        get
        {
            var kind = AssetHelper.ClassifyName(SafeName);
            return kind is AssetClass.Model or AssetClass.Texture or AssetClass.Audio or AssetClass.Video or AssetClass.Shader or AssetClass.Package or AssetClass.Text;
        }
    }

    // rebuilt from the bytes by the class of its name. the copy is the pressers own so same rule as a copy on disk
    // or a copies-off world leaks through it
    public void PressOpenHere()
    {
        if (_taking)
            return;
        if (!MayTake(out var refusal))
        {
            ToolNotice.Say(World, RefusedTitle.Resolve(), refusal ?? string.Empty);
            return;
        }
        if (!CanOpenHere || URL.Value is not { } url)
        {
            ToolNotice.Say(World, ImportLabel.Resolve(), NotOpenable.Resolve());
            return;
        }
        if (ImportDialog.SpawnRefusal(World) is { } worldRefusal)
        {
            ToolNotice.Say(World, ImportLabel.Resolve(), worldRefusal);
            return;
        }
        _taking = true;
        var name = SafeName;
        var kind = AssetHelper.ClassifyName(name);
        StartTask(async () =>
        {
            string? temp = null;
            string? problem = null;
            await WorldContext.ToBackground();
            try
            {
                var db = Engine.Current?.LocalDB;
                bool held = db != null && await StoredFiles.EnsureHeldAsync(url, ReportFetch, default);
                if (held)
                {
                    // a folder of its own, the dialog that opens this shows the files own name
                    var folder = db!.GetTempFilePath();
                    Directory.CreateDirectory(folder);
                    temp = Path.Combine(folder, name);
                    await using var source = await StoredFiles.OpenHeldAsync(url);
                    if (source == null)
                    {
                        temp = null;
                        problem = StoredFiles.NotHere.Resolve();
                    }
                    else
                    {
                        await using var sink = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        await source.CopyToAsync(sink);
                    }
                }
                else
                    problem = StoredFiles.NotHere.Resolve();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                temp = null;
                problem = ex.Message;
            }

            await WorldContext.ToWorld();
            _taking = false;
            ReportFetchDone();
            if (temp == null)
            {
                ToolNotice.Say(World, ImportLabel.Resolve(), problem ?? StoredFiles.NotHere.Resolve());
                return;
            }
            if (!InspectorSpawnPose.TryInFront(World, InspectorSpawnPose.PanelDistance, out var at, out var facing))
            {
                at = Slot.GlobalPosition;
                facing = Slot.GlobalRotation;
            }
            UniversalImporter.Import(kind, new[] { temp }, World, at, facing);
        });
    }

    protected virtual void ReportFetch(long done, long total)
    {
    }

    protected virtual void ReportFetchDone()
    {
    }
}
