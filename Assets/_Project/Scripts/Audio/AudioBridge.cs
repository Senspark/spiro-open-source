using UnityEngine;

/// <summary>
/// Mock audio bridge singleton. In Cocos, audio was streamed via React Native bridge.
/// In Unity standalone, replace internals with real AudioSource / streaming when ready.
/// </summary>
public class AudioBridge
{
    private static AudioBridge instance;
    public static AudioBridge Instance => instance ??= new AudioBridge();

    public void GetAudioStatus()
    {
        LogManager.Log("[AudioBridge] GetAudioStatus");
    }

    public void PlayWithDuration(string name, float durationMs)
    {
        LogManager.Log($"[AudioBridge] Play: {name}, duration={durationMs}ms");
    }

    public void Pause()
    {
        LogManager.Log("[AudioBridge] Pause");
    }

    public void Resume()
    {
        LogManager.Log("[AudioBridge] Resume");
    }

    public void Stop()
    {
        LogManager.Log("[AudioBridge] Stop");
    }

    public void Seek(float seconds)
    {
        LogManager.Log($"[AudioBridge] Seek: {seconds}s");
    }

    public void DownloadTrack(string audioKey)
    {
        LogManager.Log($"[AudioBridge] DownloadTrack: {audioKey}");
    }
}
