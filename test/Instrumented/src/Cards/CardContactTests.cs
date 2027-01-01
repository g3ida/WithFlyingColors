namespace Wfc.test.instrumented.Cards;

using System.Threading.Tasks;
using Chickensoft.GoDotTest;
using Godot;
using Shouldly;
using Wfc.Entities.World.Cards;
using Wfc.test.instrumented.Helpers;
using Wfc.test.instrumented.Helpers.Fakes;
using Wfc.Utils;
using BoxFace = Wfc.Entities.World.Player.BoxFace;
using PlayerNode = Wfc.Entities.World.Player.Player;

// The whole of the card game, played out on one card: the cube stands on a back that every face is
// safe on, the card turns over underneath it, and what happens next is decided by the colour it
// comes back up on. Nothing else in the game changes what a surface is worth while the player is
// already resting on it, and the rule that makes it work - contact is judged as an area is entered,
// never while one is stood in - means a card that stopped dropping its contact for the turn would
// deal lethal colours underneath the cube and kill nobody. That failure is invisible: the card
// still turns, still deals a new colour, and the level simply stops being a game.
public class CardContactTests(Node testScene) : TestClass(testScene) {
  private const string PLAYER_SCENE = "res://src/Wfc/Entities/World/Player/Player/Player.tscn";

  // Default, platform and fall zone, minus the layers this test has nothing on.
  private const uint PLAYER_MASK = 13;

  // Long enough that the cube is set down well clear of either turn, and short enough that a test
  // waits out two of them.
  private const float HOLD = 1.0f;
  private const float TURN = 0.15f;
  private const double TIMEOUT = 4.0;

  private const int A_CONTACT_AND_THE_STATE_THAT_TAKES_IT = 4;

  // A card left to itself deals a fresh hand every run, so these two pin theirs. Which colour a
  // pinned seed comes back up on is what picks the case, so the two cases this is about -
  // the card coming up wearing what the cube wears, and coming up wearing anything else - are
  // chosen by dealing it a hand. Each test says out loud which of the two it got before it asserts
  // anything, so a change to how a hand is dealt fails here rather than quietly testing nothing.
  private const int A_SEED_THAT_COMES_BACK_UP_ON_THE_CUBES_OWN_COLOUR = 2;
  private const int A_SEED_THAT_COMES_BACK_UP_ON_ANOTHER = 1;

  private FakeDependenciesProvider _services = default!;
  private FakeGameLevelProvider _level = default!;
  private CardPlatform _card = default!;
  private PlayerNode _player = default!;

  [Setup]
  public async Task Setup() {
    _services = new FakeDependenciesProvider();
    TestScene.AddChild(_services);
    _level = new FakeGameLevelProvider();
    _services.AddChild(_level);
    await PhysicsFrames.Frame(TestScene);
  }

  [Cleanup]
  public void Cleanup() {
    _services.Input.ReleaseAll();
    _services.QueueFree();
  }

  // The one beat in a row where the player owes the cards nothing. A back that answered to a colour
  // would leave three of the four faces with nowhere in the row to be.
  [Test]
  [Timeout(SlowTest.TIMEOUT_MILLISECONDS)]
  public async Task TheBackOfACardIsSafeForWhateverFaceTheCubeBringsDown() {
    await _standOnTheBackOf(A_SEED_THAT_COMES_BACK_UP_ON_ANOTHER);

    _underside().AcceptsColor(_card.DealtColorGroup)
      .ShouldBeFalse("the card is holding the cube's own colour, so its back proves nothing about being neutral");
    _player.IsDying().ShouldBeFalse("the back of a card killed the cube");
  }

  [Test]
  [Timeout(SlowTest.TIMEOUT_MILLISECONDS)]
  public async Task ACardComingBackUpOnAColourTheCubeIsNotWearingKillsIt() {
    await _standOnTheBackOf(A_SEED_THAT_COMES_BACK_UP_ON_ANOTHER);
    await _waitForTheCardToComeBackUp();

    _underside().AcceptsColor(_card.DealtColorGroup)
      .ShouldBeFalse("the card came back up on the cube's own colour, which is the other test");
    await PhysicsFrames.Advance(TestScene, A_CONTACT_AND_THE_STATE_THAT_TAKES_IT);

    _player.IsDying().ShouldBeTrue("the card dealt a colour the cube cannot wear underneath it and nothing happened");
  }

