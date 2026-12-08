using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DesktopPet
{
    /// <summary>문제가 생기면 실행 폴더의 log.txt 에 기록한다 (같은 오류는 몇 번만).</summary>
    internal static class Log
    {
        static string path;
        static readonly object gate = new object();
        static readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        static int total;

        public static void Init(string dir)
        {
            path = Path.Combine(dir, "log.txt");
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
            }
            catch (Exception) { }
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Error(string where, Exception ex)
        {
            lock (gate)
            {
                int n;
                counts.TryGetValue(where, out n);
                counts[where] = n + 1;
                if (n >= 5) return;
            }
            Write("ERROR", where + ": " + (ex == null ? "(알 수 없음)" : ex.ToString()));
        }

        static void Write(string level, string message)
        {
            if (path == null) return;
            lock (gate)
            {
                if (total++ > 3000) return;
                try
                {
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + message + Environment.NewLine, Encoding.UTF8);
                }
                catch (Exception) { }
            }
        }
    }
}
