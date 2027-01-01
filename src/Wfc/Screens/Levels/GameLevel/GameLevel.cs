namespace Wfc.Screens.Levels;

using System;
using Chickensoft.AutoInject;
using Chickensoft.Introspection;
using Chickensoft.Sync.Primitives;
using Godot;
using Wfc.Core.Audio;
using Wfc.Core.Event;
using Wfc.Core.Persistence;
using Wfc.Core.Serialization;
using Wfc.Entities.HUD;
using Wfc.Entities.World.Camera;
using Wfc.Entities.World.Cutscenes;
using Wfc.Entities.World.Gems;
using Wfc.Entities.World.Player;
using Wfc.Screens.Levels;
using Wfc.Utils;
using Wfc.Utils.Attributes;

[Meta(typeof(IAutoNode))]
public partial class GameLevel :
  Node2D,
  IGameLevel,
  IPersistent,
  IProvide<IGameLevel>,
  IProvide<IGameRepo> {
  public override void _Notification(int what) => this.Notify(what);
  [Export]
  public string Track { get; set; } = default!;
  // How long the intro cutscene walks the player forward when this level starts from
  // its beginning. Per level, because spawns differ: a level whose spawn hangs in the
  // air or sits near a ledge sets zero rather than walking the player blind.
  [Export]
  public float IntroWalkTime { get; set; } = 1.2f;
  [NodePath("Cutscene")]
  private Cutscene _cutsceneNode = default!;
  [NodePath("Player")]
  private Player _playerNode = default!;
  [NodePath("Camera2D")]
  private GameCamera _cameraNode = default!;
  [NodePath("Camera2D/PauseMenu")]
  private PauseMenu _pauseMenuNode = default!;
  [NodePath("HUD/GemContainerHUD")]
  private GemsHUDContainer _gemsHUDContainerNode = default!;

  public LevelId LevelId { get; set; }

  private LevelMusicDirector? _musicDirector;
  private AutoChannel.Binding? _checkpointBinding;
  private MusicSaveData? _restoredMusic;

  private sealed record MusicSaveData(string? Track = null, float PitchScale = IMusicTrackManager.DEFAULT_PITCH_SCALE);

  public void OnResolved() {
    _musicDirector = new LevelMusicDirector(MusicTrackManager, Track);
    _musicDirector.Start();
    // Only reached when a slot was loaded before dependencies resolved; a load that lands
    // after this has a director to talk to and applies itself.
    if (_restoredMusic != null) {
      _musicDirector.Restore(_restoredMusic.Track, _restoredMusic.PitchScale);
      _restoredMusic = null;
    }
    _applyBankedGems();
  }

  // Gems this level has already given up stay given up: the HUD opens with their slots
  // filled, and the ones still standing in the world are left as ghosts of themselves.
  // Runs here rather than in the gems' own _Ready because only the level knows which
  // level it is, and the slot is not readable until dependencies resolve.
  private void _applyBankedGems() {
    var bankedGems = SaveManager.GetSlotMetaData()?.GemsCollectedIn(LevelId);
    if (bankedGems == null || bankedGems.Count == 0) {
      return;
    }

    _gemsHUDContainerNode.MarkAlreadyCollected(bankedGems);
    foreach (var gem in this.FindDescendants<Gem>()) {
      if (bankedGems.Contains(gem.GroupName)) {
        gem.MarkAlreadyCollected();
      }
    }
  }

  [Dependency]
  public IMusicTrackManager MusicTrackManager => this.DependOn<IMusicTrackManager>();

  [Dependency]
  public ISaveManager SaveManager => this.DependOn<ISaveManager>();

  public Player PlayerNode => _playerNode;

  public GameCamera CameraNode => _cameraNode;

  public Cutscene CutsceneNode => _cutsceneNode;

  public PauseMenu PauseMenuNode => _pauseMenuNode;

  public GemsHUDContainer GemsHUDContainerNode => _gemsHUDContainerNode;

  public override void _EnterTree() {
    base._EnterTree();
    this.WireNodes();
    this.Provide();
    _checkpointBinding ??= GameEvents.Instance.Channel.Bind()
      .On((in IGameEvents.CheckpointReached _) => _musicDirector?.OnCheckpointReached())
      .On((in IGameEvents.CheckpointLoaded _) => _musicDirector?.OnRespawn());
  }

  public override void _ExitTree() {
    base._ExitTree();
    _checkpointBinding?.Dispose();
    _checkpointBinding = null;
    MusicTrackManager.Stop();
  }

  public override void _Ready() {
    base._Ready();
    AddToGroup(IPersistent.PERSISTENT_GROUP_NAME);
    SetProcess(false);
    GameRepo.SetPlayer(_playerNode);
    // The level knows which level it is; the menu inside it does not, and the
    // entries it offers depend on that.
    _pauseMenuNode.ConfigureForLevel(LevelId);
  }

  // The music a resumed run comes back to is the level's, because the level is what a save
  // belongs to: held anywhere longer-lived it outlives the run that wrote it.
  public string GetSaveId() => GetPath();

  public string Save(ISerializer serializer) =>
    serializer.Serialize(new MusicSaveData(
      _musicDirector?.CheckpointTrack,
      _musicDirector?.CheckpointPitchScale ?? IMusicTrackManager.DEFAULT_PITCH_SCALE
    ));

  public void Load(ISerializer serializer, string data) {
    _restoredMusic = serializer.Deserialize<MusicSaveData>(data);
    if (_restoredMusic == null) {
      return;
    }
    _musicDirector?.Restore(_restoredMusic.Track, _restoredMusic.PitchScale);
  }

  public IGameLevel Value() => this;

  public IGameRepo GameRepo => Levels.GameRepo.Instance;
  IGameRepo IProvide<IGameRepo>.Value() => GameRepo;
}
