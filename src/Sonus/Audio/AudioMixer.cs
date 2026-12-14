namespace Sonus.Audio;

/// One WASAPI session (an app can have several: one per process or stream).
internal sealed class Session : IDisposable
{
    readonly IAudioSessionControl2 _control;
    readonly ISimpleAudioVolume _volume;
    readonly IAudioMeterInformation _meter;
    static Guid _context = Guid.NewGuid();

    public Session(string instanceId, IAudioSessionControl2 control, AppInfo app, int pid)
    {
        InstanceId = instanceId;
        _control = control;
        _volume = (ISimpleAudioVolume)control;            // QueryInterface on the session control
        _meter = (IAudioMeterInformation)control;
        App = app;
        Pid = pid;
        RefreshState();
    }

    public string InstanceId { get; }
    public AppInfo App { get; }
    public int Pid { get; }
    public AudioSessionState State { get; private set; }
    /// Expired, or its process has exited (such sessions can linger as "inactive").
    public bool Gone { get; private set; }

    public void RefreshState()
    {
        try { _control.GetState(out var s); State = s; }
        catch { State = AudioSessionState.Expired; }
        Gone = State == AudioSessionState.Expired || (!App.IsSystem && !ProcessInfo.IsAlive(Pid));
    }

    /// The volume Windows plays the session at (below UserVolume while Fade lowers it).
    public float Volume
    {
        get { try { _volume.GetMasterVolume(out float v); return v; } catch { return 0; } }
    }

    /// The volume the user set: what the mixer's slider shows, and what the session goes back to after Fade.
    public float UserVolume => _userVolume ?? Volume;

    /// While Fade lowers the session: the volume it goes back to (also saved in lowered.json).
    internal float? LoweredFrom => _userVolume;

    float? _userVolume;
    float _duckGain = 1, _applied;

    /// Fade (AudioMixer.SetDuck): plays at the user's volume x gain; gain 1 puts the user's volume back.
    public void Duck(float gain)
    {
        if (gain >= 1f)
        {
            if (_userVolume is float back) WriteVolume(back);
            _userVolume = null;
            _duckGain = 1;
            return;
        }
        if (_userVolume is null) _userVolume = Volume;
        // Changed elsewhere meanwhile (Windows' mixer, the app itself): that is the user's volume now
        else if (Math.Abs(Volume - _applied) > 0.02f) _userVolume = Volume;
        _duckGain = gain;
        WriteVolume(_applied = _userVolume.Value * gain);
    }

    public bool Muted
    {
        get { try { _volume.GetMute(out bool m); return m; } catch { return false; } }
    }

    public float Peak
    {
        get { try { _meter.GetPeakValue(out float p); return p; } catch { return 0; } }
    }

    /// Peak from the last AudioMixer.SampleMeters (one read per frame, shared by the meter and the mirror check).
    public float LastPeak { get; private set; }
    public void ReadPeak() => LastPeak = Peak;

    /// Plays and is heard (active, not muted).
    public bool Plays => !Gone && !Muted && State == AudioSessionState.Active;

    /// LastPeak after the session's own volume (see AudioMixer.SessionMeterIsPreVolume).
    public float OwnLevel => LastPeak * (AudioMixer.SessionMeterIsPreVolume ? Volume : 1f);

    /// For a session that records the mix (MirrorsMix): the peak of what its process itself plays, from a
    /// ProcessMeter while the mixer is open (0 without one). Measured after the app's volume in the Windows mixer.
    public float ProcessPeak { get; internal set; }

    /// This session's meter copies the whole mix instead of the app's own sound: a recorder capturing the output
    /// with WASAPI loopback (Medal's replay buffer, Discord's echo cancellation). Windows lists such capture streams
    /// as sessions of the output device and gives them no mark, so it is recognised by its meter (SampleMeters).
    public bool MirrorsMix { get; private set; }
    int _mirrorEvidence;

