namespace Wfc.Entities.World.Cards;

using System;
using System.Collections.Generic;
using Chickensoft.AutoInject;
using Chickensoft.Introspection;
using Chickensoft.Sync.Primitives;
using Godot;
using Wfc.Core.Event;
using Wfc.Entities.World.Platforms;
using Wfc.Entities.World.Player;
using Wfc.Screens.Levels;
using Wfc.Skin;
using Wfc.Utils;
using Wfc.Utils.Attributes;
using Wfc.Utils.Colors;

// A playing card standing on edge as a platform, turning itself over on a clock. Face-up it wears
// one of the four colours and only that face of the cube may land on it; face-down it is the white
// of a card back, which is the ground's own colour and so safe for every face. Each time it comes
// back up it deals itself a new colour and the suit that goes with it.
//
// The card is solid throughout - it is never taken out from under the player - so what the turn
// costs is not a fall but a colour: the contact underneath the cube is dropped as the card goes
// edge-on and retaken as it opens out, which is what makes standing on a card that is about to
// deal a colour you cannot wear fatal. Leaving before it turns is the whole game.
//
// A card deals itself a fresh hand on every run, and a death does not rewind it: the row the player
// comes back to is turning where it was, dealing colours it has not dealt before. Nothing here is
// meant to be learned by heart - a card says what it is going to do, by blinking before it turns and
// by showing the colour it comes back up on, and a row that replayed the same hand would be crossed
// from memory rather than from what is on the table. Seed pins the hand anyway, for a scripted row
// and for the tests.
[Tool]
[ScenePath]
[Meta(typeof(IAutoNode))]
public partial class CardPlatform : StaticBody2D {
  private AutoChannel.Binding? _binding;

  #region Constants
  // The proportions of the card itself, all as shares of its own size so a card of any size is the
  // same card seen closer. The corner rounding and the rim on the back are read off the shorter
  // side, which is what keeps a rounded corner round rather than an ellipse.
  private const float CORNER_RADIUS_SHARE = 0.11f;
  private const float BACK_RIM_SHARE = 0.055f;
  private const float BACK_LATTICE_PITCH_SHARE = 0.19f;
  private const float BACK_LATTICE_WIDTH_SHARE = 0.032f;
  private const float SHADE_WIDTH_SHARE = 0.04f;

  // The printing on the face: one large suit in the middle and a small one in two opposite corners,
  // the far one upside down, which is how a card reads the same way up from either end.
  private const float CENTER_SUIT_SHARE = 0.55f;
  private const float PIP_SHARE = 0.17f;
  private const float PIP_INSET_SHARE = 0.13f;

  // What the back is printed in. Deliberately the ground's own white rather than anything taken
  // through the skin: a card back that wore a colour would read as a surface only one face may
  // land on, when it is the one surface in the row every face may.
  private static readonly Color BACK_RIM_COLOR = new Color(1.0f, 1.0f, 1.0f);
  private static readonly Color BACK_PANEL_COLOR = new Color(0.82f, 0.82f, 0.84f);

  // A card scaled to nothing at all is a transform Godot refuses to invert, and the turn passes
  // exactly through it.
  private const float MIN_FORESHORTENING = 0.002f;

  // The tell a card gives before it turns: it blinks, twice, over the last BlinkLead of its hold.
  // Two rather than one because a single blink is indistinguishable from the card having been
  // glanced at mid-frame, and a count is what the player is really reading - the second blink says
  // the turn is next rather than merely coming.
  //
  // Stepped rather than faded: a card that eased its way out reads as one already turning, and the
  // player has to be able to tell the warning from the thing it is warning about.
  private const int BLINK_COUNT = 2;
  private const float BLINK_OFF_SHARE = 0.45f;
  private const float BLINK_ALPHA = 0.3f;

  private const float MIN_SIZE = 8.0f;

  // Roughly what the cube stands, for the landing check. Mirrored rather than read off the player:
  // it is the one thing about the cube a card has to be authored against.
  private const float PLAYER_WIDTH = 95.4f;

  // How much of a card's own width the cube may hang over each end and still be said to have
  // somewhere to land.
  private const float LANDING_OVERHANG_SHARE = 0.25f;

