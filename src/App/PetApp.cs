using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DesktopPet
{
    /// <summary>프로그램 전체를 묶는 곳: 타이머, 그리기, 마우스, 개발자 모드, 트레이 메뉴.</summary>
    internal sealed class PetApp : ApplicationContext, IAnimInfo
    {
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValueName = "DesktopPet";
        const int GestureClicksNeeded = 7;
        const double GestureWindow = 2.0;   // 클릭 사이 최대 간격(초)

        readonly string exePath, exeDir, defaultFolder;
        DevState dev;
        AssetPack baked;
        string activeFolder;        // 개발자 모드에서 쓰는 폴더 (override 또는 default). 없으면 null

        Settings settings;
        readonly BrainConfig brainConfig = new BrainConfig();
        readonly Lines lines;
        readonly Brain brain;
        SpriteSet sprites = new SpriteSet();
        readonly Placeholder placeholder = new Placeholder();
        readonly Scanner scanner = new Scanner();
        readonly PetWindow win;
        NotifyIcon tray;
        ContextMenuStrip menu;
        readonly Timer timer;
        readonly Stopwatch clock = Stopwatch.StartNew();

        List<MonitorInfo> monitors;
        ScanResult lastScan;
        WorldSnapshot snapshot;
        bool snapshotDirty = true;
        double lastTick, nextMonitorPoll, nextVisibilityPoll, nextFullscreenPoll, nextTopmost;
        bool hiddenByFullscreen, windowVisible;

        double artScale = -1;
        float anchorX, anchorY;
        Font bubbleFont;
        float bubbleLineH;
        readonly StringFormat centered = new StringFormat();
        string lastVisualKey;
        int lastPosX = int.MinValue, lastPosY = int.MinValue;

        bool mouseDown, dragging, gestureClick, resizing, altHover;
        Native.POINT downPt;
        double grabDx, grabDy;
        int gestureCount;
        double lastGestureTime = -999;
        double resizeStartScale, resizeCx, resizeCy, resizeR0;
        string resizeText;
        System.Drawing.RectangleF frameBoxBuf;   // 리사이즈 테두리(버퍼 좌표)

        AiStore aiStore;
        string aiStoreFolder;
        AiSettingsForm aiSettings;
        AiChatForm aiChat;
        bool autogenBusy;           // AI 대사 자동 생성이 돌고 있는 중

        enum ResizeRegion { None, L, R, T, B, TL, TR, BL, BR, Inside }

        public PetApp()
        {
            exePath = Application.ExecutablePath;
            exeDir = Path.GetDirectoryName(exePath);
            defaultFolder = Path.Combine(exeDir, "sprites");
            centered.Alignment = StringAlignment.Center;
            centered.LineAlignment = StringAlignment.Center;
            centered.Trimming = StringTrimming.EllipsisCharacter;

            dev = DevState.Load();
            baked = AssetPack.LoadFromExe(exePath);
            activeFolder = dev.Enabled ? ResolveActiveFolder() : null;
            if (dev.Enabled && activeFolder != null) PrepareFolder(activeFolder);   // 재시작해도 템플릿 유지

            lines = new Lines(Environment.TickCount);
            LoadConfig();   // settings + lines (내장 + 활성 폴더)

            brain = new Brain(brainConfig, lines, this, Environment.TickCount ^ 0x5bd1e995);
            monitors = Native.GetMonitors();
            if (monitors.Count == 0) monitors.Add(FallbackMonitor());
            snapshot = BuildSnapshot();
            snapshotDirty = false;

            win = new PetWindow();
            win.MouseDown += OnMouseDown;
            win.MouseMove += OnMouseMove;
            win.MouseUp += OnMouseUp;
            win.MouseCaptureChanged += OnCaptureChanged;

            tray = new NotifyIcon();
            tray.Text = "데스크톱 펫";
            tray.Icon = LoadAppIcon();
            tray.Visible = true;
            menu = new ContextMenuStrip();
            tray.ContextMenuStrip = menu;
            RebuildMenu();

            MonitorInfo prim = monitors.Find(delegate(MonitorInfo m) { return m.Primary; }) ?? monitors[0];
            LoadArt(prim.DpiScale);
            brain.Place(prim.WorkArea.Left + prim.WorkArea.Width * 0.7, prim.WorkArea.Bottom - 260 * prim.DpiScale);

            win.Show();
            windowVisible = true;
            Render(true);

            ApplyScanState();
            scanner.Start();

            timer = new Timer();
            timer.Interval = 33;
            timer.Tick += OnTick;
            timer.Start();

            Log.Info("시작: dev=" + dev.Enabled + ", 내장팩=" + (baked != null ? baked.MotionCount + "동작" : "없음")
                + ", 활성폴더=" + (activeFolder ?? "(없음)") + ", 그림=" + (sprites.HasAny ? sprites.Count + "동작" : "임시"));
            if (settings.LoadError != null) tray.ShowBalloonTip(5000, "데스크톱 펫", settings.LoadError, ToolTipIcon.Warning);

            MaybeAutogenOnStartup();   // AI 연결 시, 빈 동작의 대사를 1회 자동 생성(백그라운드)
        }

        // ================= IAnimInfo =================

        public double OneShotDuration(string motion)
        {
            if (sprites != null)
            {
                Anim a = sprites.Get(motion);
                if (a != null && !a.Loop && a.Frames.Count > 1) return a.Duration;
            }
            return Placeholder.OneShotDuration(motion);
        }

        // ================= 개발자 모드 =================

        bool DevOn { get { return dev.Enabled; } }

        void RegisterGestureClick()
        {
            double now = clock.Elapsed.TotalSeconds;
            gestureCount = (now - lastGestureTime <= GestureWindow) ? gestureCount + 1 : 1;
            lastGestureTime = now;
            if (gestureCount >= GestureClicksNeeded)
            {
                gestureCount = 0;
                if (!dev.Enabled) EnableDev();
            }
        }

        void EnableDev()
        {
            dev.Enabled = true;
            activeFolder = ResolveActiveFolder();
            if (activeFolder == null) activeFolder = PromptCreateFolder();   // default 폴더가 없으면 사용자가 만들게
            else PrepareFolder(activeFolder);                                // 기존 폴더에도 빠진 템플릿(lines.txt 등) 채움
            dev.Save();
            LoadConfig();
            ReloadArt();
            RebuildMenu();
            string where = activeFolder != null ? "\n폴더: " + activeFolder : "\n(폴더 없음 — 우클릭 메뉴에서 만들 수 있어요)";
            tray.ShowBalloonTip(4000, "데스크톱 펫", "개발자 모드 ON" + where, ToolTipIcon.Info);
        }

        void DisableDev()
        {
            dev.Enabled = false;
            dev.Save();
            CloseAiForms();
            aiStore = null; aiStoreFolder = null;
            activeFolder = null;
            LoadConfig();
            ReloadArt();
            RebuildMenu();
            tray.ShowBalloonTip(3000, "데스크톱 펫", "개발자 모드 OFF — 최초 배포 상태로 동작해요.", ToolTipIcon.Info);
        }

        /// <summary>override(있으면) → default(있으면) → null. 새로 만들지는 않는다.</summary>
        string ResolveActiveFolder()
        {
            if (!string.IsNullOrEmpty(dev.OverrideFolder) && Directory.Exists(dev.OverrideFolder)) return dev.OverrideFolder;
            if (Directory.Exists(defaultFolder)) return defaultFolder;
            return null;
        }

        string PromptCreateFolder()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "펫 그림을 넣을 폴더를 고르거나 새로 만드세요.\n(동작별 하위 폴더가 자동으로 만들어져요)";
                dlg.ShowNewFolderButton = true;
                if (dlg.SelectedPath == "" && Directory.Exists(exeDir)) dlg.SelectedPath = exeDir;
                if (dlg.ShowDialog() != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return null;
                string folder = dlg.SelectedPath;
                PrepareFolder(folder);
                dev.OverrideFolder = Path.GetFullPath(folder) == Path.GetFullPath(defaultFolder) ? null : folder;
                dev.Save();
                return folder;
            }
        }

        /// <summary>폴더에 동작별 하위 폴더와 설정·대사 기본 파일을 만든다.</summary>
        void PrepareFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                foreach (string m in SpriteSet.ScaffoldMotions) Directory.CreateDirectory(Path.Combine(folder, m));
                Settings.EnsureFile(folder);
                LinesFile.EnsureFile(folder);
                LinesFile.EnsureMotionScripts(folder);   // 각 동작 폴더에 lines.txt 템플릿(설명만)
                string guide = Path.Combine(folder, "그림 넣는 법.txt");
                if (!File.Exists(guide)) File.WriteAllText(guide, SpriteGuideText, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Error("폴더 준비", ex);
                MessageBox.Show("폴더를 준비하지 못했어요: " + ex.Message, "데스크톱 펫", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void LoadConfig()
        {
            string bakedSettings = baked != null ? baked.SettingsJson : null;
            string bakedLines = baked != null ? baked.LinesJson : null;
            string folder = dev.Enabled ? activeFolder : null;
            settings = Settings.Load(bakedSettings, folder);
            settings.ApplyTo(brainConfig);
            LinesFile.Load(bakedLines, folder, lines);
            LinesFile.LoadMotionLines(baked, folder, dev.Enabled, lines);   // 동작별 대사 파일
            ApplyScanState();
            snapshotDirty = true;
        }

        // ================= 메인 루프 =================

        void OnTick(object sender, EventArgs e)
        {
            try
            {
                double now = clock.Elapsed.TotalSeconds;
                double dt = now - lastTick;
                lastTick = now;

                if (now >= nextMonitorPoll)
                {
                    nextMonitorPoll = now + 2;
                    List<MonitorInfo> m = Native.GetMonitors();
                    if (m.Count > 0 && !SameMonitors(m, monitors)) { monitors = m; snapshotDirty = true; }
                }
                ScanResult sr = scanner.Latest;
                if (sr != null && !ReferenceEquals(sr, lastScan)) { lastScan = sr; snapshotDirty = true; }
                if (now >= nextVisibilityPoll)
                {
                    nextVisibilityPoll = now + 0.7;
                    if (lastScan != null && lastScan.Icons.Count > 0) snapshotDirty = true;
                }
                if (snapshotDirty) { snapshot = BuildSnapshot(); snapshotDirty = false; }

                if (now >= nextFullscreenPoll)
                {
                    nextFullscreenPoll = now + 1;
                    bool fs = settings.HideInFullscreen && Native.IsFullscreenActive(win.Handle, brain.X, brain.Y);
                    if (fs != hiddenByFullscreen) { hiddenByFullscreen = fs; ApplyVisibility(); ApplyScanState(); }
                }
                if (!windowVisible) return;

                if (now >= nextTopmost)
                {
                    nextTopmost = now + 3;
                    Native.SetWindowPos(win.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
                }

                UpdateAltHover();
                // 크기 조절 중이거나 Alt 로 조준 중이면 캐릭터를 멈춰서 조준을 쉽게
                if (!resizing && !altHover) brain.Update(dt, snapshot, Native.IdleSeconds(), DateTime.Now);

                if (Math.Abs(brain.Scale - artScale) > 0.01 && !dragging && !resizing) { LoadArt(brain.Scale); Render(true); }
                else Render(false);

                int want = (brain.IsBusyMoving || dragging || resizing || altHover || brain.Bubble != null) ? 33 : 66;
                if (timer.Interval != want) timer.Interval = want;
            }
            catch (Exception ex)
            {
                Log.Error("tick", ex);
            }
        }

        WorldSnapshot BuildSnapshot()
        {
            WorldSnapshot s = new WorldSnapshot();
            s.Monitors = monitors;
            if (lastScan != null)
            {
                if (settings.ExploreDesktopIcons)
                {
                    foreach (Poi p in lastScan.Icons)
                    {
                        Poi c = p.Clone();
                        c.Visible = IconVisible(c.Rect);
                        s.Icons.Add(c);
                    }
                }
                if (settings.ExploreTaskbar) s.TaskbarButtons = lastScan.Taskbar;
            }
            return s;
        }

        bool IconVisible(RectD r)
        {
            IntPtr self = (win != null && win.IsHandleCreated) ? win.Handle : IntPtr.Zero;
            double[][] pts =
            {
                new[] { r.CenterX, r.Top + r.Height * 0.3 },
                new[] { r.Left + r.Width * 0.25, r.Top + r.Height * 0.55 },
                new[] { r.Right - r.Width * 0.25, r.Top + r.Height * 0.55 },
            };
            bool answered = false;
            foreach (double[] p in pts)
            {
                bool? v = Native.IsDesktopAt((int)p[0], (int)p[1], self);
                if (!v.HasValue) continue;
                answered = true;
                if (v.Value) return true;
            }
            return !answered;
        }

        static bool SameMonitors(List<MonitorInfo> a, List<MonitorInfo> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Bounds.ToString() != b[i].Bounds.ToString() || a[i].WorkArea.ToString() != b[i].WorkArea.ToString()
                    || Math.Abs(a[i].DpiScale - b[i].DpiScale) > 0.001) return false;
            return true;
        }

        static MonitorInfo FallbackMonitor()
        {
            Rectangle b = Screen.PrimaryScreen.Bounds, w = Screen.PrimaryScreen.WorkingArea;
            MonitorInfo m = new MonitorInfo();
            m.Bounds = new RectD(b.Left, b.Top, b.Right, b.Bottom);
            m.WorkArea = new RectD(w.Left, w.Top, w.Right, w.Bottom);
            m.Primary = true;
            return m;
        }

        // ================= 그림 =================

        void ReloadArt()
        {
            LoadArt(brain.Scale > 0 ? brain.Scale : (artScale > 0 ? artScale : 1));
            Render(true);
        }

        void LoadArt(double dpi)
        {
            if (dpi <= 0) dpi = 1;
            if (sprites != null) sprites.Dispose();
            double sizeScale = dev.SizeScale;   // 사용자가 정한 크기 배율
            List<FrameSource> sources = SpriteSet.CollectSources(activeFolder, baked, dev.Enabled);
            sprites = SpriteSet.Build(sources, settings.SpriteHeight * sizeScale * dpi, settings.PixelArt, settings.AutoAlignSprites, settings.MaxFramesPerAnim);
            // 그림이 있든 없든 임시 캐릭터도 같은 기준 높이를 쓴다 → 그림을 넣고 빼도 크기가 튀지 않음.
            placeholder.Size = settings.SpriteHeight * sizeScale;

            // 물리 크기는 idle 기준으로 고정(동작이 바뀌어도 일정해야 착지·걷기가 안정적).
            Anim idle = sprites.Get("idle");
            if (idle != null)
            {
                Bitmap f0 = idle.Frames[0];
                brain.SetPetSize(f0.Width * 0.7 / dpi, idle.AnchorY * f0.Height / dpi);
            }
            else brain.SetPetSize(placeholder.Size * 0.92, placeholder.Size * 0.92);

            // 버퍼 크기: 그림이 모든 동작을 덮지 못하면 임시 캐릭터도 그려지므로 둘 다 들어갈 크기로.
            double left, right, up, down;
            sprites.Extents(out left, out right, out up, out down);
            bool allCovered = sprites.HasAny;
            foreach (string name in SpriteSet.MotionNames) if (!sprites.Has(name)) { allCovered = false; break; }
            if (!allCovered)
            {
                double pl, pr, pu, pd;
                placeholder.Extents(dpi, out pl, out pr, out pu, out pd);
                left = Math.Max(left, pl); right = Math.Max(right, pr); up = Math.Max(up, pu); down = Math.Max(down, pd);
            }
            double fpad = 9 * dpi;   // 리사이즈 테두리·핸들이 잘리지 않도록 여유
            left += fpad; right += fpad; up += fpad; down += fpad;

            if (bubbleFont != null) bubbleFont.Dispose();
            string family = settings.BubbleFont;
            try { using (new FontFamily(family)) { } }
            catch (Exception) { family = "Segoe UI"; }
            bubbleFont = new Font(family, (float)(settings.BubbleFontSize * dpi), FontStyle.Regular, GraphicsUnit.Pixel);
            bubbleLineH = bubbleFont.Height;

            CanvasLayout layout = Painter.Layout(left, right, up, down, bubbleLineH, dpi);
            anchorX = layout.AnchorX;
            anchorY = layout.AnchorY;
            win.EnsureBuffer(layout.Width, layout.Height);
            artScale = dpi;
            lastVisualKey = null;
            if (brain != null)
            {
                brain.SetCustomAnimations(sprites.CustomAnimationNames());   // 새로 추가된 폴더들을 랜덤 재생 목록에
                // 전용 그림이 있는 특수 동작만 알려 준다 → 그림 없는 자율 특수 동작은 아예 안 함
                List<string> avail = new List<string>();
                foreach (string n in SpriteSet.MotionNames)
                    if (n != "idle" && n != "walk" && sprites.Has(n)) avail.Add(n);
                brain.SetAvailableSpecials(avail);
            }

            // 아트 로딩에서 생긴 대형 임시 버퍼(원본 PNG·비트맵)는 .NET 대형 객체 힙(LOH)에 남아
            // OS 반환이 늦다. 로딩 직후(시작·크기 변경 때만) 한 번 압축·수거해 상주 메모리를 낮춘다.
            try
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
            }
            catch (Exception) { }
        }

        /// <summary>전용 그림이 없는 동작을 어떤 기본 동작으로 대체할지. 움직임·공중 계열은 walk, 나머지는 idle.</summary>
        static string FallbackBase(string motion)
        {
            if (motion == "walk" || motion == "jump" || motion == "fall" || motion == "land") return "walk";
            return "idle";
        }

        void Render(bool force)
        {
            if (!windowVisible || win.Surface == null) return;
            string motion = brain.Motion;
            double t = brain.MotionTime;
            // 이 동작 전용 그림이 있으면 그걸 쓰고, 없으면 idle/walk 로 대체(특수 동작 포함). 둘 다 없으면 임시 캐릭터.
            Anim a = sprites.Get(motion);
            string phBase = null;
            if (a == null)
            {
                string b = FallbackBase(motion);
                a = sprites.Get(b);
                if (a == null) a = sprites.Get(b == "walk" ? "idle" : "walk");
                if (a == null) phBase = b;
            }
            int fi = 0;
            string frameKey;
            if (a != null) { fi = a.FrameIndex(t, brain.ForceLoop); frameKey = a.Name + "#" + fi; }
            else frameKey = phBase + "@" + (int)(t * (brain.IsBusyMoving || dragging ? 24 : 12));

            // 캐릭터 박스(버퍼 좌표) → 리사이즈 테두리 위치·히트테스트에 쓴다. 매 틱 갱신.
            System.Drawing.RectangleF cbox;
            if (a != null)
            {
                Bitmap bf = a.Frames[fi];
                cbox = new System.Drawing.RectangleF((float)(anchorX - a.AnchorX * bf.Width), (float)(anchorY - a.AnchorY * bf.Height), bf.Width, bf.Height);
            }
            else
            {
                double pl, pr, pu, pd; placeholder.Extents(artScale, out pl, out pr, out pu, out pd);
                cbox = new System.Drawing.RectangleF((float)(anchorX - pl), (float)(anchorY - pu), (float)(pl + pr), (float)(pu + pd));
            }
            float fm = (float)Math.Max(4.0, 5 * artScale);
            frameBoxBuf = System.Drawing.RectangleF.Inflate(cbox, fm, fm);
            bool overlay = altHover || resizing;

            string bubble = resizing ? resizeText : (settings.ShowSpeechBubbles ? brain.Bubble : null);
            string visualKey = frameKey + "|" + brain.Facing + "|" + bubble + "|" + (resizing ? "R" : (altHover ? "H" : "")) + "|" + dev.SizeScale.ToString("0.##");
            int px = (int)Math.Round(brain.X - anchorX);
            int py = (int)Math.Round(brain.Y - anchorY);
            bool redraw = force || visualKey != lastVisualKey;
            if (!redraw && px == lastPosX && py == lastPosY) return;

            if (redraw)
            {
                using (Graphics g = Graphics.FromImage(win.Surface))
                {
                    g.Clear(Color.Transparent);
                    double headTop;
                    if (a != null)
                    {
                        Bitmap f = a.Frames[fi];
                        Painter.DrawSprite(g, a, f, anchorX, anchorY, (brain.Facing > 0) != settings.SpritesFaceRight);
                        headTop = anchorY - a.AnchorY * f.Height;
                    }
                    else
                    {
                        placeholder.Draw(g, phBase, t, anchorX, anchorY, brain.Facing, artScale);
                        headTop = anchorY - placeholder.TopOffset(artScale);
                    }
                    if (bubble != null)
                        Painter.DrawBubble(g, bubble, bubbleFont, bubbleLineH, centered, anchorX, (float)headTop, win.BufferWidth, artScale);
                    if (overlay)
                        Painter.DrawResizeFrame(g, frameBoxBuf, artScale, resizing);
                }
                lastVisualKey = visualKey;
            }
            win.Present(px, py);
            lastPosX = px;
            lastPosY = py;
        }

        // ================= 마우스 =================

        void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            mouseDown = true;
            dragging = false;
            Native.GetCursorPos(out downPt);
            bool devGesture = (Control.ModifierKeys & (Keys.Control | Keys.Shift)) == (Keys.Control | Keys.Shift);
            gestureClick = devGesture;
            if (AltOnly())
            {
                // Alt + 테두리/핸들 잡고 끌기 = 창처럼 크기 조절
                ResizeRegion rg = RegionAt(downPt.X, downPt.Y);
                if (rg != ResizeRegion.None)
                {
                    resizing = true;
                    altHover = false;
                    resizeStartScale = dev.SizeScale;
                    System.Drawing.RectangleF b = FrameScreen();
                    resizeCx = b.Left + b.Width * 0.5;
                    resizeCy = b.Top + b.Height * 0.5;
                    resizeR0 = Math.Max(Dist(downPt.X, downPt.Y, resizeCx, resizeCy), 8 * artScale);
                    resizeText = Pct(dev.SizeScale);
                    win.Cursor = CursorFor(rg);
                    Render(true);
                }
                return;   // Alt 를 누르고 있는 동안엔 이동/클릭하지 않음
            }
            grabDx = brain.X - downPt.X;
            grabDy = brain.Y - downPt.Y;
        }

        void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!mouseDown) return;
            if (resizing)
            {
                Native.POINT rp;
                Native.GetCursorPos(out rp);
                // 핸들을 중심에서 멀리 끌수록 커지고 가까이 끌수록 작아짐 (비율 유지)
                double ns = MathUtil.Clamp(resizeStartScale * (Dist(rp.X, rp.Y, resizeCx, resizeCy) / resizeR0), DevState.MinScale, DevState.MaxScale);
                if ((int)Math.Round(ns * 50) != (int)Math.Round(dev.SizeScale * 50))   // 2% 단위로만 다시 그림
                {
                    dev.SizeScale = ns;
                    ReloadArt();
                }
                resizeText = Pct(dev.SizeScale);
                Render(true);
                return;
            }
            if (gestureClick) return;   // 개발자 모드 제스처 중엔 끌지 않음
            Native.POINT p;
            Native.GetCursorPos(out p);
            if (!dragging)
            {
                if (Math.Abs(p.X - downPt.X) + Math.Abs(p.Y - downPt.Y) < 6) return;
                dragging = true;
                brain.PickUp();
            }
            brain.HoldAt(p.X + grabDx, p.Y + grabDy, clock.Elapsed.TotalSeconds);
            Render(false);
        }

        void OnMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (!mouseDown) return;
                mouseDown = false;
                if (resizing) { resizing = false; resizeText = null; win.Cursor = Cursors.Default; dev.SizeScale = MathUtil.Clamp(dev.SizeScale, DevState.MinScale, DevState.MaxScale); dev.Save(); if (DevOn) RebuildMenu(); Render(true); return; }
                if (gestureClick && !dragging) { gestureClick = false; RegisterGestureClick(); return; }
                gestureClick = false;
                if (dragging) { dragging = false; brain.Release(clock.Elapsed.TotalSeconds); }
                else brain.Click();
                Render(false);
            }
            else if (e.Button == MouseButtons.Right)
            {
                if (!dev.Enabled) return;   // 개발자 모드일 때만 우클릭 메뉴
                Native.POINT p;
                Native.GetCursorPos(out p);
                Native.SetForegroundWindow(win.Handle);
                menu.Show(new Point(p.X, p.Y));
            }
        }

        void OnCaptureChanged(object sender, EventArgs e)
        {
            if (mouseDown && !win.Capture)
            {
                mouseDown = false;
                if (resizing) { resizing = false; resizeText = null; win.Cursor = Cursors.Default; dev.Save(); }
                else if (dragging) { dragging = false; brain.Release(clock.Elapsed.TotalSeconds); }
            }
        }

        // ================= 크기 조절 (창 리사이즈 방식) =================

        static double Dist(double x1, double y1, double x2, double y2)
        {
            double dx = x1 - x2, dy = y1 - y2;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static bool AltOnly()
        {
            return (Control.ModifierKeys & Keys.Alt) == Keys.Alt
                && (Control.ModifierKeys & (Keys.Control | Keys.Shift)) != (Keys.Control | Keys.Shift);
        }

        System.Drawing.RectangleF FrameScreen()
        {
            return new System.Drawing.RectangleF(lastPosX + frameBoxBuf.X, lastPosY + frameBoxBuf.Y, frameBoxBuf.Width, frameBoxBuf.Height);
        }

        ResizeRegion RegionAt(int x, int y)
        {
            System.Drawing.RectangleF b = FrameScreen();
            if (b.Width <= 1 || b.Height <= 1) return ResizeRegion.None;
            float band = (float)Math.Max(6.0, 9 * artScale);
            if (x < b.Left - band || x > b.Right + band || y < b.Top - band || y > b.Bottom + band) return ResizeRegion.None;
            bool nL = Math.Abs(x - b.Left) <= band, nR = Math.Abs(x - b.Right) <= band;
            bool nT = Math.Abs(y - b.Top) <= band, nB = Math.Abs(y - b.Bottom) <= band;
            if (nT && nL) return ResizeRegion.TL;
            if (nT && nR) return ResizeRegion.TR;
            if (nB && nL) return ResizeRegion.BL;
            if (nB && nR) return ResizeRegion.BR;
            if (nL) return ResizeRegion.L;
            if (nR) return ResizeRegion.R;
            if (nT) return ResizeRegion.T;
            if (nB) return ResizeRegion.B;
            if (x >= b.Left && x <= b.Right && y >= b.Top && y <= b.Bottom) return ResizeRegion.Inside;
            return ResizeRegion.None;
        }

        static Cursor CursorFor(ResizeRegion r)
        {
            switch (r)
            {
                case ResizeRegion.TL: case ResizeRegion.BR: return Cursors.SizeNWSE;
                case ResizeRegion.TR: case ResizeRegion.BL: return Cursors.SizeNESW;
                case ResizeRegion.L: case ResizeRegion.R: return Cursors.SizeWE;
                case ResizeRegion.T: case ResizeRegion.B: return Cursors.SizeNS;
                case ResizeRegion.Inside: return Cursors.SizeAll;
                default: return Cursors.Default;
            }
        }

        /// <summary>Alt 를 누른 채 캐릭터(테두리 범위)에 호버하면 리사이즈 테두리를 띄우고 커서를 바꾼다.</summary>
        void UpdateAltHover()
        {
            if (resizing) return;
            bool hover = false;
            ResizeRegion rg = ResizeRegion.None;
            if (AltOnly() && windowVisible)
            {
                Native.POINT cp;
                Native.GetCursorPos(out cp);
                rg = RegionAt(cp.X, cp.Y);
                hover = rg != ResizeRegion.None;
            }
            if (hover != altHover)
            {
                altHover = hover;
                if (!hover) win.Cursor = Cursors.Default;
                Render(true);
            }
            if (hover)
            {
                Cursor c = CursorFor(rg);
                if (win.Cursor != c) win.Cursor = c;
            }
        }

        // ================= AI =================

        bool EnsureAiFolder()
        {
            if (activeFolder != null) return true;
            ChooseFolder();
            return activeFolder != null;
        }

        void EnsureStore()
        {
            if (aiStore == null || aiStoreFolder != activeFolder)
            {
                aiStore = new AiStore(activeFolder);
                aiStore.Load();
                aiStoreFolder = activeFolder;
            }
        }

        void OpenAiSettings()
        {
            if (!EnsureAiFolder()) return;
            EnsureStore();
            if (aiSettings != null && !aiSettings.IsDisposed) { aiSettings.Activate(); return; }
            aiSettings = new AiSettingsForm(aiStore, delegate(AiProvider p) { OpenAiChatFor(p); });
            aiSettings.FormClosed += delegate { aiSettings = null; };
            aiSettings.Show();
        }

        void OpenAiChat()
        {
            if (!EnsureAiFolder()) return;
            EnsureStore();
            if (!aiStore.HasKey(aiStore.Provider)) { OpenAiSettings(); return; }
            OpenAiChatFor(aiStore.Provider);
        }

        void OpenAiChatFor(AiProvider p)
        {
            EnsureStore();
            aiStore.Provider = p;
            aiStore.SaveConfig();
            if (aiChat != null && !aiChat.IsDisposed) aiChat.Close();
            AiService svc = new AiService(aiStore, p, new HttpTransport());
            aiChat = new AiChatForm(svc, delegate(string reply) { try { brain.Announce(reply, 5.0); Render(false); } catch (Exception) { } });
            aiChat.FormClosed += delegate { aiChat = null; };
            aiChat.Show();
            int cx = (int)Math.Round(brain.X);
            int topY = (int)Math.Round(brain.Y - brain.PetHeightDip * brain.Scale);
            aiChat.PlaceAbove(cx, topY);
        }

        void CloseAiForms()
        {
            try { if (aiChat != null && !aiChat.IsDisposed) aiChat.Close(); } catch (Exception) { }
            try { if (aiSettings != null && !aiSettings.IsDisposed) aiSettings.Close(); } catch (Exception) { }
            aiChat = null;
            aiSettings = null;
        }

        // ---- 동작별 대사 자동 생성 (페르소나 기반) ----

        // 시작 시 1회: AI가 연결돼 있고 설정이 켜져 있으면, 그림은 있는데 대사가 빈 동작에 대사를 생성해 넣는다.
        void MaybeAutogenOnStartup()
        {
            if (!dev.Enabled || activeFolder == null) return;
            if (!settings.AiAutoGenerateLines) return;
            EnsureStore();
            if (!aiStore.HasKey(aiStore.Provider)) return;   // AI 미연결이면 조용히 건너뜀
            RunAutogen(false);
        }

        // manual=true : 개발자 메뉴에서 직접 실행 (AI 미설정이면 안내/설정창)
        void RunAutogen(bool manual)
        {
            if (autogenBusy) { if (manual) tray.ShowBalloonTip(2500, "데스크톱 펫", "대사를 생성하는 중이에요…", ToolTipIcon.Info); return; }
            if (manual) { if (!EnsureAiFolder()) return; }
            if (activeFolder == null) return;
            EnsureStore();
            if (!aiStore.HasKey(aiStore.Provider))
            {
                if (manual) { tray.ShowBalloonTip(3000, "데스크톱 펫", "먼저 AI 설정에서 키를 연결해 주세요.", ToolTipIcon.Warning); OpenAiSettings(); }
                return;
            }

            autogenBusy = true;
            if (manual) tray.ShowBalloonTip(2500, "데스크톱 펫", "빈 동작의 대사를 AI로 생성하는 중이에요…", ToolTipIcon.Info);

            AiStore store = aiStore;
            string folder = activeFolder;
            HttpTransport tx = new HttpTransport();
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                int made = 0; string err = null;
                try { made = AiAutogen.GenerateMissing(store, tx, folder, 5, null, out err); }
                catch (Exception ex) { err = ex.Message; Log.Error("대사 자동 생성", ex); }
                AutogenDone(made, err, manual);
            });
            t.IsBackground = true;
            t.Start();
        }

        void AutogenDone(int made, string err, bool manual)
        {
            try
            {
                if (win != null && win.IsHandleCreated)
                {
                    win.BeginInvoke((MethodInvoker)delegate
                    {
                        autogenBusy = false;
                        if (made > 0) { LoadConfig(); Render(false); }   // 새 대사를 즉시 반영
                        if (err != null)
                            tray.ShowBalloonTip(5000, "데스크톱 펫", "대사 자동 생성 중단: " + err + (made > 0 ? " (그 전까지 " + made + "개 생성)" : ""), ToolTipIcon.Warning);
                        else if (made > 0)
                            tray.ShowBalloonTip(4000, "데스크톱 펫", made + "개 동작의 대사를 자동 생성했어요.", ToolTipIcon.Info);
                        else if (manual)
                            tray.ShowBalloonTip(3500, "데스크톱 펫", "새로 만들 동작이 없어요. (이미 대사가 있거나 그림이 없는 폴더뿐)", ToolTipIcon.Info);
                    });
                    return;
                }
            }
            catch (Exception) { }
            autogenBusy = false;
        }

        // ================= 메뉴 =================

        void RebuildMenu()
        {
            menu.Items.Clear();
            if (!dev.Enabled)
            {
                // 최초 배포 상태: 트레이에 종료만
                menu.Items.Add(new ToolStripMenuItem("종료", null, delegate { ExitThread(); }));
                return;
            }
            menu.Items.Add(Header("— 개발자 모드 —"));
            menu.Items.Add(new ToolStripMenuItem("개발자 모드 끄기", null, delegate { DisableDev(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(BuildSizeMenu());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("그림·설정 다시 불러오기", null, delegate { ReloadAll(); }));
            menu.Items.Add(new ToolStripMenuItem("그림 폴더 열기", null, delegate { OpenActiveFolder(); }));
            menu.Items.Add(new ToolStripMenuItem("그림 폴더 선택·만들기…", null, delegate { ChooseFolder(); }));
            menu.Items.Add(new ToolStripMenuItem("설정 파일 열기 (settings.json)", null, delegate { OpenConfigFile("settings.json"); }));
            menu.Items.Add(new ToolStripMenuItem("대사 파일 열기 (lines.json)", null, delegate { OpenConfigFile("lines.json"); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("AI 설정…", null, delegate { OpenAiSettings(); }));
            menu.Items.Add(new ToolStripMenuItem("AI와 대화…", null, delegate { OpenAiChat(); }));
            menu.Items.Add(new ToolStripMenuItem("동작별 대사 자동 생성 (AI)", null, delegate { RunAutogen(true); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("배포용 exe 내보내기…", null, delegate { ExportExe(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("상태 보기", null, delegate { ShowStatus(); }));
            ToolStripMenuItem startup = new ToolStripMenuItem("Windows 시작 시 실행", null, delegate { SetStartup(!IsStartupEnabled()); });
            startup.Checked = IsStartupEnabled();
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("종료", null, delegate { ExitThread(); }));
        }

        static ToolStripMenuItem Header(string text)
        {
            ToolStripMenuItem h = new ToolStripMenuItem(text);
            h.Enabled = false;
            return h;
        }

        static string Pct(double scale) { return (int)Math.Round(scale * 100) + "%"; }

        ToolStripMenuItem BuildSizeMenu()
        {
            ToolStripMenuItem size = new ToolStripMenuItem("크기 (" + Pct(dev.SizeScale) + ")");
            int[] presets = { 40, 60, 80, 100, 125, 150, 200 };
            foreach (int p in presets)
            {
                double s = p / 100.0;
                ToolStripMenuItem it = new ToolStripMenuItem(p + "%", null, delegate { SetSize(s); });
                it.Checked = Math.Abs(dev.SizeScale - s) < 0.02;
                size.DropDownItems.Add(it);
            }
            size.DropDownItems.Add(new ToolStripSeparator());
            size.DropDownItems.Add(new ToolStripMenuItem("조금 크게  (+10%)", null, delegate { SetSize(dev.SizeScale + 0.1); }));
            size.DropDownItems.Add(new ToolStripMenuItem("조금 작게  (−10%)", null, delegate { SetSize(dev.SizeScale - 0.1); }));
            size.DropDownItems.Add(new ToolStripMenuItem("기본값 (100%)", null, delegate { SetSize(1.0); }));
            return size;
        }

        void SetSize(double scale)
        {
            dev.SizeScale = MathUtil.Clamp(scale, DevState.MinScale, DevState.MaxScale);
            dev.Save();
            ReloadArt();
            if (DevOn) RebuildMenu();
        }

        void ReloadAll()
        {
            dev.SizeScale = DevState.Load().SizeScale;   // 저장해둔 크기를 확실히 유지(초기화 방지)
            LoadConfig();
            ReloadArt();
            string msg = settings.LoadError ?? (sprites.HasAny ? "그림 " + sprites.Count + "개 동작을 불러왔어요." : "그림이 없어 임시 캐릭터로 표시해요.");
            tray.ShowBalloonTip(3000, "데스크톱 펫", msg, settings.LoadError != null ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }

        void ChooseFolder()
        {
            string folder = PromptCreateFolder();
            if (folder != null)
            {
                activeFolder = folder;
                LoadConfig();
                ReloadArt();
                tray.ShowBalloonTip(3000, "데스크톱 펫", "폴더: " + folder, ToolTipIcon.Info);
            }
        }

        void OpenActiveFolder()
        {
            string folder = activeFolder;
            if (folder == null)
            {
                folder = PromptCreateFolder();
                if (folder == null) return;
                activeFolder = folder;
                LoadConfig();
                ReloadArt();
            }
            try { Process.Start("explorer.exe", "\"" + folder + "\""); }
            catch (Exception ex) { Log.Error("폴더 열기", ex); }
        }

        void OpenConfigFile(string name)
        {
            if (activeFolder == null) { ChooseFolder(); if (activeFolder == null) return; }
            if (name == "settings.json") Settings.EnsureFile(activeFolder);
            else LinesFile.EnsureFile(activeFolder);
            try { Process.Start("notepad.exe", "\"" + Path.Combine(activeFolder, name) + "\""); }
            catch (Exception ex) { Log.Error("파일 열기", ex); }
        }

        void ExportExe()
        {
            if (activeFolder == null || AssetPack.CountPngs(activeFolder) == 0)
            {
                MessageBox.Show("내보낼 그림이 없어요.\n먼저 그림 폴더에 PNG를 넣어 주세요.", "데스크톱 펫", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "배포용 exe 내보내기";
                dlg.Filter = "실행 파일 (*.exe)|*.exe";
                dlg.FileName = "DesktopPet-dist.exe";
                dlg.InitialDirectory = exeDir;
                if (dlg.ShowDialog() != DialogResult.OK) return;
                if (Path.GetFullPath(dlg.FileName) == Path.GetFullPath(exePath))
                {
                    MessageBox.Show("실행 중인 exe 에는 덮어쓸 수 없어요. 다른 이름으로 저장해 주세요.", "데스크톱 펫", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                try
                {
                    AssetPack.ExportExe(exePath, dlg.FileName, activeFolder);
                    int n = AssetPack.CountPngs(activeFolder);
                    MessageBox.Show("완료! 그림 " + n + "장을 암호화해 넣었어요.\n\n" + dlg.FileName
                        + "\n\n이 exe 하나만 복사하면 다른 PC에서도 그림 그대로 돌아가요. (개발자 모드는 기본으로 꺼진 상태로 시작해요.)",
                        "데스크톱 펫", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    Log.Error("배포용 내보내기", ex);
                    MessageBox.Show("내보내기에 실패했어요: " + ex.Message, "데스크톱 펫", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        void ShowStatus()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("개발자 모드: " + (dev.Enabled ? "ON" : "OFF"));
            sb.AppendLine("exe: " + exePath);
            sb.AppendLine("내장 팩: " + (baked != null ? baked.MotionCount + "개 동작 포함" : "없음 (그림 미포함 exe)"));
            sb.AppendLine("활성 폴더: " + (activeFolder ?? "(없음)"));
            sb.AppendLine("크기: " + Pct(dev.SizeScale));
            List<string> dpis = monitors.ConvertAll(delegate(MonitorInfo m) { return ((int)Math.Round(m.DpiScale * 100)) + "%"; });
            sb.AppendLine("모니터: " + monitors.Count + "개 (배율 " + string.Join(", ", dpis.ToArray()) + ")");
            ScanResult sr = lastScan;
            if (sr == null) sb.AppendLine("화면 읽기: 아직 결과 없음");
            else
            {
                int visible = 0;
                foreach (Poi p in snapshot.Icons) if (p.Visible) visible++;
                sb.AppendLine("바탕화면 아이콘: " + sr.Icons.Count + "개 (보이는 것 " + visible + "개)");
                sb.AppendLine("작업 표시줄 버튼: " + sr.Taskbar.Count + "개");
                if (sr.Error != null) sb.AppendLine("읽기 오류: " + sr.Error);
            }
            sb.AppendLine();
            if (sprites.HasAny)
            {
                sb.AppendLine("그림 (동작 " + sprites.Count + "개):");
                sb.Append(sprites.Report);
                List<string> missing = new List<string>();
                foreach (string name in SpriteSet.MotionNames)
                    if (!sprites.Has(name)) missing.Add(name);
                if (missing.Count > 0) sb.AppendLine("그림 없는 동작 (원래 애니메이션 사용): " + string.Join(", ", missing.ToArray()));
            }
            else sb.AppendLine("그림: 없음 → 임시 캐릭터로 표시 중");
            sb.AppendLine();
            sb.AppendLine(string.Format("지금: {0} / {1} / {2:0},{3:0} / 배율 {4:0}%", brain.Mode, brain.Motion, brain.X, brain.Y, brain.Scale * 100));
            MessageBox.Show(sb.ToString(), "데스크톱 펫 상태", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        static bool IsStartupEnabled()
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath)) return k != null && k.GetValue(RunValueName) != null; }
            catch (Exception) { return false; }
        }

        void SetStartup(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (on) k.SetValue(RunValueName, "\"" + exePath + "\"");
                    else k.DeleteValue(RunValueName, false);
                }
                RebuildMenu();
            }
            catch (Exception ex) { Log.Error("시작 프로그램", ex); }
        }

        static Icon LoadAppIcon()
        {
            try
            {
                Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DesktopPet.pet.ico");
                if (s != null) using (s) return new Icon(s, SystemInformation.SmallIconSize);
            }
            catch (Exception ex) { Log.Error("아이콘", ex); }
            return SystemIcons.Application;
        }

        // 스캐너 상태 반영: 설정(탐색 on/off)과 주기, 그리고 전체화면으로 숨겨졌을 땐 스캔을 멈춘다(explorer 부하↓).
        void ApplyScanState()
        {
            bool active = !hiddenByFullscreen;
            scanner.ScanIcons = settings.ExploreDesktopIcons && active;
            scanner.ScanTaskbar = settings.ExploreTaskbar && active;
            scanner.IconScanMs = Math.Max(1, settings.IconScanSeconds) * 1000;
            scanner.TaskbarScanMs = Math.Max(1, settings.TaskbarScanSeconds) * 1000;
        }

        void ApplyVisibility()
        {
            bool show = !hiddenByFullscreen;
            if (show == windowVisible) return;
            windowVisible = show;
            Native.ShowWindow(win.Handle, show ? Native.SW_SHOWNOACTIVATE : Native.SW_HIDE);
            if (show) { lastTick = clock.Elapsed.TotalSeconds; Render(true); }
        }

        protected override void ExitThreadCore()
        {
            try
            {
                CloseAiForms();
                timer.Stop();
                scanner.Stop();
                tray.Visible = false;
                tray.Dispose();
                win.Close();
                win.Dispose();
                sprites.Dispose();
                if (bubbleFont != null) bubbleFont.Dispose();
            }
            catch (Exception ex) { Log.Error("종료", ex); }
            base.ExitThreadCore();
        }

        const string SpriteGuideText =
"그림 넣는 법\r\n============\r\n\r\n동작별 폴더(idle, walk, peek ...)에 배경이 투명한 PNG를 넣으세요.\r\n파일 이름 순서대로 재생되고, 넣은 개수만큼 프레임이 돼요(1장=정지).\r\n\r\n- 모든 장을 같은 캔버스 크기로, 발바닥은 맨 아래 가운데에 맞추세요.\r\n- 캐릭터는 오른쪽을 보게 그리세요(왼쪽은 자동으로 뒤집어요).\r\n- idle 첫 장 높이가 settings.json 의 spriteHeight 가 되도록 전부 같은 비율로 줄여요.\r\n- 없는 동작은 비슷한 동작으로 대신하니 idle 하나만 넣어도 돼요.\r\n- 세부 조정은 폴더에 anim.json: { \"fps\": 8, \"loop\": true, \"anchorX\": 0.5, \"anchorY\": 1.0 }\r\n\r\n그림을 넣은 뒤 캐릭터 우클릭 → [그림·설정 다시 불러오기].\r\n다 되면 우클릭 → [배포용 exe 내보내기]로 그림을 넣은 단일 exe를 만들 수 있어요.\r\n";
    }
}
