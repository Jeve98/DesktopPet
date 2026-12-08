using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DesktopPet
{
    /// <summary>창 버퍼 크기와 그 안에서 발 위치.</summary>
    internal struct CanvasLayout
    {
        public int Width, Height;
        public float AnchorX, AnchorY;
    }

    /// <summary>캐릭터 그림과 말풍선을 버퍼에 그린다. (WinForms 와 무관해서 미리보기 테스트가 가능)</summary>
    internal static class Painter
    {
        const float BubbleTextWidth = 230;   // DIP

        /// <summary>그림이 차지하는 범위(발 기준)와 말풍선 공간을 합쳐 창 크기를 정한다.</summary>
        public static CanvasLayout Layout(double left, double right, double up, double down, float lineHeight, double dpi)
        {
            float padX = (float)(10 * dpi), padY = (float)(6 * dpi), tail = (float)(8 * dpi), gap = (float)(4 * dpi);
            float bubbleW = (float)(BubbleTextWidth * dpi) + 2 * padX;
            float bubbleH = lineHeight * 3 + 2 * padY + tail + gap;
            double half = Math.Max(Math.Max(left, right), bubbleW / 2 + 2);
            CanvasLayout c = new CanvasLayout();
            c.Width = (int)Math.Ceiling(2 * half + 6);
            if (c.Width % 2 == 1) c.Width++;
            c.Height = (int)Math.Ceiling(up + down + bubbleH + 8);
            c.AnchorX = c.Width / 2;
            c.AnchorY = (float)Math.Round(4 + bubbleH + up);
            return c;
        }

        /// <summary>창 리사이즈처럼 보이는 반투명 테두리 + 8개 핸들(모서리·변)을 그린다.</summary>
        public static void DrawResizeFrame(Graphics g, RectangleF box, double dpi, bool active)
        {
            float d = (float)dpi;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Color accent = Color.FromArgb(active ? 70 : 46, 96, 156, 240);
            using (SolidBrush fill = new SolidBrush(accent)) g.FillRectangle(fill, box);
            using (Pen border = new Pen(Color.FromArgb(235, 96, 156, 240), Math.Max(1f, 1.4f * d)))
            {
                border.DashStyle = DashStyle.Dash;
                g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);
            }
            float hs = Math.Max(4.5f, 4.5f * d);
            float[] xs = { box.Left, box.Left + box.Width * 0.5f, box.Right };
            float[] ys = { box.Top, box.Top + box.Height * 0.5f, box.Bottom };
            using (SolidBrush hb = new SolidBrush(Color.White))
            using (Pen hp = new Pen(Color.FromArgb(235, 64, 116, 206), Math.Max(1f, 1.2f * d)))
            {
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        if (i == 1 && j == 1) continue;   // 가운데는 핸들 없음
                        RectangleF r = new RectangleF(xs[i] - hs, ys[j] - hs, hs * 2, hs * 2);
                        g.FillRectangle(hb, r);
                        g.DrawRectangle(hp, r.X, r.Y, r.Width, r.Height);
                    }
            }
        }

        public static void DrawSprite(Graphics g, Anim a, Bitmap f, float anchorX, float anchorY, bool flip)
        {
            int left = (int)Math.Round(anchorX - a.AnchorX * f.Width);
            int top = (int)Math.Round(anchorY - a.AnchorY * f.Height);
            g.CompositingMode = CompositingMode.SourceOver;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            Rectangle dest = new Rectangle(left, top, f.Width, f.Height);
            if (flip)
            {
                GraphicsState s = g.Save();
                g.TranslateTransform(anchorX, 0);
                g.ScaleTransform(-1, 1);
                g.TranslateTransform(-anchorX, 0);
                g.DrawImage(f, dest, 0, 0, f.Width, f.Height, GraphicsUnit.Pixel);
                g.Restore(s);
            }
            else
            {
                g.DrawImage(f, dest, 0, 0, f.Width, f.Height, GraphicsUnit.Pixel);
            }
        }

        /// <summary>머리 위(headTop)에 말풍선을 그린다. 최대 3줄, 넘치면 … 으로 줄인다.</summary>
        public static void DrawBubble(Graphics g, string text, Font font, float lineHeight, StringFormat fmt,
            float anchorX, float headTop, int canvasWidth, double dpiScale)
        {
            float dpi = (float)dpiScale;
            float padX = 10 * dpi, padY = 6 * dpi, tail = 8 * dpi, r = 9 * dpi, tw = 6 * dpi;
            float maxText = BubbleTextWidth * dpi;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            SizeF sz = g.MeasureString(text, font, (int)maxText, fmt);
            float w = Math.Max(Math.Min(maxText, sz.Width) + 2 * padX + 2, 2 * r + 2 * tw + 4);
            float h = Math.Min(sz.Height, lineHeight * 3) + 2 * padY;
            float bx = Math.Max(2, Math.Min(canvasWidth - w - 2, anchorX - w / 2));
            float bottom = headTop - 3 * dpi;
            float by = Math.Max(2, bottom - tail - h);
            float tx = Math.Max(bx + r + tw, Math.Min(bx + w - r - tw, anchorX));

            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(bx, by, 2 * r, 2 * r, 180, 90);
                path.AddArc(bx + w - 2 * r, by, 2 * r, 2 * r, 270, 90);
                path.AddArc(bx + w - 2 * r, by + h - 2 * r, 2 * r, 2 * r, 0, 90);
                path.AddLine(tx + tw, by + h, tx, by + h + tail);
                path.AddLine(tx, by + h + tail, tx - tw, by + h);
                path.AddArc(bx, by + h - 2 * r, 2 * r, 2 * r, 90, 90);
                path.CloseFigure();
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(246, 255, 255, 255)))
                using (Pen pen = new Pen(Color.FromArgb(255, 112, 88, 152), Math.Max(1f, 1.5f * dpi)))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
            }
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(255, 52, 42, 70)))
            {
                g.DrawString(text, font, ink, new RectangleF(bx + padX - 1, by + padY, w - 2 * padX + 2, h - 2 * padY), fmt);
            }
        }
    }
}
