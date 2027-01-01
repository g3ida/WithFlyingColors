namespace Wfc.Core.Audio;

using System.Collections.Generic;
using Godot;
using Wfc.Core.Logger;
using Wfc.Utils.Attributes;

// The mixer, and only the mixer. What it owns is process-wide - the effects hung on the music
// bus, and one stream player per track it has loaded - which is what it outlives scene changes
// for. What a respawn should return to is not process-wide, and lives with the level that knows
// it: see LevelMusicDirector.
[ScenePath]
public partial class MusicTrackManager : Node2D, IMusicTrackManager {
  public partial class Track {
    public string Name { get; }
    public AudioStreamPlayer Stream { get; }
    public float Volume { get; }

    public Track(string name, AudioStreamPlayer stream, float volume) {
      Name = name;
      Stream = stream;
      Volume = volume;
    }
  }

  private enum State {
    STOPPED,
    FADE_IN,
    PLAYING,
    FADE_OUT
  }

  private Tween? _fadeTweener;

  private Dictionary<string, Track> _musicPool = new Dictionary<string, Track>();
  private Track? _currentTrack;
  private Track? _nextTrack;
  private float _pitchScale = IMusicTrackManager.DEFAULT_PITCH_SCALE;

  private const float FADE_DURATION = 1.0f;
  private const float FADE_VOLUME = -40.0f;

  private const string BUS_NAME = "music";
  private const int EFF_INDEX = 0;
  private const int NOTCH_EFF_INDEX = 1;

  // Looked up by name rather than pinned to a position in the layout. The bus order is a
  // resource the project is free to rearrange, and an effect added to the wrong bus says
  // nothing about it - the music simply stops answering the pause filter and the pitch.
  private static int BusIndex => AudioServer.GetBusIndex(BUS_NAME);

  private State _currentState = State.STOPPED;

  // The track a caller would have to ask for to hear what is playing now, which during a swap
  // is the one being faded in rather than the one on its way out.
  public string? CurrentTrack => (_nextTrack ?? _currentTrack)?.Name;

  public float PitchScale => _pitchScale;

  public override void _Ready() {
    ProcessMode = ProcessModeEnum.Always;
    AddPitchScaleEffect();
    AddNotchEffect();
    SetPauseMenuEffect(false);
  }

  private static void AddPitchScaleEffect() {
    var shift = new AudioEffectPitchShift {
      PitchScale = IMusicTrackManager.DEFAULT_PITCH_SCALE
    };
    AudioServer.AddBusEffect(BusIndex, shift, EFF_INDEX);
  }

  private static void AddNotchEffect() {
    var notch = new AudioEffectNotchFilter {
      Resonance = 0.05f
    };
    AudioServer.AddBusEffect(BusIndex, notch, NOTCH_EFF_INDEX);
  }

  public void SetPauseMenuEffect(bool isOn) {
    AudioServer.SetBusEffectEnabled(BusIndex, NOTCH_EFF_INDEX, isOn);
  }

  // Held rather than written straight through to the stream, because the stream that will carry
  // it may not be playing yet: a caller that sets the pitch during a swap is talking about the
  // track it just asked for, not the one still fading out.
  public void SetPitchScale(float pitchScale) {
    _pitchScale = pitchScale;
    ApplyPitchScale();
  }

  private void ApplyPitchScale() {
    var shift = (AudioEffectPitchShift)AudioServer.GetBusEffect(BusIndex, EFF_INDEX);
    shift.PitchScale = 1.0f / _pitchScale;
    if (_currentTrack != null) {
      _currentTrack.Stream.PitchScale = _pitchScale;
    }
  }

  public void LoadTrack(string name) {
    if (GameMusicTracks.Data.TryGetValue(name, out var track)) {
      AddTrack(name, track.Path, track.Volume);
    }
    else {
      Log.Error($"Invalid track name: {name}");
      return;
    }
  }

