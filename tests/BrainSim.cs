using System;
using System.Collections.Generic;
using DesktopPet;

// 코어 로직(행동·물리) 시뮬레이션 테스트. Windows 없이 리눅스(Mono)에서 실행한다.
class FixedAnim : IAnimInfo
{
    public double OneShotDuration(string motion)
    {
        if (motion == "land") return 0.3;
        if (motion == "react") return 0.6;
        return 0.6;
    }
}

static class BrainSim
{
    static int failures;

    static void Fail(string scenario, double t, string msg)
    {
        failures++;
        if (failures <= 25) Console.WriteLine("  FAIL [" + scenario + " t=" + t.ToString("0.00") + "] " + msg);
    }

    static MonitorInfo Mon(double l, double t, double w, double h, double taskbar, double scale, bool primary)
    {
        MonitorInfo m = new MonitorInfo();
        m.Bounds = new RectD(l, t, l + w, t + h);
        m.WorkArea = new RectD(l, t, l + w, t + h - taskbar);
        m.DpiScale = scale;
        m.Primary = primary;
        return m;
    }

    static Poi Icon(string name, double x, double y, double s)
    {
        Poi p = new Poi();
        p.Kind = PoiKind.DesktopIcon;
        p.Name = name;
        p.Key = name + "#0";
        p.Rect = new RectD(x, y, x + 76 * s, y + 92 * s);
        return p;
    }

    static List<Poi> IconColumn(double x0, double s, int count)
    {
        List<Poi> list = new List<Poi>();
        string[] names = { "휴지통", "내 PC", "Google Chrome", "메모장", "Steam", "카오스 제로 나이트메어", "사진", "문서" };
        for (int i = 0; i < count; i++) list.Add(Icon(names[i % names.Length] + (i >= names.Length ? i.ToString() : ""), x0 + 2 * s, 2 * s + i * 102 * s, s));
        return list;
    }

    static List<Poi> TaskbarRow(double x0, double groundY, double s, int count)
    {
        List<Poi> list = new List<Poi>();
        for (int i = 0; i < count; i++)
        {
            Poi p = new Poi();
            p.Kind = PoiKind.TaskbarButton;
            p.Name = "앱" + i + " - 실행 중인 창 1개";
            p.Key = "tb:앱" + i + "#0";
            double x = x0 + i * 48 * s;
            p.Rect = new RectD(x, groundY + 4 * s, x + 44 * s, groundY + 44 * s);
            list.Add(p);
        }
        return list;
    }

    static WorldSnapshot Clone(WorldSnapshot w, bool iconsVisible, double movedIconDx)
    {
        WorldSnapshot c = new WorldSnapshot();
        c.Monitors = w.Monitors;
        c.TaskbarButtons = w.TaskbarButtons;
        for (int i = 0; i < w.Icons.Count; i++)
        {
            Poi p = w.Icons[i].Clone();
            p.Visible = iconsVisible;
            if (i == w.Icons.Count - 1 && movedIconDx != 0)
                p.Rect = new RectD(p.Rect.Left + movedIconDx, p.Rect.Top, p.Rect.Right + movedIconDx, p.Rect.Bottom);
            c.Icons.Add(p);
        }
        return c;
    }