  private static readonly StringName SizeParam = "u_size";
  private static readonly StringName RadiusParam = "u_radius";
  private static readonly StringName BodyParam = "u_body";
  private static readonly StringName RimParam = "u_rim";
  private static readonly StringName RimWidthParam = "u_rim_width";
  private static readonly StringName LatticeParam = "u_lattice";
  private static readonly StringName LatticeColorParam = "u_lattice_color";
  private static readonly StringName LatticePitchParam = "u_lattice_pitch";
  private static readonly StringName LatticeWidthParam = "u_lattice_width";
  private static readonly StringName ShadeWidthParam = "u_shade_width";
  #endregion Constants

  #region Dependencies
  public override void _Notification(int what) => this.Notify(what);

  [Dependency]
  public IGameLevel GameLevel => this.DependOn<IGameLevel>();

  // Held rather than asked for each tick, and the one thing the card reads off the cube.
  public void OnResolved() => _player = GameLevel.PlayerNode;
  #endregion Dependencies

  #region Exports
  // The card's footprint in pixels, which is also its collision box. Portrait by default, the way a
  // card is dealt: the cube lands on the short edge.
  [Export]
  public Vector2 Size {
    get => _size;
    set {
      _size = _evenSize(value);
      _applyShape();
    }
  }
  private Vector2 _size = new Vector2(160.0f, 224.0f);

  // How long the card holds each side before turning over. The turn is paid out of the end of that
  // hold rather than added to it, so a card really does turn over once every interval.
  [Export(PropertyHint.Range, "0.2,10,0.1,or_greater")]
  public float FlipInterval {
    get => _flipInterval;
    set {
      _flipInterval = Mathf.Max(value, CardFlipCycle.MIN_TURN_DURATION);
      _reread();
    }
  }
  private float _flipInterval = 3.0f;

  // How long the card spends turning over. It is the warning the player gets, and it is also what
  // has the colour underneath a standing cube judged again, so it is never allowed to reach zero.
  [Export(PropertyHint.Range, "0.1,2,0.02,or_greater")]
  public float TurnDuration {
    get => _turnDuration;
    set {
      _turnDuration = Mathf.Max(value, CardFlipCycle.MIN_TURN_DURATION);
      _reread();
    }
  }
  private float _turnDuration = 0.36f;

  // How long before the turn the card starts blinking. It is the whole of the warning the player
  // gets, and the crossing is designed around it: a card that dealt a lethal colour with no notice
  // would be read off its neighbours' phase rather than off itself. Set it to zero for a card that
  // turns without a word.
  [Export(PropertyHint.Range, "0,3,0.05,or_greater")]
  public float BlinkLead {
    get => _blinkLead;
    set {
      _blinkLead = Mathf.Max(value, 0.0f);
      _reread();
    }
  }
  private float _blinkLead = 0.9f;

  // How far ahead of the level's own clock this card runs. A row sets it from each card's place in
  // the row, which is what turns a line of cards into a wave rather than a wall.
  [Export]
  public float PhaseOffset {
    get => _phaseOffset;
    set {
      _phaseOffset = Mathf.Max(value, 0.0f);
      _reread();
    }
  }
  private float _phaseOffset;

  // Which hand this card is dealt. Left at zero it is dealt a fresh one every run, which is what a
  // row in a level wants: the crossing is read off the cards rather than remembered. Set it to pin
  // the hand - two cards sharing a seed deal the same colours in the same order as each other.
  [Export]
  public int Seed {
    get => _seed;
    set {
      _seed = value;
      _openHand();
    }
  }
  private int _seed;

  // Pinned rather than dealt fresh. Zero is not a hand a card can be dealt, so it is the one value
  // free to mean "no hand in particular".
  public const int UNPINNED = 0;
  #endregion Exports

  #region Fields
  private float _elapsed;
  private Player? _player;
  private bool _isSubscribed;
  // The exported setters fire while the scene is still loading, before there are any nodes to push
  // the new value into.
  private bool _isWired;

