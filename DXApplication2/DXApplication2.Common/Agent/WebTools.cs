using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace DXApplication2.Common.Agent
{
    public static class WebTools
    {
        static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

        public static async Task<string> LookupAsync(string query)
        {
            try
            {
                var cfg = AgentSettingsStore.Load();
                if (string.IsNullOrWhiteSpace(cfg.ApiKey)) return "web search 不可用:未配置 API key。";

                var body = new JsonObject
                {
                    ["model"] = "deepseek-flash",          // 联网工具要求 deepseek-flash
                    ["max_tokens"] = 1500,
                    ["tools"] = new JsonArray               // 只带联网工具,别放任何自定义工具
                    {
                        new JsonObject { ["type"]="deepseek_web_search", ["name"]="deepseek_web_search" },
                        new JsonObject { ["type"]="deepseek_read_url",   ["name"]="deepseek_read_url" }
                    },
                    ["messages"] = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = query } }
                };

                using var req = new HttpRequestMessage(HttpMethod.Post, cfg.BaseUrl);  // BaseUrl 本身就是完整 /v1/messages 端点,别再拼
                req.Headers.Add("x-api-key", cfg.ApiKey.Trim());
                req.Headers.Add("anthropic-version", "2023-06-01");
                req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

                var resp = await _http.SendAsync(req);
                var raw = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode)
                    return $"web search 失败 HTTP {(int)resp.StatusCode} @ {cfg.BaseUrl}: {raw}";   // ← 把实际 URL 打出来

                var content = JsonNode.Parse(raw)?["content"] as JsonArray;
                if (content == null) return "web search 无返回内容。";

                var sb = new StringBuilder();
                var urls = new List<string>();
                foreach (var block in content.OfType<JsonObject>())
                {
                    if ((string?)block["type"] != "text") continue;     // server_tool_use/web_search_tool_result 块跳过
                    sb.AppendLine((string?)block["text"] ?? "");
                    if (block["citations"] is JsonArray cites)
                        foreach (var c in cites.OfType<JsonObject>())
                        {
                            var u = (string?)c["url"];
                            if (!string.IsNullOrEmpty(u) && !urls.Contains(u!)) urls.Add(u!);
                        }
                }
                if (urls.Count > 0) { sb.AppendLine("\n来源:"); foreach (var u in urls) sb.AppendLine("- " + u); }

                var text = sb.ToString().Trim();
                return string.IsNullOrEmpty(text) ? "web search 未返回文本。" : text;
            }
            catch (Exception ex) { return "web search 异常: " + ex.Message; }
        }
    }
}