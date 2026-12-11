using DXApplication2.Common.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace DXApplication2.Common.Agent
{
    /// Main 启动时注入,让 Common 层 Agent 能触发只有 Main 能做的事。
    public static class AgentHooks
    {
        /// 跑和 "Update" 按钮一样的增量导入+刷新。folder=null 表示默认/全部。返回简短状态。
        public static Func<string?, Task<string>>? UpdateDatabase;
        public static Action<string, List<DataRecord>>? ShowPlot;
        public static Action? RefreshUi;
    }
}