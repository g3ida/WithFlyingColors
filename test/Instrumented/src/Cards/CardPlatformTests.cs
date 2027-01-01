namespace Wfc.test.instrumented.Cards;

using System.Collections.Generic;
using System.Threading.Tasks;
using Chickensoft.GoDotTest;
using Godot;
using Shouldly;
using Wfc.Core.Event;
using Wfc.Entities.World;
using Wfc.Entities.World.Cards;
using Wfc.Utils;
using Wfc.Utils.Colors;
using Wfc.test.instrumented.Helpers;

// A card is the one surface in the game that changes what it is worth while the player is standing
// on it, and nothing about it says so out loud: the colour area is rewritten, and whether the cube
// is killed by that depends entirely on the contact being dropped and retaken around it. All of
// this happens between two frames, so a card that stopped going dark for its turn, or came back up
// answering to the colour it had before, would look exactly the same and quietly stop being a game.
public class CardPlatformTests(Node testScene) : TestClass(testScene) {
  // Short enough that a hold is a handful of frames rather than a wall-clock wait, and still long
  // enough that a settled side is sampled well away from either turn.
  private const float HOLD = 0.4f;
  private const float TURN = 0.12f;

  // Long enough that the blink and the pause between the two are each several frames, which is what
  // makes them countable at all.
  private const float A_LONG_HOLD = 1.2f;
  private const float A_LONG_WARNING = 0.8f;

  // Enough cards that all of them opening on the same colour is not something a fair deal does.
  private const int A_HANDFUL_OF_CARDS = 12;

  private CardPlatform _card = default!;

  [Setup]
  public async Task Setup() {
    _card = _spawn(seed: 5);
    await PhysicsFrames.Frame(TestScene);
  }

  [Cleanup]
  public void Cleanup() => _card.QueueFree();

  [Test]
  public void ACardOpensFaceUpOnTheColourItDeals() {
    _card.IsFaceUp.ShouldBeTrue();
    _card.LandingGroup.ShouldBe(_card.DealtColorGroup);
    ColorUtils.OwnColorGroupOf(_area()).ShouldBe(_card.DealtColorGroup);
  }

  // The back is the ground's own white, and a white surface in this game is landed on by every
  // face. It is the one beat in the row where the player owes the cards nothing.
  [Test]
  public async Task ACardShowingItsBackIsSafeForEveryFace() {
    (await _settleOnBack()).ShouldBeTrue("the card never turned over");

    ColorUtils.OwnColorGroupOf(_area()).ShouldBeNull("the back answers to one colour rather than to every face");
    foreach (var group in ColorUtils.COLOR_GROUPS) {
      _area().IsInGroup(group).ShouldBeTrue($"the back left the {group} face with nowhere to stand");
    }
  }

  // The whole mechanic rests on this. Contact is judged as an area is entered, so a colour swapped
  // underneath a resting cube says nothing to it: without the area dropping out for the turn and
  // coming back, a card could deal a lethal colour under the player's feet and nothing at all
  // would happen. Clearing the area's monitorable flag is not enough - it leaves every overlap it
  // is already in exactly where it was - so what goes for the turn is the shape.
  [Test]
  public async Task ACardTakesItsColourAreaAwayWhileItTurnsSoTheContactUnderTheCubeIsRetaken() {
    (await PhysicsFrames.WaitFor(TestScene, () => _card.IsTurning, 2.0)).ShouldBeTrue("the card never turned");
    await PhysicsFrames.Advance(TestScene, 2);

    _colorAreaShape().Disabled.ShouldBeTrue("a turning card can still be touched, so the colour under the cube is never judged again");

    (await PhysicsFrames.WaitFor(TestScene, () => !_card.IsTurning, 2.0)).ShouldBeTrue("the turn never ended");
    await PhysicsFrames.Advance(TestScene, 2);
    _colorAreaShape().Disabled.ShouldBeFalse("the card came back from its turn with nothing to land on");
  }

  // The only notice the player gets that the colour under them is about to change. Two blinks rather
  // than one, because what is being read is a count: the second says the turn is next.
  [Test]
  public async Task ACardBlinksTwiceBeforeItComesBackUp() {
    var card = _spawnSlow();
    (await PhysicsFrames.WaitFor(TestScene, () => !card.IsFaceUp && !card.IsTurning, 4.0))
      .ShouldBeTrue("the card never turned face-down");

    var pivot = card.GetNode<Node2D>("Pivot");
    var blinks = 0;
    var wasShowing = true;
    var frames = 0;
    while (!card.IsTurning && frames < 240) {
      var showing = pivot.Modulate.A > 0.9f;
      if (wasShowing && !showing) {
        blinks++;
      }
      wasShowing = showing;
      frames++;
      await PhysicsFrames.Frame(TestScene);
    }

    blinks.ShouldBe(2, "the card gave a different number of blinks before coming back up");
    pivot.Modulate.A.ShouldBe(1.0f, "the card was still blinking once the turn had started");
    card.QueueFree();
  }

