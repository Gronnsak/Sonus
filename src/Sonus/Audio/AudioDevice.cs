namespace Sonus.Audio;

/// Something with a volume slider, a mute button and a level meter: the output device or an app.
public interface IVolumeChannel
{
    string Name { get; }
    /// 0..1, as Windows shows it (x 100 = the number in the Windows mixer).
    float Volume { get; }
    bool Muted { get; }
    /// Current peak level 0..1 of what this channel plays.
    float Peak { get; }
    void SetVolume(float volume);
    void SetMuted(bool muted);
}

/// The output endpoint (headset, speakers): master volume, mute and the device's level meter.
/// A call that fails (device unplugged) marks it Failed; the mixer then picks the device again.
public sealed class AudioDevice : IVolumeChannel, IDisposable
{
    readonly IMMDevice? _device;
    readonly IAudioEndpointVolume? _volume;
    readonly IAudioMeterInformation? _meter;
    static Guid _context = Guid.NewGuid();
    readonly bool _demo;
    float _demoVolume, _demoPeak;

    internal AudioDevice(IMMDevice device, string id)
    {
        _device = device;
        Id = id;
        FullName = CoreAudio.ReadString(device, CoreAudio.DeviceFriendlyName) ?? "Output device";
        Name = CoreAudio.ShortName(CoreAudio.ReadString(device, CoreAudio.DeviceDescription), FullName);
        FormFactor = CoreAudio.ReadInt(device, CoreAudio.FormFactor, 10);
        try { _volume = CoreAudio.Activate<IAudioEndpointVolume>(device, CoreAudio.IidAudioEndpointVolume); } catch { Failed = true; }
        try { _meter = CoreAudio.Activate<IAudioMeterInformation>(device, CoreAudio.IidAudioMeterInformation); } catch { }
    }

    /// Developer aid (--demo, README pictures): a made-up device with no Windows endpoint behind it.
    internal AudioDevice(string name, int formFactor, float volume, float peak)
    {
        Id = "demo";
        Name = FullName = name;
        FormFactor = formFactor;
        _demo = true;
        _demoVolume = volume;
        _demoPeak = peak;
    }

    public string Id { get; }
    /// Short name, e.g. "Arctis 7".
    public string Name { get; }
    /// Windows' full name, e.g. "Headphones (Arctis 7 Game)".
    public string FullName { get; }
    public bool Failed { get; private set; }
    /// EndpointFormFactor: picks the icon (headset, display, speakers).
    public int FormFactor { get; }

    public float Volume
    {
        get
        {
            if (_demo) return _demoVolume;
            if (_volume is null) return 0;
            try { _volume.GetMasterVolumeLevelScalar(out float v); return v; }
            catch { Failed = true; return 0; }
        }
    }

    public bool Muted
    {
        get
        {
            if (_volume is null) return false;
            try { _volume.GetMute(out bool m); return m; }
            catch { Failed = true; return false; }
        }
    }

    public float Peak
    {
        get
        {
            if (_demo) return _demoPeak;
            if (_meter is null) return 0;
            try { _meter.GetPeakValue(out float p); return p; }
            catch { return 0; }
        }
    }

    /// Master level in dB and the endpoint's hardware support mask (developer aids).
    internal string DescribeVolume()
    {
        try
        {
            _volume!.GetMasterVolumeLevel(out float db);
            _volume.QueryHardwareSupport(out int hw);
            int meterHw = 0;
            _meter?.QueryHardwareSupport(out meterHw);
            return $"master {db:0.0} dB (x{Math.Pow(10, db / 20):0.000}), volume hardware mask 0x{hw:X}, meter hardware mask 0x{meterHw:X}";
        }
        catch (Exception ex) { return ex.Message; }
    }

    public void SetVolume(float volume)
    {
        if (_demo) { _demoVolume = Math.Clamp(volume, 0f, 1f); return; }
        try { _volume?.SetMasterVolumeLevelScalar(Math.Clamp(volume, 0f, 1f), ref _context); }
        catch { Failed = true; }
    }

    public void SetMuted(bool muted)
    {
        try { _volume?.SetMute(muted, ref _context); }
        catch { Failed = true; }
    }

    public void Dispose()
    {
        CoreAudio.Release(_meter);
        CoreAudio.Release(_volume);
        CoreAudio.Release(_device);
    }
}
