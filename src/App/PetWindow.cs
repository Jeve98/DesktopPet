using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DesktopPet
{
    /// <summary>
    /// 펫을 그리는 투명 창. 픽셀마다 투명도를 갖는 레이어드 창(UpdateLayeredWindow)이라
    /// 그림이 없는 부분은 클릭이 아래로 통과한다. 포커스를 빼앗지 않는다.
    /// </summary>
    internal sealed class PetWindow : Form
    {
        IntPtr memDC = IntPtr.Zero, dib = IntPtr.Zero, oldObj = IntPtr.Zero;
        Bitmap surface;
        int bufW, bufH;

        public Bitmap Surface { get { return surface; } }
        public int BufferWidth { get { return bufW; } }
        public int BufferHeight { get { return bufH; } }

        public PetWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "DesktopPet";
            Location = new Point(-32000, -32000);
            Size = new Size(1, 1);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE)
            {
                m.Result = new IntPtr(Native.MA_NOACTIVATE);
                return;
            }
            if (m.Msg == Native.WM_DPICHANGED)
            {
                m.Result = IntPtr.Zero;   // 크기·배율은 직접 관리한다
                return;
            }
            base.WndProc(ref m);
        }

        public void EnsureBuffer(int w, int h)
        {
            w = Math.Max(1, w);
            h = Math.Max(1, h);
            if (surface != null && w == bufW && h == bufH) return;
            FreeBuffer();
            Native.BITMAPINFOHEADER bi = new Native.BITMAPINFOHEADER();
            bi.biSize = 40;
            bi.biWidth = w;
            bi.biHeight = -h;   // 위에서 아래로
            bi.biPlanes = 1;
            bi.biBitCount = 32;
            bi.biCompression = 0;
            IntPtr bits;
            dib = Native.CreateDIBSection(IntPtr.Zero, ref bi, 0, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero) throw new InvalidOperationException("그림 버퍼를 만들지 못했습니다.");
            memDC = Native.CreateCompatibleDC(IntPtr.Zero);
            oldObj = Native.SelectObject(memDC, dib);
            surface = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
            bufW = w;
            bufH = h;
        }

        /// <summary>버퍼 내용을 화면의 (x, y) 위치에 표시한다.</summary>
        public void Present(int x, int y)
        {
            if (surface == null || !IsHandleCreated) return;
            Native.GdiFlush();
            Native.POINT dst = new Native.POINT(x, y);
            Native.SIZE size = new Native.SIZE(bufW, bufH);
            Native.POINT src = new Native.POINT(0, 0);
            Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
            blend.BlendOp = Native.AC_SRC_OVER;
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = 255;
            blend.AlphaFormat = Native.AC_SRC_ALPHA;
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDC, ref src, 0, ref blend, Native.ULW_ALPHA);
        }

        void FreeBuffer()
        {
            if (surface != null) { surface.Dispose(); surface = null; }
            if (memDC != IntPtr.Zero)
            {
                if (oldObj != IntPtr.Zero) Native.SelectObject(memDC, oldObj);
                Native.DeleteDC(memDC);
                memDC = IntPtr.Zero;
                oldObj = IntPtr.Zero;
            }
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
            bufW = bufH = 0;
        }

        protected override void Dispose(bool disposing)
        {
            FreeBuffer();
            base.Dispose(disposing);
        }
    }
}
