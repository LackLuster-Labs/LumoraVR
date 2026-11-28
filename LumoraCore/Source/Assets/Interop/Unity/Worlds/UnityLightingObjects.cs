// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Unity;

// lighting references can target the same binary file or another asset - xlinka
internal sealed class UnityLightingObjects
{
    internal sealed record File(UnitySerializedFile? Binary, IReadOnlyList<UnityDocument>? Documents);
    internal sealed record Object(UnityNode Body, File Source);
    private readonly UnityPackageArchive _archive;
    private readonly Dictionary<string, File> _files = new();
    public UnityLightingObjects(UnityPackageArchive archive) => _archive = archive;

    public Object? Read(UnityPackageAsset asset, long id, int classId)
    {
        if (asset.File == null) return null;
        if (!_files.TryGetValue(asset.Guid, out var file))
        {
            file = UnitySerializedFile.LooksBinary(asset.File)
                ? new(UnitySerializedFile.Read(asset.File), null)
                : new(null, UnityYaml.Parse(_archive.ReadText(asset) ?? ""));
            _files[asset.Guid] = file;
        }
        return Read(file, id, classId);
    }

    private static Object? Read(File file, long id, int classId)
    {
        if (file.Binary is { } binary)
        {
            var entry = id == 0 ? binary.OfClass(classId).Cast<UnitySerializedFile.Entry?>().FirstOrDefault() : binary.Find(id);
            return entry is { } e && e.ClassId == classId && binary.ReadObject(e) is { } body ? new(body, file) : null;
        }
        var doc = file.Documents?.FirstOrDefault(d => d.ClassId == classId && (id == 0 || id == d.FileId));
        return doc == null ? null : new(doc.Body, file);
    }

    public Object? Resolve(UnityNode? pointer, Object source, int classId)
    {
        if (pointer == null) return null;
        long id = pointer["m_PathID"]?.Long() ?? pointer.Ref.FileId;
        if (id == 0) return null;
        int fileId = pointer["m_FileID"]?.Int() ?? 0;
        string? guid = pointer.Ref.Guid ?? source.Source.Binary?.ExternalGuid(fileId);
        if (guid != null) return _archive.Find(guid) is { } asset ? Read(asset, id, classId) : null;
        return fileId == 0 ? Read(source.Source, id, classId) : null;
    }

    public string? GuidOf(UnityNode? pointer, Object source) => pointer?.Ref.Guid
        ?? source.Source.Binary?.ExternalGuid(pointer?["m_FileID"]?.Int() ?? 0);
}
