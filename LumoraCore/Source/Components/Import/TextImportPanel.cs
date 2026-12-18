// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

// text file or pasted text before it comes in. the preview is a local slot cos the panel is shared and a paste can be a password
[ComponentCategory("Assets/Import")]
public sealed class TextImportPanel : ImportPanel
{
    private const int PreviewChars = 1200;
    private static readonly float2 SheetSpacing = new(0.5f, 0.62f);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(90);

    private static readonly LocaleText Title = "Files.TextDialog.Title".AsLocale("Text Import");
    private static readonly LocaleText Reading = "Files.TextDialog.Reading".AsLocale("Reading the file…");
    private static readonly LocaleText Question = "Files.TextDialog.Question".AsLocale("Bring this text in?");
    private static readonly LocaleText Shared = "Files.TextDialog.Shared".AsLocale("Everyone in this world can read it once it's in. Only you can see this preview.");
    private static readonly LocaleText Sheet = "Files.TextDialog.Sheet".AsLocale("As a sheet to read");
    private static readonly LocaleText Raw = "Files.Dialog.AsRaw".AsLocale("As a raw file");
    private static readonly LocaleText Close = "Files.Dialog.Close".AsLocale("Close");
    private static readonly LocaleText NotTextTitle = "Files.TextDialog.NotTextTitle".AsLocale("This isn't text");
    private static readonly LocaleText NotText = "Files.TextDialog.NotText".AsLocale("{0} has a text name, but what's inside isn't text: {1}. It can still come in as a raw file for people to save.");
    private static readonly LocaleText BinaryWords = "Files.TextDialog.Binary".AsLocale("binary data");
    private static readonly LocaleText EmptyTitle = "Files.TextDialog.EmptyTitle".AsLocale("Nothing to read");
    private static readonly LocaleText Empty = "Files.TextDialog.Empty".AsLocale("{0} is empty.");
    private static readonly LocaleText LongTitle = "Files.TextDialog.LongTitle".AsLocale("A long one");
    private static readonly LocaleText Long = "Files.TextDialog.Long".AsLocale("{0} is {1}. A sheet holds the first {2}. As a raw file, all of it stays whole for people to save.");
    private static readonly LocaleText First = "Files.TextDialog.First".AsLocale("The first {0} as a sheet");
    private static readonly LocaleText CouldNotRead = "Files.Dialog.CouldNotRead".AsLocale("Couldn't read {0}: {1}");
    private static readonly LocaleText Silent = "Files.Dialog.Silent".AsLocale("{0} didn't answer. It may be on a drive that's offline.");
    private static readonly LocaleText Bringing = "Files.Dialog.Bringing".AsLocale("Bringing it in…");
    private static readonly LocaleText Several = "Files.TextDialog.Several".AsLocale("{0} text files, each its own sheet.");
    private static readonly LocaleText About = "Files.TextDialog.About".AsLocale("{0}\n{1}  ·  {2, plural, one {# line} other {# lines}}  ·  {3}\n{4}");
    private static readonly LocaleText StoreRefused = "Files.Dialog.StoreRefused".AsLocale("the asset store refused it");
    private static readonly LocaleText PastedName = "Files.TextDialog.PastedName".AsLocale("Pasted text.txt");
    private static readonly LocaleText ProblemTitle = "Files.Dialog.ProblemTitle".AsLocale("Can't bring that in");

    // pasted text, no file behind it. set before OnStart on the pasting machine
    public string? Pasted;

    // no question, every file that reads as text comes in as soon as its read
    public bool GoStraightIn;

    protected override LocaleText TitleText => Title;
    protected override float2 CanvasSize => new float2(560f, 620f);
    protected override float PhysicalHeight => 0.42f;

    private sealed class Read
    {
        public string Path = string.Empty;
        public string Name = string.Empty;
        public long Size;
        public string Kind = FileSniff.Text;
        public string Preview = string.Empty;
        public string Encoding = string.Empty;
        public int Lines;
        public bool Binary;
        public bool TooLong;
        public LocaleText? Problem;
        // bytes a cut sheet comes from, or a paste. a whole file imports from disk instead
        public byte[]? Bytes;
    }

    private readonly List<Read> _reads = new();

