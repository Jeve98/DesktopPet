using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopPet
{
    internal enum AiProvider { OpenAI, Anthropic, Google }

    internal sealed class AiMessage
    {
        public string Role;      // "user" 또는 "assistant"
        public string Content;
        public AiMessage() { }
        public AiMessage(string role, string content) { Role = role; Content = content; }
    }

    internal static class AiProviders
    {
        public static string Key(AiProvider p)
        {
            if (p == AiProvider.Anthropic) return "anthropic";
            if (p == AiProvider.Google) return "google";
            return "openai";
        }

        public static bool TryParse(string s, out AiProvider p)
        {
            p = AiProvider.OpenAI;
            if (string.IsNullOrEmpty(s)) return false;
            s = s.Trim().ToLowerInvariant();
            if (s == "anthropic" || s == "claude") { p = AiProvider.Anthropic; return true; }
            if (s == "google" || s == "gemini") { p = AiProvider.Google; return true; }
            if (s == "openai" || s == "gpt") { p = AiProvider.OpenAI; return true; }
            return false;
        }

        public static string DisplayName(AiProvider p)
        {
            if (p == AiProvider.Anthropic) return "Claude (Anthropic)";
            if (p == AiProvider.Google) return "Gemini (Google)";
            return "GPT (OpenAI)";
        }

        public static string DefaultModel(AiProvider p)
        {
            if (p == AiProvider.Anthropic) return "claude-3-5-haiku-latest";
            if (p == AiProvider.Google) return "gemini-1.5-flash";
            return "gpt-4o-mini";
        }

        public static readonly AiProvider[] All = { AiProvider.OpenAI, AiProvider.Anthropic, AiProvider.Google };
    }

    /// <summary>
    /// AI 설정·키·대화 이력 저장소. 활성 폴더의 ai\ 폴더에 둔다.
    ///   ai\config.json   : 공급자, 페르소나, 공급자별 모델
    ///   ai\keys.json     : 공급자별 API 키 (평문 — 사용자 선택)
    ///   ai\history\&lt;공급자&gt;.json : 대화 이력
    /// 개발자 모드를 껐다 켜도 파일이 남아 있어 그대로 복구된다.
    /// </summary>
    internal sealed class AiStore
    {
        readonly string aiDir;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public AiProvider Provider = AiProvider.OpenAI;
        public string Persona = "";
        readonly Dictionary<string, string> models = new Dictionary<string, string>();
        readonly Dictionary<string, string> keys = new Dictionary<string, string>();

        public AiStore(string activeFolder)
        {
            aiDir = Path.Combine(activeFolder, "ai");
        }

        public string Dir { get { return aiDir; } }
        public string Model { get { return ModelOf(Provider); } set { models[AiProviders.Key(Provider)] = value; } }

        public string ModelOf(AiProvider p)
        {
            string m;
            if (models.TryGetValue(AiProviders.Key(p), out m) && !string.IsNullOrEmpty(m)) return m;
            return AiProviders.DefaultModel(p);
        }
        public void SetModel(AiProvider p, string m) { models[AiProviders.Key(p)] = m; }

        public bool HasKey(AiProvider p)
        {
            string k;
            return keys.TryGetValue(AiProviders.Key(p), out k) && !string.IsNullOrEmpty(k);
        }
        public string GetKey(AiProvider p)
        {
            string k;
            return keys.TryGetValue(AiProviders.Key(p), out k) ? (k ?? "") : "";
        }
        public void SetKey(AiProvider p, string k) { keys[AiProviders.Key(p)] = k ?? ""; }
        public void ClearKey(AiProvider p) { keys.Remove(AiProviders.Key(p)); }

        // ---------- 불러오기 / 저장 ----------

        public void Load()
        {
            try
            {
                string cfg = Path.Combine(aiDir, "config.json");
                if (File.Exists(cfg))
                {
                    Dictionary<string, object> d = Json.Parse(File.ReadAllText(cfg, Encoding.UTF8));
                    AiProvider p;
                    if (AiProviders.TryParse(Json.Str(d, "provider", null), out p)) Provider = p;
                    Persona = Json.Str(d, "persona", "");
                    object mo;
                    if (TryGet(d, "models", out mo))
                    {
                        Dictionary<string, object> mm = mo as Dictionary<string, object>;
                        if (mm != null) foreach (KeyValuePair<string, object> kv in mm) models[kv.Key] = Convert.ToString(kv.Value);
                    }
                }
                string kf = Path.Combine(aiDir, "keys.json");
                if (File.Exists(kf))
                {
                    Dictionary<string, object> d = Json.Parse(File.ReadAllText(kf, Encoding.UTF8));
                    foreach (KeyValuePair<string, object> kv in d) keys[kv.Key] = Convert.ToString(kv.Value);
                }
            }
            catch (Exception ex)
            {
                Log.Error("AI 설정 읽기", ex);
            }
        }

        public void SaveConfig()
        {
            try
            {
                Directory.CreateDirectory(aiDir);
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["provider"] = AiProviders.Key(Provider);
                root["persona"] = Persona ?? "";
                root["models"] = models;
                File.WriteAllText(Path.Combine(aiDir, "config.json"), new JavaScriptSerializer().Serialize(root), Utf8);
            }
            catch (Exception ex) { Log.Error("AI 설정 저장", ex); }
        }

        public void SaveKeys()
        {
            try
            {
                Directory.CreateDirectory(aiDir);
                File.WriteAllText(Path.Combine(aiDir, "keys.json"), new JavaScriptSerializer().Serialize(keys), Utf8);
            }
            catch (Exception ex) { Log.Error("AI 키 저장", ex); }
        }

        // ---------- 대화 이력 (공급자별) ----------

        string HistoryPath(AiProvider p)
        {
            return Path.Combine(Path.Combine(aiDir, "history"), AiProviders.Key(p) + ".json");
        }

        public List<AiMessage> LoadHistory(AiProvider p)
        {
            List<AiMessage> list = new List<AiMessage>();
            try
            {
                string path = HistoryPath(p);
                if (!File.Exists(path)) return list;
                object parsed = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8));
                object[] arr = parsed as object[];
                if (arr == null) return list;
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    string role = d.ContainsKey("role") ? Convert.ToString(d["role"]) : "user";
                    string content = d.ContainsKey("content") ? Convert.ToString(d["content"]) : "";
                    if (!string.IsNullOrEmpty(content)) list.Add(new AiMessage(role, content));
                }
            }
            catch (Exception ex) { Log.Error("AI 이력 읽기", ex); }
            return list;
        }

        public void SaveHistory(AiProvider p, List<AiMessage> messages)
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(aiDir, "history"));
                List<Dictionary<string, string>> list = new List<Dictionary<string, string>>();
                foreach (AiMessage m in messages)
                {
                    Dictionary<string, string> d = new Dictionary<string, string>();
                    d["role"] = m.Role;
                    d["content"] = m.Content;
                    list.Add(d);
                }
                File.WriteAllText(HistoryPath(p), new JavaScriptSerializer().Serialize(list), Utf8);
            }
            catch (Exception ex) { Log.Error("AI 이력 저장", ex); }
        }

        public void ClearHistory(AiProvider p)
        {
            try { string path = HistoryPath(p); if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { Log.Error("AI 이력 삭제", ex); }
        }

        static bool TryGet(Dictionary<string, object> d, string key, out object v)
        {
            v = null;
            if (d == null) return false;
            foreach (KeyValuePair<string, object> kv in d)
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) { v = kv.Value; return true; }
            return false;
        }
    }
}
