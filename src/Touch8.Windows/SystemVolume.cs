using NAudio.CoreAudioApi;

namespace Touch8.Windows;

public readonly record struct VolumeState(float Level, bool Muted);

public sealed class SystemVolume : IDisposable
{
    private readonly MMDeviceEnumerator devices = new();

    public VolumeState Read()
    {
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var endpoint = device.AudioEndpointVolume;
        return new(endpoint.MasterVolumeLevelScalar, endpoint.Mute);
    }

    public void Set(float value)
    {
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var endpoint = device.AudioEndpointVolume;
        endpoint.MasterVolumeLevelScalar = Math.Clamp(value, 0, 1);
        if (value > 0 && endpoint.Mute)
            endpoint.Mute = false;
    }

    public void Dispose() => devices.Dispose();
}