    protected override void OpenRoot(UIBuilder ui)
    {
        SetupSection(ui, Reading, backButton: false);
        if (Pasted != null)
        {
            var read = FromPaste(Pasted);
            Pasted = null;
            _reads.Add(read);
            RunInUpdates(1, ShowChoice);
            return;
        }
        var files = new List<string>(Paths);
        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var done = new List<Read>();
            foreach (var path in files)
                done.Add(await ReadFile(path));
            await WorldContext.ToWorld();
            _reads.AddRange(done);
            ShowChoice();
        });
    }

    private static Read FromPaste(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var read = new Read { Name = PastedName.Resolve(), Kind = FileSniff.Text, Encoding = "UTF-8" };
        if (bytes.Length > TextDecoding.MaxBytes)
        {
            int cut = TextDecoding.CutOnLine(bytes, TextDecoding.MaxBytes);
            Array.Resize(ref bytes, cut);
            read.TooLong = true;
        }
        read.Size = bytes.Length;
        read.Bytes = bytes;
        var clean = TextDecoding.Defuse(Encoding.UTF8.GetString(bytes));
        read.Lines = TextDecoding.CountLines(clean);
        read.Preview = clean.Length > PreviewChars ? clean.Substring(0, PreviewChars) : clean;
        return read;
    }

    private static async System.Threading.Tasks.Task<Read> ReadFile(string path)
    {
        var read = new Read { Path = path, Name = FileNames.Clean(System.IO.Path.GetFileName(path)) };
        var outcome = await BlockingCall.Run(PathInput.RootOf(path), ReadTimeout, () =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long size = stream.Length;
            int want = (int)System.Math.Min(size, TextDecoding.MaxBytes);
            var bytes = new byte[want];
            stream.ReadExactly(bytes);
            return (size, bytes);
        }).ConfigureAwait(false);

        if (!outcome.Answered)
        {
            read.Problem = Silent.WithArgs(read.Name);
            return read;
        }
        if (outcome.Error != null)
        {
            read.Problem = CouldNotRead.WithArgs(read.Name, outcome.Error.Message);
            return read;
        }

        var (length, data) = outcome.Value;
        read.Size = length;
        read.Kind = FileSniff.Identify(data.AsSpan(0, System.Math.Min(data.Length, FileSniff.HeadBytes)));
        var decoded = TextDecoding.Decode(data, data.Length);
        if (decoded.Binary)
        {
            read.Binary = true;
            return read;
        }

        read.Kind = FileSniff.Text;
        read.Encoding = decoded.Encoding;
        var clean = TextDecoding.Defuse(decoded.Text ?? string.Empty);
        read.Lines = TextDecoding.CountLines(clean);
        read.Preview = clean.Length > PreviewChars ? clean.Substring(0, PreviewChars) : clean;
        if (length > TextDecoding.MaxBytes)
        {
            int cut = TextDecoding.CutOnLine(data, data.Length);
            if (cut != data.Length)
                Array.Resize(ref data, cut);
            read.Bytes = data;
            read.TooLong = true;
        }
        return read;
    }

    private void ShowChoice()
    {
        if (GoStraightIn)
        {
            RunImport();
            return;
        }
        if (_reads.Count == 1)
        {
            var read = _reads[0];
            if (read.Problem is { } problem)
            {
                ShowProblem(ProblemTitle, problem);
                return;
            }
            if (read.Binary)
            {
                ShowPage(NotTextTitle, NotText.WithArgs(read.Name, read.Kind != FileSniff.Unknown ? FileSniff.Label(read.Kind) : BinaryWords), null,
                    body =>
                    {
                        GridButton(body, Raw, AsRawFile, primary: true, icon: "document");
                        GridButton(body, Close, () => Slot.Destroy(), icon: "close");
                    });
                return;
            }
            if (read.Size == 0)
            {
                ShowPage(EmptyTitle, Empty.WithArgs(read.Name), null, body =>
                {
                    GridButton(body, Raw, AsRawFile, icon: "document");
                    GridButton(body, Close, () => Slot.Destroy(), icon: "close");
                });
                return;
            }
            if (read.TooLong)
            {
                var cutSize = FileNames.FormatBytes(read.Bytes?.Length ?? TextDecoding.MaxBytes);
                ShowPage(LongTitle, Long.WithArgs(read.Name, FileNames.FormatBytes(read.Size), cutSize), read.Preview, body =>
                {
                    GridButton(body, First.WithArgs(cutSize), RunImport, primary: true, icon: "subtitles");
                    if (read.Path.Length > 0)
                        GridButton(body, Raw, AsRawFile, icon: "document");
                    GridButton(body, Close, () => Slot.Destroy(), icon: "close");
                });
                return;
            }
            ShowPage(Question, About.WithArgs(read.Name, FileNames.FormatBytes(read.Size), read.Lines, read.Encoding, Shared), read.Preview, body =>
            {
                GridButton(body, Sheet, RunImport, primary: true, icon: "subtitles");
                if (read.Path.Length > 0)
                    GridButton(body, Raw, AsRawFile, icon: "document");
                GridButton(body, Close, () => Slot.Destroy(), icon: "close");
            });
            return;
        }

        var lines = new StringBuilder(Several.WithArgs(_reads.Count).Resolve());
        foreach (var read in _reads)
        {
            lines.Append('\n').Append(read.Name).Append("  ·  ");
            lines.Append(read.Problem != null ? ProblemTitle.Resolve() : read.Binary ? NotTextTitle.Resolve() : FileNames.FormatBytes(read.Size));
        }
        lines.Append('\n').Append(Shared.Resolve());
        ShowPage(Question, LocaleText.Plain(lines.ToString()), null, body =>
        {
            GridButton(body, Sheet, RunImport, primary: true, icon: "subtitles");
            GridButton(body, Raw, AsRawFile, icon: "document");
            GridButton(body, Close, () => Slot.Destroy(), icon: "close");
        });
    }

    // the height is synced so it goes by the English, LinesOf leaves room for a translation running a third longer
    private void ShowPage(LocaleText title, LocaleText message, string? preview, Action<UIBuilder> buttons)
    {
        OpenPage(ui =>
        {
            var body = SetupSection(ui, title, backButton: false);
            float height = LinesOf(LocaleManager.ResolveEnglish(in message)) * 19f + 6f;
            body.PushStyle().MinHeight(height).PreferredHeight(height).FlexibleHeight(preview == null ? 1f : 0f);
            var text = body.Text(message, 14f, ButtonText);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            text.VerticalAlignment.Value = TextVerticalAlignment.Top;
            text.WordWrap.Value = true;
            body.PopStyle();

            if (preview != null)
            {
                var host = body.Root.AddSlot("Preview");
                host.AttachComponent<RectTransform>();
                var element = host.AttachComponent<LayoutElement>();
                element.FlexibleHeight.Value = 1f;
                element.MinHeight.Value = 140f;
                BuildPreview(host, preview);
            }

            SetupGrid(body);
            buttons(body);
        });
    }

    // Text gives a layout no height to wrap into, cheers, so count the rows the message takes here
    private static int LinesOf(string message)
    {
        const int charsPerLine = 54;
        int lines = 0;
        foreach (var line in message.Split('\n'))
            lines += System.Math.Max(1, (line.Length + charsPerLine - 1) / charsPerLine);
        return lines;
    }

    private void BuildPreview(Slot host, string preview)
    {
        var local = host.AddLocalSlot("Local Preview");
        var rect = local.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
        SettingsUI.Panel(local, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        local.AttachComponent<Mask>();
        var font = local.AttachComponent<FontProvider>();
        font.URL.Value = DashTheme.FontRegular;
        var label = SettingsUI.Label(local, "Text", font, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(10f, 8f), new float2(-10f, -8f));
        label.WordWrap.Value = true;
        label.VerticalAlignment.Value = TextVerticalAlignment.Top;
        label.RichText.Value = false;
        label.Content.Value = preview;
    }

    private void ShowProblem(LocaleText title, LocaleText message)
    {
        ReleaseClaim(Panel?.ContentSlot);
        OpenPage(ui =>
        {
            var body = SetupSection(ui, title, backButton: false);
            body.PushStyle().FlexibleHeight(1f);
            var text = body.Text(message, 14f, ButtonText);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            text.WordWrap.Value = true;
            body.PopStyle();
            SetupGrid(body);
            // past the claim, anyone can clear a window thats finished
            ActionButton(body, Close, () => Slot.Destroy(), icon: "close");
        });
    }

    public void RunImport()
    {
        if (!CanInteract || RefuseSpawn())
            return;

        var reads = new List<Read>();
        foreach (var read in _reads)
        {
            if (read.Problem == null && !read.Binary && (read.Size > 0 || read.Bytes != null))
                reads.Add(read);
        }
        if (reads.Count == 0)
        {
            Slot.Destroy();
            return;
        }

        OpenPage(ui => SetupSection(ui, Bringing, backButton: false));
        var target = ResolveTargetWorld();
        var basePos = Slot.GlobalPosition;
        var baseRot = Slot.GlobalRotation;
        int rowSize = (int)MathF.Max(1f, MathF.Ceiling(MathF.Sqrt(reads.Count)));

        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var db = Engine.Current?.LocalDB;
            var stored = new List<(Read Read, string? Uri)>();
            foreach (var read in reads)
            {
                string? uri = null;
                if (db != null)
                {
                    uri = read.Bytes != null
                        ? await db.SaveAssetAsync(read.Bytes, Extension(read.Name))
                        : await db.ImportLocalAssetAsync(read.Path, LocalDB.ImportLocation.Copy);
                }
                stored.Add((read, uri));
            }

            await WorldContext.ToWorld();
            int index = 0;
            string? failed = null;
            foreach (var (read, uri) in stored)
            {
                if (string.IsNullOrEmpty(uri))
                {
                    failed = read.Name;
                    continue;
                }
                var cell = ImportDispatcher.GridOffset(ref index, rowSize);
                var offset = new float3(cell.x * SheetSpacing.x, cell.y * SheetSpacing.y, 0f);
                long whole = read.Bytes != null && read.Path.Length > 0 ? read.Size : 0L;
                long held = read.Bytes?.Length ?? read.Size;
                ImportDispatcher.SpawnTextSheet(target, new Uri(uri), read.Name, held, whole, basePos + baseRot * offset, baseRot);
            }
            if (failed != null)
            {
                ShowProblem(ProblemTitle, CouldNotRead.WithArgs(failed, StoreRefused));
                return;
            }
            Logger.Debug($"TextImportPanel: {stored.Count} sheet(s) brought in");
            Slot.Destroy();
        });
    }

    private static string Extension(string name)
    {
        var ext = System.IO.Path.GetExtension(name);
        return string.IsNullOrEmpty(ext) ? ".txt" : ext;
    }
}
