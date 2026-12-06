using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace CrystalUI
{
    internal enum AiState { Off, SignedOut, Connecting, Ready, Failed }

    // How much of the Claude or ChatGPT plan limit is used. Signing in happens on the real site
    // inside a WebView2 window: CrystalUI never sees the password, and the session lives in a
    // temporary profile that is deleted on sign-out and on quit, so nothing is kept.
    internal static class AiUsage
    {
        public static AiState State = AiState.Off;
        public static string Provider;              // "claude" or "chatgpt"
        public static double? Session, Week;        // percent used
        public static DateTime? SessionReset, WeekReset;
        public static string Error;
        public static event Action Changed;

        static DispatcherTimer poll;
        static bool swept;

        public static string Name { get { return Provider == "chatgpt" ? "ChatGPT" : "Claude"; } }
        public static string Site { get { return Provider == "chatgpt" ? "https://chatgpt.com" : "https://claude.ai"; } }

        public static void Apply(Config c)
        {
            if (!swept) { swept = true; AiBrowser.SweepOldProfiles(); }
            string want = c.AiUsage == "claude" || c.AiUsage == "chatgpt" ? c.AiUsage : null;
            if (want == Provider) return;
            End();
            Provider = want;
            State = want == null ? AiState.Off : AiState.SignedOut;
            Raise();
        }

        // CRYSTALUI_DEMO=chips: a sample reading, no sign-in, nothing fetched
        public static void Demo(double used, DateTime reset)
        {
            if (Provider == null) Provider = "claude";
            State = AiState.Ready;
            Session = used;
            SessionReset = reset;
            Week = 18;
            Raise();
        }

        public static void SignIn()
        {
            if (Provider == null) return;
            if (State != AiState.Ready) { State = AiState.Connecting; Error = null; Raise(); }
            AiBrowser.Open(Provider);
        }

        public static void Refresh() { if (State == AiState.Ready) AiBrowser.Probe(); }

        public static void SignOut()
        {
            End();
            if (Provider != null) State = AiState.SignedOut;
            Raise();
        }

        public static void Stop() { End(); }

        static void End()
        {
            if (poll != null) poll.Stop();
            AiBrowser.End();
            Session = Week = null;
            SessionReset = WeekReset = null;
        }

        // the sign-in window was closed before signing in
        internal static void Abandoned()
        {
            if (State == AiState.Ready) return;
            End();
            State = Provider == null ? AiState.Off : AiState.SignedOut;
            Raise();
        }

        internal static void Fail(string why)
        {
            End();
            State = AiState.Failed;
            Error = why;
            Raise();
        }

        // what the page script posted back
        internal static void Result(string json)
        {
            Dictionary<string, object> d;
            try { d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json); }
            catch { return; }
            if (d == null) return;
            object ok;
            if (d.TryGetValue("ok", out ok) && ok is bool && (bool)ok)
            {
                Session = Num(d, "session");
                Week = Num(d, "week");
                SessionReset = When(d, "sessionReset");
                WeekReset = When(d, "weekReset");
                Error = null;
                bool first = State != AiState.Ready;
                State = AiState.Ready;
                AiBrowser.HideWindow();
                if (poll == null)
                {
                    poll = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
                    poll.Tick += (s, e) => AiBrowser.Probe();
                }
                if (first) poll.Start();
                Raise();
                return;
            }
            int code = (int)(Num(d, "code") ?? 0);
            if (State == AiState.Ready && (code == 401 || code == 403))
            {
                // the site ended the session
                SignOut();
            }
            // otherwise the person is still signing in, or a refresh failed: keep what we have
        }

        static double? Num(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return null;
            try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
        }

        static DateTime? When(Dictionary<string, object> d, string key)
        {
            var ms = Num(d, key);
            if (ms == null || ms <= 0) return null;
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms.Value).ToLocalTime();
        }

        static void Raise() { if (Changed != null) Changed(); }

        // The site's own icon, fetched from the site and kept in %LOCALAPPDATA%\CrystalUI\icons.
        // Nothing ships in the repo; ChatGPT's icon path changes, so it's read from the page.
        public static void LoadIcon(string provider, Action<ImageSource> done)
        {
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                byte[] bytes = null;
                try
                {
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrystalUI", "icons");
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, provider + ".png");
                    bool fresh = File.Exists(file) && (DateTime.Now - File.GetLastWriteTime(file)).TotalDays < 14;
                    if (!fresh)
                    {
                        try
                        {
                            var got = Download(provider);
                            if (IsPng(got)) File.WriteAllBytes(file, got);
                        }
                        catch (Exception ex) { Log.Write("ai icon: " + ex.Message); }
                    }
                    if (File.Exists(file)) bytes = File.ReadAllBytes(file);
                }
                catch (Exception ex) { Log.Write("ai icon: " + ex.Message); }
                if (!IsPng(bytes)) return;
                ui.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        var img = new System.Windows.Media.Imaging.BitmapImage();
                        img.BeginInit();
                        img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        img.DecodePixelWidth = 64;
                        img.StreamSource = new MemoryStream(bytes);
                        img.EndInit();
                        img.Freeze();
                        done(img);
                    }
                    catch { }
                }));
            });
        }

        static byte[] Download(string provider)
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            using (var web = new System.Net.WebClient())
            {
                web.Headers[System.Net.HttpRequestHeader.UserAgent] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";
                if (provider != "chatgpt") return web.DownloadData("https://claude.ai/apple-touch-icon.png");
                var html = web.DownloadString("https://chatgpt.com/");
                var m = System.Text.RegularExpressions.Regex.Match(html, "<link[^>]*rel=\"apple-touch-icon\"[^>]*href=\"([^\"]+)\"");
                if (!m.Success) m = System.Text.RegularExpressions.Regex.Match(html, "<link[^>]*rel=\"icon\"[^>]*href=\"([^\"]+\\.png)\"");
                if (!m.Success) return null;
                var url = new Uri(new Uri("https://chatgpt.com/"), System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
                if (url.Scheme != "https") return null;
                web.Headers[System.Net.HttpRequestHeader.UserAgent] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";
                return web.DownloadData(url);
            }
        }

        static bool IsPng(byte[] b)
        {
            return b != null && b.Length > 8 && b.Length < 2 * 1024 * 1024 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
        }

        // "até 17:40" today, "qui 09:00" another day
        public static string ResetText(DateTime? at)
        {
            if (at == null) return null;
            var t = at.Value;
            var c = Lang.Culture;
            if (t.Date == DateTime.Today) return t.ToString("t", c);
            return t.ToString("ddd", c).Replace(".", "") + " " + t.ToString("t", c);
        }
    }

    // The WebView2 SDK travels inside CrystalUI.exe; this hands it to .NET and Windows on first use.
    internal static class Embedded
    {
        public static void Hook()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, a) =>
            {
                if (!a.Name.StartsWith("Microsoft.Web.WebView2.Core,", StringComparison.Ordinal)) return null;
                var bytes = Bytes("WebView2.Core.dll");
                return bytes == null ? null : Assembly.Load(bytes);
            };
        }

        static byte[] Bytes(string name)
        {
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (st == null) return null;
                using (var ms = new MemoryStream()) { st.CopyTo(ms); return ms.ToArray(); }
            }
        }

        public static string LoaderFolder()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrystalUI");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "WebView2Loader.dll");
            var bytes = Bytes("WebView2Loader.dll");
            try
            {
                if (bytes != null && (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)) File.WriteAllBytes(path, bytes);
            }
            catch (IOException) { } // in use by another copy: that one is the same file
            return dir;
        }
    }

    internal class AiBrowser : Window
    {
        const string Prefix = "CrystalUI-web-";

        // Runs inside the site, with its own cookies; only numbers come back out.
        const string ClaudeProbe = @"(async()=>{const post=o=>window.chrome.webview.postMessage(JSON.stringify(o));try{
let r=await fetch('/api/organizations',{credentials:'include'});if(!r.ok)return post({ok:false,code:r.status});
const orgs=await r.json();if(!orgs||!orgs.length)return post({ok:false,code:404});
const org=(orgs.find(o=>(o.capabilities||[]).indexOf('chat')>=0)||orgs[0]).uuid;
r=await fetch('/api/organizations/'+org+'/usage',{credentials:'include'});if(!r.ok)return post({ok:false,code:r.status});
const d=await r.json(),f=d.five_hour||{},w=d.seven_day||{};
post({ok:true,session:f.utilization,sessionReset:f.resets_at?Date.parse(f.resets_at):null,week:w.utilization,weekReset:w.resets_at?Date.parse(w.resets_at):null});
}catch(e){post({ok:false,code:0})}})();";

        const string ChatGptProbe = @"(async()=>{const post=o=>window.chrome.webview.postMessage(JSON.stringify(o));try{