  // The row holds still while the cube is dying rather than turning over behind the explosion. Read
  // off the cube itself, so a hazard that reports a contact the cube then shrugs off leaves the
  // cards running - see AReportedDeathTheCubeShrugsOffDoesNotStopTheCards.
  [Test]
  [Timeout(SlowTest.TIMEOUT_MILLISECONDS)]
  public async Task TheCardsHoldStillWhileTheCubeIsDying() {
    await _standOnTheBackOf(A_SEED_THAT_COMES_BACK_UP_ON_ANOTHER);
    await _waitForTheCardToComeBackUp();
    await PhysicsFrames.Advance(TestScene, A_CONTACT_AND_THE_STATE_THAT_TAKES_IT);
    _player.IsDying().ShouldBeTrue("the card never killed the cube, so there is no death to hold still for");

    var side = _card.IsFaceUp;
    (await PhysicsFrames.WaitFor(TestScene, () => _card.IsFaceUp != side, 2.0))
      .ShouldBeFalse("the card went on turning over behind the cube's own death");
  }

  // The other half of the rule, and the half a card that simply killed everything standing on it
  // would pass: leaving in time is not the only way to survive a turn.
  [Test]
  [Timeout(SlowTest.TIMEOUT_MILLISECONDS)]
  public async Task ACardComingBackUpOnTheCubesOwnColourLeavesItStanding() {
    await _standOnTheBackOf(A_SEED_THAT_COMES_BACK_UP_ON_THE_CUBES_OWN_COLOUR);
    await _waitForTheCardToComeBackUp();

    _underside().AcceptsColor(_card.DealtColorGroup)
      .ShouldBeTrue("the card came back up on a colour the cube is not wearing, which is the other test");
    await PhysicsFrames.Advance(TestScene, A_CONTACT_AND_THE_STATE_THAT_TAKES_IT);

    _player.IsDying().ShouldBeFalse("the cube was killed by the colour it was already wearing");
  }

  // The cube is built before the card and handed to the level first, because a card reads the cube
  // off the level as its dependencies resolve - which is the moment it is added. Set down rather
  // than dropped once the card is showing its back: a fall of its own costs frames the card spends
  // turning, and what is being measured is the card turning under a cube already resting on it.
  private async Task _standOnTheBackOf(int seed) {
    _player = GD.Load<PackedScene>(PLAYER_SCENE).Instantiate<PlayerNode>();
    _player.CollisionMask = PLAYER_MASK;
    _level.PlayerNode = _player;

    _card = SceneHelpers.InstantiateNode<CardPlatform>();
    _card.FlipInterval = HOLD;
    _card.TurnDuration = TURN;
    _card.Seed = seed;
    _level.AddChild(_card);

    (await PhysicsFrames.WaitFor(TestScene, () => !_card.IsFaceUp && !_card.IsTurning, TIMEOUT))
      .ShouldBeTrue("the card never turned face-down");

    _level.AddChild(_player);
    _player.GlobalPosition = new Vector2(
      _card.GlobalPosition.X,
      _card.GlobalPosition.Y - (_card.Size.Y / 2.0f) - _player.GetCollisionHalfExtents().Y
    );

    await PhysicsFrames.Advance(TestScene, A_CONTACT_AND_THE_STATE_THAT_TAKES_IT);
  }

  private async Task _waitForTheCardToComeBackUp() {
    (await PhysicsFrames.WaitFor(TestScene, () => _card.IsFaceUp && !_card.IsTurning, TIMEOUT))
      .ShouldBeTrue("the card never came back up");
  }

  private BoxFace _underside() => _player.GetNode<BoxFace>("BottomFace");
}