    /// One sample where another app played with a level of its own: did this session's meter equal the device's?
    public void AddMirrorEvidence(bool equalsDevice)
    {
        _mirrorEvidence = Math.Clamp(_mirrorEvidence + (equalsDevice ? 1 : -1), -20, 20);
        if (_mirrorEvidence >= 8) MirrorsMix = true;
        else if (_mirrorEvidence <= -8) MirrorsMix = false;
    }

    public void SetVolume(float v)
    {
        v = Math.Clamp(v, 0f, 1f);
        if (_userVolume is null) WriteVolume(v);
        else
        {
            _userVolume = v;                                   // moved while Fade lowers it
            WriteVolume(_applied = v * _duckGain);
        }
    }

    void WriteVolume(float v) { try { _volume.SetMasterVolume(v, ref _context); } catch { } }
    public void SetMuted(bool m) { try { _volume.SetMute(m, ref _context); } catch { } }

    /// Everything Windows says about the session (developer aid --sessions).
    internal string Describe()
    {
        static string Get(Func<string?> f) { try { return f() ?? "(null)"; } catch (Exception ex) { return "!" + ex.GetType().Name; } }
        return string.Join("\n      ", new[]
        {
            $"pid {Pid} {App.Key} state={State} volume={Volume:0.00} muted={Muted} mirrors mix={MirrorsMix} (evidence {_mirrorEvidence})",
            "display: " + Get(() => { _control.GetDisplayName(out var v); return v; }),
            "icon: " + Get(() => { _control.GetIconPath(out var v); return v; }),
            "grouping: " + Get(() => { _control.GetGroupingParam(out var g); return g.ToString(); }),
            "session id: " + Get(() => { _control.GetSessionIdentifier(out var v); return v; }),
            "instance id: " + InstanceId,
            "meter channels: " + Get(() => { _meter.GetMeteringChannelCount(out int n); return n.ToString(); }),
        });
    }

    public void Dispose() => CoreAudio.Release(_control);   // one RCW: the volume and meter casts share it
}

/// One row in the mixer: every session of one app on the device. Volume and mute apply to all of them;
/// the meter shows the loudest.
public sealed class AppGroup : IVolumeChannel
{
    internal List<Session> Sessions { get; } = new();

    readonly AudioMixer _mixer;

    internal AppGroup(AppInfo app, AudioMixer mixer)
    {
        App = app;
        _mixer = mixer;
    }

    public AppInfo App { get; internal set; }
    public string Key => App.Key;
    public string Name => App.Name;
    public bool IsActive => Sessions.Any(s => s.State == AudioSessionState.Active);

    public float Volume => Demo?.Volume ?? (Sessions.Count > 0 ? Sessions[0].UserVolume : 0);
    public bool Muted => Demo?.Muted ?? (Sessions.Count > 0 && Sessions.All(s => s.Muted));

    /// Developer aid (--demo, README pictures): a made-up app's volume, mute and level (it has no sessions).
    internal (float Volume, bool Muted, float Peak)? Demo { get; set; }

    /// The app's level in the mix, from the peaks read by AudioMixer.SampleMeters. A session meter measures before
    /// the app's own volume (SessionMeterIsPreVolume) and before call ducking (AudioMixer.MeterGain), so it is scaled
    /// by both. A session that records the mix (MirrorsMix) has a meter showing everything that plays: its process's
    /// own sound is measured instead (Discord's voices in a call play through its recording session). Muted sessions
    /// count as silent.
    public float Peak
    {
        get
        {
            if (Demo is { } demo) return demo.Muted ? 0 : demo.Peak;
            float max = 0;
            foreach (var s in Sessions)
            {
                if (!s.Plays) continue;
                float p = s.MirrorsMix ? s.ProcessPeak : s.OwnLevel * _mixer.MeterGain;
                if (p > max) max = p;
            }
            return max;
        }
    }

    /// The loudest session's meter as Windows reports it (developer aids).
    internal float RawPeak => Sessions.Count == 0 ? 0 : Sessions.Max(s => s.Peak);

