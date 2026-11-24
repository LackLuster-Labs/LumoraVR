// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

// Builder-provided drives take precedence over this face driver; additions and removals notify it to reselect shapes.
public interface IFaceDriver
{
    void FaceShapesChanged();
}
