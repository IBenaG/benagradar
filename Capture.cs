using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Astra;

internal record Source(string Key, string Name)
{
    public override string ToString() => Name;
    public static List<Source> List()
    {
        List<Source> result = [new("auto","Otomatik  ·  PUBG / CS2"), new("pubg","Yalnızca PUBG"),
            new("cs2","Yalnızca CS2"), new("system","Tüm sesler  ·  Varsayılan çıkış")];
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))
            {
                using (device) result.Add(new Source(device.ID,device.FriendlyName));
            }
        }
        catch (Exception) { } // Keep game and default-device modes available during device changes.
        return result;
    }
}

internal sealed class Capture : IDisposable
{
    private readonly WasapiRecorder recorder;
    public readonly Analyzer Analyzer;
    public readonly string Format;
    public volatile bool Stopped;
    public volatile Exception? Error;
    public long Packets;

    private Capture(WasapiRecorder source,bool pubg)
    {
        recorder = source;
        var fmt = recorder.WaveFormat;
        if (fmt.BitsPerSample != 32 || (fmt.Encoding != WaveFormatEncoding.IeeeFloat &&
            !(fmt is WaveFormatExtensible ex && ex.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"))))
            throw new NotSupportedException("32 bit float");
        int mask = (fmt as WaveFormatExtensible)?.ChannelMask ?? 0;
        Analyzer = new Analyzer(fmt.SampleRate, new Layout(fmt.Channels,mask)) { PubgHrtf = pubg };
        string layout = fmt.Channels switch { 1 => "Mono", 2 => "Stereo", 6 => "5.1", 8 => "7.1", _ => $"{fmt.Channels} kanal" };
        Format = $"{layout}  ·  {fmt.SampleRate / 1000.0:0.#} kHz" + (pubg ? "  ·  HRTF filtresi" : "");
        recorder.DataAvailable += ProcessPacket;
        recorder.RecordingStopped += (_, e) => { Error = e.Exception; Stopped = true; };
    }

    private void ProcessPacket(ReadOnlySpan<byte> bytes, AudioClientBufferFlags flags, long device, long qpc)
    {
        Interlocked.Increment(ref Packets);
        if ((flags & AudioClientBufferFlags.Silent) != 0) return;
        Analyzer.Push(MemoryMarshal.Cast<byte,float>(bytes),Environment.TickCount64);
    }

    public static async Task<Capture> Start(uint processId, MMDevice? device, int sensitivity,bool pubg=false)
    {
        var builder = new WasapiRecorderBuilder().WithSharedMode().WithEventSync()
            .WithMmcssThreadPriority("Audio").WithBufferLength(30);
        if (processId > 0)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,20348)) throw new PlatformNotSupportedException();
            builder.WithProcessLoopback(processId,ProcessLoopbackMode.IncludeTargetProcessTree)
                   .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(48000,2));
        }
        else if (device is not null)
            builder.WithDevice(device).WithLoopbackCapture();
        else throw new InvalidOperationException();

        var recorder = await builder.BuildAsync().ConfigureAwait(false);
        try
        {
            var capture = new Capture(recorder,pubg);
            capture.Analyzer.Sensitivity = sensitivity;
            recorder.StartRecording();
            return capture;
        }
        catch { recorder.Dispose(); throw; }
    }

    public void Dispose() => recorder.Dispose();
}

internal enum Mode { Waiting, Listening, Error }
internal record MonitorState(Mode Mode, string Title, string Detail, Capture? Audio = null);

internal sealed class AudioMonitor : IDisposable
{
    private readonly CancellationTokenSource cancel = new();
    private readonly SemaphoreSlim changed = new(0,1);
    private readonly Task worker;
    private volatile string source;
    private volatile int sensitivity;
    public volatile MonitorState State = new(Mode.Waiting, "Hazırlanıyor", "Ses kaynağı kontrol ediliyor.");
    public AudioMonitor(string source, int sensitivity)
    {
        this.source = source;
        this.sensitivity = sensitivity;
        worker = Task.Run(Watch);
    }

    public void Configure(string newKey, int newSensitivity)
    {
        sensitivity = newSensitivity;
        if (State.Audio is { } c) c.Analyzer.Sensitivity = newSensitivity;
        if (source == newKey) return;
        source = newKey;
        if (changed.CurrentCount == 0) changed.Release();
    }

    private static uint FindGame(string exe)
    {
        Process[] games = Process.GetProcessesByName(exe);
        try
        {
            // The actual game can coexist briefly with a bootstrap process.
            foreach (var game in games)
                if (game.MainWindowHandle != IntPtr.Zero) return (uint)game.Id;
            return games.Length == 0 ? 0 : (uint)games[0].Id;
        }
        finally { foreach (var game in games) game.Dispose(); }
    }

    private async Task Watch()
    {
        Capture? current = null;
        string? bound = null;
        var ct = cancel.Token;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                string key = source;
                try
                {
                    bool gameMode = key is "auto" or "pubg" or "cs2";
                    uint pid = 0;
                    string name = "PUBG";
                    if (key is "auto" or "pubg") pid = FindGame("TslGame");
                    if (pid == 0 && key is "auto" or "cs2") { pid = FindGame("cs2"); name = "CS2"; }

                    using var devices = gameMode ? null : new MMDeviceEnumerator();
                    using var device = gameMode ? null : key == "system"
                        ? devices!.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia)
                        : devices!.GetDevice(key);
                    string? target = gameMode ? (pid == 0 ? null : $"pid:{pid}") : device!.ID;
                    if (bound != target || current?.Stopped == true)
                    {
                        bound = null;
                        current?.Dispose();
                        current = null;
                    }
                    if (target == null)
                    {
                        string title = key == "auto" ? "PUBG veya CS2 bekleniyor" : $"{(key == "pubg" ? "PUBG" : "CS2")} bekleniyor";
                        State = new(Mode.Waiting,title,"Oyunu açtığında otomatik bağlanır.");
                    }
                    else if (current == null)
                    {
                        current = await Capture.Start(pid,device,sensitivity,gameMode && name=="PUBG").ConfigureAwait(false);
                        bound = target;
                        string title = gameMode ? $"{name} dinleniyor" : "Çıkış dinleniyor";
                        State = new(Mode.Listening,title,gameMode ? current.Format : $"{device!.FriendlyName}  ·  {current.Format}",current);
                    }
                }
                catch (Exception ex)
                {
                    bound = null;
                    current?.Dispose();
                    current = null;
                    State = new(Mode.Error,"Ses kaynağına bağlanılamadı",
                        $"Yeniden deneniyor (0x{ex.HResult:X8}). Başka bir çıkış seçebilirsin.");
                }
                if (source == key) await changed.WaitAsync(1500,ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { current?.Dispose(); }
    }

    public void Dispose()
    {
        cancel.Cancel();
        if (worker.Wait(1700))
        {
            changed.Dispose();
            cancel.Dispose();
        }
    }
}
