namespace Wfc.test.instrumented.Cards;

using System.Collections.Generic;
using System.Threading.Tasks;
using Chickensoft.GoDotTest;
using Godot;
using Shouldly;
using Wfc.Entities.World.Cards;
using Wfc.Screens.Levels;
using Wfc.Utils;
using Wfc.test.instrumented.Helpers;

// A row is authored entirely from the inspector, and what it deals out has to hold together in two
// ways at once: the cards have to stand where a jump can reach them, and they have to be out of
// step with each other or the row turns as one wall and there is nowhere to be while it does. Both
// look fine in the editor and only fail as a crossing that cannot be made.
public class CardRowTests(Node testScene) : TestClass(testScene) {
  // Enough cards that all of them opening on the same colour is not something a fair deal does.
  private const int A_HANDFUL_OF_CARDS = 12;

  private CardRow _row = default!;

  // The row deals its cards once, as it enters the tree, so every test sets the row up before it is
  // dealt rather than reaching for a knob a row already on the table would not hear.
  [Setup]
  public void Setup() => _row = SceneHelpers.InstantiateNode<CardRow>();

  [Cleanup]
  public void Cleanup() => _row.QueueFree();

  [Test]
  public async Task TheRowDealsOneCardForEveryPlaceInIt() {
    await _deal();

    _cards().Count.ShouldBe(_row.CardCount);
  }

  // The head start is the whole rhythm of the crossing: without it every card in the row turns at
  // the same moment and the player has nowhere to stand while it happens.
  [Test]
  public async Task EachCardRunsItsOwnPlaceInTheWaveAheadOfTheOneBeforeIt() {
    await _deal();
    var cards = _cards();
    for (var index = 0; index < cards.Count; index++) {
      cards[index].PhaseOffset.ShouldBe(index * _row.PhaseOffset);
    }
  }

  // The row a level is built from is left unpinned, and every card in it deals itself a fresh hand
  // on every run: what makes the crossing is reading the cards, not remembering them.
  [Test]
  public async Task AnUnpinnedRowLeavesEveryCardToDealItsOwnHand() {
    _row.CardCount = A_HANDFUL_OF_CARDS;
    await _deal();

    var colors = new HashSet<string>();
    foreach (var card in _cards()) {
      card.Seed.ShouldBe(CardPlatform.UNPINNED, "an unpinned row pinned one of its cards anyway");
      colors.Add(card.DealtColorGroup);
    }

    colors.Count.ShouldBeGreaterThan(1, "every card in the row opened on the same colour");
  }

  // The one way back to a crossing that can be named. Two cards on the same seed deal the same
  // colours in the same order, so a pinned row still has to hand each of its own a different one.
  [Test]
  public async Task APinnedRowPinsEachCardToAHandOfItsOwn() {
    _row.Seed = 5;
    await _deal();

    var seeds = new HashSet<int>();
    foreach (var card in _cards()) {
      seeds.Add(card.Seed).ShouldBeTrue($"two cards in the row share seed {card.Seed}");
    }
  }

  [Test]
  public async Task TheRowClimbsByItsRiseAndStandsOnItsSpacing() {
    _row.Rise = 96.0f;
    await _deal();
    var cards = _cards();

    for (var index = 0; index < cards.Count; index++) {
      cards[index].Position.ShouldBe(new Vector2(index * _row.Spacing, -index * 96.0f));
    }
  }

  // The cube runs out of ground long before it runs out of height, so a rise that looks reasonable
  // beside the jump height alone is one that cannot be flown at the far side of a gap.
  [Test]
  public void ARiseNoJumpCouldBuyIsWarnedAbout() {
    _row.Rise = _row.ReachableRise * 2.0f;

    _row._GetConfigurationWarnings().ShouldNotBeEmpty("a row that cannot be crossed raised no warning");
  }

  [Test]
  public void CardsWithNoGapBetweenThemAreWarnedAbout() {
    _row.Spacing = _row.CardSize.X;

    _row._GetConfigurationWarnings().ShouldNotBeEmpty("a row with nothing to jump raised no warning");
  }

  // An offset of a whole cycle leaves every card showing the same side at the same moment, which is
  // the one arrangement of a row that has no crossing in it at all.
  [Test]
  public void ARowThatTurnsAsOneWallIsWarnedAbout() {
    _row.PhaseOffset = _row.Cycle.Period;

    _row._GetConfigurationWarnings().ShouldNotBeEmpty("a row that turns as one wall raised no warning");
  }

  [Test]
  public void ARowAsAuthoredRaisesNoWarning() {
    _row._GetConfigurationWarnings().ShouldBeEmpty();
  }

  // The rule is worth nothing if the shipped crossings break it, and a row that cannot be jumped is
  // only found by playing the level to the exact card it fails on.
  [Test]
  public void TheRowsTheLevelIsBuiltFromRaiseNoWarning() {
    var level = LevelDispatcher.InstantiateLevel(LevelId.Cards);
    level.ShouldNotBeNull();

    var rows = 0;
    foreach (var node in _descendantsOf(level)) {
      if (node is not CardRow row) {
        continue;
      }
      rows++;
      row._GetConfigurationWarnings().ShouldBeEmpty($"{row.Name} cannot be crossed as authored");
    }

    rows.ShouldBeGreaterThan(0, "the cards level has no card rows left in it");
    level.QueueFree();
  }

  private async Task _deal() {
    TestScene.AddChild(_row);
    await PhysicsFrames.Frame(TestScene);
  }

  private List<CardPlatform> _cards() {
    var cards = new List<CardPlatform>();
    foreach (var child in _row.GetChildren()) {
      if (child is CardPlatform card) {
        cards.Add(card);
      }
    }
    return cards;
  }

  private static IEnumerable<Node> _descendantsOf(Node node) {
    foreach (var child in node.GetChildren()) {
      yield return child;
      foreach (var descendant in _descendantsOf(child)) {
        yield return descendant;
      }
    }
  }
}