  // Only one of the two turns costs the player anything. Going face-down is going neutral, which no
  // face has to be ready for - warning about it would spend the signal on the safe half of the
  // cycle and leave the row flashing at the player constantly.
  [Test]
  public async Task AFaceUpCardTurnsToItsBackWithoutAWord() {
    var card = _spawnSlow();
    var pivot = card.GetNode<Node2D>("Pivot");

    var frames = 0;
    while (card.IsFaceUp && !card.IsTurning && frames < 240) {
      pivot.Modulate.A.ShouldBe(1.0f, "a card on its way to showing its back blinked a warning nobody needs");
      frames++;
      await PhysicsFrames.Frame(TestScene);
    }

    frames.ShouldBeGreaterThan(0, "the card was never settled face-up");
    card.QueueFree();
  }

  // Heard from where it stands rather than through the sound bank, so a row deals its flips as a
  // rhythm passing along it and the rows the player is nowhere near stay quiet.
  [Test]
  public async Task ACardIsHeardTurningOver() {
    var card = _spawnSlow();
    card.GetNode<AudioStreamPlayer2D>("FlipSfx").Playing
      .ShouldBeFalse("the card sounded a turn it had not made, on the frame it was dealt");

    (await PhysicsFrames.WaitFor(TestScene, () => card.IsTurning, 4.0)).ShouldBeTrue("the card never turned");
    await PhysicsFrames.Frame(TestScene);

    card.GetNode<AudioStreamPlayer2D>("FlipSfx").Playing.ShouldBeTrue("the card turned over in silence");
    card.QueueFree();
  }

  // A card that turned over and came back the same colour reads as a card that did not turn at all,
  // and the row stops being something the player can plan against.
  [Test]
  public async Task ComingBackUpDealsAColourItWasNotWearing() {
    var opening = _card.DealtColorGroup;

    (await _settleOnBack()).ShouldBeTrue("the card never turned over");
    (await PhysicsFrames.WaitFor(TestScene, () => _card.IsFaceUp && !_card.IsTurning, 2.0))
      .ShouldBeTrue("the card never came back up");

    _card.DealtColorGroup.ShouldNotBe(opening);
    ColorUtils.OwnColorGroupOf(_area()).ShouldBe(_card.DealtColorGroup, "the card came back up answering to the colour it had before");
  }

  // A PlayerDying message is a hazard reporting a contact, not the cube saying it is done for. The
  // cube throws some of them away - a gem reached by a face that cannot wear it, and then collected
  // anyway, among them - and when it does, no death and no respawn follow. A card that latched on
  // one and waited for a respawn to release it stopped turning for the rest of the level, with the
  // player still walking around on it.
  [Test]
  public async Task AReportedDeathTheCubeShrugsOffDoesNotStopTheCards() {
    var card = _spawnSlow();
    (await PhysicsFrames.WaitFor(TestScene, () => !card.IsFaceUp, 4.0)).ShouldBeTrue("the card never turned");

    // No PlayerDied and no CheckpointLoaded follow, because nobody died.
    GameEvents.Instance.OnPlayerDying(Vector2.Zero, EntityType.Platform);
    var side = card.IsFaceUp;

    (await PhysicsFrames.WaitFor(TestScene, () => card.IsFaceUp != side, 4.0))
      .ShouldBeTrue("a reported death that killed nobody stopped the cards for the rest of the level");
    card.QueueFree();
  }

  // The crossing is meant to be read off the table rather than learned by heart, and a card that
  // opened on the same colour every run would be memorised long before it was read. Judged over a
  // handful of cards rather than two, so that a fresh hand landing on the colour a neighbour got is
  // the coincidence it is rather than a failure.
  [Test]
  public async Task CardsLeftToThemselvesAreEachDealtTheirOwnHand() {
    var hands = new List<CardPlatform>();
    for (var index = 0; index < A_HANDFUL_OF_CARDS; index++) {
      hands.Add(_spawnSlow());
    }
    await PhysicsFrames.Frame(TestScene);

    var colors = new HashSet<string>();
    foreach (var card in hands) {
      colors.Add(card.DealtColorGroup);
      card.QueueFree();
    }

    colors.Count.ShouldBeGreaterThan(1, "every card opened on the same colour, so nothing was dealt");
  }

