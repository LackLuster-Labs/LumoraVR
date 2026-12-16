// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// shared rows resolve labels in each peers language, created slot names stay English
public static class CreateNewLocale
{
    public static readonly LocaleText Title = "CreateNew.Heading".AsLocale("Create");
    public static readonly LocaleText Back = "CreateNew.Back".AsLocale("< Back");
    public static LocaleText Open(in LocaleText group) => "CreateNew.Open".AsLocale("{0} >", group);

    public static readonly LocaleText GroupText = "CreateNew.Group.Text".AsLocale("Text");
    public static readonly LocaleText GroupUI = "CreateNew.Group.UI".AsLocale("UI");
    public static readonly LocaleText GroupObject = "CreateNew.Group.Object".AsLocale("Object");
    public static readonly LocaleText GroupMaterials = "CreateNew.Group.Materials".AsLocale("Materials");
    public static readonly LocaleText GroupWizards = "CreateNew.Group.Wizards".AsLocale("Wizards");
    public static readonly LocaleText GroupModel = "CreateNew.Group.Model".AsLocale("3D Model");
    public static readonly LocaleText GroupCollider = "CreateNew.Group.Collider".AsLocale("Collider");
    public static readonly LocaleText GroupLight = "CreateNew.Group.Light".AsLocale("Light");
    public static readonly LocaleText GroupTools = "CreateNew.Group.Tools".AsLocale("Tools");
    public static readonly LocaleText GroupBrushes = "CreateNew.Group.Brushes".AsLocale("Brushes");

    public static readonly LocaleText EmptyObject = "CreateNew.Item.EmptyObject".AsLocale("Empty Object");
    public static readonly LocaleText ParticleSystem = "CreateNew.Item.ParticleSystem".AsLocale("Particle System");
    public static readonly LocaleText TextBasic = "CreateNew.Item.TextBasic".AsLocale("Basic");
    public static readonly LocaleText TextOutline = "CreateNew.Item.TextOutline".AsLocale("Outline");
    public static readonly LocaleText Canvas = "CreateNew.Item.Canvas".AsLocale("Canvas");
    public static readonly LocaleText Dropdown = "CreateNew.Item.Dropdown".AsLocale("Dropdown");
    public static LocaleText Option(int number) => "CreateNew.Item.DropdownOption".AsLocale("Option {0}", number);
    public static readonly LocaleText AvatarStudio = "CreateNew.Item.AvatarStudio".AsLocale("Avatar Studio");
    public static readonly LocaleText Seat = "CreateNew.Item.Seat".AsLocale("Seat");
    public static readonly LocaleText GlowMarker = "CreateNew.Item.GlowMarker".AsLocale("Glow Marker");
    public static readonly LocaleText ReflectionProbe = "CreateNew.Item.ReflectionProbe".AsLocale("Reflection Probe");
    public static readonly LocaleText Mirror = "CreateNew.Item.Mirror".AsLocale("Mirror");
    public static readonly LocaleText Keyboard = "CreateNew.Item.Keyboard".AsLocale("Keyboard");
    public static readonly LocaleText Notes = "CreateNew.Item.Notes".AsLocale("Notes");
    public static readonly LocaleText KanbanBoard = "CreateNew.Item.KanbanBoard".AsLocale("Kanban Board");
    public static readonly LocaleText ShaderGraph = "CreateNew.Item.ShaderGraph".AsLocale("Shader Graph");

    public static readonly LocaleText WizardLighting = "CreateNew.Wizard.Lighting".AsLocale("Lighting");
    public static readonly LocaleText WizardLightBaking = "LightBaking.Title".AsLocale("Light Baking");
    public static readonly LocaleText WizardProbes = "CreateNew.Wizard.Probes".AsLocale("Reflection Probes");
    public static readonly LocaleText WizardLoom = "CreateNew.Wizard.Loom".AsLocale("Loom Diagnostic");
    public static readonly LocaleText WizardUser = "UserInspector.Heading".AsLocale("User Inspector");
    public static readonly LocaleText WizardColliders = "ColliderWizard.Title".AsLocale("Collider Management");
    public static readonly LocaleText WizardTextures = "TransferTextureWizard.Title".AsLocale("Transfer Textures");

    public static readonly LocaleText Box = "CreateNew.Shape.Box".AsLocale("Box");
    public static readonly LocaleText Sphere = "CreateNew.Shape.Sphere".AsLocale("Sphere");
    public static readonly LocaleText Capsule = "CreateNew.Shape.Capsule".AsLocale("Capsule");
    public static readonly LocaleText Cone = "CreateNew.Shape.Cone".AsLocale("Cone");
    public static readonly LocaleText Cylinder = "CreateNew.Shape.Cylinder".AsLocale("Cylinder");
    public static readonly LocaleText Quad = "CreateNew.Shape.Quad".AsLocale("Quad");
    public static readonly LocaleText Circle = "CreateNew.Shape.Circle".AsLocale("Circle");
    public static readonly LocaleText Triangle = "CreateNew.Shape.Triangle".AsLocale("Triangle");
    public static readonly LocaleText Ring = "CreateNew.Shape.Ring".AsLocale("Ring");
    public static readonly LocaleText Ramp = "CreateNew.Shape.Ramp".AsLocale("Ramp");

    public static readonly LocaleText LightPoint = "CreateNew.Light.Point".AsLocale("Point");
    public static readonly LocaleText LightSpot = "CreateNew.Light.Spot".AsLocale("Spot");
    public static readonly LocaleText LightDirectional = "CreateNew.Light.Directional".AsLocale("Directional");

    public static readonly LocaleText DevTool = "CreateNew.Tool.Dev".AsLocale("Dev Tool");
    public static readonly LocaleText ShapeTool = "CreateNew.Tool.Shape".AsLocale("Shape Tool");
    public static readonly LocaleText LightTool = "CreateNew.Tool.Light".AsLocale("Light Tool");
    public static readonly LocaleText MaterialTool = "CreateNew.Tool.Material".AsLocale("Material Tool");
    public static readonly LocaleText TintTool = "CreateNew.Tool.Tint".AsLocale("Colour Tool");
    public static readonly LocaleText GlueTool = "CreateNew.Tool.Glue".AsLocale("Glue Tool");
    public static readonly LocaleText MeshColliderTool = "CreateNew.Tool.MeshCollider".AsLocale("Mesh Collider Tool");
    public static readonly LocaleText JointTool = "CreateNew.Tool.Joint".AsLocale("Joint Tool");
    public static readonly LocaleText Duplicator = "CreateNew.Tool.Duplicator".AsLocale("Duplicator");
    public static readonly LocaleText MeterTool = "CreateNew.Tool.Meter".AsLocale("Meter Tool");
    public static readonly LocaleText MicTool = "CreateNew.Tool.Mic".AsLocale("Microphone Tool");
    public static readonly LocaleText ScriptNodeTool = "CreateNew.Tool.ScriptNode".AsLocale("Loom Tool");
    public static readonly LocaleText Camera = "CreateNew.Tool.Camera".AsLocale("Camera");
    public static readonly LocaleText CameraAnchor = "CreateNew.Tool.CameraAnchor".AsLocale("Camera Anchor");
    public static readonly LocaleText CameraLeaveOut = "CreateNew.Tool.CameraLeaveOut".AsLocale("Camera Leave-Out Tool");
}