  // What is on the card now, so the groups and the contact are only rewritten when the card
  // actually turns rather than on every tick of the turn.
  private int _shownHold = int.MinValue;
  private bool _isTurning;
  private readonly RandomNumberGenerator _rng = new RandomNumberGenerator();
  private int _dealIndex;
  private int _colorIndex;

  private float _splashTimer = 10.0f;
  private Vector2 _contactPosition = Vector2.Zero;
  #endregion Fields

  #region Nodes
  [NodePath("Pivot")]
  private Node2D _pivotNode = default!;
  [NodePath("Pivot/Front")]
  private Node2D _frontNode = default!;
  [NodePath("Pivot/Front/Body")]
  private ColorRect _frontBodyNode = default!;
  [NodePath("Pivot/Front/CenterSuit")]
  private Sprite2D _centerSuitNode = default!;
  [NodePath("Pivot/Front/PipNear")]
  private Sprite2D _pipNearNode = default!;
  [NodePath("Pivot/Front/PipFar")]
  private Sprite2D _pipFarNode = default!;
  [NodePath("Pivot/Back")]
  private ColorRect _backNode = default!;
  [NodePath("CollisionShape")]
  private CollisionShape2D _collisionShapeNode = default!;
  [NodePath("Area2D")]
  private Area2D _areaNode = default!;
  [NodePath("FlipSfx")]
  private AudioStreamPlayer2D _flipSfxNode = default!;
  [NodePath("Area2D/ColorAreaShape")]
  private CollisionShape2D _colorAreaShapeNode = default!;
  #endregion Nodes

  public CardFlipCycle Cycle => new CardFlipCycle(FlipInterval, TurnDuration);

  // Which colour the card is dealing, whether or not it is the side facing up. Neutral while the
  // back is showing is not a property of the deal - it is what the back is.
  public string DealtColorGroup => ColorUtils.COLOR_GROUPS[_colorIndex];

  // What the card is showing, rather than what its clock says: these are read off the side the
  // colour area was last set from, so nothing can report a card as safe a frame before the area
  // underneath the cube agrees.
  public bool IsFaceUp => (_shownHold & 1) == 0;

  public bool IsTurning => _isTurning;

  // What the cube is judged against right now: the dealt colour while the face is up, and nothing
  // in particular while the back is.
  public string LandingGroup => IsFaceUp ? DealtColorGroup : FlatPlatform.NEUTRAL;

  public override void _Ready() {
    base._Ready();
    this.WireNodes();
    _isWired = true;

    _deal();
    _applyShape();

    if (Engine.IsEditorHint()) {
      SetPhysicsProcess(false);
    }
    // Nothing to feed the shader until something lands; OnPlayerLanded turns this back on.
    SetProcess(false);
  }

  public override void _EnterTree() {
    base._EnterTree();
    if (Engine.IsEditorHint() || _isSubscribed) {
      return;
    }
    _binding ??= GameEvents.Instance.Channel.Bind()
      .On((in IGameEvents.PlayerLandedOn m) => _onPlayerLanded(m.Area, m.Position));

    _isSubscribed = true;
  }

  public override void _ExitTree() {
    base._ExitTree();
    if (!_isSubscribed) {
      return;
    }
    _binding?.Dispose();
    _binding = null;
    _isSubscribed = false;
  }

  public override string[] _GetConfigurationWarnings() {
    var warnings = new List<string>();

    // Scale is what the turn itself is drawn with, so a card left scaled would open out to the
    // wrong width and its rounding and rim would come out a different size from its neighbours'.
    if (!Scale.IsEqualApprox(Vector2.One)) {
      warnings.Add("Scale is what the turn is drawn with, and it stretches the rounding and the rim out of step with the other cards. Leave Scale at (1, 1) and set Size instead.");
    }

    if (Size.X < PLAYER_WIDTH * (1.0f - LANDING_OVERHANG_SHARE)) {
      warnings.Add("The card is narrower than the cube has to put down on it, so a landing hangs over both ends at once. Widen Size.X.");
    }

    if (TurnDuration >= FlipInterval) {
      warnings.Add("TurnDuration fills the whole hold, so the card never settles on a side long enough to be read. Shorten it, or lengthen FlipInterval.");
    }
    else if (BlinkLead >= FlipInterval - TurnDuration) {
      warnings.Add("BlinkLead covers the whole time the card stands still, so it blinks from the moment it settles and the warning says nothing about when the turn is due. Shorten it, or lengthen FlipInterval.");
    }

    return [.. warnings];
  }

