// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

// cache a typed writer because BoxedValue allocates for every driven field update - xlinka
public class AnyFieldDrive : LinkBase<IField>
{
    public AnyFieldDrive()
    {
    }

    public AnyFieldDrive(IWorldElement? owner) : base(owner)
    {
    }

    // handles a user's edit to the driven field, null = read only to users
    public System.Action<object?>? TakesEdit { get; set; }

    // Idle true = stopped driving, the field is written and synced like any other
    public System.Func<bool>? Idle { get; set; }

    public override bool IsDriving => Idle?.Invoke() != true;

    public override bool IsHooking => false;

    public override bool IsModificationAllowed => true;

    public IField? Field => IsLinkValid ? Target : null;

    public System.Type? DrivenType => Target?.ValueType;

    // null releases the current target
    public void DriveTarget(IField? target)
    {
        Target = target!;
    }

    // only drops the link, the member is disposed with its owner
    public void Release()
    {
        ReleaseLink();
    }
}
