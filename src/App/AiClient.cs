using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopPet
{
    internal sealed class AiException : Exception
    {
        public AiException(string message) : base(message) { }
    }

    internal sealed class AiHttpResult
    {
        public int Status;
        public string Body;
        public string Error;   // 네트워크 자체 실패(응답 없음)일 때
    }

    internal sealed class AiHttpRequest
    {
        public string Url;
        public Dictionary<string, string> Headers = new Dictionary<string, string>();
        public string Body;
    }

    /// <summary>실제 HTTP 전송을 추상화(테스트에서 가짜로 교체 가능).</summary>
    internal interface IAiTransport
    {
        AiHttpResult Post(AiHttpRequest req);
    }

    /// <summary>.NET Framework 기본 기능만으로 HTTPS POST.</summary>
    internal sealed class HttpTransport : IAiTransport
    {
        public int TimeoutMs = 60000;

        public AiHttpResult Post(AiHttpRequest req)
        {
            AiHttpResult r = new AiHttpResult();
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { } // TLS 1.2
                HttpWebRequest w = (HttpWebRequest)WebRequest.Create(req.Url);
                w.Method = "POST";
                w.Timeout = TimeoutMs;
                w.ReadWriteTimeout = TimeoutMs;
                w.ContentType = "application/json";
                w.Accept = "application/json";
                foreach (KeyValuePair<string, string> h in req.Headers)
                {
                    if (string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) { w.ContentType = h.Value; continue; }
                    w.Headers[h.Key] = h.Value;
                }
                byte[] body = Encoding.UTF8.GetBytes(req.Body ?? "");
                w.ContentLength = body.Length;
                using (Stream s = w.GetRequestStream()) s.Write(body, 0, body.Length);
                using (HttpWebResponse resp = (HttpWebResponse)w.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    r.Status = (int)resp.StatusCode;
                    r.Body = sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    try
                    {
                        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            r.Status = (int)resp.StatusCode;
                            r.Body = sr.ReadToEnd();
                        }
                    }
                    catch (Exception) { r.Error = wex.Message; }
                    finally { resp.Close(); }
                }
                else r.Error = wex.Message;
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
            }
            return r;
        }
    }

    /// <summary>공급자별 요청 만들기 / 응답·오류 해석.</summary>
    internal static class AiRequests
    {
        public static AiHttpRequest Build(AiProvider p, string key, string model, string persona, List<AiMessage> messages)
        {
            if (p == AiProvider.Anthropic) return BuildAnthropic(key, model, persona, messages);
            if (p == AiProvider.Google) return BuildGoogle(key, model, persona, messages);
            return BuildOpenAI(key, model, persona, messages);
        }

        public static string ParseReply(AiProvider p, string json)
        {
            object root = Parse(json);
            string text;
            if (p == AiProvider.Anthropic)
            {
                text = Str(Index(Get(root, "content"), 0), "text");
            }
            else if (p == AiProvider.Google)
            {
                object cand = Index(Get(root, "candidates"), 0);
                object parts = Get(Get(cand, "content"), "parts");
                text = Str(Index(parts, 0), "text");
            }
            else
            {
                text = Str(Get(Index(Get(root, "choices"), 0), "message"), "content");
            }
            if (string.IsNullOrEmpty(text)) throw new AiException("응답에서 답변을 찾지 못했어요.");
            return text.Trim();
        }

        public static string ParseError(string json)
        {
            try
            {
                object root = Parse(json);
                object err = Get(root, "error");
                if (err is string) return (string)err;
                string m = Str(err, "message");
                if (!string.IsNullOrEmpty(m)) return m;
                m = Str(root, "message");
                if (!string.IsNullOrEmpty(m)) return m;
            }
            catch (Exception) { }
            return null;
        }

        // ---------- 공급자별 바디 ----------

        static AiHttpRequest BuildOpenAI(string key, string model, string persona, List<AiMessage> messages)
        {
            List<object> msgs = new List<object>();
            if (!string.IsNullOrEmpty(persona)) msgs.Add(Msg("system", persona));
            foreach (AiMessage m in messages) msgs.Add(Msg(m.Role == "assistant" ? "assistant" : "user", m.Content));
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = model;
            body["messages"] = msgs;
            AiHttpRequest r = new AiHttpRequest();
            r.Url = "https://api.openai.com/v1/chat/completions";
            r.Headers["Authorization"] = "Bearer " + key;
            r.Body = Json(body);
            return r;
        }

        static AiHttpRequest BuildAnthropic(string key, string model, string persona, List<AiMessage> messages)
        {
            List<object> msgs = new List<object>();
            foreach (AiMessage m in messages) msgs.Add(Msg(m.Role == "assistant" ? "assistant" : "user", m.Content));
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = model;
            body["max_tokens"] = 1024;
            if (!string.IsNullOrEmpty(persona)) body["system"] = persona;
            body["messages"] = msgs;
            AiHttpRequest r = new AiHttpRequest();
            r.Url = "https://api.anthropic.com/v1/messages";
            r.Headers["x-api-key"] = key;
            r.Headers["anthropic-version"] = "2023-06-01";
            r.Body = Json(body);
            return r;
        }

        static AiHttpRequest BuildGoogle(string key, string model, string persona, List<AiMessage> messages)
        {
            List<object> contents = new List<object>();
            foreach (AiMessage m in messages)
            {
                Dictionary<string, object> c = new Dictionary<string, object>();
                c["role"] = m.Role == "assistant" ? "model" : "user";
                c["parts"] = new List<object> { Part(m.Content) };
                contents.Add(c);
            }
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["contents"] = contents;
            if (!string.IsNullOrEmpty(persona))
            {
                Dictionary<string, object> sys = new Dictionary<string, object>();
                sys["parts"] = new List<object> { Part(persona) };
                body["systemInstruction"] = sys;
            }
            AiHttpRequest r = new AiHttpRequest();
            r.Url = "https://generativelanguage.googleapis.com/v1beta/models/" + Uri.EscapeDataString(model) + ":generateContent?key=" + Uri.EscapeDataString(key);
            r.Body = Json(body);
            return r;
        }

        static Dictionary<string, object> Msg(string role, string content)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["role"] = role; d["content"] = content; return d;
        }
        static Dictionary<string, object> Part(string text)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["text"] = text; return d;
        }

        // ---------- JSON 유틸 ----------

        static string Json(object o) { return new JavaScriptSerializer().Serialize(o); }
        static object Parse(string json) { return new JavaScriptSerializer().DeserializeObject(json); }

        static object Get(object obj, string key)
        {
            Dictionary<string, object> d = obj as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
        static object Index(object arr, int i)
        {
            object[] a = arr as object[];
            return a != null && i >= 0 && i < a.Length ? a[i] : null;
        }
        static string Str(object obj, string key)
        {
            object v = Get(obj, key);
            return v == null ? null : Convert.ToString(v);
        }
    }

    /// <summary>설정+이력을 들고 한 번의 대화를 처리. 네트워크는 호출자가 백그라운드 스레드에서 돌린다.</summary>
    internal sealed class AiService
    {
        readonly AiStore store;
        readonly IAiTransport transport;
        public readonly AiProvider Provider;
        public List<AiMessage> History;

        public AiService(AiStore store, AiProvider provider, IAiTransport transport)
        {
            this.store = store;
            Provider = provider;
            this.transport = transport;
            History = store.LoadHistory(provider);
        }

        public int Count { get { return History.Count; } }

        public void ResetHistory()
        {
            History.Clear();
            store.ClearHistory(Provider);
        }

        /// <summary>사용자 메시지를 보내고 답변 텍스트를 돌려준다. 실패 시 AiException.</summary>
        public string Send(string userText)
        {
            if (!store.HasKey(Provider)) throw new AiException(AiProviders.DisplayName(Provider) + " API 키가 없어요. 먼저 AI 설정에서 키를 넣어 주세요.");
            string key = store.GetKey(Provider);
            string model = store.ModelOf(Provider);
            History.Add(new AiMessage("user", userText));
            AiHttpRequest req = AiRequests.Build(Provider, key, model, store.Persona, History);
            AiHttpResult res = transport.Post(req);
            if (res.Error != null)
            {
                History.RemoveAt(History.Count - 1);
                throw new AiException("네트워크 오류: " + res.Error);
            }
            if (res.Status < 200 || res.Status >= 300)
            {
                History.RemoveAt(History.Count - 1);
                string msg = AiRequests.ParseError(res.Body);
                throw new AiException("(" + res.Status + ") " + (msg ?? "요청이 거부됐어요. 키·모델명을 확인해 주세요."));
            }
            string reply;
            try { reply = AiRequests.ParseReply(Provider, res.Body); }
            catch (Exception ex)
            {
                History.RemoveAt(History.Count - 1);
                throw new AiException(ex.Message);
            }
            History.Add(new AiMessage("assistant", reply));
            store.SaveHistory(Provider, History);
            return reply;
        }
    }
}