  public override void _PhysicsProcess(double delta) {
    // The row holds still while the cube is dying, so it is not turning over behind the explosion.
    // Read off the cube rather than latched from a PlayerDying message: that message is a hazard
    // reporting a contact, not the cube saying it is done for - the cube discards some of them
    // outright, a gem being collected by the wrong face among them - and a card that latched on one
    // and waited for a respawn to release it would stop turning for the rest of the level with the
    // player still walking around on it.
    if (_player is not null && _player.IsDying()) {
      return;
    }
    _elapsed += (float)delta;
    _applyReading(_readingNow());
  }

  public override void _Process(double delta) {
    base._Process(delta);
    if (Engine.IsEditorHint()) {
      return;
    }

    _splashTimer += (float)delta;

    var camera = GameLevel.CameraNode;
    if (camera != null && _shownMaterial() is ShaderMaterial material) {
      PlatformSplash.Write(material, camera, ToGlobal(_contactPosition), _splashTimer);
    }

    if (_splashTimer > PlatformSplash.Duration) {
      SetProcess(false);
    }
  }

  private CardFlipCycle.Reading _readingNow() => Cycle.At(_elapsed + PhaseOffset);

  // The card as it is first dealt onto the table. Only ever on the way in - a respawn does not come
  // through here, because a row that started over would be the same row every time it killed
  // somebody.
  private void _deal() {
    _elapsed = 0.0f;
    _openHand();
    // Nothing about the card has been drawn for this hand yet, so the first reading has to be
    // applied whatever it happens to match.
    _shownHold = int.MinValue;
    var opening = _readingNow();
    // A row opening is not a row that has just turned - the cards are dealt as they stand - so a
    // card whose phase puts it mid-turn at the start is not sounded.
    _isTurning = opening.IsTurning;
    _applyReading(opening);
  }

  private void _applyReading(CardFlipCycle.Reading reading) {
    if (!_isWired) {
      return;
    }

    _pivotNode.Scale = new Vector2(Mathf.Max(reading.Foreshortening, MIN_FORESHORTENING), 1.0f);
    _pivotNode.Modulate = new Color(1.0f, 1.0f, 1.0f, _blinkAlpha(reading));

    if (reading.ShownHold == _shownHold && reading.IsTurning == _isTurning) {
      return;
    }
    var wasTurning = _isTurning;
    _shownHold = reading.ShownHold;
    _isTurning = reading.IsTurning;

    // The card is heard from where it stands rather than through the sound bank, so a row deals its
    // flips as a rhythm passing along it and the rows the player is nowhere near stay quiet.
    if (reading.IsTurning && !wasTurning && !Engine.IsEditorHint()) {
      _flipSfxNode.Play();
    }

    _dealTo(reading.Deal);
    _frontNode.Visible = reading.IsFaceUp;
    _backNode.Visible = !reading.IsFaceUp;
    if (reading.IsFaceUp) {
      _applyDeal();
    }
    _applyContact(reading);
  }

  // The blink itself, as the share of the card that is drawn: on the card rather than under it, so
  // a card warning of its turn is still exactly the surface it was, wearing the colour it was, for
  // as long as it stands.
  //
  // Only a card showing its back gives the tell. A warning is about what the turn is going to cost,
  // and only one of the two turns costs anything: a card going face-down is going neutral, which no
  // face has to be ready for, while a back coming up is a colour arriving under whoever is standing
  // there. Blinking on both would spend the signal on the safe half of the cycle and leave the
  // player reading a row that flashes at them constantly.
  private float _blinkAlpha(CardFlipCycle.Reading reading) {
    if (reading.IsFaceUp) {
      return 1.0f;
    }
    var progress = reading.WarningProgress(BlinkLead);
    if (progress <= 0.0f) {
      return 1.0f;
    }
    var blink = progress * BLINK_COUNT;
    return blink - Mathf.Floor(blink) < BLINK_OFF_SHARE ? BLINK_ALPHA : 1.0f;
  }

