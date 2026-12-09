using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace DXApplication2.Common.Agent
{
    public record SessionInfo(string Id, string Title, DateTime Updated);

    public static class AgentSessionStore
    {
        private static string Dir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SHGManager", "agent_sessions");
        public static void Delete(string id)
        {
            try { var p = Path.Combine(Dir, id + ".json"); if (File.Exists(p)) File.Delete(p); } catch { }
        }
        public static string NewId() => DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");

        public static void Save(string id, string title, JsonArray messages, JsonArray? images = null)
        {
            Directory.CreateDirectory(Dir);
            var path = Path.Combine(Dir, id + ".json");
            DateTime created = DateTime.Now;
            if (File.Exists(path))
                try { created = JsonNode.Parse(File.ReadAllText(path))?["createdAt"]?.GetValue<DateTime>() ?? created; } catch { }

            var obj = new JsonObject
            {
                ["id"] = id,
                ["title"] = title,
                ["createdAt"] = created,
                ["updatedAt"] = DateTime.Now,
                ["messages"] = messages.DeepClone(),
                ["images"] = (images ?? new JsonArray()).DeepClone()
            };
            File.WriteAllText(path, obj.ToJsonString());
        }

        public static JsonArray LoadImages(string id)
        {
            var path = Path.Combine(Dir, id + ".json");
            if (!File.Exists(path)) return new JsonArray();
            try { return JsonNode.Parse(File.ReadAllText(path))?["images"]?.AsArray()?.DeepClone().AsArray() ?? new JsonArray(); }
            catch { return new JsonArray(); }
        }

        public static List<SessionInfo> List()
        {
            if (!Directory.Exists(Dir)) return new();
            var res = new List<SessionInfo>();
            foreach (var f in Directory.GetFiles(Dir, "*.json"))
            {
                try
                {
                    var o = JsonNode.Parse(File.ReadAllText(f))!.AsObject();
                    res.Add(new SessionInfo(
                        (string)o["id"]!,
                        (string?)o["title"] ?? "(无标题)",
                        o["updatedAt"]?.GetValue<DateTime>() ?? File.GetLastWriteTime(f)));
                }
                catch { }
            }
            return res.OrderByDescending(s => s.Updated).ToList();
        }

        public static JsonArray? Load(string id)
        {
            var path = Path.Combine(Dir, id + ".json");
            if (!File.Exists(path)) return null;
            try { return JsonNode.Parse(File.ReadAllText(path))!["messages"]!.AsArray().DeepClone().AsArray(); }
            catch { return null; }
        }
    }
}