  // A death does not deal the row again. Coming back to the crossing exactly as it was is what makes
  // it something to memorise, and the card already says what it is about to do - it blinks first,
  // and it shows the colour it comes back up on.
  [Test]
  public async Task ARespawnLeavesTheCardTurningWhereItWas() {
    var card = _spawnSlow();
    (await PhysicsFrames.WaitFor(TestScene, () => !card.IsFaceUp && !card.IsTurning, 4.0))
      .ShouldBeTrue("the card never turned over");
    var hand = card.DealtColorGroup;

    GameEvents.Instance.OnCheckpointLoaded();
    await PhysicsFrames.Advance(TestScene, 3);

    card.IsFaceUp.ShouldBeFalse("the respawn dealt the card back onto the side it opened on");
    card.DealtColorGroup.ShouldBe(hand, "the respawn dealt the card a hand it had already played");
    card.QueueFree();
  }

  // A pinned card is the one way back to a hand that can be named, which is what the crossings a
  // test needs are built out of.
  [Test]
  public async Task TwoCardsOnTheSameSeedDealTheSameHandInTheSameOrder() {
    var left = _spawn(seed: 21);
    var right = _spawn(seed: 21);
    await PhysicsFrames.Frame(TestScene);

    var previous = left.DealtColorGroup;
    var hands = 0;
    for (var frame = 0; frame < 240 && hands < 3; frame++) {
      right.DealtColorGroup.ShouldBe(left.DealtColorGroup, "two cards on the same seed drifted apart");
      if (left.DealtColorGroup != previous) {
        previous = left.DealtColorGroup;
        hands++;
      }
      await PhysicsFrames.Frame(TestScene);
    }

    hands.ShouldBeGreaterThanOrEqualTo(3, "the cards never got through three hands");
    left.QueueFree();
    right.QueueFree();
  }

  // The box the cube stands on and the box that decides whether it should have is the card itself:
  // a colour area reaching even a little above the surface is entered by the cube's side faces
  // while it stands correctly on the top, and kills a landing that was right.
  [Test]
  public async Task ResizingCarriesBothBoxesWithIt() {
    var size = new Vector2(224.0f, 320.0f);
    _card.Size = size;
    await PhysicsFrames.Frame(TestScene);

    _solidShape().Size.ShouldBe(size);
    _colorShape().Size.ShouldBe(size);
    _colorShape().Size.Y.ShouldBe(_solidShape().Size.Y, "the colour area stands proud of the card the cube lands on");
  }

  // A centred box with an odd size puts its own edges on half-pixels however carefully it is
  // placed, and there is no step-up tolerance to hide it.
  [Test]
  public void AnOddSizeIsHeldEven() {
    _card.Size = new Vector2(161.0f, 225.0f);

    (_card.Size.X % 2.0f).ShouldBe(0.0f);
    (_card.Size.Y % 2.0f).ShouldBe(0.0f);
  }

  // A card whose hold and warning are both long enough to be counted frame by frame.
  private CardPlatform _spawnSlow() {
    var card = SceneHelpers.InstantiateNode<CardPlatform>();
    card.FlipInterval = A_LONG_HOLD;
    card.TurnDuration = TURN;
    card.BlinkLead = A_LONG_WARNING;
    TestScene.AddChild(card);
    return card;
  }

  private CardPlatform _spawn(int seed) {
    var card = SceneHelpers.InstantiateNode<CardPlatform>();
    card.FlipInterval = HOLD;
    card.TurnDuration = TURN;
    // The warning has to fit inside a hold this short, or the card blinks from the moment it
    // settles and these tests sample a card that is never fully drawn.
    card.BlinkLead = (HOLD - TURN) * 0.5f;
    card.Seed = seed;
    TestScene.AddChild(card);
    return card;
  }

  private async Task<bool> _settleOnBack() =>
    await PhysicsFrames.WaitFor(TestScene, () => !_card.IsFaceUp && !_card.IsTurning, 2.0);

  private Area2D _area() => _card.GetNode<Area2D>("Area2D");

  private RectangleShape2D _solidShape() =>
    (RectangleShape2D)_card.GetNode<CollisionShape2D>("CollisionShape").Shape;

  private RectangleShape2D _colorShape() => (RectangleShape2D)_colorAreaShape().Shape;

  private CollisionShape2D _colorAreaShape() =>
    _card.GetNode<CollisionShape2D>("Area2D/ColorAreaShape");
}
