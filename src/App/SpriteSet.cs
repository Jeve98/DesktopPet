using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopPet
{
    /// <summary>동작 하나의 프레임들. 프레임은 화면 배율에 맞게 미리 줄여 둔다.</summary>
    internal sealed class Anim : IDisposable
    {
        public string Name;
        public readonly List<Bitmap> Frames = new List<Bitmap>();
        public double Fps = 8;
        public bool Loop = true;
        public double AnchorX = 0.5;   // 발 위치 (프레임 폭 대비 비율)
        public double AnchorY = 1.0;   // 발 위치 (프레임 높이 대비 비율)
        public int SourceWidth, SourceHeight;
        public bool FromDisk;          // 외부 폴더에서 왔는지(상태 보기용). false = 내장 팩

        public int FrameIndex(double t, bool forceLoop)
        {
            int n = Frames.Count;
            if (n <= 1) return 0;
            int i = (int)Math.Floor(t * Fps);
            if (i < 0) i = 0;
            if (Loop || forceLoop) return i % n;
            return i >= n ? n - 1 : i;
        }

        public double Duration { get { return Frames.Count / Math.Max(0.1, Fps); } }

        public void Dispose()
        {
            foreach (Bitmap b in Frames) b.Dispose();
            Frames.Clear();
        }
    }

    /// <summary>한 동작의 원본 프레임(아직 안 줄인 png 바이트). 외부 폴더 또는 내장 팩에서 모은다.</summary>
    internal sealed class FrameSource
    {
        public string Motion;
        public List<byte[]> Pngs = new List<byte[]>();   // 내장 팩: 메모리의 바이트 (또는 테스트에서 직접 주입)
        public List<string> PngPaths;                     // 폴더 소스: 파일 경로(지연 로딩). null이 아니면 이쪽을 씀
        public byte[] AnimJson;   // 없을 수 있음
        public bool FromDisk;

        // 폴더 소스는 경로만 들고 있다가, 빌드 때 '고른 프레임만' 디스크에서 읽는다(메모리·디스크 절약).
        public int Count { get { return PngPaths != null ? PngPaths.Count : Pngs.Count; } }
        public byte[] BytesAt(int i) { return PngPaths != null ? File.ReadAllBytes(PngPaths[i]) : Pngs[i]; }
    }

    /// <summary>
    /// 동작별 프레임 모음. 외부 폴더(개발자 모드)와 내장 암호화 팩을 합쳐 쓴다.
    /// 어느 쪽에도 없는 동작은 Resolve 가 비슷한 동작으로 대신한다.
    /// </summary>
    internal sealed class SpriteSet : IDisposable
    {
        public static readonly string[] MotionNames =
        {
            "idle", "walk", "tilt", "peek", "poke", "look_up", "sit", "sleep", "jump", "fall", "land", "held", "react"
        };

        public static readonly Dictionary<string, string> MotionLabels = new Dictionary<string, string>
        {
            { "idle", "대기 (숨쉬기·눈 깜빡임)" }, { "walk", "걷기" }, { "tilt", "고개 갸웃" },
            { "peek", "들여다보기" }, { "poke", "콕 찌르기 (한 번)" }, { "look_up", "올려다보기" },
            { "sit", "앉기" }, { "sleep", "잠자기" }, { "jump", "점프" }, { "fall", "떨어지기" },
            { "land", "착지 (한 번)" }, { "held", "집혀서 버둥거리기" }, { "react", "클릭 반응 (한 번)" },
        };

        static readonly Dictionary<string, double> DefaultFps = new Dictionary<string, double>
        {
            { "idle", 6 }, { "walk", 10 }, { "tilt", 6 }, { "peek", 6 }, { "poke", 10 }, { "look_up", 6 },
            { "sit", 4 }, { "sleep", 3 }, { "jump", 10 }, { "fall", 10 }, { "land", 12 }, { "held", 10 }, { "react", 12 },
        };

        static readonly HashSet<string> OneShot = new HashSet<string> { "poke", "land", "react" };

        // 역할이 정해진 예약 동작 13개. 그 외 이름의 폴더는 '사용자 정의(랜덤 재생) 애니메이션'이 된다.
        static readonly HashSet<string> Reserved = new HashSet<string>(MotionNames, StringComparer.OrdinalIgnoreCase);
        public static bool IsReserved(string name) { return Reserved.Contains(name); }

        // 기본으로 폴더를 만들어 두는 동작. 나머지(특수 동작 포함)는 그림이 없으면 idle/walk 로 대체되므로 비워 둔다.
        public static readonly string[] ScaffoldMotions = { "idle", "walk" };

        readonly Dictionary<string, Anim> anims = new Dictionary<string, Anim>(StringComparer.OrdinalIgnoreCase);
        public string Report = "";
        public double Scale = 1;

        public bool HasAny { get { return anims.Count > 0; } }
        public int Count { get { return anims.Count; } }
        public bool Has(string motion) { return anims.ContainsKey(motion); }
        public bool IsFromDisk(string motion) { Anim a; return anims.TryGetValue(motion, out a) && a.FromDisk; }

        /// <summary>예약 동작이 아닌(사용자가 새 폴더로 추가한) 애니메이션 이름들 — 랜덤 재생 대상.</summary>
        public List<string> CustomAnimationNames()
        {
            List<string> r = new List<string>();
            foreach (string k in anims.Keys) if (!Reserved.Contains(k)) r.Add(k);
            r.Sort(StringComparer.OrdinalIgnoreCase);
            return r;
        }

        // ---------- 소스 모으기 ----------

        /// <summary>외부 폴더(개발자 모드일 때만) 우선, 없으면 내장 팩에서 동작별 프레임을 모은다.</summary>
        /// <summary>
        /// 쓸 수 있는 애니메이션 이름 목록: 예약 동작 13개 + (개발자 폴더에 새로 추가된, 이미지가 든 폴더) + (내장 팩에 든 폴더).
        /// 새 폴더를 추가하면 그 이름이 여기에 들어오고, 사용자 정의 애니메이션으로 쓰인다.
        /// </summary>
        public static List<string> DiscoverNames(string externalFolder, AssetPack baked, bool useExternal)
        {
            List<string> names = new List<string>(MotionNames);
            HashSet<string> seen = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            if (useExternal && !string.IsNullOrEmpty(externalFolder) && Directory.Exists(externalFolder))
            {
                foreach (string dir in Directory.GetDirectories(externalFolder))
                {
                    string name = Path.GetFileName(dir);
                    if (string.Equals(name, "ai", StringComparison.OrdinalIgnoreCase)) continue;   // AI 설정 폴더는 애니메이션 아님
                    if (seen.Contains(name)) continue;
                    if (Directory.GetFiles(dir, "*.png").Length == 0) continue;   // 이미지가 있는 폴더만
                    seen.Add(name);
                    names.Add(name);
                }
            }
            if (baked != null)
            {
                foreach (string key in baked.Motions.Keys)
                    if (!seen.Contains(key)) { seen.Add(key); names.Add(key); }
            }
            return names;
        }

        public static List<FrameSource> CollectSources(string externalFolder, AssetPack baked, bool useExternal)
        {
            List<FrameSource> list = new List<FrameSource>();
            foreach (string motion in DiscoverNames(externalFolder, baked, useExternal))
            {
                FrameSource src = null;
                if (useExternal && !string.IsNullOrEmpty(externalFolder))
                {
                    string dir = Path.Combine(externalFolder, motion);
                    if (Directory.Exists(dir))
                    {
                        List<string> pngs = new List<string>(Directory.GetFiles(dir, "*.png"));
                        if (pngs.Count > 0)
                        {
                            pngs.Sort(NaturalCompare);
                            src = new FrameSource();
                            src.Motion = motion;
                            src.FromDisk = true;
                            src.PngPaths = pngs;   // 경로만 보관 — 빌드 때 고른 프레임만 읽음(전부 즉시 읽지 않음)
                            string anim = Path.Combine(dir, "anim.json");
                            if (File.Exists(anim)) { try { src.AnimJson = File.ReadAllBytes(anim); } catch (Exception) { } }
                            if (src.Count == 0) src = null;
                        }
                    }
                }
                if (src == null && baked != null && baked.HasMotion(motion))
                {
                    src = new FrameSource();
                    src.Motion = motion;
                    src.FromDisk = false;
                    foreach (KeyValuePair<string, byte[]> kv in baked.Motions[motion]) src.Pngs.Add(kv.Value);
                    byte[] anim;
                    if (baked.AnimJson.TryGetValue(motion, out anim)) src.AnimJson = anim;
                }
                if (src != null) list.Add(src);
            }
            return list;
        }

        // ---------- 만들기 ----------

        public static SpriteSet Build(List<FrameSource> sources, double targetHeightPx, bool pixelArt)
        {
            return Build(sources, targetHeightPx, pixelArt, false, 0);
        }

        /// <summary>
        /// autoAlign=true 면 각 동작을 '캐릭터 내용(투명 제외)'의 발 중심·바닥 기준으로 잘라 정렬하고,
        /// idle 캐릭터 높이를 기준으로 한 배율로 통일한다. 크기·캔버스가 제각각인 게임 스프라이트도 맞춰짐.
        /// maxFrames>0 이면 프레임이 그보다 많은 동작은 고르게 추출해서 그 수 이하로 줄인다.
        /// </summary>
        public static SpriteSet Build(List<FrameSource> sources, double targetHeightPx, bool pixelArt, bool autoAlign, int maxFrames)
        {
            SpriteSet set = new SpriteSet();
            if (sources == null || sources.Count == 0) return set;
            if (autoAlign) return BuildAligned(set, sources, targetHeightPx, pixelArt, maxFrames);

            int refHeight = ReferenceHeight(sources);
            if (refHeight <= 0) return set;
            double scale = targetHeightPx / refHeight;
            set.Scale = scale;
            StringBuilder report = new StringBuilder();
            report.AppendLine("  (원본 " + refHeight + "px → 화면 " + Math.Round(targetHeightPx) + "px, 배율 " + scale.ToString("0.###") + ")");
            foreach (FrameSource src in sources)
            {
                try
                {
                    Anim a = BuildAnim(src, scale, pixelArt, maxFrames);
                    if (a == null) continue;
                    set.anims[src.Motion] = a;
                    report.AppendLine("  " + src.Motion + ": " + a.Frames.Count + "프레임 " + (src.FromDisk ? "[폴더]" : "[내장]")
                        + " (" + a.SourceWidth + "×" + a.SourceHeight + ", " + a.Fps + "fps" + (a.Loop ? ", 반복" : ", 한 번") + ")");
                }
                catch (Exception ex)
                {
                    report.AppendLine("  " + src.Motion + ": 실패 - " + ex.Message);
                    Log.Error("동작 만들기 " + src.Motion, ex);
                }
            }
            set.Report = report.ToString();
            return set;
        }

        // ---------- 자동 정렬(크기 보정) ----------

        static SpriteSet BuildAligned(SpriteSet set, List<FrameSource> sources, double targetHeightPx, bool pixelArt, int maxFrames)
        {
            // idle 을 먼저 처리해서 '기준 내용 높이'를 잡는다(없으면 처음 동작 기준).
            List<FrameSource> order = new List<FrameSource>();
            FrameSource idle = sources.Find(delegate(FrameSource s) { return s.Motion == "idle" && s.Count > 0; });
            if (idle != null) order.Add(idle);
            foreach (FrameSource s in sources) if (!ReferenceEquals(s, idle) && s.Count > 0) order.Add(s);

            StringBuilder report = new StringBuilder();
            double refContentH = -1, scale = 1;
            foreach (FrameSource src in order)
            {
                List<Bitmap> raw = new List<Bitmap>();
                try
                {
                    List<int> idx = PickIndices(src.Count, maxFrames);
                    foreach (int i in idx) raw.Add(DecodePng(src.BytesAt(i)));
                    int L, T, R, B;
                    if (!UnionBounds(raw, 20, out L, out T, out R, out B)) continue;
                    int cropW = R - L, cropH = B - T;
                    if (cropW < 1 || cropH < 1) continue;
                    int bandTop = Math.Max(T, B - Math.Max(1, (int)(cropH * 0.20)));
                    double footX = FootCenterX(raw, L, R, bandTop, B, 20);

                    if (refContentH < 0)
                    {
                        refContentH = cropH;
                        scale = targetHeightPx / Math.Max(1, refContentH);
                        set.Scale = scale;
                        report.AppendLine("  (기준 캐릭터높이 " + refContentH + "px → 화면 " + Math.Round(targetHeightPx) + "px, 배율 " + scale.ToString("0.###") + ", 자동정렬)");
                    }

                    Anim a = new Anim();
                    a.Name = src.Motion;
                    a.FromDisk = src.FromDisk;
                    double fps;
                    a.Fps = DefaultFps.TryGetValue(src.Motion, out fps) ? fps : 8;
                    a.Loop = !OneShot.Contains(src.Motion);
                    if (src.AnimJson != null)
                    {
                        try
                        {
                            Dictionary<string, object> d = Json.Parse(Utf8(src.AnimJson));
                            a.Fps = Json.Num(d, "fps", a.Fps, 0.5, 60);
                            a.Loop = Json.Bool(d, "loop", a.Loop);
                        }
                        catch (Exception ex) { Log.Error(src.Motion + " anim.json", ex); }
                    }
                    a.AnchorX = cropW > 0 ? (footX - L) / cropW : 0.5;
                    a.AnchorY = 1.0;   // 발 = 내용 바닥
                    a.SourceWidth = cropW;
                    a.SourceHeight = cropH;
                    foreach (Bitmap bm in raw) a.Frames.Add(CropScale(bm, L, T, cropW, cropH, scale, pixelArt));
                    set.anims[src.Motion] = a;
                    report.AppendLine("  " + src.Motion + ": " + a.Frames.Count + "프레임 " + (src.FromDisk ? "[폴더]" : "[내장]")
                        + " (내용 " + cropW + "×" + cropH + (idx.Count < src.Count ? (", " + src.Count + "장중 추출") : "")
                        + ", " + a.Fps + "fps" + (a.Loop ? ", 반복" : ", 한 번") + ")");
                }
                catch (Exception ex)
                {
                    report.AppendLine("  " + src.Motion + ": 실패 - " + ex.Message);
                    Log.Error("동작 정렬 " + src.Motion, ex);
                }
                finally
                {
                    foreach (Bitmap bm in raw) bm.Dispose();
                }
            }
            set.Report = report.ToString();
            return set;
        }

        // 전체 프레임 중 maxFrames 이하로 고르게 '인덱스'만 추린다(실제 바이트는 고른 것만 읽음).
        static List<int> PickIndices(int count, int maxFrames)
        {
            List<int> r = new List<int>();
            if (maxFrames <= 0 || count <= maxFrames) { for (int i = 0; i < count; i++) r.Add(i); return r; }
            int step = (count + maxFrames - 1) / maxFrames;
            for (int i = 0; i < count; i += step) r.Add(i);
            return r;
        }

        static bool AlphaBounds(Bitmap bmp, int thr, out int L, out int T, out int R, out int B)
        {
            L = int.MaxValue; T = int.MaxValue; R = -1; B = -1;
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = d.Stride, W = bmp.Width, H = bmp.Height;
                byte[] row = new byte[Math.Abs(stride)];
                long baseA = d.Scan0.ToInt64();
                for (int y = 0; y < H; y++)
                {
                    Marshal.Copy((IntPtr)(baseA + (long)y * stride), row, 0, row.Length);
                    int off = 3;
                    for (int x = 0; x < W; x++, off += 4)
                        if (row[off] > thr) { if (x < L) L = x; if (x > R) R = x; if (y < T) T = y; if (y > B) B = y; }
                }
            }
            finally { bmp.UnlockBits(d); }
            if (R < 0) return false;
            R++; B++;
            return true;
        }

        static bool UnionBounds(List<Bitmap> raw, int thr, out int L, out int T, out int R, out int B)
        {
            L = int.MaxValue; T = int.MaxValue; R = -1; B = -1; bool any = false;
            foreach (Bitmap bm in raw)
            {
                int l, t, r, b;
                if (AlphaBounds(bm, thr, out l, out t, out r, out b)) { any = true; if (l < L) L = l; if (t < T) T = t; if (r > R) R = r; if (b > B) B = b; }
            }
            return any;
        }

        static double FootCenterX(List<Bitmap> raw, int L, int R, int bandTop, int bandBottom, int thr)
        {
            double sx = 0, sw = 0;
            int n = raw.Count, stepF = Math.Max(1, n / 10);
            for (int i = 0; i < n; i += stepF)
            {
                Bitmap bm = raw[i];
                int bt = Math.Max(0, bandTop), bb = Math.Min(bm.Height, bandBottom);
                int lo = Math.Max(0, L), hi = Math.Min(bm.Width, R);
                if (hi <= lo || bb <= bt) continue;
                BitmapData d = bm.LockBits(new Rectangle(0, 0, bm.Width, bm.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int stride = d.Stride;
                    byte[] row = new byte[Math.Abs(stride)];
                    long baseA = d.Scan0.ToInt64();
                    for (int y = bt; y < bb; y++)
                    {
                        Marshal.Copy((IntPtr)(baseA + (long)y * stride), row, 0, row.Length);
                        for (int x = lo; x < hi; x++) if (row[x * 4 + 3] > thr) { sx += x; sw += 1; }
                    }
                }
                finally { bm.UnlockBits(d); }
            }
            return sw > 0 ? sx / sw : (L + R) / 2.0;
        }

        static Bitmap CropScale(Bitmap src, int L, int T, int w, int h, double scale, bool pixelArt)
        {
            int dw = Math.Max(1, (int)Math.Round(w * scale)), dh = Math.Max(1, (int)Math.Round(h * scale));
            Bitmap dst = new Bitmap(dw, dh, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(dst))
            using (ImageAttributes ia = new ImageAttributes())
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = pixelArt ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = pixelArt ? PixelOffsetMode.Half : PixelOffsetMode.HighQuality;
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle(0, 0, dw, dh), L, T, w, h, GraphicsUnit.Pixel, ia);
            }
            return dst;
        }

        static int ReferenceHeight(List<FrameSource> sources)
        {
            FrameSource idle = sources.Find(delegate(FrameSource s) { return s.Motion == "idle" && s.Count > 0; });
            FrameSource pick = idle ?? sources.Find(delegate(FrameSource s) { return s.Count > 0; });
            if (pick == null) return 0;
            using (Bitmap b = DecodePng(pick.BytesAt(0))) return b.Height;
        }

        static Anim BuildAnim(FrameSource src, double scale, bool pixelArt, int maxFrames)
        {
            if (src.Count == 0) return null;
            Anim a = new Anim();
            a.Name = src.Motion;
            a.FromDisk = src.FromDisk;
            double fps;
            a.Fps = DefaultFps.TryGetValue(src.Motion, out fps) ? fps : 8;
            a.Loop = !OneShot.Contains(src.Motion);

            if (src.AnimJson != null)
            {
                try
                {
                    Dictionary<string, object> d = Json.Parse(Utf8(src.AnimJson));
                    a.Fps = Json.Num(d, "fps", a.Fps, 0.5, 60);
                    a.Loop = Json.Bool(d, "loop", a.Loop);
                    a.AnchorX = Json.Num(d, "anchorX", a.AnchorX, -1, 2);
                    a.AnchorY = Json.Num(d, "anchorY", a.AnchorY, -1, 2);
                }
                catch (Exception ex) { Log.Error(src.Motion + " anim.json", ex); }
            }

            foreach (int i in PickIndices(src.Count, maxFrames))
            {
                using (Bitmap raw = DecodePng(src.BytesAt(i)))
                {
                    if (a.Frames.Count == 0) { a.SourceWidth = raw.Width; a.SourceHeight = raw.Height; }
                    a.Frames.Add(ScaleImage(raw, scale, pixelArt));
                }
            }
            return a;
        }

        static string Utf8(byte[] b)
        {
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return new UTF8Encoding(false).GetString(b, 3, b.Length - 3);
            return new UTF8Encoding(false).GetString(b);
        }

        static Bitmap DecodePng(byte[] bytes)
        {
            using (MemoryStream ms = new MemoryStream(bytes, false))
            using (Bitmap tmp = new Bitmap(ms))
            {
                Bitmap copy = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(copy))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(tmp, new Rectangle(0, 0, tmp.Width, tmp.Height), 0, 0, tmp.Width, tmp.Height, GraphicsUnit.Pixel);
                }
                return copy;
            }
        }

        static Bitmap ScaleImage(Bitmap src, double scale, bool pixelArt)
        {
            int w = Math.Max(1, (int)Math.Round(src.Width * scale));
            int h = Math.Max(1, (int)Math.Round(src.Height * scale));
            Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(dst))
            using (ImageAttributes ia = new ImageAttributes())
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = pixelArt ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = pixelArt ? PixelOffsetMode.Half : PixelOffsetMode.HighQuality;
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            return dst;
        }

        /// <summary>
        /// 이 동작에 해당하는 그림만 돌려준다. 없으면 null (호출부가 원래 애니메이션/임시 캐릭터로 그림).
        /// 다른 동작의 그림을 대신 가져오지 않는다 — "그림 넣은 동작만 바뀌고 나머지는 원래대로".
        /// </summary>
        public Anim Get(string motion)
        {
            Anim a;
            return motion != null && anims.TryGetValue(motion, out a) ? a : null;
        }

        public void Extents(out double left, out double right, out double up, out double down)
        {
            left = right = up = down = 0;
            foreach (Anim a in anims.Values)
            {
                foreach (Bitmap f in a.Frames)
                {
                    left = Math.Max(left, a.AnchorX * f.Width);
                    right = Math.Max(right, (1 - a.AnchorX) * f.Width);
                    up = Math.Max(up, a.AnchorY * f.Height);
                    down = Math.Max(down, (1 - a.AnchorY) * f.Height);
                }
            }
        }

        public static int NaturalCompare(string a, string b)
        {
            a = Path.GetFileNameWithoutExtension(a);
            b = Path.GetFileNameWithoutExtension(b);
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a.Substring(si, i - si).TrimStart('0');
                    string nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                    int c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    int c = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        public void Dispose()
        {
            foreach (Anim a in anims.Values) a.Dispose();
            anims.Clear();
        }
    }
}