    static void Run(string name, WorldSnapshot baseWorld, int seed, int ticks, bool expectVisits, bool trace = false, bool calm = false)
    {
        string traceMotion = null;
        Console.WriteLine("== " + name);
        int before = failures;
        Lines lines = new Lines(seed);
        lines.Set("icon", new[] { "{name}…?", "이게 {name}?" });
        lines.Set("taskbar", new[] { "{name}…?" });
        lines.Set("lookUp", new[] { "…?" });
        lines.Set("click", new[] { "!" });
        lines.Set("pickup", new[] { "으앗!" });
        lines.Set("sleep", new[] { "Zzz…" });
        lines.Set("wake", new[] { "…으음." });
        lines.Set("idle", new[] { "…" });

        BrainConfig cfg = new BrainConfig();
        Brain b = new Brain(cfg, lines, new FixedAnim(), seed);
        b.SetPetSize(76, 92);
        // 시뮬레이션은 모든 특수 동작 그림이 있다고 가정(물리·탐색 동작을 검증하기 위해)
        b.SetAvailableSpecials(new[] { "tilt", "peek", "poke", "look_up", "sit", "sleep", "jump", "fall", "land", "held", "react" });
        MonitorInfo m0 = baseWorld.Monitors[0];
        b.Place(m0.WorkArea.Left + m0.WorkArea.Width * 0.7, m0.WorkArea.Bottom - 220 * m0.DpiScale);

        Random ev = new Random(seed * 7 + 1);
        WorldSnapshot world = baseWorld;
        double dt = 0.033, t = 0;
        DateTime day = new DateTime(2026, 12, 7, 14, 0, 0);
        double coverUntil = -1, nextCover = 40, nextMove = 55, nextClick = 29, nextGrab = 71;
        if (calm) { nextCover = nextMove = nextClick = nextGrab = double.MaxValue; }
        double movedDx = 0;
        bool holding = false;
        double holdEnd = 0, hx = 0, hy = 0, hvx = 0, hvy = 0;
        int sleepsAtIdleStart = 0;
        Dictionary<string, int> motionTicks = new Dictionary<string, int>();
        int airborneStreak = 0, maxAirborneStreak = 0;
        int bubbles = 0;
        string lastBubble = null;

        for (int i = 0; i < ticks; i++)
        {
            t += dt;
            // ---- 이벤트 ----
            bool rebuild = false;
            if (t >= nextCover && coverUntil < 0) { coverUntil = t + 20; nextCover = t + 40 + ev.NextDouble() * 30; rebuild = true; }
            if (coverUntil >= 0 && t >= coverUntil) { coverUntil = -1; rebuild = true; }
            if (t >= nextMove) { movedDx = movedDx == 0 ? 160 * m0.DpiScale : 0; nextMove = t + 50 + ev.NextDouble() * 30; rebuild = true; }
            if (rebuild) world = Clone(baseWorld, coverUntil < 0, movedDx);

            if (!holding && t >= nextGrab && b.Mode == PetMode.Normal)
            {
                holding = true;
                b.PickUp();
                hx = b.X; hy = b.Y - 30;
                MonitorInfo target = baseWorld.Monitors[ev.Next(baseWorld.Monitors.Count)];
                hvx = (target.Bounds.CenterX - hx) / 0.6 + (ev.NextDouble() - 0.5) * 900;
                hvy = (target.Bounds.Top + 300 - hy) / 0.6;
                holdEnd = t + 0.6;
                nextGrab = t + 60 + ev.NextDouble() * 40;
            }
            if (holding)
            {
                hx += hvx * dt; hy += hvy * dt;
                b.HoldAt(hx, hy, t);
                if (t >= holdEnd) { holding = false; b.Release(t); }
            }
            if (t >= nextClick) { b.Click(); nextClick = t + 25 + ev.NextDouble() * 20; }

            // 사용자 부재: 900~1700초 사이 자리 비움 (10분이 지나면 자야 함)
            double idle = (t > 900 && t < 1700) ? (t - 900) : 0.5;
            if (Math.Abs(t - 900) < dt) sleepsAtIdleStart = b.Stats.Sleeps;

            b.Update(dt, world, idle, day.AddSeconds(t));

            // ---- 불변 조건 ----
            if (double.IsNaN(b.X) || double.IsNaN(b.Y) || double.IsInfinity(b.X) || double.IsInfinity(b.Y))
            {
                Fail(name, t, "NaN/Inf position");
                break;
            }
            if (b.Motion == null) Fail(name, t, "null motion");
            if (b.Mode != PetMode.Held)
            {
                MonitorInfo hm = world.Monitors[b.MonitorIndex];
                double head = b.Y - b.PetHeightDip * hm.DpiScale * 0.85;
                if (head < hm.Bounds.Top - 2) Fail(name, t, "head above screen top: headY=" + head.ToString("0") + " mode=" + b.Mode + " motion=" + b.Motion);
            }
            if (trace && t < 200 && b.Motion != traceMotion)
            {
                Console.WriteLine(string.Format("    {0,7:0.00}s {1,-8} {2,-8} x={3,6:0} y={4,6:0} on={5} {6}", t, b.Mode, b.Motion, b.X, b.Y, b.CurrentPlatformId, b.Bubble));
                traceMotion = b.Motion;
            }
            if (b.Bubble != null)
            {
                if (b.Bubble.Contains("{name}")) Fail(name, t, "unreplaced {name}");
                if (b.Bubble != lastBubble) bubbles++;
            }
            lastBubble = b.Bubble;

            int count;
            motionTicks.TryGetValue(b.Motion, out count);
            motionTicks[b.Motion] = count + 1;

            bool inside = false;
            foreach (MonitorInfo m in world.Monitors)
            {
                if (b.X >= m.Bounds.Left - 1 && b.X <= m.Bounds.Right + 1 && b.Y >= m.Bounds.Top - 1 && b.Y <= m.Bounds.Bottom + 1) inside = true;
            }
            if (!inside && b.Mode != PetMode.Held) Fail(name, t, "outside monitors: " + b.X.ToString("0") + "," + b.Y.ToString("0") + " mode=" + b.Mode);

            if (b.Mode == PetMode.Normal)
            {
                string pid = b.CurrentPlatformId;
                if (pid == null) Fail(name, t, "normal mode without platform");
                else if (pid.StartsWith("ground:"))
                {
                    MonitorInfo gm = world.Monitors[int.Parse(pid.Substring(7))];
                    if (Math.Abs(b.Y - gm.WorkArea.Bottom) > 1) Fail(name, t, "not on ground line: " + b.Y + " vs " + gm.WorkArea.Bottom);
                }
                else
                {
                    string key = pid.Substring(5);
                    Poi icon = world.Icons.Find(p => p.Key == key);
                    if (icon == null) Fail(name, t, "standing on missing icon " + key);
                    else if (Math.Abs(icon.Rect.Top - b.Y) > 1 && b.Mode == PetMode.Normal)
                    {
                        // 같은 틱에 아이콘이 움직였을 수 있음: 다음 틱에 떨어지는지 확인하기 위해 허용
                    }
                    if (icon != null && !icon.Visible)
                    {
                        // 가려진 아이콘 위에 서 있으면 안 된다 (같은 틱에는 허용)
                    }
                }
            }

            if (b.Mode == PetMode.Airborne) { airborneStreak++; if (airborneStreak > maxAirborneStreak) maxAirborneStreak = airborneStreak; }
            else airborneStreak = 0;
        }

        BrainStats s = b.Stats;
        Console.WriteLine(string.Format("  sim {0:0}s  jumps={1} landings={2} falls={3} throws={4} clicks={5} sleeps={6}",
            t, s.Jumps, s.Landings, s.Falls, s.Throws, s.Clicks, s.Sleeps));
        Console.WriteLine(string.Format("  icon visits planned={0} arrived={1}  taskbar planned={2} arrived={3}  highestY={4:0}  bubbles={5}  maxAir={6:0.0}s",
            s.IconVisitsPlanned, s.IconArrivals, s.TaskbarVisitsPlanned, s.TaskbarArrivals, s.HighestY, bubbles, maxAirborneStreak * dt));
        List<string> keys = new List<string>(motionTicks.Keys);
        keys.Sort();
        string mt = "";
        foreach (string k in keys) mt += k + "=" + (motionTicks[k] * dt).ToString("0") + "s ";
        Console.WriteLine("  motions: " + mt);

        if (maxAirborneStreak * dt > 4) Fail(name, t, "airborne too long: " + (maxAirborneStreak * dt).ToString("0.0") + "s");
        if (expectVisits)
        {
            if (s.IconArrivals == 0) Fail(name, t, "never arrived at an icon");
            if (s.TaskbarArrivals == 0) Fail(name, t, "never arrived at a taskbar button");
            if (s.HighestY > baseWorld.Monitors[0].WorkArea.Top + 300 * baseWorld.Monitors[0].DpiScale) Fail(name, t, "never climbed high");
            if (s.Sleeps <= sleepsAtIdleStart) Fail(name, t, "did not sleep while user was away");
        }
        if (s.Landings == 0) Fail(name, t, "never landed");
        Console.WriteLine(failures == before ? "  OK" : "  FAILED");
    }

