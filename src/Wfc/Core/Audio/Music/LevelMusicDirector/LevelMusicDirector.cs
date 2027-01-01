namespace Wfc.Core.Audio;

// What a respawn should hear. The player is process-wide because a bus and its streams are;
// this is not, and belongs to the level that declared the track. Held anywhere longer-lived, a
// run that dies before reaching its first checkpoint comes back to whatever the last checkpoint
// of the previous level left behind.
public sealed class LevelMusicDirector {
  private readonly IMusicTrackManager _musicTrackManager;
  private readonly string? _levelTrack;
  private string? _checkpointTrack;
  private float _checkpointPitchScale = IMusicTrackManager.DEFAULT_PITCH_SCALE;

  public LevelMusicDirector(IMusicTrackManager musicTrackManager, string? levelTrack) {
    _musicTrackManager = musicTrackManager;
    _levelTrack = string.IsNullOrEmpty(levelTrack) ? null : levelTrack;
    _checkpointTrack = _levelTrack;
  }

  public string? CheckpointTrack => _checkpointTrack;

  public float CheckpointPitchScale => _checkpointPitchScale;

  // A resumed run picks up at the checkpoint it was saved on, music included: the room the
  // player is standing in may not be the one the level opens with.
  public void Restore(string? track, float pitchScale) {
    _checkpointTrack = string.IsNullOrEmpty(track) ? null : track;
    _checkpointPitchScale = pitchScale;
    OnRespawn();
  }

  public void Start() {
    _musicTrackManager.SetPitchScale(IMusicTrackManager.DEFAULT_PITCH_SCALE);
    if (_levelTrack == null) {
      return;
    }
    _musicTrackManager.Play(_levelTrack);
  }

  // A checkpoint is where the run is worth keeping, music included: a level that swaps its own
  // track partway through - the pool, the brick breaker - hands the player one on the way in,
  // and the swap has to survive the deaths that follow it.
  public void OnCheckpointReached() {
    _checkpointTrack = _musicTrackManager.CurrentTrack ?? _levelTrack;
    _checkpointPitchScale = _musicTrackManager.PitchScale;
  }

  public void OnRespawn() {
    _musicTrackManager.SetPitchScale(_checkpointPitchScale);
    if (_checkpointTrack == null) {
      _musicTrackManager.Stop();
      return;
    }
    _musicTrackManager.Play(_checkpointTrack);
  }
}
