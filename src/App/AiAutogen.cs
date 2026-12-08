using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DesktopPet
{
    /// <summary>
    /// 그림은 있는데 대사(lines.txt)가 비어 있는 동작 폴더를, 폴더 이름(동작)에 맞춰
    /// 페르소나 기반으로 AI가 대사를 생성해 채운다. 이미 대사가 있으면 건너뛴다.
    /// </summary>
    internal static class AiAutogen
    {
        static readonly Dictionary<string, string> Hints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "idle", "가만히 서 있는다" }, { "walk", "걸어서 돌아다닌다" }, { "tilt", "고개를 갸웃한다" },
            { "peek", "바탕화면 아이콘을 들여다본다" }, { "poke", "아이콘을 콕 찔러 본다" }, { "look_up", "위를 올려다본다" },
            { "sit", "앉아서 쉰다" }, { "sleep", "잠을 잔다" }, { "jump", "폴짝 뛰어오른다" }, { "fall", "아래로 떨어진다" },
            { "land", "바닥에 착지한다" }, { "held", "마우스에 집혀 버둥거린다" }, { "react", "깜짝 놀란다" },
        };

        /// <summary>대사가 없는 동작 폴더에 대사를 생성해 넣는다. 생성한 폴더 수를 돌려준다.</summary>
        public static int GenerateMissing(AiStore store, IAiTransport tx, string activeFolder, int perMotion, Action<string> progress, out string error)
        {
            error = null;
            int made = 0;
            if (string.IsNullOrEmpty(activeFolder) || !Directory.Exists(activeFolder)) { error = "폴더가 없어요."; return 0; }
            if (!store.HasKey(store.Provider)) { error = "AI 키가 없어요."; return 0; }
            if (perMotion < 1) perMotion = 6;
            string key = store.GetKey(store.Provider), model = store.ModelOf(store.Provider), persona = store.Persona;

            foreach (string dir in Directory.GetDirectories(activeFolder))
            {
                string motion = Path.GetFileName(dir);
                if (string.Equals(motion, "ai", StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.GetFiles(dir, "*.png").Length == 0) continue;   // 그림이 있는 폴더만
                string lp = Path.Combine(dir, "lines.txt");
                if (File.Exists(lp))
                {
                    try { if (LinesFile.ParseScript(File.ReadAllText(lp, Encoding.UTF8)).Count > 0) continue; }   // 이미 대사가 있으면 건너뜀
                    catch (Exception) { }
                }
                if (progress != null) progress(motion);

                string hint;
                if (!Hints.TryGetValue(motion, out hint)) hint = "'" + motion + "' 동작을 한다";
                List<AiMessage> msgs = new List<AiMessage>();
                msgs.Add(new AiMessage("user", BuildPrompt(hint, persona, perMotion)));
                AiHttpRequest req = AiRequests.Build(store.Provider, key, model, persona, msgs);
                AiHttpResult res = tx.Post(req);
                if (res.Error != null) { error = "네트워크 오류: " + res.Error; return made; }
                if (res.Status < 200 || res.Status >= 300) { error = "(" + res.Status + ") " + (AiRequests.ParseError(res.Body) ?? "요청이 거부됐어요."); return made; }
                string reply;
                try { reply = AiRequests.ParseReply(store.Provider, res.Body); }
                catch (Exception ex) { error = ex.Message; return made; }

                List<string> lines = ParseLines(reply, perMotion);
                if (lines.Count == 0) continue;
                try { WriteLines(lp, lines); made++; }
                catch (Exception ex) { Log.Error("대사 쓰기 " + motion, ex); }
            }
            return made;
        }

        static string BuildPrompt(string hint, string persona, int n)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("너는 컴퓨터 바탕화면 위에 사는 작은 마스코트 캐릭터야. ");
            if (!string.IsNullOrEmpty(persona)) sb.Append("너의 성격과 말투는 시스템 설정(페르소나)을 그대로 따른다. ");
            sb.Append("지금 ").Append(hint).Append(" 상황이야. 이 상황에서 네가 혼잣말로 할 법한 서로 다른 짧은 대사 ").Append(n).Append("개를 만들어줘.\n");
            sb.Append("출력은 '한 줄에 대사 하나'로, 정확히 ").Append(n).Append("줄. 번호·불릿·따옴표·설명·빈 줄 없이 대사만 적어. 각 줄 20자 이내. 페르소나의 말투와 언어를 지켜.\n");
            sb.Append("예시 형식:\n반가워!\n오늘도 힘내자\n또 보네");
            return sb.ToString();
        }

        static List<string> ParseLines(string reply, int max)
        {
            List<string> r = new List<string>();
            if (string.IsNullOrEmpty(reply)) return r;
            // 1차: 줄바꿈 기준으로 분리
            AddPieces(reply.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'), r, max);
            // 모델이 여러 대사를 '한 줄'에 몰아넣은 경우(번호나 구분자)엔 그 한 줄을 다시 쪼갠다
            if (r.Count <= 1 && reply.Trim().Length > 0)
            {
                r.Clear();
                string one = reply.Replace("\r", " ").Replace("\n", " ");
                string[] parts = System.Text.RegularExpressions.Regex.Split(one, @"\s*(?:\d+\s*[.)]\s*|[|/•·\t]+)\s*");
                AddPieces(parts, r, max);
            }
            return r;
        }

        static void AddPieces(string[] parts, List<string> r, int max)
        {
            foreach (string raw in parts)
            {
                string s = raw.Trim();
                s = s.TrimStart('-', '*', '•', '·', ' ', '\t');
                // "1." "2)" 같은 앞 번호 제거
                int cut = 0;
                while (cut < s.Length && cut < 2 && char.IsDigit(s[cut])) cut++;
                if (cut > 0 && cut < s.Length && (s[cut] == '.' || s[cut] == ')')) s = s.Substring(cut + 1).Trim();
                s = s.Trim('"', '\'', '“', '”', '‘', '’', ' ', '\t').Trim();
                if (s.Length == 0) continue;
                if (s.EndsWith(":")) continue;        // "다음과 같아요:" 같은 안내문 제거
                if (s.Length > 40) s = s.Substring(0, 40);
                r.Add(s);
                if (r.Count >= max) break;
            }
        }

        static void WriteLines(string path, List<string> lines)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# AI가 페르소나로 자동 생성한 대사예요. 자유롭게 고치거나 지우세요.\r\n");
            foreach (string s in lines) sb.Append(s).Append("\r\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