    public void SetVolume(float volume)
    {
        if (Demo is { } demo) Demo = demo with { Volume = volume };
        foreach (var s in Sessions) s.SetVolume(volume);
    }

    public void SetMuted(bool muted)
    {
        if (Demo is { } demo) Demo = demo with { Muted = muted };
        foreach (var s in Sessions) s.SetMuted(muted);
    }
}

/// The output device that Sonus shows (the Windows default, or one picked in Settings) and its apps.
/// Used from the UI thread only: Core Audio objects are free-threaded, and polling keeps it simple
/// (sessions and one meter sample every second while hidden; meters every frame while the mixer is open).
public sealed class AudioMixer : IDisposable
{
    /// Session peak meters read before the session's own volume (Windows applies it later in the mix): checked with
    /// --meter-test on 2026-12-14. The app meter multiplies by the volume so it shows what is heard.
    public static bool SessionMeterIsPreVolume { get; set; } = true;

    readonly IMMDeviceEnumerator _enumerator = CoreAudio.CreateEnumerator();
    IAudioSessionManager2? _manager;
    readonly Dictionary<string, Session> _sessions = new();
    readonly Dictionary<string, AppGroup> _groups = new();
    List<AppGroup> _apps = new();
    string? _preferredId;

    public AudioDevice? Device { get; private set; }
    /// Every session read from the device, also those of exited processes (developer aids).
    internal IEnumerable<Session> AllSessions => _sessions.Values;
    /// Apps on the device, sorted by name (system sounds last). Rows keep their AppGroup between refreshes.
    public IReadOnlyList<AppGroup> Apps => _apps;

    /// The device changed (another default, unplugged, or picked in Settings).
    public event Action? DeviceChanged;
    /// Apps came or went, or the order changed.
    public event Action? AppsChanged;

    /// Device picked in Settings; null = follow the Windows default output.
    public string? PreferredDeviceId
    {
        get => _preferredId;
        set { _preferredId = value; RefreshDevice(); }
    }

    public sealed record DeviceEntry(string Id, string Name, string FullName, bool IsDefault, int FormFactor, string? IconPath);

    /// Active output devices, the Windows default first.
    public IReadOnlyList<DeviceEntry> ListDevices()
    {
        if (IsDemo) return DemoDevices;
        var list = new List<DeviceEntry>();
        string? defaultId = DefaultDeviceId();
        try
        {
            _enumerator.EnumAudioEndpoints(EDataFlow.Render, CoreAudio.DeviceStateActive, out var col);
            col.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                col.Item(i, out var d);
                d.GetId(out string id);
                string full = CoreAudio.ReadString(d, CoreAudio.DeviceFriendlyName) ?? id;
                string name = CoreAudio.ShortName(CoreAudio.ReadString(d, CoreAudio.DeviceDescription), full);
                list.Add(new DeviceEntry(id, name, full, id == defaultId, CoreAudio.ReadInt(d, CoreAudio.FormFactor, 10), CoreAudio.ReadString(d, CoreAudio.IconPath)));
                CoreAudio.Release(d);
            }
            CoreAudio.Release(col);
        }
        catch { }
        // Two devices with the same short name ("Speakers"): show their full names instead
        list = list.Select(d => list.Count(x => x.Name == d.Name) > 1 ? d with { Name = d.FullName } : d).ToList();
        return list.OrderByDescending(d => d.IsDefault).ThenBy(d => d.FullName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    string? DefaultDeviceId()
    {
        try
        {
            _enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out var d);
            d.GetId(out string id);
            CoreAudio.Release(d);
            return id;
        }
        catch { return null; }   // no output device at all
    }

