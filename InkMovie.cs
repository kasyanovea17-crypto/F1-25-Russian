using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// The form owns this object. Construct, play, paint Frame and dispose on the UI
// thread. Only the decoder thread touches Media Foundation. No audio renderer.
sealed class InkMovie : IDisposable
{
    readonly string filename;
    readonly Action updated;
    readonly Control dispatcher = new Control();
    readonly object gate = new object();
    bool active, started, disposed;
    int epoch;
    Bitmap front, pending, spare;

    public InkMovie(string filename, Action updated)
    {
        this.filename = filename;
        this.updated = updated;
        dispatcher.CreateControl();
    }

    // Borrowed until the next update; never dispose the returned bitmap.
    public Bitmap Frame { get { return front; } }

    public void Play(bool enabled)
    {
        lock (gate)
        {
            if (disposed || active == enabled) return;
            active = enabled;
            epoch++;
            Monitor.PulseAll(gate);
            if (!enabled || started) return;
            started = true;
            var thread = new Thread(Decode) { IsBackground = true, Name = "Ink backdrop" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }
    }

    void Present()
    {
        lock (gate)
        {
            if (disposed) return;
            if (active)
            {
                spare = front;
                front = pending;
            }
            else spare = pending;
            pending = null;
            Monitor.PulseAll(gate);
        }
        if (active && updated != null) updated();
    }

    void Failed()
    {
        if (disposed) return;
        if (front != null) front.Dispose();
        front = null;
        if (updated != null) updated();
    }

    void Decode()
    {
        Bitmap writing = null;
        try
        {
            if (String.IsNullOrEmpty(filename) || !File.Exists(filename)) return;
            Native.MFStartup(0x20070, 0);
            try
            {
                using (var reader = new Video(filename))
                {
                    var clock = Stopwatch.StartNew();
                    double due = 0;
                    int generation = -1;
                    const double step = 1000.0 / 30;
                    while (true)
                    {
                        lock (gate)
                        {
                            // At most one posted callback. The UI must relinquish
                            // the previous bitmap before the worker can reuse it.
                            while (!disposed && (!active || pending != null)) Monitor.Wait(gate);
                            if (disposed) return;
                            writing = spare;
                            spare = null;
                        }
                        if (writing == null)
                            writing = new Bitmap(reader.Width, reader.Height, PixelFormat.Format32bppRgb);
                        reader.Read(writing);
                        lock (gate)
                        {
                            for (;;)
                            {
                                if (disposed) return;
                                if (!active) { Monitor.Wait(gate); continue; }
                                double now = clock.Elapsed.TotalMilliseconds;
                                if (generation != epoch || now - due >= step)
                                {
                                    generation = epoch;
                                    due = now;
                                }
                                if (now >= due) break;
                                Monitor.Wait(gate, (int)Math.Ceiling(due - now));
                            }
                            pending = writing;
                            writing = null;
                            due += step;
                        }
                        dispatcher.BeginInvoke((MethodInvoker)Present);
                    }
                }
            }
            finally { Native.MFShutdown(); }
        }
        catch (Exception ex)
        {
            // Windows N, unavailable codecs, unreadable or truncated movie:
            // leave the launcher's normal poster and controls operational.
            Debug.WriteLine("InkMovie: " + ex);
            try { dispatcher.BeginInvoke((MethodInvoker)Failed); }
            catch (InvalidOperationException) { } // form already closed
        }
        finally { if (writing != null) writing.Dispose(); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            active = false;
            Monitor.PulseAll(gate);
            if (front != null) front.Dispose();
            if (pending != null) pending.Dispose();
            if (spare != null) spare.Dispose();
            front = pending = spare = null;
        }
        // Never join an in-progress native read on the UI thread.
        dispatcher.Dispose();
    }

    sealed class Video : IDisposable
    {
        const int VideoStream = -4, AllStreams = -2;
        IReader reader;
        public readonly int Width, Height;
        readonly int stride;

        public Video(string path)
        {
            IAttributes options = null;
            IMediaType request = null, actual = null;
            try
            {
                Native.MFCreateAttributes(out options, 1);
                options.SetUINT32(Native.VideoProcessing, 1);
                Native.MFCreateSourceReaderFromURL(Path.GetFullPath(path), options, out reader);
                reader.SetStreamSelection(AllStreams, 0);
                reader.SetStreamSelection(VideoStream, 1);
                Native.MFCreateMediaType(out request);
                ((IAttributes)request).SetGUID(Native.MajorType, Native.Video);
                ((IAttributes)request).SetGUID(Native.Subtype, Native.Rgb32);
                reader.SetCurrentMediaType(VideoStream, IntPtr.Zero, request);
                reader.GetCurrentMediaType(VideoStream, out actual);
                var attributes = (IAttributes)actual;
                long size;
                attributes.GetUINT64(Native.FrameSize, out size);
                Width = (int)(size >> 32);
                Height = (int)size;
                if (Width != 1536 || Height != 1024)
                    throw new InvalidDataException("Unexpected ink movie dimensions.");
                int pitch;
                stride = attributes.GetUINT32(Native.Stride, out pitch) < 0 ? -Width * 4 : pitch;
                if (Math.Abs(stride) < Width * 4 || Math.Abs(stride) > Width * 8)
                    throw new InvalidDataException("Invalid ink movie stride.");
            }
            catch { Dispose(); throw; }
            finally { Release(actual); Release(request); Release(options); }
        }

        public void Read(Bitmap target)
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                ISample sample = null;
                IMediaBuffer buffer = null;
                try
                {
                    int stream, flags;
                    long timestamp;
                    reader.ReadSample(VideoStream, 0, out stream, out flags, out timestamp, out sample);
                    if ((flags & 1) != 0)
                        throw new InvalidDataException("Media Foundation stream failed.");
                    if ((flags & 0x30) != 0) CheckFormat();
                    if ((flags & 2) != 0)
                    {
                        // VT_I8, 100-nanosecond units. Seek without reopening the file.
                        var zero = new Position { Type = 20, Value = 0 };
                        reader.SetCurrentPosition(Guid.Empty, ref zero);
                        continue;
                    }
                    if (sample == null) continue;
                    sample.ConvertToContiguousBuffer(out buffer);
                    IntPtr data;
                    int capacity, length;
                    buffer.Lock(out data, out capacity, out length);
                    try
                    {
                        if (data == IntPtr.Zero || length > capacity || length < Math.Abs(stride) * Height)
                            throw new InvalidDataException("Truncated RGB frame.");
                        Copy(data, target);
                    }
                    finally { buffer.Unlock(); }
                    return;
                }
                finally { Release(buffer); Release(sample); }
            }
            throw new InvalidDataException("No decodable frame in ink movie.");
        }

