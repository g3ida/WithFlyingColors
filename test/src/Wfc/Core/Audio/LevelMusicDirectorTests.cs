namespace Wfc.Core.Audio.Test;

using System.Collections.Generic;
using Chickensoft.GoDotTest;
using Godot;
using Shouldly;
using Wfc.Core.Audio;

// A player that records what it was asked for instead of touching the audio bus, so the rules
// about which track a respawn returns to can be read off in one place.
internal sealed class FakeMusicTrackManager : IMusicTrackManager {
  public List<string> Played { get; } = [];
  public int StopCount { get; private set; }
  public string? CurrentTrack { get; private set; }
  public float PitchScale { get; private set; } = IMusicTrackManager.DEFAULT_PITCH_SCALE;

  public void Play(string name) {
    Played.Add(name);
    CurrentTrack = name;
  }

  public void Stop() {
    StopCount++;
    CurrentTrack = null;
  }

  public void SetPitchScale(float pitchScale) => PitchScale = pitchScale;

  public void SetPauseMenuEffect(bool isOn) { }
}

// The music a level owns and the music a respawn owes it. The bug this exists for: the track a
// death returned to was remembered process-wide, so a level died back into the previous one.
public class LevelMusicDirectorTests(Node testScene) : TestClass(testScene) {
  private const string LEVEL_TRACK = "cards";
  private const string MINIGAME_TRACK = "tetris";

  private FakeMusicTrackManager _music = default!;

  [Setup]
  public void Setup() => _music = new FakeMusicTrackManager();

  [Test]
  public void ALevelStartsOnItsOwnTrackAtTheDefaultPitch() {
    _music.SetPitchScale(1.4f);

    var director = new LevelMusicDirector(_music, LEVEL_TRACK);
    director.Start();

    _music.Played.ShouldBe(new[] { LEVEL_TRACK });
    _music.PitchScale.ShouldBe(IMusicTrackManager.DEFAULT_PITCH_SCALE);
  }

  // The regression: dying before the level's first checkpoint used to hand the player whatever
  // the last checkpoint of the previous level had been playing.
  [Test]
  public void DyingBeforeAnyCheckpointReturnsToTheLevelsOwnTrack() {
    var director = new LevelMusicDirector(_music, LEVEL_TRACK);
    director.Start();

    director.OnRespawn();

    _music.Played.ShouldBe(new[] { LEVEL_TRACK, LEVEL_TRACK });
  }

  // A room that brings its own music is entered through a checkpoint, so the checkpoint is what
  // makes the swap survive the deaths inside that room.
  [Test]
  public void DyingAfterAMidLevelSwapReturnsToTheSwappedTrackAndItsPitch() {
    var director = new LevelMusicDirector(_music, LEVEL_TRACK);
    director.Start();

    _music.Play(MINIGAME_TRACK);
    _music.SetPitchScale(1.2f);
    director.OnCheckpointReached();
    _music.SetPitchScale(1.6f);

    director.OnRespawn();

    _music.Played[^1].ShouldBe(MINIGAME_TRACK);
    _music.PitchScale.ShouldBe(1.2f);
  }

  [Test]
  public void APitchClimbInsideARoomIsUnwoundByTheRespawn() {
    var director = new LevelMusicDirector(_music, LEVEL_TRACK);
    director.Start();
    director.OnCheckpointReached();

    _music.SetPitchScale(1.5f);
    director.OnRespawn();

    _music.PitchScale.ShouldBe(IMusicTrackManager.DEFAULT_PITCH_SCALE);
  }

  // A run resumed from a save opens in the room it was saved in, not the one the level starts
  // with, so the restored baseline has to beat the level's own opening track.
  [Test]
  public void ARestoredRunPicksUpTheTrackItWasSavedOn() {
    var director = new LevelMusicDirector(_music, LEVEL_TRACK);
    director.Start();

    director.Restore(MINIGAME_TRACK, 1.4f);

    _music.Played[^1].ShouldBe(MINIGAME_TRACK);
    _music.PitchScale.ShouldBe(1.4f);
    director.CheckpointTrack.ShouldBe(MINIGAME_TRACK);
  }

  // A level that declares no track of its own is silent, and a respawn in it stays silent
  // rather than reviving the last thing the player happened to hear.
  [Test]
  public void ALevelWithNoTrackPlaysNothingAndRespawnsIntoSilence() {
    var director = new LevelMusicDirector(_music, "");
    director.Start();

    director.OnRespawn();

    _music.Played.ShouldBeEmpty();
    _music.StopCount.ShouldBe(1);
  }
}
