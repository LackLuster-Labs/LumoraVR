// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Media;

public sealed partial class VideoFace
{
    private VideoOptionsPanel? _card;

    internal bool CardOpen => _card is { IsDestroyed: false };

    internal VideoOptionsPanel? Card => CardOpen ? _card : null;

    private void ToggleCard()
    {
        if (CardOpen && _card!.Page == VideoOptionsPage.Main)
            CloseCard();
        else
            OpenCard(VideoOptionsPage.Main);
    }

    internal void OpenCard(VideoOptionsPage page)
    {
        if (CardOpen && _card!.Page == page && page != VideoOptionsPage.Main)
        {
            CloseCard();
            Refresh();
            return;
        }
        CloseSheet();
        _idle = 0f;
        if (!CardOpen)
        {
            var slot = Layer("Options");
            _card = slot.AttachComponent<VideoOptionsPanel>();
            _card.Player.Target = _player;
            _card.Build(_parts, _controlsInk, press => Do(press));
            _card.Lay(_width, _height);
        }
        _card!.Turn(page);
        Refresh();
    }

    internal void CloseCard()
    {
        if (_card is not { IsDestroyed: false } card)
            return;
        _card = null;
        card.Slot.Destroy();
        if (_wanted)
            Refresh();
    }
}
