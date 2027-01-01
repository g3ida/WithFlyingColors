namespace Wfc.Entities.World.Cards;

using System.Collections.Generic;
using Godot;
using Wfc.Utils.Colors;

// Which suit a card of each colour is printed with. The pairing is fixed rather than rolled
// alongside the colour, so the suit is a second way of reading the same card: a player who cannot
// tell the pink card from the purple one still sees a heart and a spade, and the four faces of the
// cube stay tellable apart on the one surface the whole game is about landing on.
public static class CardSuits {
  private const string SUIT_TEXTURE_BASE_PATH = "res://Assets/Sprites/Cards/";

  private static readonly Dictionary<string, Texture2D> _byColorGroup = new() {
    { ColorUtils.BLUE, GD.Load<Texture2D>(SUIT_TEXTURE_BASE_PATH + "suit-clubs.png") },
    { ColorUtils.PINK, GD.Load<Texture2D>(SUIT_TEXTURE_BASE_PATH + "suit-hearts.png") },
    { ColorUtils.YELLOW, GD.Load<Texture2D>(SUIT_TEXTURE_BASE_PATH + "suit-diamonds.png") },
    { ColorUtils.PURPLE, GD.Load<Texture2D>(SUIT_TEXTURE_BASE_PATH + "suit-spades.png") },
  };

  // Null for anything the four colour groups do not name, which is a card with no suit to print
  // rather than a missing texture.
  public static Texture2D? TextureOf(string colorGroup) =>
    _byColorGroup.TryGetValue(colorGroup, out var texture) ? texture : null;
}
