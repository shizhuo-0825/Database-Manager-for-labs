using System;
using System.IO;
using System.Text.Json.Nodes;

namespace DXApplication2.Common.Agent
{
    public static class AgentSettingsStore
    {
        private static string Dir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHGManager");
        private static string File_ => Path.Combine(Dir, "agent_config.json");
        public static AgentConfig Load()
        {
            var c = new AgentConfig();   // 默认值(含你硬编码的 key/model/url)作兜底
            try
            {
                if (File.Exists(File_))
                {

                    var o = JsonNode.Parse(File.ReadAllText(File_))!.AsObject();
                    if ((string?)o["ApiKey"] is { Length: > 0 } k) c.ApiKey = k;
                    if ((string?)o["Model"] is { Length: > 0 } m) c.Model = m;
                    if ((string?)o["BaseUrl"] is { Length: > 0 } b) c.BaseUrl = b;
                    if (o["DepthPreset"] is JsonValue dv && dv.TryGetValue<int>(out var dp)) c.DepthPreset = dp;
                }
            }
            catch { }
            return c;
        }

        public static void Save(AgentConfig c)
        {
            Directory.CreateDirectory(Dir);
            var o = new JsonObject { ["ApiKey"] = c.ApiKey, ["Model"] = c.Model, ["BaseUrl"] = c.BaseUrl, ["DepthPreset"] = c.DepthPreset };
            File.WriteAllText(File_, o.ToJsonString());
        }
    }
}