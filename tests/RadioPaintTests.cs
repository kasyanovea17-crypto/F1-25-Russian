using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;

internal static class PaintProbe {
    const BindingFlags All=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    static Button Make(Type type,string name,string glyph,string kind,int x,int width){
        var b=(Button)Activator.CreateInstance(type,All,null,new object[]{name,glyph,kind},null);
        b.Bounds=new Rectangle(x,8,width,44);return b;
    }
    static Bitmap Draw(Button b,Color seed){
        var frame=new Bitmap(b.Width,b.Height);
        using(var g=Graphics.FromImage(frame))
        using(var p=new PaintEventArgs(g,b.ClientRectangle)){
            g.Clear(seed);
            b.GetType().GetMethod("OnPaint",All).Invoke(b,new object[]{p});
        }
        return frame;
    }
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr w);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr w,IntPtr dc);
    [DllImport("gdi32.dll")]static extern bool BitBlt(IntPtr dc,int x,int y,int w,int h,IntPtr from,int a,int b,int op);
    static Bitmap Read(Button b){
        var frame=new Bitmap(b.Width,b.Height);
        IntPtr from=GetDC(b.Handle);
        try {
            using(var g=Graphics.FromImage(frame)){
                IntPtr dc=g.GetHdc();
                try{if(!BitBlt(dc,0,0,b.Width,b.Height,from,0,0,0x00CC0020))throw new Exception("BitBlt failed");}
                finally{g.ReleaseHdc(dc);}
            }
        }finally{ReleaseDC(b.Handle,from);}
        return frame;
    }
    class Watch:NativeWindow,IDisposable{
        public int paints;
        internal Watch(Button b){AssignHandle(b.Handle);}
        protected override void WndProc(ref Message m){base.WndProc(ref m);if(m.Msg==15)paints++;}
        public void Dispose(){ReleaseHandle();}
    }
    [STAThread] static int Main(string[] args){
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var t=Assembly.LoadFrom(Path.GetFullPath(args[0])).GetType("RadioAction",true);
        int dirty=0,paints=0,foreign=0,invalid=0;
        using(var f=new Form{ShowInTaskbar=false,Opacity=0,FormBorderStyle=FormBorderStyle.None,ClientSize=new Size(670,60),BackColor=Color.FromArgb(20,21,26)}){
            var buttons=new[]{Make(t,"Скачать и установить","download","primary",208,258),Make(t,"Журнал","journal","link",8,105),
                       Make(t,"Об озвучке","info","icon",121,44),Make(t,"Проверить","","outline",490,156)};
            f.Controls.AddRange(buttons);f.Show();Application.DoEvents();
            foreach(var b in buttons){
                using(var a=Draw(b,Color.Fuchsia))using(var c=Draw(b,Color.Lime)){
                    for(int x=0;x<a.Width;x++)for(int y=0;y<a.Height;y++)if(a.GetPixel(x,y)!=c.GetPixel(x,y))dirty++;
                }
            }
            string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);
            for(int i=0;i<3;i++)for(int index=0;index<buttons.Length;index++){
                Button b=buttons[index];
                if(i==1||i==2)
                    t.GetMethod(i==1?"OnMouseEnter":"OnMouseLeave",All).Invoke(b,new object[]{EventArgs.Empty});
                using(var observer=new Watch(b)){
                    buttons[0].Refresh();b.Refresh();
                    Application.DoEvents();paints+=observer.paints;
                    using(Bitmap snap=Read(b)){
                        int red=0,lit=0;
                        for(int x=0;x<snap.Width;x++)for(int y=0;y<snap.Height;y++){
                            var p=snap.GetPixel(x,y);
                            if(p.R>140&&p.R>p.G*1.5&&p.R>p.B*1.4)red++;
                            if(p.R>115&&p.G>115&&p.B>115)lit++;
                        }
                        if(index==0&&red<4000||lit<10||observer.paints==0)invalid++;
                        if(index!=0)foreign+=red;
                        if(i==0)snap.Save(Path.Combine(folder,"wm-"+index+".png"),ImageFormat.Png);
                    }
                }
            }
            f.Close();
        }
        Console.WriteLine("PAINT seed_diff="+dirty+" wm_paint="+paints+" foreign_red="+foreign+" invalid="+invalid);
        return dirty+foreign+invalid==0?0:1;
    }
}
