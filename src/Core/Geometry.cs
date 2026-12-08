using System;
using System.Collections.Generic;

namespace DesktopPet
{
    /// <summary>화면 좌표(물리 픽셀) 사각형. 플랫폼 독립.</summary>
    public struct RectD
    {
        public double Left, Top, Right, Bottom;

        public RectD(double left, double top, double right, double bottom)
        {
            Left = left; Top = top; Right = right; Bottom = bottom;
        }

        public double Width { get { return Right - Left; } }
        public double Height { get { return Bottom - Top; } }
        public double CenterX { get { return (Left + Right) * 0.5; } }
        public double CenterY { get { return (Top + Bottom) * 0.5; } }
        public bool IsEmpty { get { return Width <= 0 || Height <= 0; } }

        public bool Contains(double x, double y)
        {
            return x >= Left && x < Right && y >= Top && y < Bottom;
        }

        public override string ToString()
        {
            return string.Format("[{0:0},{1:0} {2:0}x{3:0}]", Left, Top, Width, Height);
        }
    }

    public static class MathUtil
    {
        public static double Clamp(double v, double lo, double hi)
        {
            if (hi < lo) return (lo + hi) * 0.5;
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }
    }

    public enum PoiKind { DesktopIcon, TaskbarButton }

    /// <summary>펫이 구경하러 가는 대상(바탕화면 아이콘, 작업 표시줄 버튼).</summary>
    public sealed class Poi
    {
        public string Key;
        public string Name;
        public PoiKind Kind;
        public RectD Rect;
        public bool Visible = true;

        public Poi Clone()
        {
            return (Poi)MemberwiseClone();
        }
    }

    public sealed class MonitorInfo
    {
        public RectD Bounds;
        public RectD WorkArea;
        public double DpiScale = 1.0;
        public bool Primary;
    }

    /// <summary>한 시점의 화면 상태. UI 스레드가 만들어 Brain에 넘긴다.</summary>
    public sealed class WorldSnapshot
    {
        public List<MonitorInfo> Monitors = new List<MonitorInfo>();
        public List<Poi> Icons = new List<Poi>();
        public List<Poi> TaskbarButtons = new List<Poi>();
    }

    /// <summary>펫이 설 수 있는 발판. 바닥(작업 영역 아래쪽 가장자리) 또는 아이콘 윗면.</summary>
    public sealed class Platform
    {
        public string Id;
        public double Y;
        public double Left, Right;   // 발 위치(X)가 있을 수 있는 범위
        public int Monitor;
        public Poi Icon;              // null 이면 바닥

        public bool IsGround { get { return Icon == null; } }
        public double CenterX { get { return (Left + Right) * 0.5; } }

        public bool ContainsX(double x)
        {
            return x >= Left - 0.5 && x <= Right + 0.5;
        }
    }
}
