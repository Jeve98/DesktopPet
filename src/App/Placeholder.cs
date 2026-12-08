using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DesktopPet
{
    /// <summary>
    /// 그림 파일이 하나도 없을 때 쓰는 임시 캐릭터 (말랑한 보라색 떡에 새싹 하나).
    /// 코드로 그리기 때문에 파일이 필요 없고, 모든 동작을 흉내 낸다.
    /// </summary>
    internal sealed class Placeholder
    {
        public double Size = 96;   // 키 (DIP)

        static readonly Color BodyTop = Color.FromArgb(255, 243, 236, 255);
        static readonly Color BodyBottom = Color.FromArgb(255, 206, 186, 245);
        static readonly Color Outline = Color.FromArgb(255, 104, 78, 156);
        static readonly Color Cheek = Color.FromArgb(150, 247, 150, 186);
        static readonly Color EyeColor = Color.FromArgb(255, 46, 34, 66);
        static readonly Color Leaf = Color.FromArgb(255, 116, 190, 104);
        static readonly Color LeafDark = Color.FromArgb(255, 66, 132, 70);

        enum Eyes { Open, Closed, Happy, Surprised, Dizzy }

        public void Extents(double dpi, out double left, out double right, out double up, out double down)
        {
            double h = Size * dpi;
            left = right = h * 0.75;
            up = h * 1.3;
            down = h * 0.08;
        }

        /// <summary>말풍선을 띄울 머리 꼭대기 높이 (발 기준, 픽셀).</summary>
        public double TopOffset(double dpi)
        {
            return Size * dpi * 1.05;
        }

        public static double OneShotDuration(string motion)
        {
            if (motion == "land") return 0.3;
            if (motion == "react") return 0.6;
            if (motion == "poke") return 0.6;
            return 0.5;
        }

        public void Draw(Graphics g, string motion, double t, float footX, float footY, int facing, double dpi)
        {
            float u = (float)(Size * dpi / 100.0);   // 1u = 키의 1%
            double lean = 0, tilt = 0, swing = 0;    // 도 단위
            double bob = 0, sx = 1, sy = 1;
            double eyeDx = 2, eyeDy = 0, feetPhase = 0;
            bool feetTucked = false, feetForward = false, hand = false;
            double handReach = 0, sprout = 4 * Math.Sin(t * 2.0);
            Eyes eyes = Eyes.Open;

            switch (motion)
            {
                case "walk":
                    bob = -Math.Abs(Math.Sin(t * Math.PI * 2.6)) * 5 * u;
                    lean = 5;
                    feetPhase = Math.Sin(t * Math.PI * 2.6);
                    eyeDx = 4;
                    sprout = 8 * Math.Sin(t * Math.PI * 2.6);
                    break;
                // 임시 캐릭터(내장)는 idle 과 walk 만 그린다. 그 외 동작은 렌더러가 idle/walk 로 넘겨 준다.
                default: // idle
                    {
                        double breath = 1 + 0.025 * Math.Sin(t * 2 * Math.PI / 2.4);
                        sy = breath;
                        sx = 1 / Math.Sqrt(breath);
                        if ((t % 3.7) > 3.55) eyes = Eyes.Closed;
                        eyeDx = 2 + 2 * Math.Sin(t * 0.7);
                    }
                    break;
            }

            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(footX, footY);
            if (facing < 0) g.ScaleTransform(-1, 1);
            g.TranslateTransform(0, (float)bob);
            if (swing != 0)
            {
                // 머리 위(집힌 곳)를 중심으로 흔들린다
                g.TranslateTransform(0, -96 * u);
                g.RotateTransform((float)swing);
                g.TranslateTransform(0, 96 * u);
            }
            if (lean != 0) g.RotateTransform((float)lean);
            if (tilt != 0)
            {
                g.TranslateTransform(0, -45 * u);
                g.RotateTransform((float)tilt);
                g.TranslateTransform(0, 45 * u);
            }

            float pen = Math.Max(1.5f, 2.4f * u);
            using (Pen outline = new Pen(Outline, pen))
            {
                outline.LineJoin = LineJoin.Round;

                // 발
                using (SolidBrush feet = new SolidBrush(BodyBottom))
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float fx = side * 17 * u, fy = -6 * u;
                        if (feetTucked) { fx = side * 12 * u; fy = -10 * u; }
                        else if (feetForward) { fx = side * 10 * u + 16 * u; fy = -5 * u; }
                        else if (feetPhase != 0) { fx += (float)(side * feetPhase * 7 * u); fy -= (float)(Math.Max(0, side * feetPhase) * 4 * u); }
                        RectangleF r = new RectangleF(fx - 11 * u, fy - 6 * u, 22 * u, 12 * u);
                        g.FillEllipse(feet, r);
                        g.DrawEllipse(outline, r);
                    }
                }

                // 몸통 (발바닥 근처를 중심으로 늘어나고 찌그러진다)
                GraphicsState body = g.Save();
                g.TranslateTransform(0, -6 * u);
                g.ScaleTransform((float)sx, (float)sy);
                g.TranslateTransform(0, 6 * u);

                // 새싹
                GraphicsState sproutState = g.Save();
                g.TranslateTransform(0, -80 * u);
                g.RotateTransform((float)sprout);
                using (Pen stem = new Pen(LeafDark, Math.Max(1.5f, 2.6f * u)))
                {
                    stem.StartCap = LineCap.Round;
                    stem.EndCap = LineCap.Round;
                    g.DrawBezier(stem, 0, 0, 1 * u, -6 * u, 2 * u, -10 * u, 3 * u, -14 * u);
                }
                using (SolidBrush leaf = new SolidBrush(Leaf))
                using (Pen leafPen = new Pen(LeafDark, Math.Max(1f, 1.6f * u)))
                {
                    DrawLeaf(g, leaf, leafPen, 3 * u, -14 * u, 12 * u, 7 * u, -25);
                    DrawLeaf(g, leaf, leafPen, 2 * u, -13 * u, 10 * u, 6 * u, 200);
                }
                g.Restore(sproutState);

                RectangleF bodyRect = new RectangleF(-44 * u, -82 * u, 88 * u, 76 * u);
                using (LinearGradientBrush fill = new LinearGradientBrush(new PointF(0, bodyRect.Top), new PointF(0, bodyRect.Bottom), BodyTop, BodyBottom))
                {
                    g.FillEllipse(fill, bodyRect);
                }
                g.DrawEllipse(outline, bodyRect);

                // 볼
                using (SolidBrush cheek = new SolidBrush(Cheek))
                {
                    float cy = (float)((-36 + eyeDy * 0.5) * u);
                    g.FillEllipse(cheek, (float)((-31 + eyeDx * 0.6) * u), cy, 14 * u, 8 * u);
                    g.FillEllipse(cheek, (float)((17 + eyeDx * 0.6) * u), cy, 14 * u, 8 * u);
                }

                // 눈
                DrawEyes(g, eyes, (float)(eyeDx * u), (float)((-50 + eyeDy) * u), u);

                // 콕 찌르는 손
                if (hand)
                {
                    float hx = (float)((40 + 14 * handReach) * u), hy = (float)((-30 + 6 * handReach) * u);
                    RectangleF hr = new RectangleF(hx - 7 * u, hy - 7 * u, 14 * u, 14 * u);
                    using (SolidBrush hb = new SolidBrush(BodyTop)) g.FillEllipse(hb, hr);
                    g.DrawEllipse(outline, hr);
                }
                g.Restore(body);
            }
            g.Restore(state);
        }

        static void DrawLeaf(Graphics g, Brush fill, Pen pen, float x, float y, float len, float width, float angle)
        {
            GraphicsState s = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform(angle);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(0, 0, len * 0.3f, -width, len * 0.8f, -width * 0.8f, len, 0);
                p.AddBezier(len, 0, len * 0.8f, width * 0.8f, len * 0.3f, width, 0, 0);
                g.FillPath(fill, p);
                g.DrawPath(pen, p);
            }
            g.Restore(s);
        }

        static void DrawEyes(Graphics g, Eyes eyes, float dx, float cy, float u)
        {
            using (SolidBrush b = new SolidBrush(EyeColor))
            using (Pen p = new Pen(EyeColor, Math.Max(1.5f, 2.6f * u)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                for (int side = -1; side <= 1; side += 2)
                {
                    float ex = side * 14 * u + dx;
                    switch (eyes)
                    {
                        case Eyes.Closed:
                            g.DrawArc(p, ex - 6 * u, cy - 3 * u, 12 * u, 7 * u, 10, 160);
                            break;
                        case Eyes.Happy:
                            g.DrawArc(p, ex - 6 * u, cy - 2 * u, 12 * u, 9 * u, 200, 140);
                            break;
                        case Eyes.Surprised:
                            g.FillEllipse(b, ex - 5.5f * u, cy - 6.5f * u, 11 * u, 13 * u);
                            using (SolidBrush w = new SolidBrush(Color.White)) g.FillEllipse(w, ex - 2.5f * u, cy - 4.5f * u, 4 * u, 4 * u);
                            break;
                        case Eyes.Dizzy:
                            {
                                float k = -5 * u * side;   // > <
                                g.DrawLine(p, ex - k, cy - 5 * u, ex + k * 0.2f, cy);
                                g.DrawLine(p, ex + k * 0.2f, cy, ex - k, cy + 5 * u);
                            }
                            break;
                        default:
                            g.FillEllipse(b, ex - 4 * u, cy - 6 * u, 8 * u, 12 * u);
                            using (SolidBrush w = new SolidBrush(Color.White)) g.FillEllipse(w, ex - 2 * u, cy - 4.5f * u, 3.5f * u, 3.5f * u);
                            break;
                    }
                }
            }
        }
    }
}
