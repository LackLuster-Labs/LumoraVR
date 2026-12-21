// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Persistence;

namespace Lumora.Core.Packages;

// an opened package, its files stored here and the tree pointing at them
// MakerChecked false = the account service couldn't be asked, the name on it is only what the file says
public sealed record PackageContents(PackageManifest Manifest, DataTreeDictionary Tree, bool MakerChecked);
