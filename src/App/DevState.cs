using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DesktopPet
{
    /// <summary>
    /// 개발자 모드 상태. %APPDATA%\DesktopPet 에 저장해서 프로그램을 껐다 켜도,
    /// 어떤 exe 로 실행해도 유지된다. (최초 배포 exe 에서도 켜고 끌 수 있음)
    /// </summary>
    internal sealed class DevState
    {
        public bool Enabled;
        public string OverrideFolder;   // 사용자가 따로 만든/고른 폴더. null 이면 exe 옆 sprites 사용
        public double SizeScale = 1.0;   // 캐릭터 크기 배율 (0.4 ~ 3.0). 기본 1.0

        public const double MinScale = 0.4, MaxScale = 3.0;

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DesktopPet"); }
        }

        static string FilePath { get { return Path.Combine(Dir, "dev.json"); } }

        public static DevState Load()
        {
            DevState s = new DevState();
            try
            {
                if (File.Exists(FilePath))
                {
                    Dictionary<string, object> d = Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                    s.Enabled = Json.Bool(d, "enabled", false);
                    string f = Json.Str(d, "overrideFolder", null);
                    if (!string.IsNullOrEmpty(f)) s.OverrideFolder = f;
                    s.SizeScale = Json.Num(d, "sizeScale", 1.0, MinScale, MaxScale);
                }
            }
            catch (Exception ex)
            {
                Log.Error("dev.json 읽기", ex);
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n  \"enabled\": ").Append(Enabled ? "true" : "false").Append(",\n  \"overrideFolder\": ");
                sb.Append(OverrideFolder == null ? "null" : "\"" + JsonEscape(OverrideFolder) + "\"");
                sb.Append(",\n  \"sizeScale\": ").Append(SizeScale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append("\n}\n");
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Error("dev.json 저장", ex);
            }
        }

        static string JsonEscape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
