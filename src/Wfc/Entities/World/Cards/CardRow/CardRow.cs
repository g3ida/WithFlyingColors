namespace Wfc.Entities.World.Cards;

using System.Collections.Generic;
using Godot;
using Wfc.Utils;
using Wfc.Utils.Attributes;

// A hand of cards dealt out in a line, which is what a crossing is made of. Every card turns on the
// same clock; what makes the row a wave rather than a wall is PhaseOffset, the head start each card
// has over the one before it. At half the interval the row breaks into blocks of two turning
// against each other, and the crossing becomes a rhythm to be read off it.
//
// Three numbers are the level design:
//
//   Spacing      how far apart the cards stand, origin to origin. Less the cards themselves this is
//                the gap that has to be jumped, which _GetConfigurationWarnings checks against the
//                cube's own arc rather than leaving it to a playtest.
//   Rise         how much higher each card stands than the one before it, so a row can climb.
//   PhaseOffset  the head start, in seconds. This is the whole rhythm of the crossing.
//
// The row deals the cards; every card runs its own clock from there and holds still while the
// player is dying. A death does not restart it - the cards go on turning and go on dealing colours
// they have not dealt before, so the crossing is read off the table rather than learned by heart.
[Tool]
[ScenePath]
public partial class CardRow : Node2D {
  #region Constants
  // The row and the cards, drawn for the author only. A card that starts face-up is drawn in the
  // colour of a card and one that starts face-down in the colour of a back, so the wave the offset
  // deals can be read off the row without playing it.
  private static readonly Color ROW_COLOR = new Color(1.0f, 1.0f, 1.0f, 0.18f);
  private static readonly Color FACE_UP_COLOR = new Color(1.0f, 0.86f, 0.35f, 0.5f);
  private static readonly Color FACE_DOWN_COLOR = new Color(0.55f, 0.75f, 1.0f, 0.35f);
  private const float OUTLINE_WIDTH = 2.0f;

  // The cube's jump as the arc it actually flies. Mirrored rather than read off the player: these
  // are the one thing about the cube a row has to be designed against, and the cube is pulled down
  // at this rate on the way up as well as on the way down - which is why the arc is so much flatter
  // than a jump speed of this size suggests, and why a gap sized against the jump height alone is
  // one that cannot be crossed.
  private const float PLAYER_JUMP_SPEED = 1200.0f;
  private const float PLAYER_GRAVITY = 2450.0f;
  private const float PLAYER_RUN_SPEED = 350.0f;

  // How much of what a hop could reach the row is allowed to ask for. A hop that asks for all of it
  // is one the player has to fly perfectly, and the cards give them nothing back for it.
  private const float JUMP_BUDGET = 0.75f;

  // Only reached by a pinned row, where two cards sharing a seed would deal the same colours in the
  // same order as each other. Spaced rather than counted up, since seeds next to each other are what
  // a hand is least mixed by.
  private const int SEED_STEP = 7919;

  private const float MIN_SPACING = 8.0f;
  #endregion Constants

  #region Exports
  [Export(PropertyHint.Range, "1,24,1,or_greater")]
  public int CardCount {
    get => _cardCount;
    set {
      _cardCount = Mathf.Max(value, 1);
      _reread();
    }
  }
  private int _cardCount = 5;

  [Export]
  public Vector2 CardSize {
    get => _cardSize;
    set {
      _cardSize = value;
      _reread();
    }
  }
  private Vector2 _cardSize = new Vector2(160.0f, 224.0f);

  // Origin to origin. The gap actually jumped is this less the width of a card, which is what the
  // warnings are measured against.
  [Export]
  public float Spacing {
    get => _spacing;
    set {
      _spacing = Mathf.Max(value, MIN_SPACING);
      _reread();
    }
  }
  private float _spacing = 320.0f;

  // How much higher each card stands than the one before it. A hop rightwards is a hop upwards, and
  // the cube has far less height left at the end of a jump than at the start of one.
  [Export]
  public float Rise {
    get => _rise;
    set {
      _rise = value;
      _reread();
    }
  }
  private float _rise;

  // How long each card holds a side before turning over.
  [Export(PropertyHint.Range, "0.2,10,0.1,or_greater")]
  public float FlipInterval {
    get => _flipInterval;
    set {
      _flipInterval = Mathf.Max(value, CardFlipCycle.MIN_TURN_DURATION);
      _reread();
    }
  }
  private float _flipInterval = 3.0f;

  // The head start each card has over the one to its left. Half the interval is the reading of it
  // the row was built for: neighbours turn against each other and the row breaks into a wave.
  [Export(PropertyHint.Range, "0,10,0.1,or_greater")]
  public float PhaseOffset {
    get => _phaseOffset;
    set {
      _phaseOffset = Mathf.Max(value, 0.0f);
      _reread();
    }
  }
  private float _phaseOffset = 1.5f;

  // How long a card spends turning over, which is the warning the player gets before the colour
  // underneath them changes.
  [Export(PropertyHint.Range, "0.1,2,0.02,or_greater")]
  public float TurnDuration {
    get => _turnDuration;
    set {
      _turnDuration = Mathf.Max(value, CardFlipCycle.MIN_TURN_DURATION);
      _reread();
    }
  }
  private float _turnDuration = 0.36f;

