using System;
using System.Collections.Generic;

namespace DesktopPet
{
    /// <summary>말풍선 대사 모음. lines.json 에서 읽어 채운다.</summary>
    public sealed class Lines
    {
        readonly Dictionary<string, List<string>> map =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        readonly Random rng;

        public Lines(int seed)
        {
            rng = new Random(seed);
        }

        public void Clear()
        {
            map.Clear();
        }

        public void Set(string category, IEnumerable<string> items)
        {
            List<string> list = new List<string>();
            foreach (string s in items)
            {
                if (!string.IsNullOrEmpty(s) && s.Trim().Length > 0) list.Add(s);
            }
            map[category] = list;
        }

        public int Count(string category)
        {
            List<string> list;
            return map.TryGetValue(category, out list) ? list.Count : 0;
        }

        /// <summary>카테고리에서 대사를 하나 골라 {name}을 대상 이름으로 바꿔 돌려준다. 없으면 null.</summary>
        public string Pick(string category, string name)
        {
            if (category == null) return null;
            List<string> list;
            if (!map.TryGetValue(category, out list) || list.Count == 0) return null;
            string s = list[rng.Next(list.Count)];
            if (s.IndexOf("{name}", StringComparison.Ordinal) >= 0) s = s.Replace("{name}", ShortName(name));
            return s;
        }

        /// <summary>"Google Chrome - 실행 중인 창 1개" 같은 이름을 "Google Chrome"으로 줄인다.</summary>
        public static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "이거";
            string n = name.Replace("\r", " ").Replace("\n", " ").Trim();
            int dash = n.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0) n = n.Substring(0, dash).Trim();
            if (n.Length > 14) n = n.Substring(0, 13) + "…";
            if (n.Length == 0) n = "이거";
            return n;
        }
    }
}