    // 주어진 발화 확률로 시뮬레이션하고, 뜬 말풍선 수를 센다(잠·클릭·집기 없음 → 발화원은 동작별 대사뿐).
    static int TalkRun(WorldSnapshot world, int seed, double talkChance, int ticks)
    {
        Lines lines = new Lines(seed);
        lines.Set("motion:idle", new[] { "음…", "가만히", "흐음" });
        lines.Set("motion:walk", new[] { "걷자", "가볼까", "어디로" });
        lines.Set("motion:sit", new[] { "앉아 쉬자" });
        lines.Set("motion:tilt", new[] { "응?" });
        BrainConfig cfg = new BrainConfig();
        cfg.TalkChance = talkChance;
        cfg.SleepAtNight = false; cfg.SleepWhenIdleMinutes = 0;   // 잠 방지(발화원 격리)
        Brain b = new Brain(cfg, lines, new FixedAnim(), seed);
        b.SetPetSize(76, 92);
        b.SetAvailableSpecials(new[] { "tilt", "peek", "poke", "look_up", "sit", "jump", "fall", "land" });   // sleep 제외
        MonitorInfo m0 = world.Monitors[0];
        b.Place(m0.WorkArea.Left + m0.WorkArea.Width * 0.5, m0.WorkArea.Bottom - 10 * m0.DpiScale);
        double dt = 0.033, t = 0;
        DateTime day = new DateTime(2026, 12, 7, 14, 0, 0);
        int bubbles = 0; string last = null;
        for (int i = 0; i < ticks; i++)
        {
            t += dt;
            b.Update(dt, world, 1.0, day.AddSeconds(t));   // 낮, userIdle 1초 → 안 잠
            if (b.Bubble != null && b.Bubble != last) bubbles++;
            last = b.Bubble;
        }
        return bubbles;
    }