  // How long before a card turns it starts blinking. The tell every card in the row gives, and the
  // only notice the player has that the colour under them is about to change.
  [Export(PropertyHint.Range, "0,3,0.05,or_greater")]
  public float BlinkLead {
    get => _blinkLead;
    set {
      _blinkLead = Mathf.Max(value, 0.0f);
      _reread();
    }
  }
  private float _blinkLead = 0.9f;

  // Which hand this row is dealt. Left at zero every card in it is dealt a fresh one on every run,
  // which is what a crossing wants: nothing about it is worth memorising, because a card says what
  // it is about to do before it does it. Set it to pin the whole row, for a scripted crossing.
  [Export]
  public int Seed {
    get => _seed;
    set {
      _seed = value;
      _reread();
    }
  }
  private int _seed;
  #endregion Exports

  #region Fields
  private readonly List<CardPlatform> _cards = new List<CardPlatform>();
  #endregion Fields

  #region Derived
  public CardFlipCycle Cycle => new CardFlipCycle(FlipInterval, TurnDuration);

  // The clear air between two cards: what the cube actually has to fly over.
  public float Gap => Spacing - CardSize.X;

  // How much climb a hop across that gap can buy. The cube runs out of ground long before it runs
  // out of height, so what is left at the far side is what a rise has to be paid out of.
  public float ReachableRise {
    get {
      var flight = Gap / PLAYER_RUN_SPEED;
      return (PLAYER_JUMP_SPEED * flight) - (0.5f * PLAYER_GRAVITY * flight * flight);
    }
  }

  public Vector2 PositionOf(int index) => new Vector2(index * Spacing, -index * Rise);

  // Where in its own cycle a card stands when the row opens.
  public float PhaseOf(int index) => index * PhaseOffset;
  #endregion Derived

  public override void _Ready() {
    base._Ready();
    if (Engine.IsEditorHint()) {
      QueueRedraw();
      return;
    }
    _deal();
  }

  public override string[] _GetConfigurationWarnings() {
    var warnings = new List<string>();

    if (Gap <= 0.0f) {
      warnings.Add("Spacing is no wider than a card, so the cards touch and there is no gap to jump.");
    }
    else if (Rise > ReachableRise * JUMP_BUDGET) {
      warnings.Add("The hop between two cards asks for more climb than a jump across the gap can buy, so the row cannot be crossed. Lower Rise, or close up Spacing.");
    }

    if (TurnDuration >= FlipInterval) {
      warnings.Add("TurnDuration fills the whole hold, so a card never settles on a side long enough to be read. Shorten it, or lengthen FlipInterval.");
    }
    else if (BlinkLead >= FlipInterval - TurnDuration) {
      warnings.Add("BlinkLead covers the whole time a card stands still, so it blinks from the moment it settles and the warning says nothing about when the turn is due. Shorten it, or lengthen FlipInterval.");
    }

    // A card is back where it started after two holds, so an offset that lands on that leaves every
    // card in the row showing the same side at the same moment.
    var period = Cycle.Period;
    if (CardCount > 1 && period > 0.0f && Mathf.IsZeroApprox(Mathf.PosMod(PhaseOffset, period))) {
      warnings.Add("Every card in the row turns at the same moment, so the row is a wall rather than a wave. Set PhaseOffset to something other than a whole number of cycles - half the interval is the reading it was built for.");
    }

    return [.. warnings];
  }

  public override void _Draw() {
    if (!Engine.IsEditorHint()) {
      return;
    }

    var half = CardSize / 2.0f;
    var last = PositionOf(CardCount - 1);
    DrawLine(new Vector2(-half.X, -half.Y), new Vector2(last.X + half.X, last.Y - half.Y), ROW_COLOR, OUTLINE_WIDTH);

    for (var index = 0; index < CardCount; index++) {
      var rect = new Rect2(PositionOf(index) - half, CardSize);
      var faceUp = Cycle.At(PhaseOf(index)).IsFaceUp;
      DrawRect(rect, faceUp ? FACE_UP_COLOR : FACE_DOWN_COLOR);
      DrawRect(rect, ROW_COLOR, filled: false, width: OUTLINE_WIDTH);
    }
  }

  private void _deal() {
    foreach (var card in _cards) {
      if (IsInstanceValid(card)) {
        card.QueueFree();
      }
    }
    _cards.Clear();

    for (var index = 0; index < CardCount; index++) {
      var card = SceneHelpers.InstantiateNode<CardPlatform>();
      card.Size = CardSize;
      card.FlipInterval = FlipInterval;
      card.TurnDuration = TurnDuration;
      card.BlinkLead = BlinkLead;
      card.PhaseOffset = PhaseOf(index);
      // A pinned row pins each of its cards to its own hand; an unpinned one leaves them all to deal
      // their own, which is not the same as handing them all the seed zero would step them off.
      card.Seed = Seed == CardPlatform.UNPINNED ? CardPlatform.UNPINNED : Seed + (index * SEED_STEP);
      // Placed before it is added rather than after: physics interpolation is on project-wide, so a
      // node moved once it is already in the tree is drawn sweeping in from wherever it was added.
      card.Position = PositionOf(index);
      AddChild(card);
      _cards.Add(card);
    }
  }

  // Nothing about the row can be re-read once the level is playing, so the only thing listening is
  // the editor.
  private void _reread() {
    if (Engine.IsEditorHint()) {
      UpdateConfigurationWarnings();
      QueueRedraw();
    }
  }
}
