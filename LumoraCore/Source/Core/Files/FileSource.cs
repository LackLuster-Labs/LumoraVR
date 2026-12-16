// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Files;

public enum PlaceKind
{
    Folder,
    Drive,
    Removable,
    Optical,
    Network,
    Card,
}

public enum PlaceState
{
    Checking,
    Ready,
    Unavailable,
}

public enum PathKind
{
    Missing,
    File,
    Folder,
}

public sealed class FilePlace
{
    public string Path = string.Empty;
    public string Label = string.Empty;
    // real target of a mapped drive, \\server\share. empty otherwise
    public string Target = string.Empty;
    public string Badge = string.Empty;
    // empty = goes by Kind
    public string Icon = string.Empty;
    public PlaceKind Kind;
    public PlaceState State = PlaceState.Checking;
    public long Free = -1;
    public long Total = -1;
}

public readonly struct FileRow
{
    public readonly string Name;
    public readonly bool IsDirectory;
    public readonly long Size;

    public FileRow(string name, bool isDirectory, long size)
    {
        Name = name;
        IsDirectory = isDirectory;
        Size = size;
    }
}

// anything here can hang a minute on a dead network path, never call it on the main thread
public interface IFileSource
{
    // drives first, then folders. no disk or network time beyond the drive table
    List<FilePlace> ListPlaces();

    // fills one place's state, label and space
    void Probe(FilePlace place);

    PathKind Stat(string path);

    IEnumerable<FileRow> List(string path);

    IEnumerable<FileRow> ListShares(string server);
}

public static class FileSources
{
    // time a place gets to respond before it reads as unavailable
    public static TimeSpan AnswerTimeout = TimeSpan.FromSeconds(12);

    public static IFileSource Current { get; set; } = new SystemFileSource();
}
