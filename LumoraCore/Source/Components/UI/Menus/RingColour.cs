// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// slots on the ActionColour wheel of twelve, fixed by hand so an entry has the same colour on every ring
// making is green, changing orange to yellow, looking sky, getting about blue to mint, the body purple
// no red in here, Destructive is red and only for what destroys, removes or leaves
// two side by side on a ring must not share one, and the last slice stands beside
// the first. check every ring an entry can turn up on before adding it - xlinka
public static class RingColour
{
    public const int Orange = 0;
    public const int Gold = 1;
    public const int Yellow = 2;
    public const int Green = 3;
    public const int Mint = 4;
    public const int Cyan = 5;
    public const int Sky = 6;
    public const int Blue = 7;
    public const int Periwinkle = 8;
    public const int Purple = 9;
    public const int Orchid = 10;
    public const int Pink = 11;

    public const int Back = Cyan;
    public const int Cancel = Cyan;
    // one pair, so one colour
    public const int Previous = Periwinkle;
    public const int Next = Periwinkle;
    public const int Undo = Orange;
    public const int Redo = Blue;

    public const int Locomotion = Mint;
    public const int WorldChat = Cyan;
    public const int Scaling = Orchid;
    public const int ResetScale = Sky;
    public const int ScaleLock = Gold;
    public const int Avatar = Purple;
    public const int Calibrate = Periwinkle;
    public const int CleanOff = Pink;
    public const int Goo = Gold;

    public const int Walk = Blue;
    public const int Fly = Mint;
    public const int Blink = Periwinkle;
    public const int Noclip = Green;
    public const int DragWorld = Purple;

    public const int Profile = Pink;
    public const int GoTo = Green;
    public const int Report = Gold;
    public const int AskToEdit = Orchid;

    public const int Duplicate = Orange;
    public const int Keep = Gold;
    public const int EquipAvatar = Green;
    public const int MakePackage = Periwinkle;
    public const int MarketPublish = Sky;
    public const int Share = Periwinkle;
    public const int Ragdoll = Blue;
    public const int PictureSave = Purple;
    public const int PictureCopy = Blue;
    public const int OpenCard = Sky;
    public const int AddToInventory = Green;
    public const int WorldOpen = Purple;
    public const int WorldHostAs = Blue;
    public const int WorldPublish = Cyan;
    public const int WorldJoin = Blue;
    public const int WorldPortal = Pink;
    public const int WorldCopyUrl = Yellow;

    public const int CreateNew = Green;
    public const int UnequipTool = Pink;
    public const int EquipTool = Blue;
    public const int Mode = Sky;
    public const int Size = Yellow;
    public const int Picker = Periwinkle;

    public const int Inspector = Sky;
    public const int Selection = Purple;
    public const int DeselectAll = Gold;
    public const int Gizmo = Mint;
    public const int Translate = Periwinkle;
    public const int Rotate = Mint;
    public const int Scale = Orchid;
    public const int Space = Yellow;
    public const int SelectParent = Orange;

    public const int Box = Cyan;
    public const int Sphere = Mint;
    public const int Cylinder = Gold;
    public const int Cone = Orchid;
    public const int Capsule = Purple;
    public const int Hull = Sky;
    public const int HullPoint = Green;
    public const int HullMerge = Gold;
    public const int HullFlat = Pink;
    public static readonly int[] Sizes = { Sky, Green, Gold, Pink };

    public const int Tip = Sky;
    public const int Width = Purple;
    public const int Smooth = Gold;
    public const int Ribbon = Green;
    public const int Tube = Blue;
    public const int Neon = Pink;
    public const int Spline = Orange;
    public const int Confetti = Purple;
    public const int Fill = Mint;
    public const int Eraser = Orchid;

    public const int NewMaterial = Gold;
    public const int Material = Mint;
    public const int ConvertAll = Orchid;
    public const int MaterialEdit = Orange;
    public const int MaterialCopy = Sky;
    public const int MaterialConvert = Yellow;
    public const int MaterialEject = Pink;

    public const int LightPoint = Sky;
    public const int LightDirectional = Gold;
    public const int LightSpot = Orchid;
    public const int Shadows = Mint;
    public const int MicFormat = Purple;
    public const int MicPress = Gold;
    public const int MicSound = Sky;
    public const int ClearPick = Yellow;
    public const int ApplyTo = Gold;
    public const int StopsPeople = Yellow;
    public const int Place = Gold;
    public const int ClearMeasurement = Gold;

    public const int Hinge = Gold;
    public const int Slider = Sky;
    public const int Ball = Mint;
    public const int Fixed = Orchid;
    public const int Distance = Purple;
    public const int SwapArrow = Cyan;
    public const int StartOver = Pink;
    public const int JointSettings = Cyan;
    public const int HoldHere = Orchid;
    public const int LetMove = Gold;
    public const int LetBothMove = Green;

    public const int NodeBrowser = Sky;
    public const int ShowWrites = Mint;
    public const int Overview = Purple;
    public const int FlashFlow = Gold;
    public const int StopPlacing = Orchid;
    public const int PackHere = Cyan;
    public const int GraphText = Orange;
    public const int ShaderGraph = Orchid;
    public const int ClearSelection = Blue;
    public const int PackInto = Cyan;
    public const int Unpack = Blue;
    public const int NodeDrive = Purple;
    public const int NodeWrite = Mint;
    public const int NodeRead = Sky;
    public const int NodeReference = Orchid;
    public const int NodeCall = Purple;
    public const int ListWrite = Green;
    public const int ListRead = Cyan;
    public const int ListChange = Pink;
    public const int ListLookUp = Sky;
    public const int ListAdd = Green;
    public const int ListInsert = Mint;
    public const int ListSet = Yellow;
    public const int ListRemoveAt = Blue;
    public const int ListRemove = Orchid;
    public const int ListRemoveAll = Gold;
    public const int ListClear = Periwinkle;
    public const int ListGet = Blue;
    public const int ListIndex = Mint;
    public const int ListContains = Sky;
    public const int ListCount = Periwinkle;
    public const int ListEmpty = Green;

    public const int ResetDefault = Orange;
    public const int BreakDrive = Green;
    public const int OpenDriver = Blue;
    public const int Vector = Yellow;
    public const int Normalise = Yellow;
    public const int Average = Pink;
    public static readonly int[] Axes = { Gold, Mint, Purple, Periwinkle };
    public const int CopyPart = Gold;
    public const int MovePart = Blue;
    public const int DriveBack = Orange;
    public const int WizardApply = Green;

    public const int FluidKind = Sky;
    public const int FluidMode = Purple;
    public const int FluidFlow = Gold;
    public const int FluidThick = Mint;
    public const int FluidSticky = Orchid;
    public const int Water = Sky;
    public const int Oil = Green;
    public const int Paint = Blue;
    public const int Honey = Gold;
    public const int Slime = Mint;
    public const int FluidGlue = Pink;
    public const int Mud = Orange;
    public static readonly int[] Pours = { Pink, Orange, Blue, Yellow };
    public static readonly int[] Goos = { Green, Sky, Pink };
}
