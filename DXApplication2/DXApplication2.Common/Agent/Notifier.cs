using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace DXApplication2.Common.Agent
{
    public static class Notifier
    {
        static readonly HttpClient _http = new();

        public static async Task<string> SendAllAsync(MonitorConfig cfg, string subject, string body)
        {
            var log = new List<string>();
            if (!string.IsNullOrWhiteSpace(cfg.WeComWebhookUrl))
                try { await SendWeComAsync(cfg.WeComWebhookUrl, subject + "\n" + body); log.Add("wecom ok"); }
                catch (Exception ex) { log.Add("wecom fail: " + ex.Message); }
            if (!string.IsNullOrWhiteSpace(cfg.SmtpHost) && !string.IsNullOrWhiteSpace(cfg.MailTo))
                try { SendMail(cfg, subject, body); log.Add("mail ok"); }
                catch (Exception ex) { log.Add("mail fail: " + ex.Message); }
            return string.Join("; ", log);
        }

        static async Task SendWeComAsync(string url, string content)
        {
            var payload = new JsonObject { ["msgtype"] = "text", ["text"] = new JsonObject { ["content"] = content } };
            using var c = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
            (await _http.PostAsync(url, c)).EnsureSuccessStatusCode();
        }

        static void SendMail(MonitorConfig cfg, string subject, string body)
        {
            using var msg = new System.Net.Mail.MailMessage(cfg.MailFrom, cfg.MailTo, subject, body)
            { BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8 };
            using var client = new System.Net.Mail.SmtpClient(cfg.SmtpHost, cfg.SmtpPort)
            { EnableSsl = cfg.SmtpUseSsl, Credentials = new System.Net.NetworkCredential(cfg.SmtpUser, cfg.SmtpPassword) };
            client.Send(msg);
        }
    }
}