  // Which colours the cube may bring down onto the card, and whether the card is there to be
  // touched at all. Both change together, and the order matters: the groups are written while the
  // area is gone, so the contact the cube retakes as the card opens out is judged against the
  // colour that is now on it.
  //
  // Taking the area away for the turn is not decoration. A colour group swapped underneath a
  // resting cube says nothing to it - contact is judged as an area is entered, never while one is
  // stood in - so without the area dropping out and coming back, a card could deal a lethal colour
  // under the player's feet and nothing at all would happen.
  //
  // The shape is what goes, rather than the area's own monitorable flag: clearing that leaves every
  // overlap the area is already in exactly where it was, so the cube goes on standing in a contact
  // it was never charged for.
  private void _applyContact(CardFlipCycle.Reading reading) {
    _setColorGroups(_areaNode, reading.IsFaceUp ? DealtColorGroup : string.Empty);
    _colorAreaShapeNode.SetDeferred(CollisionShape2D.PropertyName.Disabled, reading.IsTurning);
  }

  private void _applyDeal() {
    if (!_isWired) {
      return;
    }

    var skin = SkinManager.Instance.CurrentSkin;
    var skinColor = GameSkin.ColorGroupToSkinColor(DealtColorGroup);
    if (_frontBodyNode.Material is ShaderMaterial material) {
      material.SetShaderParameter(BodyParam, skin.GetColor(skinColor, SkinColorIntensity.Basic));
    }

    var ink = skin.GetColor(skinColor, SkinColorIntensity.ExtremelyDark);
    var texture = CardSuits.TextureOf(DealtColorGroup);
    foreach (var pip in _suitNodes()) {
      pip.Texture = texture;
      pip.Modulate = ink;
    }
    _applySuitLayout();
  }

  // The card is dealt forward one hand at a time by stepping round the four colours rather than
  // rolling one outright, because what a hand may not be is the one before it: a card that turned
  // over and came back the same colour reads as a card that did not turn at all.
  private void _dealTo(int deal) {
    while (_dealIndex < deal) {
      _dealIndex++;
      _colorIndex = (_colorIndex + 1 + _rng.RandiRange(0, ColorUtils.COLOR_GROUPS.Length - 2)) % ColorUtils.COLOR_GROUPS.Length;
    }
  }

  private void _openHand() {
    if (Seed == UNPINNED) {
      _rng.Randomize();
    }
    else {
      _rng.Seed = (ulong)Seed;
    }
    _dealIndex = 0;
    _colorIndex = _rng.RandiRange(0, ColorUtils.COLOR_GROUPS.Length - 1);
  }

  private IEnumerable<Sprite2D> _suitNodes() {
    yield return _centerSuitNode;
    yield return _pipNearNode;
    yield return _pipFarNode;
  }

  private ShaderMaterial? _shownMaterial() =>
    (_frontNode.Visible ? _frontBodyNode.Material : _backNode.Material) as ShaderMaterial;

  private void _onPlayerLanded(Node area, Vector2 position) {
    if (area != _areaNode) {
      return;
    }
    _splashTimer = 0.0f;
    _contactPosition = ToLocal(position);
    SetProcess(true);
  }

