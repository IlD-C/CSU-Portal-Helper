using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CsuAssist
{
    // A small monochrome mark for the taskbar. The window and EXE use app.ico.
    internal sealed class TrayGlyph : IDisposable
    {
        readonly NotifyIcon tray;
        Icon current;
        bool paused;
        Color ink;
        int edge;

        internal TrayGlyph(NotifyIcon target) { tray=target; }

        internal static Color Palette(bool lightTaskbar)
        {
            return lightTaskbar ? Color.FromArgb(54,65,73) : Color.FromArgb(218,226,230);
        }

        static Color TaskbarInk()
        {
            if(SystemInformation.HighContrast)return SystemColors.WindowText;
            try
            {
                using(var key=Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",false))
                    if(key!=null)return Palette(Object.Equals(key.GetValue("SystemUsesLightTheme",0),1));
            }
            catch { /* Older desktops can lack this preference. */ }
            return Palette(false);
        }

        internal static Bitmap Render(int size,Color color,bool isPaused)
        {
            // Supersample the 16-unit geometry for even strokes at fractional DPI scales.
            const int scale=4;
            using(var mask=new Bitmap(size*scale,size*scale,PixelFormat.Format32bppArgb))
            {
                using(var g=Graphics.FromImage(mask))
                using(var stroke=new Pen(Color.White,1.55f))
                {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.ScaleTransform(mask.Width/16f,mask.Height/16f);
                    stroke.StartCap=stroke.EndCap=LineCap.Round;
                    stroke.LineJoin=LineJoin.Round;
                    g.DrawBezier(stroke,1.35f,5.5f,4.95f,1.8f,11.05f,1.8f,14.65f,5.5f);
                    g.DrawBezier(stroke,3.6f,8.05f,6f,5.65f,10f,5.65f,12.4f,8.05f);
                    stroke.Width=1.7f;
                    if(isPaused)
                    {
                        g.DrawLine(stroke,6.5f,10.25f,6.5f,13.15f);
                        g.DrawLine(stroke,9.5f,10.25f,9.5f,13.15f);
                    }
                    else
                    {
                        g.DrawLines(stroke,new[]{new PointF(5.5f,11.35f),
                            new PointF(7.35f,13.2f),new PointF(10.75f,9.8f)});
                    }
                }
                var image=new Bitmap(size,size,PixelFormat.Format32bppArgb);
                for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    int a=0;
                    for(int j=0;j<scale;j++)
                    for(int i=0;i<scale;i++)a+=mask.GetPixel(x*scale+i,y*scale+j).A;
                    const int samples=scale*scale;
                    image.SetPixel(x,y,Color.FromArgb((a+samples/2)/samples,color));
                }
                return image;
            }
        }

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
        internal static Icon Create(int size,Color color,bool isPaused)
        {
            using(var image=Render(size,color,isPaused))
            {
                IntPtr raw=image.GetHicon();
                try { using(var icon=Icon.FromHandle(raw))return (Icon)icon.Clone(); }
                finally { DestroyIcon(raw); }
            }
        }

        internal void SetPaused(bool value)
        {
            if(current!=null && paused==value)return;
            Apply(value);
        }

        internal void Refresh(){Apply(paused);}
        void Apply(bool value)
        {
            Icon replacement=null;
            try
            {
                int size=Math.Max(16,Math.Min(64,SystemInformation.SmallIconSize.Width));
                Color color=TaskbarInk();
                if(current!=null && edge==size && color==ink && paused==value)return;
                replacement=Create(size,color,value);
                tray.Icon=replacement;
                var old=current;
                current=replacement;replacement=null;
                edge=size;ink=color;paused=value;
                if(old!=null)old.Dispose();
            }
            catch { /* Retain the previous icon if Windows cannot replace it. */ }
            finally { if(replacement!=null)replacement.Dispose(); }
        }
        public void Dispose()
        {
            if(current!=null){current.Dispose();current=null;}
        }
    }
}
