using System;
using System.Collections.Generic;

namespace DesktopPet
{
    /// <summary>한 번만 재생하는 동작(착지, 콕 찌르기 등)의 길이를 알려준다.</summary>
    public interface IAnimInfo
    {
        double OneShotDuration(string motion);
    }

    public enum PetMode { Normal, Airborne, Held }

    public sealed class BrainConfig
    {
        public double WalkSpeed = 60;        // DIP/초
        public double Gravity = 2400;        // DIP/초²
        public double MaxHopRise = 260;      // 한 번에 뛰어오를 수 있는 높이 (DIP)
        public double MaxHopGap = 320;       // 한 번에 건너뛸 수 있는 가로 간격 (DIP)
        public bool ExploreIcons = true;
        public bool ExploreTaskbar = true;
        public bool SleepAtNight = true;
        public int NightStartHour = 1;
        public int NightEndHour = 7;
        public double SleepWhenIdleMinutes = 10;
        public double Activity = 1.0;        // 클수록 덜 쉬고 더 돌아다님
        public double TalkChance = 0.5;      // 대사를 말할 확률(0~1). 낮출수록 덜 말함
    }

    public sealed class BrainStats
    {
        public int Jumps, Landings, Falls, Throws, Clicks, Sleeps;
        public int IconVisitsPlanned, IconArrivals, TaskbarVisitsPlanned, TaskbarArrivals;
        public double HighestY = double.MaxValue;   // 도달한 가장 높은 위치 (화면 좌표라 작을수록 높음)
    }

    /// <summary>
    /// 펫의 행동과 물리. 화면 좌표(물리 픽셀)로 발 위치(X, Y)를 관리한다.
    /// Windows API 를 쓰지 않으므로 리눅스에서도 시뮬레이션 테스트가 가능하다.
    /// </summary>
    public sealed class Brain
    {
        // ---------- 외부에서 읽는 상태 ----------
        public double X { get; private set; }
        public double Y { get; private set; }
        public int Facing { get; private set; }          // +1 오른쪽, -1 왼쪽
        public string Motion { get; private set; }
        public double MotionTime { get; private set; }
        public bool ForceLoop { get; private set; }
        public string Bubble { get; private set; }
        public PetMode Mode { get; private set; }
        public double Scale { get; private set; }        // 지금 있는 모니터의 DPI 배율
        public int MonitorIndex { get; private set; }
        public BrainStats Stats { get; private set; }
        public double PetWidthDip { get; private set; }
        public double PetHeightDip { get; private set; }

        public bool IsSleeping { get { return Mode == PetMode.Normal && active is SleepStep; } }
        public bool IsBusyMoving { get { return Mode != PetMode.Normal || active is WalkStep; } }
        public bool OnIcon { get { return Mode == PetMode.Normal && current != null && !current.IsGround; } }
        public string CurrentPlatformId { get { return current == null ? null : current.Id; } }

        // ---------- 내부 ----------
        readonly BrainConfig cfg;
        readonly Lines lines;
        readonly IAnimInfo anim;
        readonly Random rng;

        WorldSnapshot world;
        WorldSnapshot builtFor;
        bool platformsDirty = true;
        readonly List<Platform> platforms = new List<Platform>();
        readonly List<IconRef> iconPois = new List<IconRef>();
        Platform current;

        sealed class IconRef
        {
            public readonly Poi Icon;
            public readonly int Monitor;
            public IconRef(Poi icon, int monitor) { Icon = icon; Monitor = monitor; }
        }

        readonly List<Step> steps = new List<Step>();
        Step active;

        double bubbleLeft;
        double clock;
        double userIdle;
        readonly Dictionary<string, double> visited = new Dictionary<string, double>();

        // 공중 상태
        double vx, vy;
        bool planned;
        Platform jumpTarget;
        double jx0, jy0, jx1, jvx, jvy0, jT, jt;

        // 들고 있을 때 마우스 궤적 (던지기 속도 계산용)
        readonly List<double[]> holdSamples = new List<double[]>();

        public Brain(BrainConfig config, Lines lines, IAnimInfo anim, int seed)
        {
            cfg = config;
            this.lines = lines;
            this.anim = anim;
            rng = new Random(seed);
            Facing = 1;
            Motion = "fall";
            Scale = 1;
            Mode = PetMode.Airborne;
            Stats = new BrainStats();
            PetWidthDip = 80;
            PetHeightDip = 100;
        }

        double Act { get { return Math.Max(0.2, cfg.Activity); } }

        readonly List<string> customAnims = new List<string>();
        readonly HashSet<string> availableSpecials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>사용자가 새 폴더로 추가한 애니메이션 이름들. 평소에 무작위로 섞어 재생한다.</summary>
        public void SetCustomAnimations(IEnumerable<string> names)
        {
            customAnims.Clear();
            if (names != null) foreach (string n in names) if (!string.IsNullOrEmpty(n)) customAnims.Add(n);
        }

