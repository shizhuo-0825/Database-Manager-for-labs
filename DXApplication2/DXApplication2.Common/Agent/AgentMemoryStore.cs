using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace DXApplication2.Common.Agent
{
    public class MemoryItem { public int Id { get; set; } public string Text { get; set; } = ""; public string Created { get; set; } = ""; }

    public static class AgentMemoryStore
    {
        static string File_ => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHGManager", "agent_memory.json");

        public static List<MemoryItem> All()
        {
            try { if (File.Exists(File_)) return JsonSerializer.Deserialize<List<MemoryItem>>(File.ReadAllText(File_)) ?? new(); } catch { }
            return new();
        }
        static void Save(List<MemoryItem> it)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, JsonSerializer.Serialize(it, new JsonSerializerOptions { WriteIndented = true }));
        }

        public static MemoryItem Add(string text)
        {
            var it = All();
            int id = it.Count > 0 ? it.Max(x => x.Id) + 1 : 1;
            var m = new MemoryItem { Id = id, Text = text.Trim(), Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
            it.Add(m); Save(it); return m;
        }
        public static bool Delete(int id) { var it = All(); int n = it.RemoveAll(x => x.Id == id); if (n > 0) Save(it); return n > 0; }

        /// 注入进 system prompt,让模型每次都"记得"。
        public static string AsPromptBlock()
        {
            var it = All(); if (it.Count == 0) return "";
            var sb = new StringBuilder("\n\n## Persistent memory (notes you saved across sessions):\n");
            foreach (var m in it) sb.AppendLine($"- [#{m.Id}] {m.Text}");
            return sb.ToString();
        }
    }
}