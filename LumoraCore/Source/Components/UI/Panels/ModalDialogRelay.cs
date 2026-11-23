// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class ModalDialogRelay : Component
{
    internal ModalHost? Host;
    internal readonly List<Button> Options = new();
    internal readonly List<Button> Choices = new();
    internal readonly List<BorderedImage> ChoicePanels = new();
    internal readonly List<Text?> ChoiceDetails = new();
    internal TextInput? PromptInput;

    public string PromptText => PromptInput != null && !PromptInput.IsDestroyed
        ? PromptInput.Text.Value ?? string.Empty
        : string.Empty;

    // pick list row, selects but doesnt close
    [SyncMethod]
    public void OnChoicePressed(Button button, UIInteractionContext context)
    {
        if (Host == null || Host.IsDestroyed || button == null)
            return;
        int index = Choices.IndexOf(button);
        if (index < 0)
            return;
        Host.SelectChoice(index);
    }

    [SyncMethod]
    public void OnOptionPressed(Button button, UIInteractionContext context)
    {
        if (Host == null || Host.IsDestroyed || button == null)
            return;
        int index = Options.IndexOf(button);
        if (index < 0)
            return;
        Host.Complete(index);
    }

    // dismiss only on a press OUTSIDE the panel, a press on a gap between rows can still reach here
    [SyncMethod]
    public void OnScrimPressed(Button button, UIInteractionContext context)
    {
        if (Host == null || Host.IsDestroyed)
            return;
        var panel = Host.PanelSlot;
        if (panel != null && !panel.IsDestroyed)
        {
            var rect = panel.GetComponent<RectTransform>();
            if (rect != null && rect.LocalComputeRect.Contains(context.PointIn(panel)))
                return;
        }
        Host.Dismiss();
    }

    [SyncMethod]
    public void OnPromptSubmitted(TextInput input, string text)
    {
        if (Host == null || Host.IsDestroyed)
            return;
        Host.CompleteDefault();
    }
}
