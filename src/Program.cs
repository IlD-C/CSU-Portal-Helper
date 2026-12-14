using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CsuAssist
{
    internal class Program : ApplicationContext
    {
        readonly MainPanel ui=new MainPanel();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer { Interval=10000 };
        Watch watch=new Watch();
        bool busy,closed,exitRequested,campusOnly,monitorOnly,hideOnClose,quiet,submitting;
        int generation,confirmCount=2,confirmDelay=2,cooldown=30;
        string lastLog,latestStatus;
        CancellationTokenSource confirmation;
        void InvalidateChecks()
        {
            generation++;
            if(confirmation!=null)confirmation.Cancel();
        }
        int? pending;
        RegisteredWaitHandle receiver;
        DateTime displayUntil;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,
                @"Local\CsuPortalHelper_Single_v1",out first))
            {
                if(!first) { signal.Set(); return; }
                bool background=Array.IndexOf(args,"--tray")>=0;
                if(background && !File.Exists(LocalData.FileName)) return;
                using(var context=new Program(background,signal)) Application.Run(context);
            }
        }
        Program(bool background,EventWaitHandle signal)
        {
            if(!background) MainForm=ui;
            var embedded=typeof(Program).Assembly.GetManifestResourceStream("app.ico");
            if(embedded!=null) using(embedded)
                using(var icon=new Icon(embedded,16,16)) tray.Icon=(Icon)icon.Clone();
            if(tray.Icon==null) tray.Icon=ui.Icon;
            tray.Text="校园网助手";
            tray.DoubleClick+=(s,e)=>Open();
            tray.ContextMenuStrip=new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("打开设置",null,(s,e)=>Open());
            tray.ContextMenuStrip.Items.Add("打开认证页",null,(s,e)=>OpenPortal());
            tray.ContextMenuStrip.Items.Add("运行记录",null,(s,e)=>History());
            tray.ContextMenuStrip.Items.Add("暂停监测",null,(s,e)=>Pause());
            tray.ContextMenuStrip.Items.Add("退出",null,(s,e)=>{exitRequested=true;ui.Close();});
            tray.Visible=true;
            ui.EnableButton.Click+=(s,e)=>Enable();
            ui.PauseButton.Click+=(s,e)=>Pause();
            ui.ClearButton.Click+=(s,e)=>Clear();
            ui.CheckButton.Click+=(s,e)=>Inspect(false);
            ui.PortalButton.Click+=(s,e)=>OpenPortal();
            ui.TrayButton.Click+=(s,e)=>Hide();
            ui.HistoryButton.Click+=(s,e)=>History();
            ui.TestFirst.Click+=(s,e)=>TestSite(true);
            ui.TestSecond.Click+=(s,e)=>TestSite(false);
            ui.ResetSites.Click+=(s,e)=>{ResetSites(); Notice("已还原默认网址与检测时间，保存后生效。");};
            ui.ResetPolicy.Click+=(s,e)=>{ResetPolicy(); Notice("已还原默认登录策略，保存后生效。");};
            ui.FormClosing+=(s,e)=>{
                if(hideOnClose && !exitRequested && e.CloseReason==CloseReason.UserClosing)
                { e.Cancel=true;Hide();return; }
                closed=true;InvalidateChecks();timer.Stop();
            };
            ui.FormClosed+=(s,e)=>{
                if(receiver!=null)receiver.Unregister(null);
                timer.Dispose();tray.Visible=false;tray.Dispose();
                if(background)ExitThread();
            };
            timer.Tick+=(s,e)=>Inspect(true);
            ui.Startup.Checked=File.Exists(LocalData.Link);
            ResetSites();ResetPolicy();
            try
            {
                var config=LocalData.Load(LocalData.FileName);
                config.Defaults();
                ui.Account.Text=config.Account??"";
                ui.Carrier.SelectedItem=config.Carrier;
                ui.MonitorMode.Checked=config.MonitorOnly;
                ui.LoginMode.Checked=!config.MonitorOnly;
                ui.IntervalSeconds=config.IntervalSeconds;
                ui.Primary.Text=config.PrimarySite;ui.Secondary.Text=config.SecondarySite;
                ui.TimeoutSeconds.Value=config.TimeoutSeconds;
                ui.ConfirmCount.Value=config.ConfirmCount;ui.ConfirmDelay.Value=config.ConfirmDelay;
                ui.Cooldown.Value=config.Cooldown;
                ui.HideOnClose.Checked=config.HideOnClose;ui.Notify.Checked=!config.QuietMode;
                Apply(config);
                bool canStart=monitorOnly || (!String.IsNullOrEmpty(config.Password) &&
                    ui.Account.TextLength>0 && ui.Carrier.SelectedIndex>=0);
                if(config.Enabled && !config.NeedsReview && canStart)
                {timer.Start();Status("正在检测网络连接…");}
                else if(config.NeedsReview)Status("上次未确认登录成功。请核对设置，重新保存后恢复。");
                else Status("可先点“仅检测”，或在“网络检测”中测试自定义网址。");
            }
            catch {Status("本机设置无法读取，请检查检测网址或清除设置后重新配置。");}
            RefreshButtons();
            ui.VisibleChanged+=(s,e)=>{
                if(ui.Visible && !closed && latestStatus!=null)ui.Status.Text=latestStatus;
            };
            IntPtr handle=ui.Handle;
            receiver=ThreadPool.RegisterWaitForSingleObject(signal,(state,timedOut)=>{
                try{if(!closed)ui.BeginInvoke(new Action(Open));}catch(InvalidOperationException){}
            },null,Timeout.Infinite,false);
            if(!background)ui.Show();
            if(timer.Enabled)ui.BeginInvoke(new Action(()=>Inspect(true)));
            else if(background&&!quiet)tray.ShowBalloonTip(5000,"校园网助手","监测已暂停，双击托盘图标可查看设置。",ToolTipIcon.Info);
        }
        void ResetSites()
        {
            ui.Primary.Text=Probe.First;ui.Secondary.Text=Probe.Second;
            ui.ResultFirst.Text=ui.ResultSecond.Text="";
            ui.IntervalSeconds=10;ui.TimeoutSeconds.Value=2;
        }
        void ResetPolicy(){ui.ConfirmCount.Value=2;ui.ConfirmDelay.Value=2;ui.Cooldown.Value=30;}
        void Apply(Settings config)
        {
            watch=new Watch(config.PrimarySite,config.SecondarySite,config.TimeoutSeconds);
            timer.Interval=config.IntervalSeconds*1000;
            campusOnly=config.Carrier=="校园网";monitorOnly=config.MonitorOnly;
            confirmCount=config.ConfirmCount;confirmDelay=config.ConfirmDelay;cooldown=config.Cooldown;
            quiet=config.QuietMode;hideOnClose=config.HideOnClose;
        }
        void Open()
        {
            if(closed)return;
            ui.Show();ui.WindowState=FormWindowState.Normal;ui.Activate();
        }
        void Hide()
        {
            ui.Password.Clear();ui.Hide();
            if(!quiet)tray.ShowBalloonTip(3000,"校园网助手",timer.Enabled?
                "每 "+(timer.Interval/1000)+" 秒检测。双击图标可打开设置。":"当前已暂停。双击图标可打开设置。",ToolTipIcon.Info);
        }
        void OpenPortal()
        {
            try {Process.Start(new ProcessStartInfo(Portal.Url){UseShellExecute=true});}
            catch {Notice("无法打开浏览器，请访问 "+Portal.Url);}
        }
        void History()
        {
            Open();
            try
            {
                using(var dialog=new Form{Text="运行记录  ·  最近 150 次状态变化",Icon=ui.Icon,
                    StartPosition=FormStartPosition.CenterParent,Font=ui.Font,ClientSize=new Size(690,390),
                    MinimumSize=new Size(460,300),BackColor=Color.White,Padding=new Padding(15)})
                using(var log=new TextBox{ReadOnly=true,Multiline=true,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,
                    BackColor=Color.White,ForeColor=MainPanel.Ink,ScrollBars=ScrollBars.Vertical})
                {
                    string[] entries=File.Exists(LocalData.EventFile)?File.ReadAllLines(LocalData.EventFile):new string[0];
                    Array.Reverse(entries);
                    log.Text=entries.Length==0?"暂无记录。启用后会在这里显示状态变化。":String.Join(Environment.NewLine+Environment.NewLine,entries);
                    log.Select(0,0);dialog.Controls.Add(log);dialog.ShowDialog(ui);
                }
            }
            catch {Notice("无法读取本机运行记录。");}
        }
        void RefreshButtons()
        {
            if(closed)return;
            bool saved=File.Exists(LocalData.FileName);
            ui.CheckButton.Enabled=ui.EnableButton.Enabled=!submitting;
            ui.PauseButton.Enabled=timer.Enabled;
            ui.ClearButton.Enabled=saved||File.Exists(LocalData.Link);
            ui.Saved.Text=timer.Enabled? (monitorOnly?"仅提醒":"自动登录")+"已启用  ·  每 "+(timer.Interval/1000)+" 秒检测":
                (saved?"已暂停  ·  设置已保存":"尚未启用");
            tray.Text=timer.Enabled?"校园网助手 · "+(monitorOnly?"仅提醒":"自动登录"):"校园网助手 · 已暂停";
        }
        void Status(string text)
        {
            if(closed)return;
            latestStatus=text;
            if(ui.Visible && ui.Status.Text!=text)ui.Status.Text=text;
        }
        void Notice(string text){displayUntil=DateTime.UtcNow.AddSeconds(8);Status(text);}
        void Report(string text,bool alert)
        {
            if(closed)return;
            bool changed=lastLog!=text;
            if(alert||DateTime.UtcNow>=displayUntil)Status(DateTime.Now.ToString("HH:mm:ss")+"  "+text);
            if(changed){LocalData.Log(text);lastLog=text;}
            if(alert&&changed&&!ui.Visible&&!quiet)tray.ShowBalloonTip(7000,"校园网助手",text,ToolTipIcon.Info);
        }
        bool Site(TextBox input,bool optional,out string canonical)
        {
            canonical="";
            if(optional && String.IsNullOrWhiteSpace(input.Text))return true;
            string error;
            if(Probe.Normalize(input.Text,out canonical,out error))return true;
            ui.SelectPage(1);input.Focus();Notice((optional?"备用站  ":"主站  ")+error);return false;
        }
        bool Sites(out string primary,out string secondary)
        {
            secondary="";
            if(!Site(ui.Primary,false,out primary)||!Site(ui.Secondary,true,out secondary))return false;
            if(primary!=secondary)return true;
            ui.SelectPage(1);ui.Secondary.Focus();Notice("备用站与主站相同。请更换网址，或将备用站留空。");return false;
        }
        async void TestSite(bool first)
        {
            var input=first?ui.Primary:ui.Secondary;
            var label=first?ui.ResultFirst:ui.ResultSecond;
            var button=first?ui.TestFirst:ui.TestSecond;
            string target;
            if(!Site(input,false,out target))return;
            string raw=input.Text;int timeout=(int)ui.TimeoutSeconds.Value;
            button.Enabled=false;label.Text="测试中…";label.ForeColor=MainPanel.Quiet;
            string response;
            try {response=await Probe.Test(target,timeout);}
            catch {response="连接失败";}
            if(closed)return;
            button.Enabled=true;
            if(input.Text!=raw)return;
            label.Text=response;
            label.ForeColor=response.EndsWith(" ms",StringComparison.Ordinal)?MainPanel.Accent:Color.FromArgb(160,71,43);
        }
        void Enable()
        {
            if(submitting)return;
            string primary,secondary;
            if(!Sites(out primary,out secondary))return;
            var account=ui.Account.Text.Trim();
            bool passive=ui.MonitorMode.Checked;
            if(!passive && (account==""||ui.Carrier.SelectedIndex<0))
            {ui.SelectPage(0);Notice("请填写统一身份认证账号，并选择平常使用的运营商。");return;}
            try
            {
                var config=LocalData.Load(LocalData.FileName);
                if(!passive)
                {
                    if(ui.Password.TextLength>0)config.Password=ui.Password.Text;
                    else if(account!=config.Account||String.IsNullOrEmpty(config.Password))
                    {ui.SelectPage(0);ui.Password.Focus();Notice("首次设置或更换账号时需要填写密码。");return;}
                    config.Account=account;
                }
                config.Carrier=ui.Carrier.SelectedItem as string;
                config.MonitorOnly=passive;config.HideOnClose=ui.HideOnClose.Checked;
                config.QuietMode=!ui.Notify.Checked;
                config.PrimarySite=primary;config.SecondarySite=secondary;
                config.IntervalSeconds=ui.IntervalSeconds;config.TimeoutSeconds=(int)ui.TimeoutSeconds.Value;
                config.ConfirmCount=(int)ui.ConfirmCount.Value;config.ConfirmDelay=(int)ui.ConfirmDelay.Value;
                config.Cooldown=(int)ui.Cooldown.Value;
                config.Enabled=true;config.NeedsReview=false;
                LocalData.Save(LocalData.FileName,config);
                InvalidateChecks();timer.Stop();Apply(config);ui.Password.Clear();
                ui.Primary.Text=primary;ui.Secondary.Text=secondary;
                if(passive)ui.Account.Text=config.Account??"";
                timer.Start();
                try { LocalData.SetStartup(ui.Startup.Checked); }
                catch {
                    ui.Startup.Checked=File.Exists(LocalData.Link);
                    MessageBox.Show(ui,"已保存设置，但无法更新随 Windows 启动选项。请核实启动文件夹。","校园网助手");
                }
                displayUntil=DateTime.MinValue;
                Report(passive?"已启用仅提醒模式，不会自动提交登录。":"已保存设置并启用自动登录。",false);
                RefreshButtons();
                if(busy)pending=generation;else Inspect(true);
            }
            catch {Notice("无法保存配置。请检查本地目录权限和网址设置。");}
        }
        void Pause()
        {
            InvalidateChecks();pending=null;timer.Stop();ui.Password.Clear();displayUntil=DateTime.MinValue;
            try
            {
                if(File.Exists(LocalData.FileName))
                {
                    var data=LocalData.Load(LocalData.FileName);
                    data.Enabled=false;
                    LocalData.Save(LocalData.FileName,data);
                }
                Report("监测已暂停。点击“保存并启用”可恢复。",true);
            }
            catch {Status("本次运行已暂停，未能写入暂停状态。");}
            RefreshButtons();
        }
        void Clear()
        {
            if(MessageBox.Show(ui,"删除助手保存的账号、密码、自定义设置、运行记录和自启快捷方式？当前网络连接会保留。",
                "清除本机设置",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)
                !=DialogResult.Yes)return;
            InvalidateChecks();pending=null;timer.Stop();
            ui.Password.Clear();ui.Account.Clear();ui.Carrier.SelectedIndex=-1;
            ui.LoginMode.Checked=true;ui.HideOnClose.Checked=false;ui.Notify.Checked=true;
            ResetSites();ResetPolicy();campusOnly=monitorOnly=hideOnClose=quiet=false;
            watch=new Watch();lastLog=null;
            try
            {
                File.Delete(LocalData.FileName);
                File.Delete(LocalData.FileName+".tmp");
                File.Delete(LocalData.EventFile);
                LocalData.SetStartup(false);
                Status("已清除本工具保存的设置、账号密码、运行记录和启动快捷方式。");
            }
            catch {Status("未能全部清除。请检查本机数据目录和启动文件夹。");}
            ui.Startup.Checked=File.Exists(LocalData.Link);RefreshButtons();
        }
        bool Active(int id){return id==generation&&!closed&&timer.Enabled;}
        void StopForReview(Settings data,string message)
        {
            timer.Stop();data.NeedsReview=true;data.Enabled=false;
            try {LocalData.Save(LocalData.FileName,data);}
            catch {message="写入本地配置失败，请检查后重新启用。";}
            Report("已暂停。"+message,true);
        }
        async void Inspect(bool automatic)
        {
            if(closed || (automatic&&!timer.Enabled))return;
            if(busy)
            {
                if(!automatic&&!submitting)
                {
                    pending=-1;
                    Notice("正在完成本轮检查，随后会按当前输入进行一次检测。");
                }
                return;
            }
            busy=true;
            bool timerWasEnabled=timer.Enabled;
            int id=generation;
            try
            {
                if(!automatic)
                {
                    string main,backup;
                    if(!Sites(out main,out backup))return;
                    var check=new Watch(main,backup,(int)ui.TimeoutSeconds.Value);
                    Status("正在检测网络和校园网认证状态…");
                    string summary=await check.Diagnose((string)ui.Carrier.SelectedItem=="校园网");
                    string link=Portal.CurrentLink();
                    string kind=link==null ? "" : link.Split('|')[0]+"  ";
                    if(id==generation&&!closed)Notice(kind+summary+" 本次仅检测。");
                    return;
                }
                var originalLink=Portal.CurrentLink();
                var state=await watch.Check(campusOnly);
                if(!Active(id))return;
                for(int round=2;state==State.Login && round<=confirmCount;round++)
                {
                    if(DateTime.UtcNow>=displayUntil)
                        Status("需要登录。"+confirmDelay+" 秒后进行第 "+round+" 次确认，共 "+confirmCount+" 次。");
                    using(var delay=new CancellationTokenSource())
                    {
                        confirmation=delay;
                        try { await Task.Delay(confirmDelay*1000,delay.Token); }
                        catch(OperationCanceledException){return;}
                        finally {confirmation=null;}
                    }
                    if(!Active(id))return;
                    if(originalLink!=Portal.CurrentLink()){Status("网络已切换，等待下一轮检测。");return;}
                    state=await watch.Check(campusOnly);
                    if(!Active(id))return;
                }
                if(originalLink!=Portal.CurrentLink()){Status("网络已切换，等待下一轮检测。");return;}
                if(monitorOnly)
                {
                    if(state==State.Login)Report("校园网需要登录，请点“打开认证页”手动登录。",true);
                    else Report(Portal.Describe(state),state==State.Error||state==State.ExternalIssue);
                    return;
                }
                if(state==State.Error){StopForReview(LocalData.Load(LocalData.FileName),Portal.Describe(state));return;}
                if(state!=State.Login){Report(Portal.Describe(state),false);return;}
                var data=LocalData.Load(LocalData.FileName);
                if(!data.Enabled||data.NeedsReview||data.MonitorOnly)
                {timer.Stop();RefreshButtons();Status("请核对设置并重新启用。");return;}
                if(data.LastAttempt>DateTime.UtcNow.AddMinutes(-cooldown).Ticks)
                {
                    Report("距上次尝试不足 "+cooldown+" 分钟，暂不重试。需要立即联网可手动登录。",false);return;
                }
                if(originalLink==null||originalLink!=Portal.CurrentLink())return;
                long previousAttempt=data.LastAttempt;
                data.LastAttempt=DateTime.UtcNow.Ticks;
                data.NeedsReview=true;
                LocalData.Save(LocalData.FileName,data);
                submitting=true;RefreshButtons();
                Report("已连续 "+confirmCount+" 次确认需要登录，正在检查网页表单。",false);
                string result;
                try
                {
                    result=await Browser.Run(ui.Handle,Path.Combine(LocalData.Root,"WebView2"),
                        data,()=>Active(id)&&Portal.CurrentLink()==originalLink);
                }
                catch {result="error";}
                if(!Active(id))return;
                if(result=="stopped")
                {
                    data.NeedsReview=false;
                    data.LastAttempt=previousAttempt;
                    LocalData.Save(LocalData.FileName,data);
                    Report("检测到网络切换，已取消本次填表，将重新检测。",false);
                    return;
                }
                var after=await Portal.Check();
                if(!Active(id))return;
                if(after!=State.Online)
                {
                    await Task.Delay(6000);
                    if(!Active(id))return;
                    after=await Portal.Check();
                    if(!Active(id))return;
                }
                if(after==State.Online && originalLink==Portal.CurrentLink())
                {
                    data.NeedsReview=false;
                    LocalData.Save(LocalData.FileName,data);
                    if(campusOnly)Report("已确认校园网恢复认证。",true);
                    else
                    {
                        bool restored=await watch.HasInternet();
                        if(Active(id))Report(restored?"校园网已认证，外网连接已恢复。":
                            "校园网已认证，暂未确认外网恢复。将继续检查。",true);
                    }
                }
                else StopForReview(data,Browser.Reason(result));
            }
            catch
            {
                if(!closed&&id==generation)
                {
                    if(automatic)timer.Stop();
                    Report("本次检测已停止，请检查本机设置。",true);
                }
            }
            finally
            {
                bool refresh=submitting||timerWasEnabled!=timer.Enabled;
                busy=false;submitting=false;
                if(!closed)
                {
                    if(refresh)RefreshButtons();
                    int? next=pending;pending=null;
                    if(next.HasValue && (next.Value==-1||Active(next.Value)))Inspect(next.Value!=-1);
                }
            }
        }
    }
}

