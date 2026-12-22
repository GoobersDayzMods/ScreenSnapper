using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ScreenSnapper
{
    /// <summary>
    /// Records PC sound (loopback) or the microphone to a raw 48 kHz stereo 16-bit file.
    /// Sample n of the file is what was heard at T0 + n/48000 s: quiet gaps are filled with silence.
    /// </summary>
    class PcmRecorder
    {
        public const int Rate = 48000, FrameBytes = 4;
        public readonly string File;
        public long T0;                 // FILETIME (100 ns)
        public volatile string Error;
        readonly bool loopback;
        readonly Thread thread;
        volatile bool stop;

        public PcmRecorder(bool loopback, string file)
        {
            this.loopback = loopback; File = file;
            thread = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            thread.SetApartmentState(ApartmentState.MTA);
        }

        public void Start() { T0 = DateTime.UtcNow.ToFileTimeUtc(); thread.Start(); }
        public void Stop() { stop = true; thread.Join(3000); }

        void Work()
        {
            try
            {
                using (var fs = new FileStream(File, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16))
                {
                    long written = 0; // frames
                    while (!stop)
                    {
                        try { Capture(fs, ref written); Error = null; }
                        catch (Exception ex)
                        {
                            // Device unplugged or the default output changed: try again on the new default.
                            if (Error == null) ScreenSnapper.Log.Write((loopback ? "PC sound: " : "Microphone: ") + ex.Message);
                            Error = ex.Message;
                            Thread.Sleep(300);
                        }
                    }
                    Fill(fs, ref written, FrameAt(DateTime.UtcNow.ToFileTimeUtc()));
                }
            }
            catch (Exception ex) { Error = ex.Message; }
        }

        long FrameAt(long fileTime) { return (long)((fileTime - T0) / 1e7 * Rate); }

        static readonly byte[] zeros = new byte[1 << 16];
        static void Fill(Stream fs, ref long written, long upTo)
        {
            long bytes = (upTo - written) * FrameBytes;
            if (bytes <= 0) return;
            written = upTo;
            while (bytes > 0) { int n = (int)Math.Min(bytes, zeros.Length); fs.Write(zeros, 0, n); bytes -= n; }
        }

        [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long v);
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long v);

        void Capture(Stream fs, ref long written)
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice dev;
            Check(en.GetDefaultAudioEndpoint(loopback ? 0 : 1, 0, out dev), loopback ? "no sound output found" : "no microphone found");
            string id; dev.GetId(out id);
            object o;
            var iid = typeof(IAudioClient).GUID;
            Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o), "cannot open the device");
            var client = (IAudioClient)o;
            try
            {
                var wf = new WAVEFORMATEX { Tag = 1, Channels = 2, Rate = Rate, BytesPerSec = Rate * FrameBytes, Block = FrameBytes, Bits = 16 };
                uint flags = 0x80000000 | 0x08000000 | (loopback ? 0x00020000u : 0u); // convert to our format, good quality, loopback
                Check(client.Initialize(0, flags, 5000000, 0, ref wf, IntPtr.Zero), loopback ? "cannot record PC sound" : "cannot record the microphone (Windows Settings › Privacy › Microphone may block it)");
                iid = typeof(IAudioCaptureClient).GUID;
                Check(client.GetService(ref iid, out o), "no capture service");
                var cap = (IAudioCaptureClient)o;
                Check(client.Start(), "cannot start");
                long q, f; QueryPerformanceCounter(out q); QueryPerformanceFrequency(out f);
                long toFileTime = DateTime.UtcNow.ToFileTimeUtc() - (long)(q * (1e7 / f)); // counter -> clock
                var buf = new byte[0];
                int idle = 0;
                while (!stop)
                {
                    uint next;
                    Check(cap.GetNextPacketSize(out next), "device changed");
                    if (next == 0)
                    {
                        Thread.Sleep(8);
                        if (++idle % 120 == 0) // about once a second: did the default device change?
                        {
                            IMMDevice d2; string id2;
                            if (en.GetDefaultAudioEndpoint(loopback ? 0 : 1, 0, out d2) == 0) { d2.GetId(out id2); if (id2 != id) return; }
                        }
                        continue;
                    }
                    IntPtr data; uint frames, fl; ulong pos, qpc;
                    Check(cap.GetBuffer(out data, out frames, out fl, out pos, out qpc), "device changed");
                    int n = (int)frames * FrameBytes, skip = 0;
                    if (buf.Length < n) buf = new byte[n];
                    if ((fl & 2) != 0) Array.Clear(buf, 0, n); else Marshal.Copy(data, buf, 0, n);
                    cap.ReleaseBuffer(frames);
                    if ((fl & 4) == 0) // time stamp is good
                    {
                        long at = FrameAt((long)qpc + toFileTime);
                        const long slack = Rate / 50; // 20 ms
                        if (at - written > slack) Fill(fs, ref written, at);
                        else if (written - at > slack) skip = (int)Math.Min(n, (written - at) * FrameBytes);
                    }
                    fs.Write(buf, skip, n - skip);
                    written += (n - skip) / FrameBytes;
                }
            }
            finally { try { client.Stop(); } catch { } Marshal.FinalReleaseComObject(client); }
        }

        static void Check(int hr, string what) { if (hr < 0) throw new Exception(what + " (0x" + hr.ToString("X8") + ")"); }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WAVEFORMATEX { public ushort Tag, Channels; public int Rate, BytesPerSec; public ushort Block, Bits, Extra; }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, ref WAVEFORMATEX fmt, IntPtr session);
            [PreserveSig] int GetBufferSize(out uint n);
            [PreserveSig] int GetStreamLatency(out long l);
            [PreserveSig] int GetCurrentPadding(out uint n);
            [PreserveSig] int IsFormatSupported(int mode, IntPtr f, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr f);
            [PreserveSig] int GetDevicePeriod(out long d, out long m);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr h);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong qpc);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }
    }
}
