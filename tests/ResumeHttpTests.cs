// Transport integration: an isolated HTTP origin on Windows loopback only.
// Production URI validators are not substituted in, or changed by, this test.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class ResumeHttpTests
{
    const int Cut=171719,Size=1287044;
    static readonly CancellationToken None=CancellationToken.None;
    static int requests;
    static void Need(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Serve(TcpListener listener,byte[] data)
    {
        for(int step=0;step<2;step++)
        using(TcpClient client=listener.AcceptTcpClient()){
            Interlocked.Increment(ref requests);
            client.ReceiveTimeout=client.SendTimeout=5000;
            using(var s=client.GetStream())
            using(var reader=new StreamReader(s,Encoding.ASCII,false,1024,true)){
                string first=reader.ReadLine();
                Need(first!=null&&first.StartsWith("GET /bank.f1ru HTTP/1."),"wrong method");
                string header,range=null;int lines=0;
                while(!String.IsNullOrEmpty(header=reader.ReadLine())){
                    Need(++lines<60,"oversized header");
                    if(header.StartsWith("Range:",StringComparison.OrdinalIgnoreCase))range=header.Substring(6).Trim();
                }
                Need(step==0?range==null:range=="bytes="+Cut+"-","wrong resume header: "+range);
                string meta=step==0?"200 OK\r\nContent-Length: "+Size:
                    "206 Partial Content\r\nContent-Range: bytes "+Cut+"-"+(Size-1)+"/"+Size+"\r\nContent-Length: "+(Size-Cut);
                byte[] raw=Encoding.ASCII.GetBytes("HTTP/1.1 "+meta+"\r\nConnection: close\r\n\r\n");
                s.Write(raw,0,raw.Length);
                if(step==0)s.Write(data,0,Cut);
                else s.Write(data,Cut,Size-Cut);
                s.Flush();
            }
        }
    }
    [StructLayout(LayoutKind.Sequential,Pack=2)] struct Pcm {
        internal ushort kind,channels;
        internal uint rate,bytesPerSec;
        internal ushort frame,bits,extra;
    }
    [DllImport("winmm.dll")] static extern int waveOutOpen(IntPtr handle,uint device,ref Pcm fmt,IntPtr cb,IntPtr cookie,uint flags);
    static int Main(string[] args){
        var listener=new TcpListener(IPAddress.Loopback,0);
        try {
            string dir=Path.Combine(args[0],"loopback-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string source=Path.Combine(dir,"source.bin"),file=Path.Combine(dir,"completed.bin");
            byte[] data=new byte[Size];new Random(8043).NextBytes(data);File.WriteAllBytes(source,data);
            string hash=Updates.Hash(source);
            listener.Start(1);
            Uri origin=new Uri("http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture)+"/bank.f1ru");
            Need(!EngineerDownload.Allowed(origin),"http must stay disabled in the launcher");
            var request=Resumable.Http(origin.AbsoluteUri,delegate(Uri uri){return uri.AbsoluteUri==origin.AbsoluteUri;});
            var server=Task.Run(delegate{Serve(listener,data);});
            string part=Resumable.Part(file,hash);
            bool interrupted=false;
            try{Resumable.Ensure(file,Size,hash,request,null,None,0);}
            catch(Resumable.Disconnected){interrupted=true;}
            Need(interrupted&&File.Exists(part)&&new FileInfo(part).Length==Cut&&!File.Exists(file),"unfinished prefix was not saved");
            bool resumed=false;
            bool initial=Resumable.Ensure(file,Size,hash,request,delegate(string kind,long n){
                if(kind=="resume"&&n==Cut)resumed=true;
            },None,0);
            Need(server.Wait(10000)&&requests==2&&!initial&&resumed&&Updates.Hash(file)==hash&&!File.Exists(part),"range or publication failed");
            listener.Stop();
            Need(Resumable.Ensure(file,Size,hash,delegate{throw new Exception("offline requested a network connection");},null,None,0),"no offline hit");
            using(var gate=new ManualResetEventSlim(false))
            using(var ready=new ManualResetEventSlim(false)){
                string concurrent=Path.Combine(dir,"shared.bin");
                var writer=Task.Run(delegate{
                    return Resumable.Ensure(concurrent,Size,hash,delegate{
                        ready.Set();Need(gate.Wait(5000),"test gate timeout");
                        return new Resumable.Reply(200,Size,null,new MemoryStream(data));
                    },null,None,0);
                });
                Need(ready.Wait(5000),"no lock");
                bool blocked=false;
                try {Resumable.Ensure(concurrent,Size,hash,delegate{throw new Exception("duplicate write");},null,None,0);}
                catch(IOException){blocked=true;}
                finally {gate.Set();}
                Need(blocked&&!writer.Result&&Updates.Hash(concurrent)==hash,"second writer not isolated");
            }
            Console.WriteLine("HTTP_RESUME_PASS prefix="+Cut+" resumed="+(Size-Cut)+" total="+Size+" requests=2 Range=bytes="+Cut+"- status=206 sha256=ok offline_calls=0 concurrent_writer=blocked remote_calls=0");
            var fmt=new Pcm{kind=1,channels=1,rate=48000,bytesPerSec=96000,frame=2,bits=16,extra=0};
            int result=waveOutOpen(IntPtr.Zero,UInt32.MaxValue,ref fmt,IntPtr.Zero,IntPtr.Zero,1);
            Console.WriteLine("WAVE_FORMAT_QUERY pcm=48000/16/1 MMRESULT="+result);
            if(result==0){
                // This test process only: exercise the exact WinMM player with a
                // silent buffer of identical duration. Do not touch system volume.
                var sample=(byte[])typeof(TeamRadio).GetField("Pcm",System.Reflection.BindingFlags.Static|
                    System.Reflection.BindingFlags.NonPublic).GetValue(null);
                var original=(byte[])sample.Clone();
                int changes=0;double last=0;
                try{
                    Array.Clear(sample,0,sample.Length);
                    using(var player=new TeamRadio()){
                        player.Play();Thread.Sleep(35);player.Dispose();
                        player.Play();
                        var timer=Stopwatch.StartNew();
                        while(timer.ElapsedMilliseconds<=6500){
                            double head=player.Fraction();
                            Need(head>=0&&head<=1&&head>=last,"device playback must be monotonic");
                            if(head>last)changes++;
                            last=head;if(head>=1)break;
                            Thread.Sleep(25);
                        }
                        Need(last==1&&changes>3,"no real playback progress");
                    }
                }finally{Array.Copy(original,sample,sample.Length);}
                Console.WriteLine("WAVEOUT_PASS frames=116640 silent=1 stop_restart=ok position=monotonic complete=1");
            }
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{listener.Stop();}
    }
}
