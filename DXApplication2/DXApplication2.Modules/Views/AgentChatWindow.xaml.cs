using DXApplication2.Common.Agent;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace DXApplication2.Modules.Views
{
    public partial class AgentChatWindow : Window
    {
        private ShgAgent _agent = new(AgentSettingsStore.Load());
        private string _sessionId = AgentSessionStore.NewId();
        private bool _webReady;
        private readonly Queue<string> _pending = new();   // 排队的 JS 调用
        private bool _loadingList;
        private JsonArray _images = new();      // 每轮一个子数组
        private JsonArray? _curTurn;
        private const string Shell = @"<!doctype html><html><head><meta charset='utf-8'>
<link rel='stylesheet' href='https://cdnjs.cloudflare.com/ajax/libs/KaTeX/0.16.9/katex.min.css'>
<script src='https://cdnjs.cloudflare.com/ajax/libs/marked/12.0.0/marked.min.js'></script>
<script src='https://cdnjs.cloudflare.com/ajax/libs/KaTeX/0.16.9/katex.min.js'></script>
<script src='https://cdnjs.cloudflare.com/ajax/libs/KaTeX/0.16.9/contrib/auto-render.min.js'></script>
<style>
body{font-family:'Segoe UI',sans-serif;font-size:14px;margin:12px;color:#222;background:#fff}
.row{display:flex;margin:10px 0}
.row.user{justify-content:flex-end}.row.assistant{justify-content:flex-start}
.bubble{max-width:82%;padding:8px 12px;border-radius:12px;line-height:1.55}
.bubble.u{background:#0b57d0;color:#fff;border-bottom-right-radius:3px}
.bubble.a{background:#f1f3f4;color:#202124;border-bottom-left-radius:3px}
.bubble.u a{color:#cfe0ff}
details.think{margin-bottom:6px}
details.think>summary{cursor:pointer;color:#8a8a8a;font-size:12px;user-select:none;list-style:none}
.thinklog{margin-top:4px;border-left:2px solid #ddd;padding-left:8px}
.tline{white-space:pre-wrap;color:#9a9a9a;margin:2px 0;font-family:Consolas,monospace;font-size:11px}
.bubble p:first-child{margin-top:0}.bubble p:last-child{margin-bottom:0}
table{border-collapse:collapse;margin:8px 0}th,td{border:1px solid #ccc;padding:4px 8px}
code{background:rgba(0,0,0,.06);padding:1px 4px;border-radius:3px}
pre{background:#f0f0f0;padding:8px;overflow:auto;border-radius:4px}
img{max-width:100%}
</style></head><body><div id='log'></div>
<script>
var log=document.getElementById('log'),_cur=null;
function scroll(){window.scrollTo(0,document.body.scrollHeight);}
function math(el){try{renderMathInElement(el,{delimiters:[{left:'$$',right:'$$',display:true},{left:'$',right:'$',display:false}]});}catch(e){}}
function addUser(md){var d=document.createElement('div');d.className='row user';
 var b=document.createElement('div');b.className='bubble u';b.innerHTML=marked.parse(md||'');
 d.appendChild(b);log.appendChild(d);math(b);scroll();}
function addAssistant(md){var d=document.createElement('div');d.className='row assistant';
 var b=document.createElement('div');b.className='bubble a';b.innerHTML=marked.parse(md||'');
 d.appendChild(b);log.appendChild(d);math(b);scroll();}
function beginAssistant(){
 var d=document.createElement('div');d.className='row assistant';
 var b=document.createElement('div');b.className='bubble a';
 var det=document.createElement('details');det.className='think';det.open=true;
 var sum=document.createElement('summary');sum.textContent='思考过程…';
 var tl=document.createElement('div');tl.className='thinklog';
 det.appendChild(sum);det.appendChild(tl);
 var ans=document.createElement('div');ans.className='answer';
 b.appendChild(det);b.appendChild(ans);d.appendChild(b);
 log.appendChild(d);_cur=d;scroll();
}
function appendThinking(t){if(!_cur)return;var p=document.createElement('div');p.className='tline';p.textContent=t;_cur.querySelector('.thinklog').appendChild(p);scroll();}
function endAssistant(md){if(!_cur)return;var a=_cur.querySelector('.answer');a.innerHTML=marked.parse(md||'');math(a);
 var s=_cur.querySelector('details.think');s.open=false;s.querySelector('summary').textContent='思考过程';_cur=null;scroll();}
function clearLog(){log.innerHTML='';_cur=null;}
function addImage(b64){if(!_cur)return;var im=document.createElement('img');
 im.src='data:image/png;base64,'+b64;_cur.querySelector('.bubble').appendChild(im);scroll();}
function addImageLast(b64){var r=document.querySelectorAll('.row.assistant .bubble');if(!r.length)return;
 var im=document.createElement('img');im.src='data:image/png;base64,'+b64;r[r.length-1].appendChild(im);scroll();}
</script></body></html>";

        public AgentChatWindow()
        {
            InitializeComponent();
            _ = InitAsync();
        }

        private async Task InitAsync()
        {
            try
            {
                var udf = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SHGManager", "webview2");
                Directory.CreateDirectory(udf);

                var env = await CoreWebView2Environment.CreateAsync(null, udf, null);  // ← 新增
                await Web.EnsureCoreWebView2Async(env);                                // ← 原来是无参,改成传 env
            }
            catch (Exception ex)
            {
                MessageBox.Show("WebView2 Failed to initialized\n" + ex, "Agent");
                RefreshSessions();   // WebView 挂了也让 session 列表能用
                return;
            }

            Web.NavigationCompleted += async (_, __) =>
            {
                _webReady = true;
                while (_pending.Count > 0) await Web.ExecuteScriptAsync(_pending.Dequeue());
            };
            Web.NavigateToString(Shell);
            RefreshSessions();
        
        }

        private Task Js(string call)
        {
            if (!_webReady) { _pending.Enqueue(call); return Task.CompletedTask; }
            return Web.ExecuteScriptAsync(call);
        }

        private async void SendClick(object sender, RoutedEventArgs e) => await SendAsync();

        private async void InputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            { e.Handled = true; await SendAsync(); }
        }
        private async System.Threading.Tasks.Task InitWebViewAsync()
        {
            try
            {
                var udf = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SHGManager", "webview2");
                Directory.CreateDirectory(udf);

                var env = await CoreWebView2Environment.CreateAsync(
                    browserExecutableFolder: null, userDataFolder: udf, options: null);
                await Web.EnsureCoreWebView2Async(env);      // 注意:把 env 传进去

                Web.NavigateToString(Shell);                 // Shell 是你现有的那个 HTML 常量
            }
            catch (Exception ex)
            {
                MessageBox.Show("WebView2 初始化失败:\n" + ex, "Agent");
            }
        }
        private async Task SendAsync()
        {
            var q = Input.Text.Trim();
            if (q.Length == 0) return;
            Input.Clear();
            SendBtn.IsEnabled = false;
            Status.Text = "Analyzing…";

            await Js($"addUser({JsonSerializer.Serialize(q)})");
            await Js("beginAssistant()");
            try
            {
                _curTurn = new JsonArray();
                _images.Add(_curTurn);

                Action<string> trace = s => Dispatcher.Invoke(() =>
                    _ = Js($"appendThinking({JsonSerializer.Serialize(s)})"));
                Action<string> onImage = b64 => Dispatcher.Invoke(() =>
                {
                    _curTurn!.Add(b64);                 // 记录进本轮
                    _ = Js($"addImage({JsonSerializer.Serialize(b64)})");
                });

                var ans = await _agent.AskAsync(q, trace, onImage);
                await Js($"endAssistant({JsonSerializer.Serialize(ans)})");
                AgentSessionStore.Save(_sessionId, Title(q), _agent.History, _images);   // ← 带上 images
                RefreshSessions();
            }
            catch (Exception ex)
            {
                await Js($"endAssistant({JsonSerializer.Serialize("**[错误]** " + ex.Message)})");
            }
            finally { SendBtn.IsEnabled = true; Status.Text = ""; Input.Focus(); }
        }

        private void NewClick(object sender, RoutedEventArgs e)
        {
            _images = new JsonArray();
            _curTurn = null;
            _agent = new ShgAgent(AgentSettingsStore.Load());
            _sessionId = AgentSessionStore.NewId();
            _ = Js("clearLog()");
            Sessions.SelectedItem = null;
        }

        private void SettingsClick(object sender, RoutedEventArgs e)
        {
            var w = new AgentSettingsWindow { Owner = this };
            if (w.ShowDialog() == true)
            {
                var hist = _agent.History.DeepClone().AsArray();   // 换配置但保留当前对话
                _agent = new ShgAgent(AgentSettingsStore.Load());
                _agent.LoadHistory(hist);
            }
        }

        private void SessionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_loadingList) return;
            if (Sessions.SelectedItem is not SessionInfo s) return;
            var msgs = AgentSessionStore.Load(s.Id);
            if (msgs == null) return;
            _agent = new ShgAgent(AgentSettingsStore.Load());
            _agent.LoadHistory(msgs);
            _sessionId = s.Id;
            _images = AgentSessionStore.LoadImages(s.Id);   // ← 取回图
            _ = Rerender(msgs);
        }

        private async Task Rerender(JsonArray msgs)
        {
            await Js("clearLog()");
            int ai = 0;  // 第几个 assistant 回答
            foreach (var m in msgs)
            {
                var d = Display(m);
                if (d is not { } x) continue;
                if (x.role == "user")
                {
                    await Js($"addUser({JsonSerializer.Serialize(x.text)})");
                }
                else
                {
                    await Js($"addAssistant({JsonSerializer.Serialize(x.text)})");
                    if (ai < _images.Count && _images[ai] is JsonArray imgs)
                        foreach (var b in imgs)
                            await Js($"addImageLast({JsonSerializer.Serialize((string?)b)})");
                    ai++;
                }
            }
        }
        private void DeleteClick(object sender, RoutedEventArgs e)
        {
            AgentSessionStore.Delete(_sessionId);
            _agent = new ShgAgent(AgentSettingsStore.Load());
            _sessionId = AgentSessionStore.NewId();
            _images = new JsonArray();
            _curTurn = null;
            _ = Js("clearLog()");
            Sessions.SelectedItem = null;
            RefreshSessions();
        }
        private void RefreshSessions()
        {
            _loadingList = true;
            Sessions.ItemsSource = AgentSessionStore.List();
            _loadingList = false;
        }

        private static (string role, string text)? Display(JsonNode? msg)
        {
            var o = msg?.AsObject(); if (o == null) return null;
            var role = (string?)o["role"];
            var content = o["content"];
            if (role == "user")
                return content is JsonValue ? ("user", content.GetValue<string>()) : null;
            if (role == "assistant" && content is JsonArray arr)
            {
                var sb = new StringBuilder();
                foreach (var b in arr) if ((string?)b!["type"] == "text") sb.Append((string?)b["text"]);
                var t = sb.ToString();
                return string.IsNullOrWhiteSpace(t) ? null : ("assistant", t);
            }
            return null;
        }

        private static string Title(string q) => q.Length <= 24 ? q : q[..24] + "…";
    }
}