        void CheckFormat()
        {
            // Some H.264 decoders report a media type change on the first frame.
            IMediaType current = null;
            try
            {
                reader.GetCurrentMediaType(VideoStream, out current);
                var a = (IAttributes)current;
                long size;
                int pitch;
                Guid subtype;
                a.GetUINT64(Native.FrameSize, out size);
                a.GetGUID(Native.Subtype, out subtype);
                if (a.GetUINT32(Native.Stride, out pitch) < 0) pitch = -Width * 4;
                if (subtype != Native.Rgb32 || (int)(size>>32) != Width ||
                    (int)size != Height || pitch != stride)
                    throw new InvalidDataException("Media Foundation changed the RGB format.");
            }
            finally { Release(current); }
        }

        void Copy(IntPtr data, Bitmap target)
        {
            BitmapData b = target.LockBits(new Rectangle(0, 0, Width, Height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                if (stride == b.Stride && stride == Width * 4)
                    Native.CopyMemory(b.Scan0, data, stride * Height);
                else
                {
                    if (stride < 0) data = IntPtr.Add(data, -stride * (Height - 1));
                    for (int y = 0; y < Height; y++)
                        Native.CopyMemory(IntPtr.Add(b.Scan0, b.Stride * y),
                            IntPtr.Add(data, stride * y), Width * 4);
                }
            }
            finally { target.UnlockBits(b); }
        }

        static void Release(object obj)
        {
            if (obj != null) Marshal.ReleaseComObject(obj);
        }

        public void Dispose()
        {
            Release(reader);
            reader = null;
        }
    }