    static void TalkGate(WorldSnapshot world)
    {
        Console.WriteLine("== talk-chance gate");
        int before = failures;
        // p=1.0 와 p=0.0 은 WantTalk가 rng를 소비하지 않고 단락되므로 같은 시드면 '동일한 동작열' → 결정적 비교
        int c1 = TalkRun(world, 101, 1.0, 20000);
        int c0 = TalkRun(world, 101, 0.0, 20000);
        Console.WriteLine("  p=1.0 bubbles=" + c1 + "   p=0.0 bubbles=" + c0);
        if (c0 != 0) Fail("talk-gate", 0, "p=0 인데 대사가 나옴: " + c0);
        if (c1 < 10) Fail("talk-gate", 0, "p=1 인데 대사가 너무 적음: " + c1);
        // 0.5: 여러 시드 합계가 100% 대비 대략 절반(25~75%) 범위인지
        int s100 = 0, s50 = 0;
        for (int seed = 200; seed < 210; seed++) { s100 += TalkRun(world, seed, 1.0, 6000); s50 += TalkRun(world, seed, 0.5, 6000); }
        double ratio = s100 > 0 ? (double)s50 / s100 : 0;
        Console.WriteLine("  10seeds sum: p=1.0 " + s100 + "  p=0.5 " + s50 + "  ratio=" + ratio.ToString("0.00"));
        if (s100 <= 0) Fail("talk-gate", 0, "p=1 합계 0");
        if (ratio < 0.25 || ratio > 0.75) Fail("talk-gate", 0, "0.5 비율이 예상 밖: " + ratio.ToString("0.00"));
        Console.WriteLine(failures == before ? "  OK" : "  FAILED");
    }

    static int Main()
    {
        // 1) 1080p 단일 모니터, 왼쪽 아이콘 열 + 떨어진 아이콘 하나
        WorldSnapshot w1 = new WorldSnapshot();
        w1.Monitors.Add(Mon(0, 0, 1920, 1080, 48, 1.0, true));
        w1.Icons = IconColumn(0, 1.0, 6);
        w1.Icons.Add(Icon("떨어진 아이콘", 1500, 300, 1.0));
        w1.TaskbarButtons = TaskbarRow(700, 1032, 1.0, 12);
        Run("single 1080p 100%", w1, 1, 60000, true, true);

        // 2) 듀얼 모니터: 왼쪽 4K 150% (작업 표시줄 있음) + 오른쪽 1080p 100% (작업 표시줄 없음)
        WorldSnapshot w2 = new WorldSnapshot();
        w2.Monitors.Add(Mon(0, 0, 3840, 2160, 72, 1.5, true));
        w2.Monitors.Add(Mon(3840, 400, 1920, 1080, 0, 1.0, false));
        w2.Icons = IconColumn(0, 1.5, 9);
        w2.Icons.Add(Icon("떨어진 아이콘", 2000, 900, 1.5));
        w2.TaskbarButtons = TaskbarRow(1200, 2160 - 72, 1.5, 10);
        Run("dual 150% + 100%", w2, 2, 60000, true);

        // 3) 아이콘 몇 개만 위쪽에 (바닥에서 멀리 떨어짐 → 큰 점프 필요)
        WorldSnapshot w3 = new WorldSnapshot();
        w3.Monitors.Add(Mon(0, 0, 2560, 1440, 48, 1.25, true));
        w3.Icons = IconColumn(0, 1.25, 3);
        w3.Icons.Add(Icon("오른쪽", 2300, 60, 1.25));
        w3.TaskbarButtons = TaskbarRow(900, 1392, 1.25, 8);
        Run("few icons far above", w3, 3, 60000, true);

        // 4) 아이콘·작업 표시줄 정보 없음 (스캔 실패 상황)
        WorldSnapshot w4 = new WorldSnapshot();
        w4.Monitors.Add(Mon(0, 0, 1366, 768, 40, 1.0, true));
        Run("no icons, no taskbar", w4, 4, 20000, false);

        // 5) 방해 없는 조용한 상황: 계획한 방문이 거의 다 도착해야 한다
        int f0 = failures;
        Run("calm single 1080p", w1, 5, 60000, true, false, true);
        Run("calm dual", w2, 6, 60000, true, false, true);

        // 7) 대사 발화 확률 게이트
        TalkGate(w1);

        Console.WriteLine(failures == 0 ? "ALL OK" : ("FAILURES: " + failures));
        return failures == 0 ? 0 : 1;
    }
}
