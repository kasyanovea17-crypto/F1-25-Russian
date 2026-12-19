using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// One offline preview, supplied by the project: Russian pack 7218-v1,
// en_engineer1.nfs (clip 5, zero-based). Never opens the microphone or game.
// Draw the same PCM the Windows mixer plays. Position is read from the device,
// not guessed from a WinForms Timer or the progress on the download.
internal sealed class TeamRadio : IDisposable
{
    const string Hash="754D6F9CD9992FC49661584CF963845270D1E741E41FED7B8D8F348D0CE1222A";
    const uint Rate=48000;
    static readonly byte[] Pcm=Read();
    static byte[] Read()
    {
        using(var s=typeof(TeamRadio).Assembly.GetManifestResourceStream("F1RU.RadioPreview.wav"))
        {
            if(s==null||s.Length<44||s.Length>500000)
                throw new InvalidDataException("Образец радиосвязи отсутствует.");
            using(var sha=SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(s)).Replace("-","")!=Hash)
                    throw new InvalidDataException("Образец радиосвязи повреждён.");
            s.Position=0;
            using(var reader=new BinaryReader(s))
            {
                if(reader.ReadUInt32()!=0x46464952||reader.ReadUInt32()!=s.Length-8||
                   reader.ReadUInt32()!=0x45564157||reader.ReadUInt32()!=0x20746D66||
                   reader.ReadUInt32()!=16||reader.ReadUInt16()!=1||reader.ReadUInt16()!=1||
                   reader.ReadUInt32()!=Rate||reader.ReadUInt32()!=Rate*2||
                   reader.ReadUInt16()!=2||reader.ReadUInt16()!=16||
                   reader.ReadUInt32()!=0x61746164||reader.ReadUInt32()!=s.Length-44)
                    throw new InvalidDataException("Неверный формат PCM.");
                return reader.ReadBytes((int)s.Length-44);
            }
        }
    }
    internal static double Seconds {get{return Pcm.Length/(Rate*2.0);}}
    internal static float[] Envelope(int bars)
    {
        if(bars<2||bars>2048)throw new ArgumentOutOfRangeException("bars");
        var result=new float[bars];int count=Pcm.Length/2;double top=1;
        for(int i=0;i<bars;i++)
        {
            int first=i*count/bars,last=(i+1)*count/bars;
            double energy=0;
            for(int j=first;j<last;j++){
                double v=BitConverter.ToInt16(Pcm,j*2);
                energy+=v*v;
            }
            result[i]=(float)Math.Sqrt(energy/(last-first));top=Math.Max(top,result[i]);
        }
        for(int i=0;i<bars;i++)result[i]=(float)(1.4+29.3*Math.Pow(result[i]/top,.68));
        return result;
    }

    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct Format { public ushort kind,channels;public uint sampleRate,bytesPerSecond;public ushort frame,bits,extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header {
        public IntPtr data;
        public uint length,recorded;
        public IntPtr user;
        public uint flags,loops;
        public IntPtr next,reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Position { public uint type,value,extra; }
    [DllImport("winmm.dll")]static extern int waveOutOpen(out IntPtr handle,uint id,ref Format format,IntPtr callback,IntPtr instance,uint flags);
    [DllImport("winmm.dll")]static extern int waveOutPrepareHeader(IntPtr h,IntPtr head,int bytes);
    [DllImport("winmm.dll")]static extern int waveOutWrite(IntPtr h,IntPtr head,int bytes);
    [DllImport("winmm.dll")]static extern int waveOutGetPosition(IntPtr h,ref Position pos,int bytes);
    [DllImport("winmm.dll")]static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")]static extern int waveOutUnprepareHeader(IntPtr h,IntPtr head,int bytes);
    [DllImport("winmm.dll")]static extern int waveOutClose(IntPtr h);
    IntPtr handle,buffer,header;
    bool prepared;
    static readonly int HeaderSize=Marshal.SizeOf(typeof(Header));
    static void Check(int code,string stage)
    {
        if(code!=0)throw new IOException("Радиопроба: "+stage+" (MMRESULT "+code+"). Проверьте устройство вывода звука.");
    }
    internal void Play()
    {
        Dispose();
        var format=new Format{kind=1,channels=1,sampleRate=Rate,bytesPerSecond=2*Rate,frame=2,bits=16};
        try
        {
            Check(waveOutOpen(out handle,UInt32.MaxValue,ref format,IntPtr.Zero,IntPtr.Zero,0),"открытие");
            buffer=Marshal.AllocHGlobal(Pcm.Length);
            Marshal.Copy(Pcm,0,buffer,Pcm.Length);
            header=Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(new Header{data=buffer,length=(uint)Pcm.Length},header,false);
            Check(waveOutPrepareHeader(handle,header,HeaderSize),"подготовка");prepared=true;
            Check(waveOutWrite(handle,header,HeaderSize),"воспроизведение");
        }
        catch {Dispose();throw;}
    }
    internal double Fraction()
    {
        if(handle==IntPtr.Zero)return 1;
        if((((Header)Marshal.PtrToStructure(header,typeof(Header))).flags&1)!=0)return 1;
        var point=new Position{type=2}; // TIME_SAMPLES, or milliseconds / bytes on older devices
        Check(waveOutGetPosition(handle,ref point,Marshal.SizeOf(typeof(Position))),"позиция");
        if(point.type!=1&&point.type!=2&&point.type!=4)
            throw new IOException("Устройство не поддерживает измерение позиции.");
        double seconds=point.value/(point.type==1?1000d:point.type==4?Rate*2d:Rate);
        return Math.Min(.99999,seconds/Seconds);
    }
    static bool Release(IntPtr output,IntPtr head,IntPtr pcm,bool queued)
    {
        if(output!=IntPtr.Zero){
            waveOutReset(output);
            // Never free a WAVEHDR still queued in a Windows audio driver.
            if(queued&&waveOutUnprepareHeader(output,head,HeaderSize)==33)return false;
            if(waveOutClose(output)==33)return false;
        }
        if(head!=IntPtr.Zero)Marshal.FreeHGlobal(head);
        if(pcm!=IntPtr.Zero)Marshal.FreeHGlobal(pcm);
        return true;
    }
    public void Dispose()
    {
        IntPtr output=handle,head=header,pcm=buffer;
        bool queued=prepared;
        handle=header=buffer=IntPtr.Zero;prepared=false;
        if(Release(output,head,pcm,queued))return;
        // A device switch can delay the reset. Keep that lease separate from
        // a subsequent Play, and never block painting pending the acknowledgement.
        System.Threading.ThreadPool.QueueUserWorkItem(delegate {
            for(int i=0;i<60;i++){
                System.Threading.Thread.Sleep(50);
                if(Release(output,head,pcm,queued))return;
            }
            System.Diagnostics.Trace.TraceError("Radio preview: waveOut did not release its buffer (MMRESULT 33).");
        });
    }
}
