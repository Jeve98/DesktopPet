using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopPet
{
    /// <summary>settings.json 내용. 파일이 없으면 기본값으로 새로 만든다.</summary>
    internal sealed class Settings
    {
        public double SpriteHeight = 140;   // 캐릭터 화면 높이 (100% 배율 기준 픽셀)
        public bool AutoAlignSprites = true;   // 크기·위치 자동 보정(캐릭터 내용 기준 정렬)
        public int MaxFramesPerAnim = 60;      // 동작당 최대 프레임(초과 시 고르게 추출). 0=제한 없음
        public double PlaceholderSize = 96;
        public bool SpritesFaceRight = true;
        public bool PixelArt = false;
        public double WalkSpeed = 60;
        public double Gravity = 2400;
        public double MaxHopHeight = 260;
        public double MaxHopDistance = 320;
        public bool ExploreDesktopIcons = true;
        public bool ExploreTaskbar = true;
        public int IconScanSeconds = 8;        // 바탕화면 아이콘 스캔 주기(초). 길수록 explorer 부하↓
        public int TaskbarScanSeconds = 20;    // 작업 표시줄 스캔 주기(초)
        public bool ShowSpeechBubbles = true;
        public string BubbleFont = "Malgun Gothic";
        public double BubbleFontSize = 13;
        public bool HideInFullscreen = true;
        public bool SleepAtNight = true;
        public int NightStartHour = 1;
        public int NightEndHour = 7;
        public double SleepWhenIdleMinutes = 10;
        public double Activity = 1.0;
        public double TalkChance = 0.5;    // 대사를 말할 확률(0~1). 0.5면 발화 기회의 절반만 말함
        public bool AiAutoGenerateLines = true;   // 시작 시 AI로 빈 동작의 대사 자동 생성(개발자 모드 + AI 키 필요)

        public string LoadError;

        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public const string DefaultJson =
@"{
  ""spriteHeight"": 140,
  ""autoAlignSprites"": true,
  ""maxFramesPerAnim"": 60,
  ""placeholderSize"": 96,
  ""spritesFaceRight"": true,
  ""pixelArt"": false,
  ""walkSpeed"": 60,
  ""gravity"": 2400,
  ""maxHopHeight"": 260,
  ""maxHopDistance"": 320,
  ""exploreDesktopIcons"": true,
  ""exploreTaskbar"": true,
  ""iconScanSeconds"": 8,
  ""taskbarScanSeconds"": 20,
  ""showSpeechBubbles"": true,
  ""bubbleFont"": ""Malgun Gothic"",
  ""bubbleFontSize"": 13,
  ""hideInFullscreen"": true,
  ""sleepAtNight"": true,
  ""nightStartHour"": 1,
  ""nightEndHour"": 7,
  ""sleepWhenIdleMinutes"": 10,
  ""activity"": 1.0,
  ""talkChance"": 0.5,
  ""aiAutoGenerateLines"": true
}
";

        /// <summary>
        /// 기본값 → 내장 팩 settings.json → 활성 폴더 settings.json 순으로 겹쳐 읽는다.
        /// (뒤가 우선) bakedJson / activeFolder 는 없으면 null. 파일을 새로 만들지는 않는다.
        /// </summary>
        public static Settings Load(string bakedJson, string activeFolder)
        {
            Settings s = new Settings();   // 필드 초기값이 곧 기본값
            if (!string.IsNullOrEmpty(bakedJson))
            {
                try { Apply(s, Json.Parse(bakedJson)); }
                catch (Exception ex) { Log.Error("내장 settings.json", ex); }
            }
            if (!string.IsNullOrEmpty(activeFolder))
            {
                string path = Path.Combine(activeFolder, "settings.json");
                if (File.Exists(path))
                {
                    try { Apply(s, Json.ReadObject(path)); }
                    catch (Exception ex)
                    {
                        s.LoadError = "settings.json 을 읽지 못해 기본값을 씁니다: " + ex.Message;
                        Log.Error("settings.json", ex);
                    }
                }
            }
            return s;
        }

        static void Apply(Settings s, Dictionary<string, object> d)
        {
            s.SpriteHeight = Json.Num(d, "spriteHeight", s.SpriteHeight, 16, 2000);
            s.AutoAlignSprites = Json.Bool(d, "autoAlignSprites", s.AutoAlignSprites);
            s.MaxFramesPerAnim = (int)Json.Num(d, "maxFramesPerAnim", s.MaxFramesPerAnim, 0, 2000);
            s.PlaceholderSize = Json.Num(d, "placeholderSize", s.PlaceholderSize, 24, 600);
            s.SpritesFaceRight = Json.Bool(d, "spritesFaceRight", s.SpritesFaceRight);
            s.PixelArt = Json.Bool(d, "pixelArt", s.PixelArt);
            s.WalkSpeed = Json.Num(d, "walkSpeed", s.WalkSpeed, 5, 1000);
            s.Gravity = Json.Num(d, "gravity", s.Gravity, 200, 20000);
            s.MaxHopHeight = Json.Num(d, "maxHopHeight", s.MaxHopHeight, 20, 3000);
            s.MaxHopDistance = Json.Num(d, "maxHopDistance", s.MaxHopDistance, 0, 3000);
            s.ExploreDesktopIcons = Json.Bool(d, "exploreDesktopIcons", s.ExploreDesktopIcons);
            s.ExploreTaskbar = Json.Bool(d, "exploreTaskbar", s.ExploreTaskbar);
            s.IconScanSeconds = (int)Json.Num(d, "iconScanSeconds", s.IconScanSeconds, 1, 300);
            s.TaskbarScanSeconds = (int)Json.Num(d, "taskbarScanSeconds", s.TaskbarScanSeconds, 1, 600);
            s.ShowSpeechBubbles = Json.Bool(d, "showSpeechBubbles", s.ShowSpeechBubbles);
            s.BubbleFont = Json.Str(d, "bubbleFont", s.BubbleFont);
            s.BubbleFontSize = Json.Num(d, "bubbleFontSize", s.BubbleFontSize, 6, 72);
            s.HideInFullscreen = Json.Bool(d, "hideInFullscreen", s.HideInFullscreen);
            s.SleepAtNight = Json.Bool(d, "sleepAtNight", s.SleepAtNight);
            s.NightStartHour = (int)Json.Num(d, "nightStartHour", s.NightStartHour, 0, 23);
            s.NightEndHour = (int)Json.Num(d, "nightEndHour", s.NightEndHour, 0, 23);
            s.SleepWhenIdleMinutes = Json.Num(d, "sleepWhenIdleMinutes", s.SleepWhenIdleMinutes, 0, 100000);
            s.Activity = Json.Num(d, "activity", s.Activity, 0.2, 5);
            s.TalkChance = Json.Num(d, "talkChance", s.TalkChance, 0, 1);
            s.AiAutoGenerateLines = Json.Bool(d, "aiAutoGenerateLines", s.AiAutoGenerateLines);
        }

        /// <summary>개발자 모드에서 활성 폴더에 settings.json 이 없으면 기본 내용으로 만든다.</summary>
        public static void EnsureFile(string folder)
        {
            try
            {
                string path = Path.Combine(folder, "settings.json");
                if (!File.Exists(path)) File.WriteAllText(path, DefaultJson, Utf8NoBom);
            }
            catch (Exception ex) { Log.Error("settings.json 만들기", ex); }
        }

        public void ApplyTo(BrainConfig c)
        {
            c.WalkSpeed = WalkSpeed;
            c.Gravity = Gravity;
            c.MaxHopRise = MaxHopHeight;
            c.MaxHopGap = MaxHopDistance;
            c.ExploreIcons = ExploreDesktopIcons;
            c.ExploreTaskbar = ExploreTaskbar;
            c.SleepAtNight = SleepAtNight;
            c.NightStartHour = NightStartHour;
            c.NightEndHour = NightEndHour;
            c.SleepWhenIdleMinutes = SleepWhenIdleMinutes;
            c.Activity = Activity;
            c.TalkChance = TalkChance;
        }
    }

    /// <summary>lines.json (말풍선 대사) 읽기.</summary>
    internal static class LinesFile
    {
        public const string DefaultJson =
@"{
  ""icon"": [""{name}…?"", ""이게 {name}인가…"", ""{name}, 오늘도 여기 있네."", ""톡톡. {name} 맞지?""],
  ""taskbar"": [""{name}…?"", ""{name} 켜져 있구나."", ""이건 뭐 하는 거지?"", ""흐음… {name}.""],
  ""lookUp"": [""…?"", ""저기 뭐가 있네."", ""올라가 볼까?""],
  ""click"": [""!"", ""깜짝이야!"", ""…불렀어?""],
  ""pickup"": [""으앗!"", ""어, 어디 가?"", ""내려 줘~""],
  ""sleep"": [""Zzz…"", ""zZ…""],
  ""wake"": [""…으음."", ""잠깐 졸았네.""],
  ""idle"": [""…"", ""심심하다."", ""흥얼흥얼♪""]
}
";

        /// <summary>기본 대사 → 내장 팩 lines.json → 활성 폴더 lines.json 순으로 겹쳐 읽는다(뒤가 우선, 카테고리 단위).</summary>
        public static string Load(string bakedJson, string activeFolder, Lines lines)
        {
            string error = null;
            lines.Clear();
            Apply(lines, DefaultJson);
            if (!string.IsNullOrEmpty(bakedJson))
            {
                try { Apply(lines, bakedJson); } catch (Exception ex) { Log.Error("내장 lines.json", ex); }
            }
            if (!string.IsNullOrEmpty(activeFolder))
            {
                string path = Path.Combine(activeFolder, "lines.json");
                if (File.Exists(path))
                {
                    try { Apply(lines, File.ReadAllText(path, Encoding.UTF8)); }
                    catch (Exception ex)
                    {
                        error = "lines.json 을 읽지 못해 기본 대사를 씁니다: " + ex.Message;
                        Log.Error("lines.json", ex);
                    }
                }
            }
            return error;
        }

        static void Apply(Lines lines, string json)
        {
            Dictionary<string, object> d = Json.Parse(json);
            foreach (KeyValuePair<string, object> kv in d)
            {
                List<string> items = new List<string>();
                IEnumerable arr = kv.Value as IEnumerable;
                if (kv.Value is string) items.Add((string)kv.Value);
                else if (arr != null)
                {
                    foreach (object o in arr) if (o != null) items.Add(Convert.ToString(o, CultureInfo.InvariantCulture));
                }
                lines.Set(kv.Key, items);
            }
        }

        public static void EnsureFile(string folder)
        {
            try
            {
                string path = Path.Combine(folder, "lines.json");
                if (!File.Exists(path)) File.WriteAllText(path, DefaultJson, new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Error("lines.json 만들기", ex); }
        }

        // ---------- 동작별 대사 파일 (각 동작 폴더의 lines.txt) ----------
        // 카테고리 이름 "motion:<동작>" 으로 Lines 에 넣는다. 그 동작을 할 때 Brain 이 꺼내 쓴다.

        public const string MotionScriptKeyPrefix = "motion:";

        public const string MotionScriptTemplateHead =
"# [{0}] 동작을 할 때 나올 대사를 한 줄에 하나씩 적으세요.\r\n" +
"# - 여러 줄을 적으면 그중 하나가 무작위로 나와요.\r\n" +
"# - 이 파일에 대사가 하나라도 있으면, 이 동작을 할 때 그 대사가 '항상' 나와요\r\n" +
"#   (전체 lines.json 의 무작위 대사 대신 이 파일이 우선합니다).\r\n" +
"# - 대사를 적지 않으면(이 설명만 두면) 이 동작은 이 파일로는 말하지 않아요.\r\n" +
"# - '#' 로 시작하는 줄은 설명이라 무시돼요.\r\n" +
"#\r\n" +
"# 예)\r\n" +
"# 음~ 산책 중!\r\n" +
"# 어디 가 볼까?\r\n" +
"\r\n";

        /// <summary>동작 폴더의 lines.txt(개발자 폴더 우선, 없으면 내장 팩)를 읽어 "motion:&lt;동작&gt;" 카테고리로 채운다.</summary>
        public static void LoadMotionLines(AssetPack baked, string activeFolder, bool devEnabled, Lines lines)
        {
            foreach (string motion in SpriteSet.DiscoverNames(activeFolder, baked, devEnabled))
            {
                List<string> entries = null;
                if (devEnabled && !string.IsNullOrEmpty(activeFolder))
                {
                    string path = Path.Combine(Path.Combine(activeFolder, motion), "lines.txt");
                    if (File.Exists(path))
                    {
                        try { entries = ParseScript(File.ReadAllText(path, Encoding.UTF8)); }
                        catch (Exception ex) { Log.Error(motion + "/lines.txt", ex); }
                    }
                }
                if ((entries == null || entries.Count == 0) && baked != null)
                {
                    string txt;
                    if (baked.MotionLines.TryGetValue(motion, out txt)) entries = ParseScript(txt);
                }
                lines.Set(MotionScriptKeyPrefix + motion, entries ?? new List<string>());
            }
        }

        /// <summary>대사 스크립트 텍스트 파싱: 빈 줄과 '#' 로 시작하는 주석 줄은 버린다.</summary>
        public static List<string> ParseScript(string text)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string s = raw.Trim();
                if (s.Length == 0 || s[0] == '#') continue;
                list.Add(s);
            }
            return list;
        }

        /// <summary>개발자 폴더의 각 동작 폴더에 lines.txt 템플릿(설명만, 데이터 없음)을 만든다.</summary>
        public static void EnsureMotionScripts(string folder)
        {
            foreach (string motion in SpriteSet.ScaffoldMotions)
            {
                try
                {
                    string dir = Path.Combine(folder, motion);
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, "lines.txt");
                    if (!File.Exists(path)) File.WriteAllText(path, string.Format(MotionScriptTemplateHead, motion), new UTF8Encoding(false));
                }
                catch (Exception ex) { Log.Error(motion + "/lines.txt 만들기", ex); }
            }
        }
    }

    /// <summary>JSON 읽기 도우미 (.NET Framework 기본 포함 JavaScriptSerializer 사용).</summary>
    internal static class Json
    {
        public static Dictionary<string, object> Parse(string text)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            Dictionary<string, object> d = js.DeserializeObject(text) as Dictionary<string, object>;
            if (d == null) throw new FormatException("JSON 객체({ ... })가 아닙니다.");
            return d;
        }

        public static Dictionary<string, object> ReadObject(string path)
        {
            return Parse(File.ReadAllText(path, Encoding.UTF8));
        }

        static bool TryGet(Dictionary<string, object> d, string key, out object v)
        {
            v = null;
            if (d == null) return false;
            foreach (KeyValuePair<string, object> kv in d)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) { v = kv.Value; return v != null; }
            }
            return false;
        }

        public static double Num(Dictionary<string, object> d, string key, double def, double min, double max)
        {
            object v;
            if (!TryGet(d, key, out v)) return def;
            try
            {
                double x = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(x)) return def;
                return Math.Max(min, Math.Min(max, x));
            }
            catch (Exception) { return def; }
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (!TryGet(d, key, out v)) return def;
            if (v is bool) return (bool)v;
            string s = Convert.ToString(v, CultureInfo.InvariantCulture).Trim().ToLowerInvariant();
            if (s == "true" || s == "1" || s == "yes") return true;
            if (s == "false" || s == "0" || s == "no") return false;
            return def;
        }

        public static string Str(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (!TryGet(d, key, out v)) return def;
            string s = Convert.ToString(v, CultureInfo.InvariantCulture);
            return string.IsNullOrEmpty(s) ? def : s;
        }
    }
}
