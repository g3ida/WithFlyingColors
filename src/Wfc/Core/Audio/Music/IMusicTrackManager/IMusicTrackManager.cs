namespace Wfc.Core.Audio;

public interface IMusicTrackManager {
  const float DEFAULT_PITCH_SCALE = 1.0f;

  string? CurrentTrack { get; }
  float PitchScale { get; }
  void Play(string name);
  void Stop();
  void SetPitchScale(float pitchScale);
  void SetPauseMenuEffect(bool isOn);
}