let r=await fetch('/api/auth/session',{credentials:'include'});const s=r.ok?await r.json():{};if(!s||!s.accessToken)return post({ok:false,code:401});
r=await fetch('/backend-api/wham/usage',{headers:{Authorization:'Bearer '+s.accessToken}});
if(!r.ok)return post({ok:true,session:null,week:null});
const d=await r.json(),l=d.rate_limit||{},p=l.primary_window||{},q=l.secondary_window||{};
const at=x=>x.reset_at?x.reset_at*1000:(x.reset_after_seconds!=null?Date.now()+x.reset_after_seconds*1000:null);
post({ok:true,session:p.used_percent,sessionReset:at(p),week:q.used_percent,weekReset:at(q)});
}catch(e){post({ok:false,code:0})}})();";

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);

        static AiBrowser current;

        readonly string provider;
        readonly DispatcherTimer settle;
        CoreWebView2Controller ctl;
        string folder;
        bool ending;

        string Home { get { return provider == "chatgpt" ? "https://chatgpt.com/" : "https://claude.ai/new"; } }
        string Origin { get { return provider == "chatgpt" ? "https://chatgpt.com" : "https://claude.ai"; } }

        public static void Open(string provider)
        {
            if (current != null && current.provider != provider) End();
            if (current == null)
            {
                current = new AiBrowser(provider);
                current.Start();
            }
            if (AiUsage.State == AiState.Ready) return; // already in: no window needed
            current.Show();
            current.Activate();
        }

        public static void Probe() { if (current != null) current.RunProbe(); }

        public static void HideWindow() { if (current != null && current.IsVisible) current.Hide(); }

        public static void End()
        {
            var c = current;
            current = null;
            if (c == null) return;
            c.ending = true;
            c.Dispose2();
            c.Close();
        }

        // profiles left behind by a crash or a power cut
        public static void SweepOldProfiles()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    foreach (var d in Directory.GetDirectories(Path.GetTempPath(), Prefix + "*"))
                        try { Directory.Delete(d, true); } catch { }
                }
                catch { }
            });
        }

        AiBrowser(string provider)
        {
            this.provider = provider;
            Title = Lang.T("Entrar no ", "Sign in to ") + AiUsage.Name + " · CrystalUI";
            Width = 480;
            Height = 720;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.Solid(Tokens.BgBase);
            ShowInTaskbar = true;
            Content = new TextBlock
            {
                Text = Lang.T("Abrindo…", "Opening…"),
                Foreground = Theme.Muted,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            settle.Tick += (s, e) => { settle.Stop(); RunProbe(); };
            SizeChanged += (s, e) => Fit();
            IsVisibleChanged += (s, e) => { if (ctl != null) try { ctl.IsVisible = IsVisible; } catch { } };
        }

        async void Start()
        {
            try
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(Embedded.LoaderFolder());
                folder = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N").Substring(0, 10));
                var env = await CoreWebView2Environment.CreateAsync(null, folder, null);
                var h = new WindowInteropHelper(this).EnsureHandle();
                var c = await env.CreateCoreWebView2ControllerAsync(h);
                if (ending) { try { c.Close(); } catch { } Wipe(folder); return; }
                ctl = c;
                ctl.IsVisible = IsVisible;
                Fit();
                var wv = ctl.CoreWebView2;
                wv.Settings.AreDevToolsEnabled = false;
                wv.Settings.IsStatusBarEnabled = false;
                wv.Settings.IsPasswordAutosaveEnabled = false;
                wv.Settings.IsGeneralAutofillEnabled = false;
                wv.WebMessageReceived += OnMessage;
                wv.NavigationCompleted += (s, e) => { if (e.IsSuccess) Later(); };
                wv.HistoryChanged += (s, e) => Later();
                wv.Navigate(Home);
            }
            catch (Exception ex)
            {
                Log.Write("ai: " + ex.Message);
                bool noRuntime = ex is WebView2RuntimeNotFoundException;
                _ = Dispatcher.BeginInvoke(new Action(() => AiUsage.Fail(noRuntime
                    ? Lang.T("Falta o WebView2 Runtime da Microsoft", "Microsoft WebView2 Runtime is missing")
                    : Lang.T("Não deu para abrir o login", "Couldn't open the sign-in"))));
            }
        }

        void Later()
        {
            settle.Stop();
            settle.Start();
        }

        void RunProbe()
        {
            if (ctl == null || ending) return;
            try { var _ = ctl.CoreWebView2.ExecuteScriptAsync(provider == "chatgpt" ? ChatGptProbe : ClaudeProbe); }
            catch (Exception ex) { Log.Write("ai probe: " + ex.Message); }
        }

        void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (e.Source == null || !(e.Source == Origin || e.Source.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase))) return;
            string json;
            try { json = e.TryGetWebMessageAsString(); } catch { return; }
            AiUsage.Result(json);
        }

        void Fit()
        {
            if (ctl == null) return;
            var h = new WindowInteropHelper(this).Handle;
            RECT r;
            if (h == IntPtr.Zero || !GetClientRect(h, out r)) return;
            try { ctl.Bounds = new System.Drawing.Rectangle(0, 0, r.Right - r.Left, r.Bottom - r.Top); } catch { }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (ending) return;
            // closing the window keeps a signed-in session alive in the background
            e.Cancel = true;
            if (AiUsage.State == AiState.Ready) Hide();
            else Dispatcher.BeginInvoke(new Action(AiUsage.Abandoned));
        }

        void Dispose2()
        {
            settle.Stop();
            var c = ctl;
            ctl = null;
            if (c != null) try { c.Close(); } catch { }
            if (folder != null) Wipe(folder);
        }

        // the browser processes let go of the profile a moment after closing
        static void Wipe(string dir)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                for (int i = 0; i < 20 && Directory.Exists(dir); i++)
                {
                    try { Directory.Delete(dir, true); } catch { Thread.Sleep(500); }
                }
            });
        }
    }
}
