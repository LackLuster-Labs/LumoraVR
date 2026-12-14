// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core;

namespace Lumora.Core.Networking.Sync;

public class ReplicatedUserCollection : ReplicatedObjectCollection<User>
{
    public ReplicatedUserCollection()
    {
        OnElementAdded += HandleUserAdded;
        OnElementRemoved += HandleUserRemoved;
    }

    // a User's sync members travel separately through the SyncElement system
    protected override void EncodeElement(BinaryWriter writer, User element)
    {
        // empty on purpose, UserName, AllocationID etc encode as separate SyncElements
    }

    // not used directly, CreateElementWithKey is overridden instead
    protected override User DecodeElement(BinaryReader reader)
    {
        throw new InvalidOperationException("UserCollection requires CreateElementWithKey - DecodeElement should not be called");
    }

    // a User needs its RefID at construction
    protected override User CreateElementWithKey(RefID key, BinaryReader reader)
    {
        return new User();
    }

    private void HandleUserAdded(ReplicatedDictionary<RefID, User> dict, RefID key, User user, bool isNew)
    {
        if (World == null || user == null) return;

        if (user.World == null)
        {
            user.InitializeFromCollection(World, key);
        }

        // before RegisterUser so LocalUser is set before OnUserJoined fires and UserRoot.OnChanges() can detect the local user
        user.Initialize();

        // loading till decoded from FullBatch or Running marks members dirty
        // decoded users only, on the hosts own users this never clears so a mute it sets wont replicate -xlinka
        if (dict.IsLoading)
        {
            foreach (var member in user.SyncMembers)
            {
                if (member is SyncElement syncElement)
                {
                    World.SyncController.HoldLoading(syncElement);
                }
            }
        }

        World.RegisterUser(user);
    }

    private void HandleUserRemoved(ReplicatedDictionary<RefID, User> dict, RefID key, User user)
    {
        if (World == null || user == null) return;

        World.UnregisterUser(user);

        // host disposes its copy when the link closes. this removal is all a guest gets so its copy goes too
        // or a stored user ref reads null on the host and still resolves here. a guests own user stays, a machine
        // the host dropped keeps it till it leaves -xlinka
        if (!IsLoading || World.IsAuthority || ReferenceEquals(user, World.LocalUser))
            return;
        var world = World;
        var userByte = user.AllocationID.Value;
        world.RunSynchronously(() =>
        {
            user.Dispose();
            if (RefIDConstants.IsValidUserByte(userByte))
                world.ReferenceController?.PurgeUserByte(userByte);
        });
    }

    public override void Dispose()
    {
        OnElementAdded -= HandleUserAdded;
        OnElementRemoved -= HandleUserRemoved;
        base.Dispose();
    }
}
