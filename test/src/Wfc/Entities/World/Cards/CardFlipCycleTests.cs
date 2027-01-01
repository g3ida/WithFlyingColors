namespace Wfc.Entities.World.Cards.Test;

using Chickensoft.GoDotTest;
using Godot;
using Shouldly;
using Wfc.Entities.World.Cards;

// The rhythm a card crossing is played to. Everything the player reads off a row - which cards are
// safe now, which are about to deal a colour, how far apart two neighbours are in the wave - comes
// out of this arithmetic, and a crossing tuned against a clock that drifts is one that cannot be
// authored at all.
public class CardFlipCycleTests(Node testScene) : TestClass(testScene) {
  private static readonly CardFlipCycle _cycle = new CardFlipCycle(3.0f, 0.36f);

  [Test]
  public void ACardOpensFaceUpAndSettled() {
    var reading = _cycle.At(0.0f);

    reading.IsFaceUp.ShouldBeTrue();
    reading.IsTurning.ShouldBeFalse();
    reading.Foreshortening.ShouldBe(1.0f);
  }

  // The turn is paid out of the end of the hold rather than added to it, which is what makes
  // "turns over every FlipInterval seconds" true of the card rather than only of its clock.
  [Test]
  public void TheTurnIsTheLastOfTheHoldAndTheCardIsOverByTheEndOfIt() {
    _cycle.At(2.63f).IsTurning.ShouldBeFalse("the card started turning before its hold was up");
    _cycle.At(2.65f).IsTurning.ShouldBeTrue("the card was still settled with the hold nearly over");
    _cycle.At(3.01f).IsFaceUp.ShouldBeFalse("the card was still face-up after its hold ended");
    _cycle.At(3.01f).IsTurning.ShouldBeFalse("the turn ran past the hold it was paid out of");
  }

  // A card shows the side it is leaving until it is edge-on, and the side it is arriving at from
  // there. Anything else and the new colour appears before the card has turned to show it.
  [Test]
  public void TheNewSideAppearsAsTheCardOpensBackOutRatherThanAsItCloses() {
    _cycle.At(2.7f).IsFaceUp.ShouldBeTrue();
    _cycle.At(2.9f).IsFaceUp.ShouldBeFalse();
  }

  [Test]
  public void TheCardClosesToNothingHalfwayThroughTheTurn() {
    _cycle.At(2.82f).Foreshortening.ShouldBeLessThan(0.05f);
    _cycle.At(2.7f).Foreshortening.ShouldBeGreaterThan(0.4f);
    _cycle.At(2.94f).Foreshortening.ShouldBeGreaterThan(0.4f);
  }

  // A face-down card still belongs to the hand it has just covered up: the number only moves as the
  // card opens back out, which is when a new colour and suit are meant to appear.
  [Test]
  public void TheHandOnlyChangesAsTheCardComesBackUp() {
    _cycle.At(1.0f).Deal.ShouldBe(0);
    _cycle.At(4.0f).Deal.ShouldBe(0, "the hand changed while the card was face-down");
    _cycle.At(6.1f).Deal.ShouldBe(1);
  }

  [Test]
  public void ACardIsBackWhereItStartedAfterAFullPeriod() {
    var opening = _cycle.At(1.0f);
    var later = _cycle.At(1.0f + _cycle.Period);

    later.IsFaceUp.ShouldBe(opening.IsFaceUp);
    later.IsTurning.ShouldBe(opening.IsTurning);
    later.Deal.ShouldBe(opening.Deal + 1);
  }

  // Half the interval is the offset the rows were built for: neighbours are on opposite sides for
  // half the cycle, which is what leaves the player somewhere to go.
  [Test]
  public void NeighboursHalfAnIntervalApartSpendHalfTheCycleOnOppositeSides() {
    var opposed = 0;
    var samples = 0;
    for (var t = 0.0f; t < _cycle.Period; t += 0.05f) {
      var mine = _cycle.At(t);
      var theirs = _cycle.At(t + 1.5f);
      if (mine.IsTurning || theirs.IsTurning) {
        continue;
      }
      samples++;
      if (mine.IsFaceUp != theirs.IsFaceUp) {
        opposed++;
      }
    }

    ((float)opposed / samples).ShouldBeInRange(0.4f, 0.6f);
  }

  // The blink is timed off this, so a countdown that did not reach zero exactly as the card started
  // to turn would leave the tell finishing after the thing it was warning about had begun.
  [Test]
  public void TheCountdownToTheTurnRunsOutAsTheTurnBegins() {
    _cycle.At(0.0f).TimeToTurn.ShouldBe(2.64f, 0.001f);
    _cycle.At(2.14f).TimeToTurn.ShouldBe(0.5f, 0.001f);
    _cycle.At(2.7f).TimeToTurn.ShouldBe(0.0f, "a card already turning is still counting down to it");
  }

  // What the card blinks off: nothing at all until the window opens, then a run from one end of it
  // to the other.
  [Test]
  public void TheWarningWindowOpensItsOwnLengthBeforeTheTurn() {
    _cycle.At(1.0f).WarningProgress(0.9f).ShouldBe(0.0f, "the card was warning with the turn still a hold away");
    _cycle.At(1.7f).WarningProgress(0.9f).ShouldBe(0.0f, "the window opened early");
    _cycle.At(1.8f).WarningProgress(0.9f).ShouldBeGreaterThan(0.0f);
    _cycle.At(2.63f).WarningProgress(0.9f).ShouldBeGreaterThan(0.95f);
    _cycle.At(2.7f).WarningProgress(0.9f).ShouldBe(0.0f, "the card went on warning about a turn it was already making");
  }

  [Test]
  public void ACardWithNoWarningNeverBlinks() {
    _cycle.At(2.63f).WarningProgress(0.0f).ShouldBe(0.0f);
  }

  // A turn is also what has the colour under a standing cube judged again, so a card whose turn
  // passed between two physics frames could deal a lethal colour under the player's feet without
  // the contact ever being retaken.
  [Test]
  public void TheTurnIsNeverShorterThanAFewFrames() {
    new CardFlipCycle(3.0f, 0.0f).EffectiveTurnDuration
      .ShouldBe(CardFlipCycle.MIN_TURN_DURATION);
  }

  [Test]
  public void TheTurnNeverOutlastsTheHoldItIsPaidOutOf() {
    new CardFlipCycle(1.0f, 4.0f).EffectiveTurnDuration.ShouldBe(1.0f);
  }

  [Test]
  public void ACardWithNoClockHoldsStill() {
    var reading = new CardFlipCycle(0.0f, 0.36f).At(12.0f);

    reading.IsFaceUp.ShouldBeTrue();
    reading.IsTurning.ShouldBeFalse();
  }
}