    /// Picks the device to show; returns true when it changed. Cheap enough to call every second.
    public bool RefreshDevice()
    {
        if (IsDemo) return false;
        IMMDevice? dev = null;
        if (_preferredId is not null)
        {
            try
            {
                _enumerator.GetDevice(_preferredId, out dev);
                dev.GetState(out int state);
                if (state != CoreAudio.DeviceStateActive) { CoreAudio.Release(dev); dev = null; }
            }
            catch { dev = null; }   // picked device is unplugged: fall back to the default
        }
        if (dev is null)
        {
            try { _enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out dev); }
            catch { dev = null; }
        }
        string? id = null;
        try { dev?.GetId(out id); } catch { }

        if (id is not null && Device is { Failed: false } current && current.Id == id && _manager is not null && !_sessionsFailed)
        {
            CoreAudio.Release(dev);
            return false;
        }
        if (id is null && Device is null) return false;

        ClearSessions();
        CoreAudio.Release(_manager);
        _manager = null;
        _sessionsFailed = false;
        Device?.Dispose();
        Device = null;
        if (dev is not null && id is not null)
        {
            Device = new AudioDevice(dev, id);
            try { _manager = CoreAudio.Activate<IAudioSessionManager2>(dev, CoreAudio.IidAudioSessionManager2); } catch (Exception ex) { LogOnce($"session manager for {Device.Name}: {ex.Message}"); }
        }
        DeviceChanged?.Invoke();
        RefreshSessions();
        return true;
    }

    /// Reads every session's peak once (AppGroup.Peak uses these), learns MeterGain and looks for sessions that mirror the mix.
    /// A session counts as a mirror when its meter keeps equalling the device meter at moments when another app
    /// plays with a level of its own, which a real app's meter can't do. When the only sound comes from one app whose
    /// meter also equals the device's, nothing can be told apart, so nothing is counted.
    /// dt: seconds since the last call (sets how fast MeterGain follows).
    public void SampleMeters(double dt = 1.0 / 30)
    {
        foreach (var s in _sessions.Values) s.ReadPeak();
        float device = Device?.Peak ?? 0;

        // Processes behind recorder sessions (their meters run while the mixer is open)
        float processSound = 0;
        foreach (var s in _sessions.Values)
        {
            s.ProcessPeak = s.MirrorsMix && _processMeters.TryGetValue(s.Pid, out var meter) ? meter.TakePeak() : 0;
            if (s.Plays && s.ProcessPeak > processSound) processSound = s.ProcessPeak;
        }

        // Learn MeterGain from the apps with a session meter of their own, at moments when no recorder's process
        // (a call's voices) adds to the device. While hidden there are no process meters: voices then only push the
        // ratio up, which a low quantile mostly ignores (replayed on a 50 s call recording, 2026-12-15).
        float loudest = 0;
        foreach (var s in _sessions.Values)
            if (s.Plays && !s.MirrorsMix && s.OwnLevel > loudest) loudest = s.OwnLevel;
        if (loudest > 0.05f && processSound < MirrorMinLevel)
        {
            // Running 30 % quantile of device / loudest app: steps up 3 : 7 down
            float step = (float)Math.Min(0.1, 0.3 * dt);
            MeterGain = Math.Clamp(MeterGain * MathF.Exp(device / loudest > MeterGain
                ? step * GainQuantile / 0.5f : -step * (1 - GainQuantile) / 0.5f), 0.02f, 1f);
        }

        // At full scale the device meter reads 1.0 but a recorder's tops out at 0.985: those samples say nothing
        if (device < MirrorMinLevel || device > 0.95f) return;
        float tolerance = Math.Max(0.002f, device * 0.01f);

        bool otherSource = false;
        foreach (var s in _sessions.Values)
            if (!s.Gone && !s.MirrorsMix && s.LastPeak > MirrorMinLevel && Math.Abs(s.LastPeak - device) > tolerance) { otherSource = true; break; }
        if (!otherSource) return;

        foreach (var s in _sessions.Values)
            if (!s.Gone && s.LastPeak > MirrorMinLevel) s.AddMirrorEvidence(Math.Abs(s.LastPeak - device) <= tolerance);
    }

    const float MirrorMinLevel = 0.01f;     // -40 dB: quieter samples say nothing

    const float GainQuantile = 0.3f;

    /// From the apps' session meters (after their volume) to the device meter, learned from the meters (a low running
    /// quantile of device / loudest app, see SampleMeters); 1 unless something turns the apps down after their own
    /// volume. Windows' call ducking does (while a voice app has a call open, other sounds play 80 % quieter by
    /// default; 2026-12-15 in a Discord call: Spotify's meter ~0.6, the headset's ~0.1, Spotify's volume 1.0
    /// throughout; device / Spotify without a voice 0.10-0.45 since the meters aren't read at the same moment of the
    /// sound), and on a device whose meter is after the master volume the master would too. Session meters are
    /// multiplied by it, so they show what reaches the device.
    public float MeterGain { get; private set; } = 1;

    /// Reads the device's sessions and regroups them; raises AppsChanged when the list of apps changed.
    public void RefreshSessions()
    {
        if (IsDemo) return;
        var seen = new HashSet<string>();
        if (_manager is not null)
        {
            IAudioSessionEnumerator? en = null;
            try
            {
                _manager.GetSessionEnumerator(out en);
                en.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    en.GetSession(i, out object o);
                    // The runtime reuses one RCW per COM object and counts each time it is handed out, so every
                    // GetSession is paired with one Release, except for a new session, which keeps it.
                    bool keep = false;
                    try
                    {
                        if (o is not IAudioSessionControl2 control) continue;
                        control.GetSessionInstanceIdentifier(out string instance);
                        seen.Add(instance);
                        if (_sessions.TryGetValue(instance, out var known)) { known.RefreshState(); continue; }

                        control.GetProcessId(out uint pid);
                        // Sonus's own ProcessMeter captures show up as sessions of the device too
                        if (pid == Environment.ProcessId) continue;
                        bool system = control.IsSystemSoundsSession() == 0;
                        string? display = null;
                        try { control.GetDisplayName(out display); } catch { }
                        var app = system ? AppInfo.SystemSounds : ProcessInfo.Describe((int)pid, display);
                        var session = new Session(instance, control, app, (int)pid);
                        _sessions[instance] = session;
                        keep = true;
                        // Mute is per app here: a new session of a muted app starts muted (a new tab, an ad), as in EarTrumpet
                        if (_groups.TryGetValue(app.Key, out var group) && group.Sessions.Count > 0 && group.Muted)
                            session.SetMuted(true);
                        // Starts while Fade has the sound lowered: lowered too
                        if (DuckGain < 1f && Ducks(session)) session.Duck(DuckGain);
                    }
                    catch (Exception ex) { LogOnce($"session: {ex.GetType().Name} {ex.Message}"); }
                    finally { if (!keep) CoreAudio.Release(o); }
                }
            }
            catch (Exception ex)
            {
                // The session manager is stale (Windows Audio restarted, device reset): RefreshDevice gets it again
                _sessionsFailed = true;
                LogOnce($"session list: {ex.GetType().Name} {ex.Message}");
            }
            finally { CoreAudio.Release(en); }
        }

        foreach (var gone in _sessions.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _sessions[gone].Duck(1);       // Windows keeps an app's volume after it quits: not the lowered one
            _sessions[gone].Dispose();
            _sessions.Remove(gone);
        }
        SaveLowered();
        Regroup();
        UpdateProcessMeters();
    }

    /// Set while the mixer is open: then the process behind each active recorder session (MirrorsMix) gets a
    /// ProcessMeter, so its row shows what that app itself plays. Off while hidden: no capture runs then.
    public bool MeterProcesses
    {
        get => _meterProcesses;
        set
        {
            _meterProcesses = value;
            UpdateProcessMeters();
        }
    }
    bool _meterProcesses;
    bool _sessionsFailed;

    /// Fade (Ducker): every session plays at its own volume x this; 1 = as set.
    public float DuckGain { get; private set; } = 1;

    /// Developer aid (--duck-test): lower only this app.
    internal string? DuckOnly { get; set; }

    /// Apps (keys) Fade leaves at their volume (Settings > Fade > Exclude apps).
    HashSet<string> _duckExcluded = new();

    public void SetDuckExcluded(IEnumerable<string> keys)
    {
        var next = keys.ToHashSet();
        if (next.SetEquals(_duckExcluded)) return;
        _duckExcluded = next;
        if (DuckGain < 1f) SetDuck(DuckGain);                  // while lowered: an app taken out comes back up now
    }

    bool Ducks(Session s) => (DuckOnly is null || s.App.Key == DuckOnly) && !_duckExcluded.Contains(s.App.Key);

    public void SetDuck(float gain)
    {
        DuckGain = Math.Clamp(gain, 0f, 1f);
        // Duck(1) on a session that isn't lowered does nothing; on one that is (just excluded) it puts its volume back
        foreach (var s in _sessions.Values) s.Duck(Ducks(s) ? DuckGain : 1);
        SaveLowered();
    }

    Dictionary<string, float>? _savedLowered;

    /// lowered.json: the volumes Fade will put back, while it has them lowered. If Sonus is stopped in the
    /// middle (killed, crashed), the next start puts them back (RestoreLoweredVolumes): Windows remembers an app's
    /// volume, so the lowered one would otherwise stay. Written when it changes, deleted when all are back.
    void SaveLowered()
    {
        if (DuckGain >= 1f && _savedLowered is null) return;
        var now = new Dictionary<string, float>();
        foreach (var s in _sessions.Values)
            if (s.LoweredFrom is float v) now[s.InstanceId] = v;
        if (_savedLowered is null ? now.Count == 0
            : _savedLowered.Count == now.Count && now.All(kv => _savedLowered.TryGetValue(kv.Key, out float o) && o == kv.Value)) return;
        try
        {
            if (now.Count == 0) System.IO.File.Delete(AppPaths.Lowered);
            else
            {
                System.IO.Directory.CreateDirectory(AppPaths.DataRoot);
                System.IO.File.WriteAllText(AppPaths.Lowered, System.Text.Json.JsonSerializer.Serialize(now));
            }
        }
        catch (Exception ex) { LogOnce($"lowered.json: {ex.Message}"); }
        _savedLowered = now.Count == 0 ? null : now;
    }

    /// At start: volumes Fade had lowered when Sonus last stopped (lowered.json) go back.
    public int RestoreLoweredVolumes()
    {
        if (!System.IO.File.Exists(AppPaths.Lowered)) return 0;
        int n = 0;
        try
        {
            var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, float>>(System.IO.File.ReadAllText(AppPaths.Lowered)) ?? new();
            foreach (var s in _sessions.Values)
                if (saved.TryGetValue(s.InstanceId, out float v)) { s.SetVolume(v); n++; }
            System.IO.File.Delete(AppPaths.Lowered);
            Log.Write($"fade: put back {n} of {saved.Count} volumes left lowered when Sonus stopped");
        }
        catch (Exception ex) { Log.Write($"lowered.json: {ex.Message}"); }
        return n;
    }
    readonly List<AppGroup> _previewApps = new();

    /// App names in the order people expect: case ignored, numbers by value ("App 2" before "App 10").
    public static readonly StringComparer NameOrder = StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture,
        System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering);

    /// Developer aid (--demo, README pictures): a made-up device and apps in place of this PC's, so none of the PC's
    /// devices or apps show. An app's icon comes from its running copy when there is one (same key).
    internal bool IsDemo { get; private set; }

    internal static readonly (string Key, string Name, float Volume, bool Muted, float Peak)[] DemoApps =
    [
        ("spotify", "Spotify", 0.8f, false, 0.62f),
        ("discord", "Discord", 1f, false, 0.4f),
        ("chrome", "Google Chrome", 0.55f, false, 0.16f),
        ("steam", "Steam", 0.7f, true, 0f),
        (AppInfo.SystemKey, "System sounds", 1f, false, 0f),
    ];

    static readonly DeviceEntry[] DemoDevices =
    [
        new("demo", "Headphones", "Headphones", true, 3, null),
        new("demo-speakers", "Speakers", "Speakers", false, 1, null),
        new("demo-tv", "TV", "TV (HDMI)", false, 9, null),
    ];

    internal void UseDemo()
    {
        var running = _groups.Values.ToDictionary(g => g.Key, g => g.App.ExePath);
        ClearSessions();
        Device?.Dispose();
        Device = new AudioDevice("Headphones", formFactor: 3, volume: 0.64f, peak: 0.56f);
        IsDemo = true;
        _previewApps.Clear();
        foreach (var (key, name, volume, muted, peak) in DemoApps)
        {
            var app = key == AppInfo.SystemKey ? AppInfo.SystemSounds : new AppInfo(key, name, running.GetValueOrDefault(key), false);
            _previewApps.Add(new AppGroup(app, this) { Demo = (volume, muted, peak) });
        }
        Regroup();
        DeviceChanged?.Invoke();
    }

    /// Developer aid (--sample-apps): extra rows without sessions, to see a long list.
    internal void AddPreviewApps(int count)
    {
        for (int i = 1; i <= count; i++)
            _previewApps.Add(new AppGroup(new AppInfo($"preview{i}", i == 2
                ? "An app with a name far too long to fit on one row of the mixer" : $"Example app {i}", null, false), this));
        Regroup();
    }
    readonly Dictionary<int, ProcessMeter> _processMeters = new();
    internal IEnumerable<ProcessMeter> ProcessMeters => _processMeters.Values;     // developer aids

    void UpdateProcessMeters()
    {
        var wanted = new HashSet<int>();
        if (_meterProcesses)
            foreach (var s in _sessions.Values)
                if (s.MirrorsMix && !s.Gone && s.State == AudioSessionState.Active && s.Pid > 0)
                    wanted.Add(s.Pid);
        foreach (int pid in _processMeters.Keys.Where(p => !wanted.Contains(p)).ToList())
        {
            _processMeters[pid].Dispose();
            _processMeters.Remove(pid);
        }
        foreach (int pid in wanted)
            if (!_processMeters.ContainsKey(pid)) _processMeters[pid] = new ProcessMeter(pid);
    }

    // Session reads run every second while the mixer shows: each distinct error is logged once per run
    readonly HashSet<string> _logged = new();
    void LogOnce(string message) { if (_logged.Count < 50 && _logged.Add(message)) Log.Write(message); }

    void Regroup()
    {
        foreach (var g in _groups.Values) g.Sessions.Clear();
        foreach (var s in _sessions.Values.Where(s => !s.Gone))
        {
            if (!_groups.TryGetValue(s.App.Key, out var g)) _groups[s.App.Key] = g = new AppGroup(s.App, this);
            g.Sessions.Add(s);
        }
        foreach (var empty in _groups.Where(kv => kv.Value.Sessions.Count == 0).Select(kv => kv.Key).ToList()) _groups.Remove(empty);

        var next = _groups.Values.Concat(_previewApps)
            .OrderBy(g => g.App.IsSystem)
            .ThenBy(g => g.Name, NameOrder)
            .ToList();
        bool changed = next.Count != _apps.Count || next.Where((g, i) => !ReferenceEquals(g, _apps[i])).Any();
        _apps = next;
        if (changed) AppsChanged?.Invoke();
    }

    void ClearSessions()
    {
        foreach (var s in _sessions.Values)
        {
            s.Duck(1);
            s.Dispose();
        }
        _sessions.Clear();
        SaveLowered();
        UpdateProcessMeters();
        _groups.Clear();
        if (_apps.Count > 0)
        {
            _apps = new();
            AppsChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        ClearSessions();
        CoreAudio.Release(_manager);
        Device?.Dispose();
        CoreAudio.Release(_enumerator);
    }
}
