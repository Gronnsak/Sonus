using System.Runtime.InteropServices;
using System.Threading;

namespace Sonus.Audio;

/// The peak level of the sound one process (and its child processes) plays, read with Windows' process loopback
/// capture (Windows 10 build 20348+; OBS's "Application Audio Capture" uses the same API). For apps whose session
/// meter shows the whole mix because the same process also records the output: Discord in a call plays the voices
/// through the session of its echo-cancellation recording. The samples are only measured for their peak and dropped.
/// Runs on its own MTA thread (event-driven, ~100 small packets a second) until disposed.
internal sealed class ProcessMeter : IDisposable
{
    const uint StreamFlagsLoopback = 0x00020000;
    const uint StreamFlagsEventCallback = 0x00040000;
    const uint BufferFlagsSilent = 0x2;

    readonly Thread _thread;
    readonly ManualResetEvent _wake = new(false);     // Dispose: stop waiting for a packet
    volatile bool _stop;
    static bool _failureLogged;
    int _peakBits;      // float bits: highest sample since the last TakePeak

    public ProcessMeter(int pid)
    {
        Pid = pid;
        _thread = new Thread(Run) { IsBackground = true, Name = $"Sonus process meter {pid}" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public int Pid { get; }

    /// Set when the capture could not start (older Windows, process gone); the meter then reads 0.
    public string? Error { get; private set; }
    public bool Started { get; private set; }

    /// Highest sample (0..1, can exceed 1) since the last call.
    public float TakePeak() => BitConverter.Int32BitsToSingle(Interlocked.Exchange(ref _peakBits, 0));

    void AddPeak(float p)
    {
        int seen;
        do
        {
            seen = Volatile.Read(ref _peakBits);
            if (BitConverter.Int32BitsToSingle(seen) >= p) return;
        }
        while (Interlocked.CompareExchange(ref _peakBits, BitConverter.SingleToInt32Bits(p), seen) != seen);
    }

    void Run()
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        using var packets = new AutoResetEvent(false);
        try
        {
            client = Activate(Pid);
            // A process loopback client has no mix format of its own: it converts to the one asked for
            var format = new WaveFormatEx
            {
                FormatTag = 3 /* WAVE_FORMAT_IEEE_FLOAT */, Channels = 2, SamplesPerSec = 48000,
                AvgBytesPerSec = 48000 * 8, BlockAlign = 8, BitsPerSample = 32,
            };
            Marshal.ThrowExceptionForHR(client.Initialize(0 /* shared */, StreamFlagsLoopback | StreamFlagsEventCallback,
                2_000_000 /* 200 ms */, 0, ref format, IntPtr.Zero));
            client.SetEventHandle(packets.SafeWaitHandle.DangerousGetHandle());
            var iid = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref iid, out object service);
            capture = (IAudioCaptureClient)service;
            client.Start();
            Started = true;

            var samples = new float[48000 / 10 * 2];
            var waits = new WaitHandle[] { packets, _wake };
            while (!_stop)
            {
                WaitHandle.WaitAny(waits, 200);
                while (!_stop && capture.GetNextPacketSize(out uint next) == 0 && next > 0)
                {
                    if (capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _) < 0) break;
                    int count = (int)frames * 2;
                    if ((flags & BufferFlagsSilent) == 0 && count > 0)
                    {
                        if (samples.Length < count) samples = new float[count];
                        Marshal.Copy(data, samples, 0, count);
                        float max = 0;
                        for (int i = 0; i < count; i++)
                        {
                            float a = Math.Abs(samples[i]);
                            if (a > max) max = a;
                        }
                        if (max > 0) AddPeak(max);
                    }
                    capture.ReleaseBuffer(frames);
                }
            }
            client.Stop();
        }
        catch (Exception e)
        {
            Error = e.Message;
            if (!_failureLogged)
            {
                _failureLogged = true;
                Log.Write($"Process meter for pid {Pid} failed (logged once): {e.Message}");
            }
        }
        finally
        {
            CoreAudio.Release(capture);
            CoreAudio.Release(client);
        }
    }

    static IAudioClient Activate(int pid)
    {
        var parameters = new ActivationParams { ActivationType = 1 /* PROCESS_LOOPBACK */, TargetProcessId = (uint)pid, Mode = 0 /* INCLUDE_TARGET_PROCESS_TREE */ };
        int size = Marshal.SizeOf<ActivationParams>();
        IntPtr blob = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(parameters, blob, false);
            var variant = new PropVariantBlob { Type = 65 /* VT_BLOB */, Blob = new Blob { Size = (uint)size, Data = blob } };
            var done = new Completion();
            ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", typeof(IAudioClient).GUID, ref variant, done, out var operation);
            try
            {
                if (!done.Completed.Wait(5000)) throw new TimeoutException("Process loopback activation did not complete");
                operation.GetActivateResult(out int hr, out object activated);
                Marshal.ThrowExceptionForHR(hr);
                return (IAudioClient)activated;
            }
            finally { CoreAudio.Release(operation); }
        }
        finally { Marshal.FreeHGlobal(blob); }
    }

    /// Stops the capture; returns at once (the thread ends after its current packet).
    public void Dispose()
    {
        _stop = true;
        _wake.Set();
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid, ref PropVariantBlob activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation activationOperation);

    [ComVisible(true)]
    sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Completed = new(false);
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation) => Completed.Set();
    }

    // audioclientactivationparams.h
    [StructLayout(LayoutKind.Sequential)]
    struct ActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Blob
    {
        public uint Size;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariantBlob
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public Blob Blob;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormatEx
    {
        public ushort FormatTag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    // mmdeviceapi.h
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    // objidlbase.h: the completion handler must be agile
    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAgileObject { }

    // audioclient.h
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, ref WaveFormatEx format, IntPtr audioSessionGuid);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormatEx format, out IntPtr closestMatch);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr eventHandle);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
