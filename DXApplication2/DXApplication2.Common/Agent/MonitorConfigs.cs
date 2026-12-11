using System;
using System.IO;
using System.Text.Json;

namespace DXApplication2.Common.Agent
{
    public class MonitorConfig
    {
        public string SmtpHost { get; set; } = "";
        public int SmtpPort { get; set; } = 587;
        public bool SmtpUseSsl { get; set; } = true;
        public string SmtpUser { get; set; } = "";
        public string SmtpPassword { get; set; } = "";   // 授权码
        public string MailFrom { get; set; } = "";
        public string MailTo { get; set; } = "";
        public string WeComWebhookUrl { get; set; } = "";
        public int PollSeconds { get; set; } = 60;
        public int NoDataMinutes { get; set; } = 10;       // 测完/停止判定
        public int BaselineFrames { get; set; } = 10;
        public double SpotDropRatio { get; set; } = 0.3;
        public string RoiTag { get; set; } = "SHGImage";
        public string RoiTimestamp { get; set; } = "";   // 空=active/最新
        public int ConsecutiveLowToAlarm { get; set; } = 5; // 连续几帧低才算候选
    }

    public static class MonitorConfigStore
    {
        public static string Path_ => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SHGManager", "monitor_config.json");

        public static MonitorConfig Load()
        {
            try { if (File.Exists(Path_)) return JsonSerializer.Deserialize<MonitorConfig>(File.ReadAllText(Path_)) ?? new(); }
            catch { }
            var def = new MonitorConfig();
            try { Save(def); } catch { }   // 首次缺失则写出模板,方便你编辑
            return def;
        }
        public static void Save(MonitorConfig c)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
            File.WriteAllText(Path_, JsonSerializer.Serialize(c, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}