        /// <summary>전용 그림이 있는 특수 동작 이름들. 그림이 없는 자율 특수 동작(점프·앉기 등)은 아예 하지 않는다.</summary>
        public void SetAvailableSpecials(IEnumerable<string> names)
        {
            availableSpecials.Clear();
            if (names != null) foreach (string n in names) if (!string.IsNullOrEmpty(n)) availableSpecials.Add(n);
        }

        bool Avail(string motion) { return availableSpecials.Contains(motion); }

        public void SetPetSize(double widthDip, double heightDip)
        {
            if (widthDip < 8) widthDip = 8;
            if (heightDip < 8) heightDip = 8;
            if (Math.Abs(widthDip - PetWidthDip) > 0.01 || Math.Abs(heightDip - PetHeightDip) > 0.01)
            {
                PetWidthDip = widthDip;
                PetHeightDip = heightDip;
                platformsDirty = true;
            }
        }

        /// <summary>지정한 위치에 놓고 떨어뜨린다 (시작할 때 하늘에서 떨어지며 등장).</summary>
        public void Place(double x, double y)
        {
            X = x; Y = y;
            vx = 0; vy = 0;
            planned = false; jumpTarget = null; current = null;
            steps.Clear(); active = null;
            Mode = PetMode.Airborne;
            SetMotion("fall", true);
        }

        public void Update(double dt, WorldSnapshot w, double userIdleSeconds, DateTime now)
        {
            if (w == null || w.Monitors == null || w.Monitors.Count == 0) return;
            if (double.IsNaN(dt) || dt < 0) dt = 0;
            if (dt > 0.1) dt = 0.1;
            if (!ReferenceEquals(w, builtFor)) platformsDirty = true;
            world = w;
            userIdle = userIdleSeconds;
            clock += dt;

            MonitorIndex = MonitorIndexAt(X, Y - 1);
            Scale = Math.Max(0.5, world.Monitors[MonitorIndex].DpiScale);
            if (platformsDirty) BuildPlatforms();

            MotionTime += dt;
            if (Bubble != null)
            {
                bubbleLeft -= dt;
                if (bubbleLeft <= 0) Bubble = null;
            }

            switch (Mode)
            {
                case PetMode.Held:
                    break;
                case PetMode.Airborne:
                    UpdateAirborne(dt);
                    break;
                default:
                    UpdateNormal(dt, now);
                    break;
            }
            if (Y < Stats.HighestY) Stats.HighestY = Y;
        }

        // ================= 사용자 조작 =================

        public void PickUp()
        {
            if (Mode == PetMode.Held) return;
            Mode = PetMode.Held;
            current = null; planned = false; jumpTarget = null;
            steps.Clear(); active = null;
            SetMotion("held", true);
            Say(lines.Pick("pickup", null));
            holdSamples.Clear();
        }

        public void HoldAt(double x, double y, double timeSeconds)
        {
            if (Mode != PetMode.Held) return;
            X = x; Y = y;
            holdSamples.Add(new double[] { timeSeconds, x, y });
            while (holdSamples.Count > 2 && timeSeconds - holdSamples[0][0] > 0.12) holdSamples.RemoveAt(0);
        }

        public void Release(double timeSeconds)
        {
            if (Mode != PetMode.Held) return;
            double rvx = 0, rvy = 0;
            while (holdSamples.Count > 2 && timeSeconds - holdSamples[0][0] > 0.12) holdSamples.RemoveAt(0);
            if (holdSamples.Count >= 2)
            {
                double[] a = holdSamples[0];
                double[] z = holdSamples[holdSamples.Count - 1];
                double span = z[0] - a[0];
                // 마우스를 멈췄다가 놓으면 던지지 않는다
                if (span > 0.01 && timeSeconds - z[0] < 0.08)
                {
                    rvx = (z[1] - a[1]) / span;
                    rvy = (z[2] - a[2]) / span;
                }
            }
            double max = 2200 * Scale;
            double mag = Math.Sqrt(rvx * rvx + rvy * rvy);
            if (mag > max) { rvx *= max / mag; rvy *= max / mag; mag = max; }
            if (mag > 300 * Scale) Stats.Throws++;
            StartAirborne(rvx, rvy);
        }

        public void Click()
        {
            if (Mode != PetMode.Normal) return;
            bool wasSleeping = active is SleepStep;
            steps.Clear();
            active = null;
            steps.Add(new PlayStep("react", -1, wasSleeping ? "wake" : "click"));
            Stats.Clicks++;
        }

        /// <summary>메뉴에서 "재우기"를 눌렀을 때. 클릭하면 깬다.</summary>
        public void ForceSleep()
        {
            if (Mode != PetMode.Normal) return;
            steps.Clear();
            active = null;
            steps.Add(new PlayStep("sit", 1.0));
            steps.Add(new SleepStep(3 * 3600, false));
            steps.Add(new PlayStep("idle", 1.5, "wake"));
        }

        // ================= 내부: 월드 =================

