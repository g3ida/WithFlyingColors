namespace Wfc.Entities.World.Cards;

using Godot;

// The clock a card turns on, as pure arithmetic: given the time a card has been running, which side
// it is holding and how far through a turn it is. Nothing here touches a node, so the rhythm a row
// of cards deals can be read off without playing the level.
//
// A card holds one side for Interval and spends the last TurnDuration of that hold turning over, so
// "flips every Interval seconds" is literally true and the turn is what the wait is paid out in
// rather than something added on top of it. Holds are counted from the row's own start: even holds
// are face-up, odd ones face-down, so a full round of the cycle is two of them.
public readonly record struct CardFlipCycle(float Interval, float TurnDuration) {
  // What a card is doing at one instant. Hold is the side being held, which is the side being
  // turned away from once the turn has started - what is actually drawn is ShownHold.
  public readonly record struct Reading(int Hold, bool IsTurning, float TurnProgress, float TimeToTurn) {
    // A card turning over shows the side it is leaving until it is edge-on, and the side it is
    // arriving at from there.
    public int ShownHold => IsTurning && TurnProgress >= 0.5f ? Hold + 1 : Hold;

    public bool IsFaceUp => (ShownHold & 1) == 0;

    // How wide the card is drawn, as a share of its own width: it closes to nothing halfway
    // through the turn and opens back out on the other side.
    public float Foreshortening => IsTurning ? Mathf.Abs((TurnProgress * 2.0f) - 1.0f) : 1.0f;

    // Which deal is on the card. A face-down hold still belongs to the deal it has just covered
    // up, so the number only moves as the card opens back out - which is exactly when the new
    // colour and suit are meant to appear.
    public int Deal => ShownHold >> 1;

    // How much of the warning window the card has already spent, as a share of a window of the
    // given length, or zero while there is still longer than that to go. What the card blinks off.
    public float WarningProgress(float lead) =>
      IsTurning || lead <= 0.0f || TimeToTurn >= lead ? 0.0f : (lead - TimeToTurn) / lead;
  }

  // A turn is also what has the colour under a standing cube judged again, so a card that turned
  // instantly would change colour underneath the player without the contact ever being retaken.
  // Held to a few frames rather than allowed to reach zero.
  public const float MIN_TURN_DURATION = 0.1f;

  public float Period => Interval * 2.0f;

  // How long a card actually spends turning: never longer than the hold it is paid out of, and
  // never so short that the turn passes between two physics frames.
  public float EffectiveTurnDuration => Mathf.Clamp(TurnDuration, MIN_TURN_DURATION, Interval);

  public Reading At(float time) {
    if (Interval <= 0.0f) {
      return new Reading(0, false, 0.0f, float.PositiveInfinity);
    }

    var turn = EffectiveTurnDuration;
    var hold = Mathf.FloorToInt(time / Interval);
    var into = time - (hold * Interval);
    var settled = Interval - turn;
    return into < settled
      ? new Reading(hold, false, 0.0f, settled - into)
      : new Reading(hold, true, (into - settled) / turn, 0.0f);
  }
}
