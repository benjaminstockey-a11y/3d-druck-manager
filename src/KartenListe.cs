using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DruckManager
{
    // ListView fuer die Modell-Kacheln mit dem Logo als blassem Wasserzeichen im Hintergrund
    public class KartenListe : ListView
    {
        [StructLayout(LayoutKind.Sequential)]
        struct NMHDR { public IntPtr hwndFrom; public IntPtr idFrom; public int code; }
        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct NMCUSTOMDRAW { public NMHDR hdr; public int dwDrawStage; public IntPtr hdc; public RECT rc; public IntPtr dwItemSpec; public int uItemState; public IntPtr lItemlParam; }

        const int OCM_NOTIFY = 0x204E, NM_CUSTOMDRAW = -12, CDDS_PREPAINT = 1;
        const int WM_VSCROLL = 0x115, WM_MOUSEWHEEL = 0x20A, WM_KEYDOWN = 0x100;

        public bool Wasserzeichen = true;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == OCM_NOTIFY && Wasserzeichen)
            {
                try
                {
                    var h = (NMHDR)Marshal.PtrToStructure(m.LParam, typeof(NMHDR));
                    if (h.code == NM_CUSTOMDRAW)
                    {
                        var cd = (NMCUSTOMDRAW)Marshal.PtrToStructure(m.LParam, typeof(NMCUSTOMDRAW));
                        if (cd.dwDrawStage == CDDS_PREPAINT && cd.hdc != IntPtr.Zero) ZeichneHintergrund(cd.hdc);
                    }
                }
                catch (Exception) { }
            }
            base.WndProc(ref m);
            // beim Scrollen alles neu zeichnen, damit das Wasserzeichen stehen bleibt
            if (Wasserzeichen && (m.Msg == WM_VSCROLL || m.Msg == WM_MOUSEWHEEL || m.Msg == WM_KEYDOWN)) Invalidate();
        }

        void ZeichneHintergrund(IntPtr hdc)
        {
            var bild = Logo.Wasserzeichen(ClientSize);
            if (bild == null) return;
            using (var g = Graphics.FromHdc(hdc))
            {
                int x = (ClientSize.Width - bild.Width) / 2, y = (ClientSize.Height - bild.Height) / 2;
                g.DrawImageUnscaled(bild, x, y);
            }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (Wasserzeichen) Invalidate(); }
    }
}
