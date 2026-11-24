// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Input;

namespace Lumora.Core.Components.Avatar;

public interface IAvatarSocketFiller : IWorldElement
{
    Task FillSocket(BodyNode node, AvatarEquipManager manager, CancellationToken cancellationToken);
}