  private void _applyShape() {
    if (!_isWired) {
      return;
    }

    var topLeft = -Size / 2.0f;
    _frontBodyNode.Position = topLeft;
    _frontBodyNode.Size = Size;
    _backNode.Position = topLeft;
    _backNode.Size = Size;

    _resizeShape(_collisionShapeNode, Size);
    // Exactly on the body, the way every other surface the cube can land on sets its colour area:
    // any higher and the cube's side faces enter it while it stands correctly on the top.
    _resizeShape(_colorAreaShapeNode, Size);

    var shortest = Mathf.Min(Size.X, Size.Y);
    var radius = shortest * CORNER_RADIUS_SHARE;
    var shade = shortest * SHADE_WIDTH_SHARE;

    if (_frontBodyNode.Material is ShaderMaterial front) {
      front.SetShaderParameter(SizeParam, Size);
      front.SetShaderParameter(RadiusParam, radius);
      front.SetShaderParameter(RimWidthParam, 0.0f);
      front.SetShaderParameter(LatticeParam, 0.0f);
      front.SetShaderParameter(ShadeWidthParam, shade);
    }

    if (_backNode.Material is ShaderMaterial back) {
      back.SetShaderParameter(SizeParam, Size);
      back.SetShaderParameter(RadiusParam, radius);
      back.SetShaderParameter(BodyParam, BACK_PANEL_COLOR);
      back.SetShaderParameter(RimParam, BACK_RIM_COLOR);
      back.SetShaderParameter(RimWidthParam, shortest * BACK_RIM_SHARE);
      back.SetShaderParameter(LatticeParam, 1.0f);
      back.SetShaderParameter(LatticeColorParam, BACK_RIM_COLOR);
      back.SetShaderParameter(LatticePitchParam, shortest * BACK_LATTICE_PITCH_SHARE);
      back.SetShaderParameter(LatticeWidthParam, shortest * BACK_LATTICE_WIDTH_SHARE);
      back.SetShaderParameter(ShadeWidthParam, shade);
    }

    _applySuitLayout();

    if (Engine.IsEditorHint()) {
      UpdateConfigurationWarnings();
    }
  }

  // The printing is laid out against the card rather than against the textures, which are all
  // different shapes: each is fitted into a square of the same size so a diamond and a heart print
  // as large as each other rather than as tall as each other.
  private void _applySuitLayout() {
    if (!_isWired) {
      return;
    }

    var shortest = Mathf.Min(Size.X, Size.Y);
    _fitSuit(_centerSuitNode, shortest * CENTER_SUIT_SHARE);
    _fitSuit(_pipNearNode, shortest * PIP_SHARE);
    _fitSuit(_pipFarNode, shortest * PIP_SHARE);

    _centerSuitNode.Position = Vector2.Zero;
    var inset = new Vector2(Size.X * PIP_INSET_SHARE, Size.Y * PIP_INSET_SHARE);
    _pipNearNode.Position = (-Size / 2.0f) + inset;
    _pipFarNode.Position = (Size / 2.0f) - inset;
  }

  private static void _fitSuit(Sprite2D sprite, float span) {
    var texture = sprite.Texture;
    if (texture == null) {
      return;
    }
    var size = texture.GetSize();
    var longest = Mathf.Max(size.X, size.Y);
    sprite.Scale = Vector2.One * (longest > 0.0f ? span / longest : 1.0f);
  }

  // A centred box with an odd size puts its own edges on half-pixels however carefully it is
  // placed, so the size is held even.
  private static Vector2 _evenSize(Vector2 size) {
    var even = (size.Round() / 2.0f).Ceil() * 2.0f;
    return new Vector2(Mathf.Max(even.X, MIN_SIZE), Mathf.Max(even.Y, MIN_SIZE));
  }

  // Anything the four colour groups do not name is neutral, and a neutral surface answers to every
  // face rather than to none.
  private static void _setColorGroups(Area2D area, string group) {
    foreach (var colorGroup in ColorUtils.COLOR_GROUPS) {
      if (area.IsInGroup(colorGroup)) {
        area.RemoveFromGroup(colorGroup);
      }
    }

    if (Array.IndexOf(ColorUtils.COLOR_GROUPS, group) >= 0) {
      area.AddToGroup(group);
      return;
    }
    foreach (var colorGroup in ColorUtils.COLOR_GROUPS) {
      area.AddToGroup(colorGroup);
    }
  }

  private static void _resizeShape(CollisionShape2D collisionShape, Vector2 size) {
    if (collisionShape.Shape is RectangleShape2D rectangle) {
      rectangle.Size = size;
    }
  }

  // Nothing about the clock can be re-read once the level is playing, so the only thing listening
  // is the editor.
  private void _reread() {
    if (Engine.IsEditorHint()) {
      UpdateConfigurationWarnings();
    }
  }
}
