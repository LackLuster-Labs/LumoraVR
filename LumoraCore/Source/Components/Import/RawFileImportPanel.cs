// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

// bytes stay local until the user chooses to share the file card
[ComponentCategory("Assets/Import")]
public sealed class RawFileImportPanel : ImportPanel
{
    private static readonly LocaleText Title = "Files.RawDialog.Title".AsLocale("File Import");
    private static readonly LocaleText Reading = "Files.RawDialog.Reading".AsLocale("Looking at the file…");
    private static readonly LocaleText Question = "Files.RawDialog.Question".AsLocale("Bring this file in?");
    private static readonly LocaleText Sharing = "Files.RawDialog.Sharing".AsLocale("It lands as a card anyone here can see. Whoever this world lets take files can save a copy to their computer. Nothing in it runs in here.");
    private static readonly LocaleText Bring = "Files.RawDialog.Bring".AsLocale("Bring it in");
    private static readonly LocaleText Close = "Files.Dialog.Close".AsLocale("Close");
    private static readonly LocaleText TooBig = "Files.RawDialog.TooBig".AsLocale("{0} is {1}. Files up to {2} can be brought in.");
    private static readonly LocaleText NoRoom = "Files.RawDialog.NoRoom".AsLocale("{0} is {1}, and there isn't room left for a copy in Lumora's data folder.");
    private static readonly LocaleText Missing = "Files.RawDialog.Missing".AsLocale("{0} isn't there any more.");
    private static readonly LocaleText Disguised = "Files.RawDialog.Disguised".AsLocale("Named like something else, but it holds a {0}.");
    private static readonly LocaleText Runs = "Files.RawDialog.Runs".AsLocale("This kind of file can run programs on the computer it's saved to. People will see that on the card.");
    private static readonly LocaleText NotOpening = "Files.RawDialog.NotOpening".AsLocale("{0} files don't open in a world yet, so this comes in as a raw file.");
    private static readonly LocaleText ProblemTitle = "Files.Dialog.ProblemTitle".AsLocale("Can't bring that in");
    private static readonly LocaleText CouldNotRead = "Files.Dialog.CouldNotRead".AsLocale("Couldn't read {0}: {1}");
    private static readonly LocaleText Silent = "Files.Dialog.Silent".AsLocale("{0} didn't answer. It may be on a drive that's offline.");

    private const int MaxListed = 6;

    private static readonly LocaleText More = "Files.RawDialog.More".AsLocale("and {0} more");

    // class that routed it here, for the first line
    public string? ClassName;

    protected override LocaleText TitleText => Title;
    protected override float2 CanvasSize => new float2(540f, 460f);
    protected override float PhysicalHeight => 0.34f;

    private sealed class Look
    {
        public string Path = string.Empty;
        public string Name = string.Empty;
        public long Size;
        public string Kind = FileSniff.Unknown;
        public string? Problem;
    }

    protected override void OpenRoot(UIBuilder ui)
    {
        SetupSection(ui, Reading, backButton: false);
        var files = new List<string>(Paths);
        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var looks = new List<Look>();
            foreach (var path in files)
                looks.Add(await LookAt(path));
            await WorldContext.ToWorld();
            ShowChoice(looks);
        });
    }

    private static async System.Threading.Tasks.Task<Look> LookAt(string path)
    {
        var look = new Look { Path = path, Name = FileNames.Clean(System.IO.Path.GetFileName(path)) };
        var outcome = await BlockingCall.Run(PathInput.RootOf(path), FileSources.AnswerTimeout,
            () => StoredFiles.ReadHead(path, FileSniff.HeadBytes)).ConfigureAwait(false);
        if (!outcome.Answered)
        {
            look.Problem = Silent.WithArgs(look.Name).Resolve();
            return look;
        }
        if (outcome.Error is FileNotFoundException or DirectoryNotFoundException)
        {
            look.Problem = Missing.WithArgs(look.Name).Resolve();
            return look;
        }
        if (outcome.Error != null)
        {
            look.Problem = CouldNotRead.WithArgs(look.Name, outcome.Error.Message).Resolve();
            return look;
        }
        look.Size = outcome.Value.Size;
        look.Kind = FileSniff.Identify(outcome.Value.Head);
        if (look.Size > StoredFiles.MaxFileBytes)
            look.Problem = TooBig.WithArgs(look.Name, FileNames.FormatBytes(look.Size), FileNames.FormatBytes(StoredFiles.MaxFileBytes)).Resolve();
        else if (!RoomFor(look.Size))
            look.Problem = NoRoom.WithArgs(look.Name, FileNames.FormatBytes(look.Size)).Resolve();
        return look;
    }

    private static bool RoomFor(long size)
    {
        try
        {
            var probe = Engine.Current?.LocalDB?.GetTempFilePath();
            var root = probe != null ? System.IO.Path.GetPathRoot(probe) : null;
            return string.IsNullOrEmpty(root) || new DriveInfo(root).AvailableFreeSpace > size + size / 8;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private void ShowChoice(List<Look> looks)
    {
        var usable = new List<string>();
        var lines = new StringBuilder();
        if (!string.IsNullOrEmpty(ClassName))
            lines.Append(NotOpening.WithArgs(ClassName!).Resolve()).Append('\n');

        bool warnRuns = false;
        string? problem = null;
        int shown = 0;
        foreach (var look in looks)
        {
            if (look.Problem != null)
            {
                problem = look.Problem;
                lines.Append(look.Problem).Append('\n');
                continue;
            }
            usable.Add(look.Path);
            warnRuns |= FileNames.RunsPrograms(look.Name) || FileSniff.IsProgram(look.Kind);
            if (shown++ >= MaxListed)
                continue;
            lines.Append(look.Name).Append("  ·  ").Append(FileNames.FormatBytes(look.Size)).Append("  ·  ").Append(FileSniff.Label(look.Kind)).Append('\n');
            if (FileSniff.IsDisguised(look.Name, look.Kind))
                lines.Append(Disguised.WithArgs(FileSniff.Label(look.Kind)).Resolve()).Append('\n');
        }
        if (shown > MaxListed)
            lines.Append(More.WithArgs(shown - MaxListed).Resolve()).Append('\n');

        if (usable.Count == 0)
        {
            ReleaseClaim(Panel?.ContentSlot);
            OpenPage(ui =>
            {
                var body = SetupSection(ui, ProblemTitle, backButton: false);
                body.PushStyle().FlexibleHeight(1f);
                var text = body.Text(problem ?? string.Empty, 14f, ButtonText);
                text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
                text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
                text.WordWrap.Value = true;
                body.PopStyle();
                SetupGrid(body);
                ActionButton(body, Close, () => Slot.Destroy(), icon: "close");
            });
            return;
        }

        Paths.Clear();
        Paths.AddRange(usable);
        if (warnRuns)
            lines.Append(Runs.Resolve()).Append('\n');
        lines.Append(Sharing.Resolve());
        OpenPage(ui =>
        {
            var body = SetupSection(ui, Question, backButton: false);
            body.PushStyle().FlexibleHeight(1f);
            var text = body.Text(lines.ToString(), 14f, ButtonText);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            text.VerticalAlignment.Value = TextVerticalAlignment.Top;
            text.WordWrap.Value = true;
            body.PopStyle();
            SetupGrid(body);
            GridButton(body, Bring, AsRawFile, primary: true, icon: "save");
            GridButton(body, Close, () => Slot.Destroy(), icon: "close");
        });
    }
}
