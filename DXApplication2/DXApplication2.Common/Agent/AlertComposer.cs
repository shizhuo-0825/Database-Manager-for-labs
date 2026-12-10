using System;
using System.Threading.Tasks;

namespace DXApplication2.Common.Agent
{
    /// <summary>把事件交给一个全新的 agent 实例裁决:它可自行用只读工具查附近数据,再决定报不报、写文案。</summary>
    public static class AlertComposer
    {
        public static async Task<(bool alert, string message)> AdjudicateAsync(string context, string fallback)
        {
            try
            {
                var settings = AgentSettingsStore.Load();
                if (string.IsNullOrWhiteSpace(settings.ApiKey)) return (true, fallback);

                var prompt =
                    "【监控事件裁决】以下是一次 SHG 数据监控触发的事件:\n" + context + "\n\n" +
                    "判断这是'正常的低信号角度/工况'还是'真的出问题'。" +
                    "SHG/PSHG 里某些角度本就接近零、扫描过极小值会很快恢复,属正常;激光/光路故障通常是信号持续塌陷且整帧结构消失。\n" +
                    "你可以(不强制)用工具查附近数据来比对:get_series 看同一扫描相邻角度的信号、find_groups/run_sql 找同材料历史、frame_stats/frame_anomaly 看整帧结构、roi_signal 量信号。\n" +
                    "判断完:不需要报警就只回一个词 SUPPRESS;需要报警就回 ALERT 加一行给实验者的简短中文提醒(现象+可能原因)。" +
                    "不要启动/停止监控,也不要生成文件。";

                // ↓↓↓ 用和 AgentChatWindow 里相同的方式构造 ShgAgent(带全部工具)。构造签名不同就改这两行。
                var agent = new ShgAgent(settings);
                var final = (await agent.AskAsync(prompt, null, null) ?? "").Trim();
                // ↑↑↑ 若你的 AskAsync 返回 void,改成:跑完后取 agent.History 里最后一条 assistant 文本。

                if (final.StartsWith("SUPPRESS", StringComparison.OrdinalIgnoreCase)) return (false, "");
                if (final.StartsWith("ALERT", StringComparison.OrdinalIgnoreCase)) final = final.Substring(5).Trim();
                return (true, string.IsNullOrWhiteSpace(final) ? fallback : final);
            }
            catch { return (true, fallback); }   // AI/网络挂了:宁可误报不漏报
        }
    }
}