    static class Native
    {
        internal static readonly Guid VideoProcessing = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
        internal static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        internal static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        internal static readonly Guid Video = new Guid("73646976-0000-0010-8000-00aa00389b71");
        internal static readonly Guid Rgb32 = new Guid("00000016-0000-0010-8000-00aa00389b71");
        internal static readonly Guid FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        internal static readonly Guid Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");

        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        internal static extern void MFStartup(int version, int flags);
        [DllImport("mfplat.dll", ExactSpelling = true)]
        internal static extern int MFShutdown();
        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        internal static extern void MFCreateAttributes(out IAttributes options, int capacity);
        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
        internal static extern void MFCreateMediaType(out IMediaType media);
        [DllImport("mfreadwrite.dll", ExactSpelling = true, PreserveSig = false, CharSet = CharSet.Unicode)]
        internal static extern void MFCreateSourceReaderFromURL(string path, IAttributes options, out IReader reader);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory", ExactSpelling = true)]
        internal static extern void CopyMemory(IntPtr destination, IntPtr source, int length);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Position
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Value;
    }

    // System COM interfaces. Skip methods reserve unused slots; no external
    // interop assembly, SDK or player executable is needed at runtime.
    [ComImport, Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAttributes
    {
        void SkipGetItem(); void SkipGetItemType(); void SkipCompareItem();
        void SkipCompare();
        [PreserveSig] int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out int value);
        void GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out long value);
        void SkipGetDouble();
        void GetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out Guid value);
        void SkipGetStringLength();
        void SkipGetString(); void SkipGetAllocatedString(); void SkipGetBlobSize();
        void SkipGetBlob(); void SkipGetAllocatedBlob(); void SkipGetUnknown();
        void SkipSetItem(); void SkipDeleteItem(); void SkipDeleteAllItems();
        void SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, int value);
        void SkipSetUINT64(); void SkipSetDouble();
        void SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
    }

    [ComImport, Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMediaType { }

    [ComImport, Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IReader
    {
        void SkipGetStreamSelection();
        void SetStreamSelection(int stream, int enabled);
        void SkipGetNativeMediaType();
        void GetCurrentMediaType(int stream, out IMediaType type);
        void SetCurrentMediaType(int stream, IntPtr reserved, IMediaType type);
        void SetCurrentPosition([In, MarshalAs(UnmanagedType.LPStruct)] Guid format, ref Position value);
        void ReadSample(int stream, int control, out int actual, out int flags, out long timestamp, out ISample sample);
    }

    [ComImport, Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISample
    {
        void SkipGetItem(); void SkipGetItemType(); void SkipCompareItem();
        void SkipCompare(); void SkipGetUINT32(); void SkipGetUINT64();
        void SkipGetDouble(); void SkipGetGUID(); void SkipGetStringLength();
        void SkipGetString(); void SkipGetAllocatedString(); void SkipGetBlobSize();
        void SkipGetBlob(); void SkipGetAllocatedBlob(); void SkipGetUnknown();
        void SkipSetItem(); void SkipDeleteItem(); void SkipDeleteAllItems();
        void SkipSetUINT32(); void SkipSetUINT64(); void SkipSetDouble();
        void SkipSetGUID(); void SkipSetString(); void SkipSetBlob();
        void SkipSetUnknown(); void SkipLockStore(); void SkipUnlockStore();
        void SkipGetCount(); void SkipGetItemByIndex(); void SkipCopyAllItems();
        void SkipGetSampleFlags(); void SkipSetSampleFlags(); void SkipGetSampleTime();
        void SkipSetSampleTime(); void SkipGetSampleDuration(); void SkipSetSampleDuration();
        void SkipGetBufferCount(); void SkipGetBufferByIndex();
        void ConvertToContiguousBuffer(out IMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42B8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMediaBuffer
    {
        void Lock(out IntPtr data, out int capacity, out int length);
        void Unlock();
    }
}