  public void AddTrack(string name, string path, float volume) {
    if (_musicPool.ContainsKey(name))
      return;

    var stream = GD.Load<AudioStream>(path);
    var audio_player = new AudioStreamPlayer {
      Stream = stream,
      StreamPaused = false,
      Bus = BUS_NAME,
      VolumeDb = volume
    };

    _musicPool[name] = new Track(name, audio_player, volume);
    AddChild(audio_player);
    audio_player.Owner = this;
  }

  public void RemoveTrack(string name) {
    if (!_musicPool.TryGetValue(name, out var value)) {
      Log.Error($"Invalid track name to remove: {name}");
      return;
    }

    // Freed, not merely detached. Dropping the pool entry is the last reference this side
    // holds, so a player left unfreed keeps itself and the stream it loaded for the rest of
    // the process with nothing able to reach it.
    RemoveChild(value.Stream);
    value.Stream.QueueFree();
    _musicPool.Remove(name);
  }

  // Loading is the player's own business: a caller that had to remember to load first got
  // silence and a log line for forgetting, and there was nothing else it could have wanted.
  public void Play(string name) {
    if (!_musicPool.ContainsKey(name)) {
      LoadTrack(name);
    }
    if (!_musicPool.TryGetValue(name, out var track)) {
      return;
    }
    if (_currentState == State.STOPPED) {
      _currentTrack = track;
      FadeIn();
    }
    else if (_currentState == State.FADE_IN) {
      _nextTrack = track;
      FadeOut();
    }
    else if (_currentState == State.FADE_OUT) {
      _nextTrack = track;
    }
    else if (_currentState == State.PLAYING && _currentTrack?.Name != track.Name) {
      _nextTrack = track;
      FadeOut();
    }
  }

  public void Stop() {
    // The tween goes with the track it was fading. Left running it keeps writing volume onto a
    // stream nothing is listening to, and lands on a state machine that has moved on.
    _fadeTweener?.Kill();
    _fadeTweener = null;
    if (_currentTrack != null) {
      _currentTrack.Stream.Stop();
      _currentTrack = null;
      _nextTrack = null;
    }
    _currentState = State.STOPPED;
  }

  private void PrepareFadeTween() {
    _fadeTweener?.Kill();
    _fadeTweener = CreateTween();
    _fadeTweener.Connect(
      Tween.SignalName.Finished,
      new Callable(this, nameof(OnTweenCompleted)),
      flags: (uint)ConnectFlags.OneShot
    );
  }

  private void FadeOut() {
    PrepareFadeTween();
    _currentState = State.FADE_OUT;
    if (_currentTrack != null) {
      var duration = FADE_DURATION * (_currentTrack.Stream.VolumeDb - FADE_VOLUME + 1.0f) / (_currentTrack.Volume - FADE_VOLUME + 1.0f);
      _fadeTweener?.TweenProperty(_currentTrack.Stream, "volume_db", FADE_VOLUME, duration);
    }
    else {
      OnTweenCompleted();
    }
  }

  private void FadeIn() {
    PrepareFadeTween();
    if (_currentTrack != null) {
      _currentState = State.FADE_IN;
      _currentTrack.Stream.Play();
      _currentTrack.Stream.VolumeDb = FADE_VOLUME;
      ApplyPitchScale();
      _fadeTweener?.TweenProperty(_currentTrack.Stream, "volume_db", _currentTrack.Volume, FADE_DURATION).From(FADE_VOLUME);
    }
    else {
      _currentState = State.STOPPED;
    }
  }

  private void OnTweenCompleted() {
    if (_currentState == State.FADE_IN) {
      _currentState = State.PLAYING;
    }
    else if (_currentState == State.FADE_OUT) {
      _currentTrack?.Stream.Stop();
      if (_nextTrack != null) {
        _currentTrack = _nextTrack;
        _nextTrack = null;
        FadeIn();
      }
      else {
        _currentState = State.STOPPED;
        _currentTrack = null;
      }
    }
  }
}
