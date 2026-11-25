// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Import;

// root is a placed slot at the dialog, world thread. the import owns it from there and takes it down when done
public delegate void FolderImportMethod(Slot root, string path);

public sealed class FolderImporterInfo
{
    public LocaleText Name { get; }
    public LocaleText Description { get; }
    public FolderImportMethod ImportMethod { get; }

    public FolderImporterInfo(LocaleText name, LocaleText description, FolderImportMethod importMethod)
    {
        Name = name;
        Description = description;
        ImportMethod = importMethod;
    }
}

public static class FolderImporter
{
    private static readonly List<FolderImporterInfo> _importers = FolderImports.BuiltIn();

    public static IReadOnlyList<FolderImporterInfo> FolderImporters => _importers;

    public static void Register(FolderImporterInfo info)
    {
        if (info == null) throw new ArgumentNullException(nameof(info));
        _importers.Add(info);
    }

    public static void Register(LocaleText name, LocaleText description, FolderImportMethod method)
    {
        Register(new FolderImporterInfo(name, description, method));
    }
}