        int MonitorIndexAt(double x, double y)
        {
            List<MonitorInfo> mons = world.Monitors;
            for (int i = 0; i < mons.Count; i++)
                if (mons[i].Bounds.Contains(x, y)) return i;
            int best = 0;
            double bestD = double.MaxValue;
            for (int i = 0; i < mons.Count; i++)
            {
                RectD b = mons[i].Bounds;
                double dx = Math.Max(0, Math.Max(b.Left - x, x - b.Right));
                double dy = Math.Max(0, Math.Max(b.Top - y, y - b.Bottom));
                double d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        void BuildPlatforms()
        {
            platforms.Clear();
            for (int i = 0; i < world.Monitors.Count; i++)
            {
                MonitorInfo m = world.Monitors[i];
                double half = PetWidthDip * Math.Max(0.5, m.DpiScale) * 0.5;
                Platform g = new Platform();
                g.Id = "ground:" + i;
                g.Y = m.WorkArea.Bottom;
                g.Monitor = i;
                g.Left = m.WorkArea.Left + half;
                g.Right = m.WorkArea.Right - half;
                if (g.Right < g.Left) { g.Left = m.WorkArea.CenterX; g.Right = g.Left; }
                platforms.Add(g);
            }
            iconPois.Clear();
            if (world.Icons != null)
            {
                foreach (Poi icon in world.Icons)
                {
                    if (icon == null || !icon.Visible || icon.Rect.IsEmpty) continue;
                    int mi = MonitorIndexAt(icon.Rect.CenterX, icon.Rect.CenterY);
                    iconPois.Add(new IconRef(icon, mi));
                    double s = Math.Max(0.5, world.Monitors[mi].DpiScale);
                    // 위쪽 여유가 펫 키보다 작으면(맨 윗줄 아이콘) 올라서면 머리가 화면 밖으로 나가므로 발판으로 쓰지 않는다.
                    if (icon.Rect.Top - world.Monitors[mi].Bounds.Top < PetHeightDip * s * 0.85) continue;
                    double inset = Math.Min(8 * s, icon.Rect.Width * 0.3);
                    Platform p = new Platform();
                    p.Id = "icon:" + icon.Key;
                    p.Y = icon.Rect.Top;
                    p.Left = icon.Rect.Left + inset;
                    p.Right = icon.Rect.Right - inset;
                    p.Monitor = mi;
                    p.Icon = icon;
                    platforms.Add(p);
                }
            }
            builtFor = world;
            platformsDirty = false;
        }

        Platform FindPlatform(string id)
        {
            for (int i = 0; i < platforms.Count; i++)
                if (platforms[i].Id == id) return platforms[i];
            return null;
        }

        Platform GroundOf(int monitor)
        {
            if (monitor >= 0 && monitor < world.Monitors.Count && monitor < platforms.Count) return platforms[monitor];
            return platforms[0];
        }

        // ================= 내부: 상태별 갱신 =================

        void UpdateNormal(double dt, DateTime now)
        {
            if (current == null) { StartAirborne(0, 0); return; }
            Platform p = FindPlatform(current.Id);
            if (p == null) { LoseSupport(); return; }
            if (p.IsGround)
            {
                if (p.Y > Y + 2) { LoseSupport(); return; }   // 작업 표시줄이 사라지는 등 바닥이 내려감
                Y = p.Y;
                if (X < p.Left || X > p.Right) X = MathUtil.Clamp(X, p.Left, p.Right);
            }
            else
            {
                double tol = 12 * Scale;
                if (Math.Abs(p.Y - current.Y) > 4 * Scale || X < p.Left - tol || X > p.Right + tol)
                {
                    LoseSupport();   // 밟고 있던 아이콘이 옮겨짐
                    return;
                }
                Y = p.Y;
            }
            current = p;

            if (active == null)
            {
                if (steps.Count == 0) Decide(now);
                if (steps.Count > 0)
                {
                    active = steps[0];
                    steps.RemoveAt(0);
                    active.Begin(this);   // JumpStep 은 여기서 공중 상태로 바꾸고 active 를 비운다
                }
            }
            if (active != null && Mode == PetMode.Normal)
            {
                if (active.Update(this, dt)) active = null;
            }
        }

        void LoseSupport()
        {
            Stats.Falls++;
            StartAirborne(0, 0);
        }

        void StartAirborne(double vx0, double vy0)
        {
            Mode = PetMode.Airborne;
            planned = false;
            jumpTarget = null;
            current = null;
            vx = vx0; vy = vy0;
            steps.Clear();
            active = null;
            SetMotion(vy0 < 0 ? "jump" : "fall", false);
        }

        internal void BeginPlannedJump(Platform target, double landX)
        {
            active = null;
            Platform t = FindPlatform(target.Id);
            if (t == null) { steps.Clear(); return; }   // 목표가 사라졌으면 계획 취소
            landX = MathUtil.Clamp(landX, t.Left, t.Right);
            double g = cfg.Gravity * Scale;
            jx0 = X; jy0 = Y; jx1 = landX;
            double y1 = t.Y;
            double dx = Math.Abs(jx1 - jx0);
            double arc = MathUtil.Clamp(25 + 0.12 * dx / Scale, 25, 90) * Scale;
            double lowestTop = Math.Min(jy0, y1);
            double peak = lowestTop - arc;
            // 머리가 화면 위로 나가지 않도록 포물선 꼭대기를 제한한다
            double ceiling = world.Monitors[t.Monitor].Bounds.Top + PetHeightDip * Scale * 0.85;
            if (peak < ceiling) peak = ceiling;
            if (peak > lowestTop - 6 * Scale) peak = lowestTop - 6 * Scale;
            jvy0 = -Math.Sqrt(2 * g * (jy0 - peak));
            double tUp = -jvy0 / g;
            double tDown = Math.Sqrt(2 * (y1 - peak) / g);
            jT = Math.Max(0.05, tUp + tDown);
            jt = 0;
            jvx = (jx1 - jx0) / jT;
            if (dx > 2) Facing = jx1 > jx0 ? 1 : -1;
            jumpTarget = t;
            planned = true;
            current = null;
            Mode = PetMode.Airborne;
            SetMotion("jump", true);
            Stats.Jumps++;
        }

        void UpdateAirborne(double dt)
        {
            double g = cfg.Gravity * Scale;
            if (planned)
            {
                Platform t = FindPlatform(jumpTarget.Id);
                bool ok = t != null && Math.Abs(t.Y - jumpTarget.Y) <= 4 * Scale;
                jt += dt;
                if (!ok)
                {
                    // 뛰어가던 아이콘이 사라짐 → 그대로 떨어진다
                    planned = false;
                    jumpTarget = null;
                    vx = jvx;
                    vy = jvy0 + g * jt;
                    steps.Clear();
                    active = null;
                    Stats.Falls++;
                }
                else if (jt >= jT)
                {
                    X = MathUtil.Clamp(jx1, t.Left, t.Right);
                    Y = t.Y;
                    Land(t);
                    return;
                }
                else
                {
                    X = jx0 + jvx * jt;
                    Y = jy0 + jvy0 * jt + 0.5 * g * jt * jt;
                    return;
                }
            }

            // 자유 낙하 (놓았을 때, 발판이 사라졌을 때)
            MonitorInfo m = world.Monitors[MonitorIndex];
            Platform ground = GroundOf(MonitorIndex);
            double prevY = Y;
            vy += g * dt;
            double maxFall = 2600 * Scale;
            if (vy > maxFall) vy = maxFall;
            vx *= Math.Pow(0.6, dt);
            X += vx * dt;
            Y += vy * dt;
            if (X < ground.Left) { X = ground.Left; vx = Math.Abs(vx) * 0.45; }
            if (X > ground.Right) { X = ground.Right; vx = -Math.Abs(vx) * 0.45; }
            double ceiling = m.Bounds.Top + PetHeightDip * Scale * 0.9;
            if (Y < ceiling) { Y = ceiling; if (vy < 0) vy = 0; }

            if (vy >= 0)
            {
                Platform hit = null;
                foreach (Platform p in platforms)
                {
                    if (!p.ContainsX(X)) continue;
                    if (p.Y >= prevY - 0.5 && p.Y <= Y + 0.5)
                    {
                        if (hit == null || p.Y < hit.Y) hit = p;
                    }
                }
                if (hit == null && Y >= ground.Y) hit = ground;   // 안전장치
                if (hit != null)
                {
                    Y = hit.Y;
                    if (!hit.ContainsX(X)) X = MathUtil.Clamp(X, hit.Left, hit.Right);
                    Land(hit);
                    return;
                }
            }
            SetMotion(vy < 0 ? "jump" : "fall", false);
        }

        void Land(Platform p)
        {
            Mode = PetMode.Normal;
            current = p;
            planned = false;
            jumpTarget = null;
            vx = 0; vy = 0;
            Stats.Landings++;
            steps.Insert(0, new PlayStep("land", -1));
        }

        // ================= 내부: 행동 결정 =================

        sealed class Option
        {
            public readonly double Weight;
            public readonly Action Run;
            public Option(double weight, Action run) { Weight = weight; Run = run; }
        }

        bool IsNight(int hour)
        {
            int a = cfg.NightStartHour, b = cfg.NightEndHour;
            if (a == b) return false;
            if (a < b) return hour >= a && hour < b;
            return hour >= a || hour < b;
        }

        void Decide(DateTime now)
        {
            Platform p = current;
            bool onGround = p.IsGround;

            // 자율 특수 동작은 전용 그림이 있을 때만. (사용자가 유발하는 끌기·클릭·던지기 낙하는 별개)
            bool idleLong = cfg.SleepWhenIdleMinutes > 0 && userIdle > cfg.SleepWhenIdleMinutes * 60;
            bool night = cfg.SleepAtNight && IsNight(now.Hour);
            if (Avail("sleep") && (idleLong || (night && rng.NextDouble() < 0.3)))
            {
                PlanSleep(idleLong);
                return;
            }

            List<Option> opts = new List<Option>();
            if (cfg.ExploreTaskbar && onGround && Avail("peek"))   // 들여다보기 그림 없으면 작업표시줄 구경 안 함
            {
                List<Poi> tb = TaskbarNear(p);
                if (tb.Count > 0)
                {
                    Poi pick = PickPoi(tb);
                    opts.Add(new Option(20, delegate { PlanTaskbarVisit(pick); }));
                }
            }
            if (cfg.ExploreIcons && Avail("jump"))   // 점프 그림 없으면 아이콘에 올라가지 않음
            {
                List<IconRef> icons = IconCandidates(p);
                if (icons.Count > 0)
                {
                    IconRef pick = PickIcon(icons);
                    opts.Add(new Option(onGround ? 24 : 22, delegate { PlanIconVisit(pick.Icon); }));
                }
            }
            if (onGround) opts.Add(new Option(18, PlanWander));
            else opts.Add(new Option(30, PlanJumpDown));
            if (customAnims.Count > 0) opts.Add(new Option(22, PlanCustom));   // 사용자 정의 애니메이션 무작위 재생
            if (Avail("tilt")) opts.Add(new Option(10, PlanLookAround));
            if (Avail("sit")) opts.Add(new Option(10, PlanSit));
            opts.Add(new Option(16, PlanIdle));

            double total = 0;
            foreach (Option o in opts) total += o.Weight;
            double r = rng.NextDouble() * total;
            foreach (Option o in opts)
            {
                r -= o.Weight;
                if (r <= 0) { o.Run(); return; }
            }
            opts[opts.Count - 1].Run();
        }

        List<Poi> TaskbarNear(Platform ground)
        {
            List<Poi> list = new List<Poi>();
            if (world.TaskbarButtons == null) return list;
            double s = Scale;
            foreach (Poi t in world.TaskbarButtons)
            {
                if (t == null || t.Rect.IsEmpty) continue;
                if (t.Rect.Top < ground.Y - 6 * s || t.Rect.Top > ground.Y + 40 * s) continue;
                if (t.Rect.CenterX < ground.Left - 30 * s || t.Rect.CenterX > ground.Right + 30 * s) continue;
                list.Add(t);
            }
            return list;
        }

        List<IconRef> IconCandidates(Platform from)
        {
            List<IconRef> list = new List<IconRef>();
            foreach (IconRef r in iconPois)
            {
                if (r.Monitor != from.Monitor) continue;
                if (!from.IsGround && from.Icon.Key == r.Icon.Key) continue;
                list.Add(r);
            }
            return list;
        }

        double Novelty(string key)
        {
            double last;
            if (!visited.TryGetValue(key, out last)) return 11;
            return 1 + Math.Min(600, clock - last) / 60.0;
        }

        Poi PickPoi(List<Poi> list)
        {
            double[] w = new double[list.Count];
            for (int i = 0; i < list.Count; i++)
                w[i] = Novelty(list[i].Key) / (1 + Math.Abs(list[i].Rect.CenterX - X) / (700 * Scale));
            return list[WeightedIndex(w)];
        }

        IconRef PickIcon(List<IconRef> list)
        {
            double[] w = new double[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                double dx = list[i].Icon.Rect.CenterX - X, dy = list[i].Icon.Rect.Top - Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                w[i] = Novelty(list[i].Icon.Key) / (1 + dist / (900 * Scale));
            }
            return list[WeightedIndex(w)];
        }

        int WeightedIndex(double[] w)
        {
            double total = 0;
            foreach (double v in w) total += v;
            double r = rng.NextDouble() * total;
            for (int i = 0; i < w.Length; i++)
            {
                r -= w[i];
                if (r <= 0) return i;
            }
            return w.Length - 1;
        }

        bool CanHop(Platform a, Platform b)
        {
            double rise = a.Y - b.Y;
            if (rise > cfg.MaxHopRise * Scale) return false;
            double gap = Math.Max(0, Math.Max(b.Left - a.Right, a.Left - b.Right));
            return gap <= cfg.MaxHopGap * Scale;
        }

        /// <summary>
        /// start 에서 goal 까지 가는 점프 경로 (start 제외, goal 포함).
        /// 작은 점프로 못 가면 첫 점프만 크게 뛰어 가장 낮은 디딤돌로 올라간 뒤 차근차근 올라간다.
        /// </summary>
        List<Platform> FindPath(Platform start, Platform goal)
        {
            List<Platform> path = FindPathStrict(start, goal);
            if (path != null) return path;
            List<Platform> firstHops = new List<Platform>();
            foreach (Platform q in platforms)
            {
                if (q.Monitor != start.Monitor || q.Id == start.Id || q.IsGround) continue;
                double gap = Math.Max(0, Math.Max(q.Left - start.Right, start.Left - q.Right));
                if (gap <= cfg.MaxHopGap * Scale) firstHops.Add(q);
            }
            firstHops.Sort(delegate(Platform a, Platform b) { return b.Y.CompareTo(a.Y); });   // 낮은 것부터
            foreach (Platform q in firstHops)
            {
                if (q.Id == goal.Id) return new List<Platform> { goal };
                List<Platform> rest = FindPathStrict(q, goal);
                if (rest != null)
                {
                    rest.Insert(0, q);
                    return rest;
                }
            }
            return null;
        }

        List<Platform> FindPathStrict(Platform start, Platform goal)
        {
            List<Platform> nodes = new List<Platform>();
            foreach (Platform q in platforms)
                if (q.Monitor == start.Monitor) nodes.Add(q);
            Dictionary<string, Platform> prev = new Dictionary<string, Platform>();
            Queue<Platform> queue = new Queue<Platform>();
            HashSet<string> seen = new HashSet<string>();
            seen.Add(start.Id);
            queue.Enqueue(start);
            bool found = false;
            while (queue.Count > 0 && !found)
            {
                Platform a = queue.Dequeue();
                foreach (Platform b in nodes)
                {
                    if (seen.Contains(b.Id) || !CanHop(a, b)) continue;
                    seen.Add(b.Id);
                    prev[b.Id] = a;
                    if (b.Id == goal.Id) { found = true; break; }
                    queue.Enqueue(b);
                }
            }
            if (!found) return null;
            List<Platform> path = new List<Platform>();
            Platform cur = goal;
            while (cur.Id != start.Id)
            {
                path.Insert(0, cur);
                cur = prev[cur.Id];
            }
            return path;
        }

        double LandingX(Platform from, Platform to)
        {
            if (!to.IsGround) return to.CenterX;
            double room = PetWidthDip * Scale * 1.1;
            double side = rng.NextDouble() < 0.5 ? -1 : 1;
            double x = from.CenterX + side * room;
            if (x < to.Left || x > to.Right) x = from.CenterX - side * room;
            return MathUtil.Clamp(x, to.Left, to.Right);
        }

        void PlanTaskbarVisit(Poi t)
        {
            Platform g = current;
            double tx = MathUtil.Clamp(t.Rect.CenterX, g.Left, g.Right);
            steps.Add(new WalkStep(tx));
            steps.Add(new CallStep(delegate { Stats.TaskbarArrivals++; }));
            steps.Add(new PlayStep("peek", 2.4, "taskbar", t.Name));
            if (Avail("poke") && rng.NextDouble() < 0.5) steps.Add(new PlayStep("poke", -1, null, null, 2));
            if (Avail("tilt") && rng.NextDouble() < 0.4) steps.Add(new PlayStep("tilt", 1.4));
            visited[t.Key] = clock;
            Stats.TaskbarVisitsPlanned++;
        }

        void PlanIconVisit(Poi icon)
        {
            Platform perch = FindPlatform("icon:" + icon.Key);
            if (perch != null) PlanPerchVisit(perch);
            else PlanVisitFromBelow(icon);
        }

        /// <summary>올라설 수 없는 아이콘(맨 윗줄 등)은 바로 아래 발판에서 올려다본다.</summary>
        void PlanVisitFromBelow(Poi icon)
        {
            int mon = current.Monitor;
            Platform stand = null;
            foreach (Platform q in platforms)
            {
                if (q.Monitor != mon) continue;
                if (q.Y < icon.Rect.Bottom - 1) continue;
                if (q.Right < icon.Rect.Left - 4 * Scale || q.Left > icon.Rect.Right + 4 * Scale) continue;
                if (stand == null || q.Y < stand.Y) stand = q;
            }
            if (stand == null) stand = GroundOf(mon);
            double sx = MathUtil.Clamp(icon.Rect.CenterX, stand.Left, stand.Right);
            if (stand.Id != current.Id)
            {
                List<Platform> path = FindPath(current, stand);
                if (path == null) path = new List<Platform> { stand };
                Platform from = current;
                foreach (Platform hop in path)
                {
                    double landX = hop.Id == stand.Id ? sx : LandingX(from, hop);
                    steps.Add(new WalkStep(MathUtil.Clamp(landX, from.Left, from.Right)));
                    steps.Add(new JumpStep(hop, landX));
                    from = hop;
                }
            }
            steps.Add(new WalkStep(sx));
            steps.Add(new CallStep(delegate { Stats.IconArrivals++; }));
            int face = icon.Rect.CenterX > sx + 3 ? 1 : (icon.Rect.CenterX < sx - 3 ? -1 : 0);
            steps.Add(new PlayStep(Avail("look_up") ? "look_up" : "idle", 2.2, "icon", icon.Name, 1, face));
            if (Avail("tilt") && rng.NextDouble() < 0.5) steps.Add(new PlayStep("tilt", 1.3));
            visited[icon.Key] = clock;
            Stats.IconVisitsPlanned++;
        }

        void PlanPerchVisit(Platform target)
        {
            List<Platform> path = FindPath(current, target);
            if (path == null) path = new List<Platform> { target };   // 길이 없으면 크게 한 번에 점프
            Platform from = current;
            bool lookedUp = false;
            foreach (Platform hop in path)
            {
                double landX = LandingX(from, hop);
                double takeoff = MathUtil.Clamp(landX, from.Left, from.Right);
                steps.Add(new WalkStep(takeoff));
                if (!lookedUp && Avail("look_up") && from.IsGround && from.Y - target.Y > PetHeightDip * Scale * 1.2)
                {
                    int face = target.CenterX > takeoff + 3 ? 1 : (target.CenterX < takeoff - 3 ? -1 : 0);
                    steps.Add(new PlayStep("look_up", 1.3, "lookUp", target.Icon.Name, 1, face));
                    lookedUp = true;
                }
                steps.Add(new JumpStep(hop, landX));
                from = hop;
            }
            steps.Add(new CallStep(delegate { Stats.IconArrivals++; }));
            // 올라가 구경하는 자세: 전용 그림이 있는 것만 쓰고, 없으면 idle 로 잠깐 머문다.
            steps.Add(new PlayStep(Avail("peek") ? "peek" : "idle", 2.2, "icon", target.Icon.Name));
            double r = rng.NextDouble();
            if (Avail("poke") && r < 0.35)
            {
                steps.Add(new PlayStep("poke", -1, null, null, 2));
                if (Avail("tilt")) steps.Add(new PlayStep("tilt", 1.2));
            }
            else if (Avail("sit") && r < 0.7)
            {
                steps.Add(new PlayStep("sit", (4 + rng.NextDouble() * 6) / Act));
            }
            else if (Avail("tilt"))
            {
                steps.Add(new PlayStep("tilt", 1.6));
            }
            else
            {
                steps.Add(new PlayStep("idle", (1.2 + rng.NextDouble() * 1.8) / Act));
            }
            visited[target.Icon.Key] = clock;
            Stats.IconVisitsPlanned++;
        }

        void PlanJumpDown()
        {
            Platform g = GroundOf(current.Monitor);
            steps.Add(new JumpStep(g, LandingX(current, g)));
            steps.Add(new PlayStep("idle", 0.8 + rng.NextDouble()));
        }

        void PlanWander()
        {
            Platform p = current;
            double dist = (150 + rng.NextDouble() * 350) * Scale;
            double dir = rng.NextDouble() < 0.5 ? -1 : 1;
            double tx = MathUtil.Clamp(X + dir * dist, p.Left, p.Right);
            if (Math.Abs(tx - X) < 40 * Scale) tx = MathUtil.Clamp(X - dir * dist, p.Left, p.Right);
            steps.Add(new WalkStep(tx));
            steps.Add(new PlayStep("idle", (0.8 + rng.NextDouble() * 1.5) / Act));
        }

        void PlanLookAround()
        {
            steps.Add(new PlayStep("tilt", 1.5, rng.NextDouble() < 0.25 ? "idle" : null));
            steps.Add(new PlayStep("idle", 1.0, null, null, 1, -Facing));
        }

        void PlanSit()
        {
            steps.Add(new PlayStep("sit", (6 + rng.NextDouble() * 10) / Act));
        }

        void PlanCustom()
        {
            if (customAnims.Count == 0) { PlanIdle(); return; }
            string name = customAnims[rng.Next(customAnims.Count)];
            double secs = (2.5 + rng.NextDouble() * 3.5) / Act;
            steps.Add(new PlayStep(name, secs, null, null, 1, 0, true));   // 지속 시간 동안 반복 재생(대사는 SetMotion 에서 자동)
        }

        void PlanIdle()
        {
            steps.Add(new PlayStep("idle", (2 + rng.NextDouble() * 3) / Act, rng.NextDouble() < 0.12 ? "idle" : null));
        }

        void PlanSleep(bool untilUserReturns)
        {
            steps.Add(new PlayStep("sit", 1.2));
            steps.Add(new SleepStep(untilUserReturns ? 6 * 3600 : 60 + rng.NextDouble() * 240, untilUserReturns));
            steps.Add(new PlayStep("idle", 1.6, "wake"));
        }

        // ================= 내부: 동작 헬퍼 =================

        string lastMotionLineKey;
        double lastMotionLineTime = -999;

        void SetMotion(string m, bool restart)
        {
            bool changed = m != Motion;
            if (restart || changed)
            {
                Motion = m;
                MotionTime = 0;
            }
            ForceLoop = false;
            if (changed) TriggerMotionLine(m);   // 동작별 대사 파일이 있으면 그 동작을 할 때 말함
        }

        /// <summary>그 동작에 대사 파일이 있으면 무작위로 하나 말한다(같은 동작 연속 스팸만 살짝 억제).</summary>
        /// <summary>이번에 대사를 말할지 확률(cfg.TalkChance)로 결정한다.</summary>
        bool WantTalk()
        {
            double p = cfg.TalkChance;
            if (p >= 1.0) return true;
            if (p <= 0.0) return false;
            return rng.NextDouble() < p;
        }

        void TriggerMotionLine(string m)
        {
            if (lines.Count("motion:" + m) == 0) return;
            if (m == lastMotionLineKey && clock - lastMotionLineTime < 3.0) return;
            if (!WantTalk()) return;   // 확률적으로만 발화(너무 자주 말하지 않도록)
            string s = lines.Pick("motion:" + m, null);
            if (s != null)
            {
                Say(s, 2.8);
                lastMotionLineKey = m;
                lastMotionLineTime = clock;
            }
        }

        /// <summary>그 동작에 전용 대사 파일이 있는지(있으면 동작별 대사가 카테고리 대사보다 우선).</summary>
        int MotionLineCount(string m)
        {
            return lines.Count("motion:" + m);
        }

        /// <summary>바깥(예: AI 답변)에서 캐릭터 머리 위 말풍선을 띄울 때.</summary>
        public void Announce(string text, double seconds)
        {
            Say(text, seconds);
        }

        void Say(string text)
        {
            Say(text, 2.8);
        }

        void Say(string text, double seconds)
        {
            if (string.IsNullOrEmpty(text)) return;
            Bubble = text;
            bubbleLeft = seconds;
        }

        // ================= 단계(Step) =================

        abstract class Step
        {
            public abstract void Begin(Brain b);
            public abstract bool Update(Brain b, double dt);
        }

        sealed class WalkStep : Step
        {
            double target;
            bool done;
            public WalkStep(double x) { target = x; }

            public override void Begin(Brain b)
            {
                if (b.current != null) target = MathUtil.Clamp(target, b.current.Left, b.current.Right);
                if (Math.Abs(target - b.X) < 0.5) { done = true; return; }
                b.Facing = target > b.X ? 1 : -1;
                b.SetMotion("walk", false);
            }

            public override bool Update(Brain b, double dt)
            {
                if (done) return true;
                double stepLen = b.cfg.WalkSpeed * b.Scale * dt;
                double d = target - b.X;
                if (Math.Abs(d) <= stepLen) { b.X = target; return true; }
                b.X += Math.Sign(d) * stepLen;
                return false;
            }
        }

        sealed class PlayStep : Step
        {
            readonly string motion;
            double seconds;
            readonly string bubbleCategory;
            readonly string name;
            readonly int repeat;
            readonly int faceTo;
            readonly bool forceLoop;
            double t;

            public PlayStep(string motion, double seconds, string bubbleCategory = null, string name = null, int repeat = 1, int faceTo = 0, bool forceLoop = false)
            {
                this.motion = motion;
                this.seconds = seconds;
                this.bubbleCategory = bubbleCategory;
                this.name = name;
                this.repeat = Math.Max(1, repeat);
                this.faceTo = faceTo;
                this.forceLoop = forceLoop;
            }

            public override void Begin(Brain b)
            {
                if (faceTo != 0) b.Facing = faceTo;
                b.SetMotion(motion, true);
                if (seconds <= 0) seconds = Math.Max(0.1, b.anim.OneShotDuration(motion)) * repeat;
                b.ForceLoop = forceLoop || repeat > 1;
                // 동작별 대사 파일이 있으면 그게 우선(SetMotion 에서 이미 말함) — 카테고리 대사는 건너뜀
                if (bubbleCategory != null && b.MotionLineCount(motion) == 0 && b.WantTalk()) b.Say(b.lines.Pick(bubbleCategory, name));
                t = 0;
            }

            public override bool Update(Brain b, double dt)
            {
                t += dt;
                return t >= seconds;
            }
        }

        sealed class JumpStep : Step
        {
            readonly Platform target;
            readonly double landX;
            public JumpStep(Platform target, double landX) { this.target = target; this.landX = landX; }
            public override void Begin(Brain b) { b.BeginPlannedJump(target, landX); }
            public override bool Update(Brain b, double dt) { return true; }
        }

        sealed class CallStep : Step
        {
            readonly Action action;
            public CallStep(Action action) { this.action = action; }
            public override void Begin(Brain b) { action(); }
            public override bool Update(Brain b, double dt) { return true; }
        }

        sealed class SleepStep : Step
        {
            readonly double seconds;
            readonly bool wakeOnActivity;
            double t, nextZ;

            public SleepStep(double seconds, bool wakeOnActivity)
            {
                this.seconds = seconds;
                this.wakeOnActivity = wakeOnActivity;
            }

            public override void Begin(Brain b)
            {
                b.SetMotion("sleep", true);
                t = 0;
                nextZ = 1.5;
                b.Stats.Sleeps++;
            }

            public override bool Update(Brain b, double dt)
            {
                t += dt;
                if (t >= nextZ)
                {
                    b.Say(b.lines.Pick("sleep", null), 2.2);
                    nextZ = t + 8 + b.rng.NextDouble() * 6;
                }
                return t >= seconds || (wakeOnActivity && t > 2 && b.userIdle < 2);
            }
        }
    }
}
