// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Streams;
using Lumora.Core.Networking.Sync;
using Lumora.Warden;

namespace Lumora.Core;

// User-record parts bypass the body-root boundary. Streams are owner-only; components also allow creator setup or owner consent.
// Check locally and on the host; world-content actors defer to graph rules. - xlinka
internal sealed class UserPartProtectionRule : IDataModelPermissionRule
{
    public DataModelPermissionResult Evaluate(in DataModelPermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;
        if ((request.Action & PermissionAction.Mutation) == 0 || actor.IsWorldContent)
            return DataModelPermissionResult.Abstain;
        if (PartOf(request.Target as IWorldElement ?? request.Parent as IWorldElement) is not { } part)
            return DataModelPermissionResult.Abstain;
        reason = Refusal(part, actor as User);
        return reason == null ? DataModelPermissionResult.Abstain : DataModelPermissionResult.Deny;
    }

    // user component or stream holding the element, else null. the user record's own fields don't count
    public static Worker? PartOf(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 8; depth++)
        {
            switch (element)
            {
                case UserComponent part:
                    return part;
                case Stream stream:
                    return stream;
                case User or Slot or Component:
                    return null;
                case SyncElement member:
                    element = member.Parent;
                    break;
                case Worker worker:
                    element = worker.Parent;
                    break;
                default:
                    return null;
            }
        }
        return null;
    }

    // refusal reason for this writer, null when allowed
    public static string? Refusal(Worker part, User? writer)
    {
        var person = part switch
        {
            UserComponent component => component.User,
            Stream stream => stream.Owner,
            _ => null,
        };
        if (person == null || person.IsDestroyed || writer == null || ReferenceEquals(person, writer))
            return null;
        if (part is Stream)
            return "a person's streams are written by that person's machine alone";
        if (SessionEditConsent.Allows(person, writer))
            return null;
        byte made = part.ReferenceID.GetUserByte();
        if (made != 0 && writer.HoldsByte(made))
            return null;
        return "another person's user components are that person's to change; ask first";
    }
}
