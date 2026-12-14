using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CsuAssist
{
    internal partial class Program : ApplicationContext
    {
        readonly MainPanel ui=new MainPanel();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly TrayGlyph trayGlyph;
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
        DateTime nextPageCheck;

        [STAThread]
        static void Main(string[] args)
        {
            if(Updater.HandleArguments(args))return;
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
            tray.Icon=ui.Icon;
            trayGlyph=new TrayGlyph(tray);
            ui.TrayStyleChanged+=trayGlyph.Refresh;
            tray.Text="校园网助手";
            tray.DoubleClick+=(s,e)=>Open();
            tray.BalloonTipClicked+=(s,e)=>{Open();ui.SelectPage(balloonPage);};
            tray.ContextMenuStrip=new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("打开设置",null,(s,e)=>Open());
            tray.ContextMenuStrip.Items.Add("打开认证页",null,(s,e)=>OpenPortal());
            tray.ContextMenuStrip.Items.Add("运行记录",null,(s,e)=>History());
            tray.ContextMenuStrip.Items.Add("通知与诊断",null,(s,e)=>{Open();ui.SelectPage(3);});
            tray.ContextMenuStrip.Items.Add("关于与更新",null,(s,e)=>{Open();ui.SelectPage(4);});
            tray.ContextMenuStrip.Items.Add("暂停监测",null,(s,e)=>Pause());
            tray.ContextMenuStrip.Items.Add("退出",null,(s,e)=>{if(!maintaining){exitRequested=true;ui.Close();}});
            ui.EnableButton.Click+=(s,e)=>Enable();
            ui.PauseButton.Click+=(s,e)=>Pause();
            ui.ClearButton.Click+=(s,e)=>Clear();
            ui.CheckButton.Click+=(s,e)=>Inspect(false);
            ui.DiagnoseButton.Click+=(s,e)=>Inspect(false);
            InitUpdates();
            ui.PortalButton.Click+=(s,e)=>OpenPortal();
            ui.TrayButton.Click+=(s,e)=>Hide();
            ui.HistoryButton.Click+=(s,e)=>History();
            ui.TestFirst.Click+=(s,e)=>TestSite(true);
            ui.TestSecond.Click+=(s,e)=>TestSite(false);
            ui.ResetSites.Click+=(s,e)=>{ResetSites(); Notice("已还原默认网址与检测时间，保存后生效。");};
            ui.ResetPolicy.Click+=(s,e)=>{ResetPolicy(); Notice("已还原默认登录策略，保存后生效。");};
            ui.FormClosing+=(s,e)=>{
                if(maintaining&&!exitRequested&&e.CloseReason==CloseReason.UserClosing)
                {e.Cancel=true;return;}
                if(hideOnClose && !exitRequested && e.CloseReason==CloseReason.UserClosing)
                { e.Cancel=true;Hide();return; }
                closed=true;InvalidateChecks();timer.Stop();StopEvents();
            };
            ui.FormClosed+=(s,e)=>{
                if(receiver!=null)receiver.Unregister(null);
                ui.TrayStyleChanged-=trayGlyph.Refresh;
                timer.Dispose();networkDebounce.Dispose();tray.Visible=false;tray.Dispose();
                trayGlyph.Dispose();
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
                ui.SetSavedPassword(config.Account,!String.IsNullOrEmpty(config.Password));
                ui.Carrier.SelectedItem=config.Carrier;
                ui.MonitorMode.Checked=config.MonitorOnly;
                ui.LoginMode.Checked=!config.MonitorOnly;
                ui.IntervalSeconds=config.IntervalSeconds;
                ui.Primary.Text=config.PrimarySite;ui.Secondary.Text=config.SecondarySite;
                ui.TimeoutSeconds.Value=config.TimeoutSeconds;
                ui.ConfirmCount.Value=config.ConfirmCount;ui.ConfirmDelay.Value=config.ConfirmDelay;
                ui.Cooldown.Value=config.Cooldown;
                ui.HideOnClose.Checked=config.HideOnClose;ui.Notify.Checked=!config.QuietMode;
                LoadPreferences(config);
                Apply(config);
                bool canStart=monitorOnly || (!String.IsNullOrEmpty(config.Password) &&
                    ui.Account.TextLength>0 && ui.Carrier.SelectedIndex>=0);
                if(config.Enabled && !config.NeedsReview && canStart)
                {timer.Start();StartEvents();Status("正在检测网络连接…");}
                else if(config.NeedsReview)Status("上次登录未确认。可点“仅检测”检查页面，核对后点“保存并启用”。"+CooldownHint(config));
                else Status("可先点“仅检测”，或在“网络检测”中测试自定义网址。");
            }
            catch {Status("本机设置无法读取，请检查检测网址或清除设置后重新配置。");}
            RefreshButtons();
            tray.Visible=true;
            ui.VisibleChanged+=(s,e)=>{
                if(ui.Visible && !closed && latestStatus!=null)ui.Status.Text=latestStatus;
            };
            IntPtr handle=ui.Handle;
            receiver=ThreadPool.RegisterWaitForSingleObject(signal,(state,timedOut)=>{
                try{if(!closed)ui.BeginInvoke(new Action(Open));}catch(InvalidOperationException){}
            },null,Timeout.Infinite,false);
            if(!background)ui.Show();
            if(timer.Enabled)ui.BeginInvoke(new Action(()=>Inspect(true)));
            else if(background&&!quiet)SendAlert(Pref.Failure,"校园网助手","监测已暂停，双击托盘图标可查看设置。",0);
            ui.BeginInvoke(new Action(Updater.SignalReady));
        }
        void ResetSites()
        {
            ui.Primary.Text=Probe.First;ui.Secondary.Text=Probe.Second;
            ui.ResultFirst.Text=ui.ResultSecond.Text="";
            ui.IntervalSeconds=10;ui.TimeoutSeconds.Value=2;
        }
        void ResetPolicy(){ui.ConfirmCount.Value=2;ui.ConfirmDelay.Value=2;ui.Cooldown.Value=30;}
        string CooldownHint(Settings data)
        {
            if(data.LastAttempt<=DateTime.UtcNow.AddMinutes(-cooldown).Ticks)return "";
            if(data.LastAttempt>DateTime.UtcNow.Ticks)return "请核对系统时间。";
            return "最早 "+new DateTime(data.LastAttempt,DateTimeKind.Utc).AddMinutes(cooldown)
                .ToLocalTime().ToString("HH:mm:ss")+" 可再次自动登录。";
        }
        void Apply(Settings config)
        {
            ResetMonitoring();
            preferences=(Pref)(config.Preferences??(int)Defaults);
            nextPageCheck=DateTime.MinValue;
            watch=new Watch(config.PrimarySite,config.SecondarySite,config.TimeoutSeconds);
            normalSeconds=config.IntervalSeconds;
            timer.Interval=normalSeconds*1000;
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
            // A routine minimize must not replace a pending result notification.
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
            ui.DiagnoseButton.Enabled=ui.CheckButton.Enabled=ui.EnableButton.Enabled=!submitting&&!maintaining;
            ui.PauseButton.Enabled=timer.Enabled&&!maintaining;
            ui.ClearButton.Enabled=!maintaining&&(saved||File.Exists(LocalData.Link)||File.Exists(Updater.LastCheckFile));
            string current=pendingLink!=null?"等待确认登录结果":(monitorOnly?"仅提醒":"自动登录")+"已启用";
            ui.Saved.Text=timer.Enabled? current+(timer.Interval!=normalSeconds*1000?"  ·  自适应检测":"")+"  ·  每 "+(timer.Interval/1000)+" 秒检测":
                (saved?"已暂停  ·  设置已保存":"尚未启用");
            tray.Text=timer.Enabled?"校园网助手 · "+current:"校园网助手 · 已暂停";
            trayGlyph.SetPaused(!timer.Enabled);
            RefreshUpdateButtons();
        }
        void Status(string text)
        {
            if(closed)return;
            latestStatus=text;
            if(ui.Visible && ui.Status.Text!=text)ui.Status.Text=text;
        }
        void Notice(string text){displayUntil=DateTime.UtcNow.AddSeconds(8);Status(text);}
        void Report(string text,bool alert,Pref category=Pref.Failure,string title="校园网助手",int page=0)
        {
            if(closed)return;
            bool changed=lastLog!=text;
            if(!changed&&!ui.Visible&&displayUntil==DateTime.MinValue)return;
            if(alert||DateTime.UtcNow>=displayUntil)
            {
                displayUntil=DateTime.MinValue;
                Status(DateTime.Now.ToString("HH:mm:ss")+"  "+text);
            }
            if(changed){LocalData.Log(text);lastLog=text;}
            if(alert&&changed)SendAlert(category,title,text,page);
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
            if(submitting||maintaining)return;
            if(pendingLink!=null&&MessageBox.Show(ui,"上次登录仍在等待确认。已手动核对结果并要恢复自动监测吗？\n登录冷却时间会保留。",
                "核对登录结果",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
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
                config.Preferences=(int)ReadPreferences();
                config.PrimarySite=primary;config.SecondarySite=secondary;
                config.IntervalSeconds=ui.IntervalSeconds;config.TimeoutSeconds=(int)ui.TimeoutSeconds.Value;
                config.ConfirmCount=(int)ui.ConfirmCount.Value;config.ConfirmDelay=(int)ui.ConfirmDelay.Value;
                config.Cooldown=(int)ui.Cooldown.Value;
                config.Enabled=true;config.NeedsReview=false;
                LocalData.Save(LocalData.FileName,config);
                InvalidateChecks();timer.Stop();Apply(config);ui.Password.Clear();
                ui.Primary.Text=primary;ui.Secondary.Text=secondary;
                if(passive)ui.Account.Text=config.Account??"";
                ui.SetSavedPassword(config.Account,!String.IsNullOrEmpty(config.Password));
                timer.Start();StartEvents();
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
            if(maintaining)return;
            InvalidateChecks();pending=null;timer.Stop();ui.Password.Clear();displayUntil=DateTime.MinValue;
            ResetMonitoring();
            try
            {
                if(File.Exists(LocalData.FileName))
                {
                    var data=LocalData.Load(LocalData.FileName);
                    data.Enabled=false;
                    LocalData.Save(LocalData.FileName,data);
                }
                Report("监测已暂停。点击“保存并启用”可恢复。",false);
            }
            catch {Status("本次运行已暂停，未能写入暂停状态。");}
            RefreshButtons();
        }
        void Clear()
        {
            if(maintaining)return;
            if(MessageBox.Show(ui,"删除助手保存的账号、密码、自定义设置、运行记录和自启快捷方式？当前网络连接会保留。",
                "清除本机设置",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)
                !=DialogResult.Yes)return;
            InvalidateChecks();pending=null;timer.Stop();
            ResetMonitoring();LoadPreferences(new Settings());preferences=Defaults;
            ResetStatistics();ResetUpdates();
            ui.Password.Clear();ui.Account.Clear();ui.Carrier.SelectedIndex=-1;
            ui.SetSavedPassword(null,false);
            ui.LoginMode.Checked=true;ui.HideOnClose.Checked=false;ui.Notify.Checked=true;
            ResetSites();ResetPolicy();campusOnly=monitorOnly=hideOnClose=quiet=false;
            watch=new Watch();lastLog=null;
            try
            {
                File.Delete(LocalData.FileName);
                File.Delete(LocalData.FileName+".tmp");
                File.Delete(LocalData.EventFile);
                File.Delete(Updater.LastCheckFile);
                LocalData.SetStartup(false);
                Status("已清除本工具保存的设置、账号密码、运行记录和启动快捷方式。");
            }
            catch {Status("未能全部清除。请检查本机数据目录和启动文件夹。");}
            ui.Startup.Checked=File.Exists(LocalData.Link);RefreshButtons();
        }
        bool Active(int id){return id==generation&&!closed&&timer.Enabled;}
        void StopForReview(Settings data,string message)
        {
            timer.Stop();StopEvents();pendingLink=null;data.NeedsReview=true;data.Enabled=false;
            try {LocalData.Save(LocalData.FileName,data);}
            catch {message="写入本地配置失败，请检查后重新启用。";}
            displayedState=null;
            ui.Diagnostics.Text="已暂停。"+message;
            Report("已暂停。"+message,true,Pref.Failure,"校园网登录需要处理");
        }
        // Apply the same recovery and pause rules to both the initial decision
        // and the final observation taken after the page has loaded.
        bool NeedsSignIn(State state)
        {
            if(Healthy(state)){Connected(state,false);return false;}
            AdjustInterval(state);
            ShowDiagnostics(state,null,false);
            ObserveLoss(state);
            if(monitorOnly)
            {
                if(state==State.Login)
                {
                    Report("校园网需要登录，请点“打开认证页”手动登录。",!needsLoginSent,Pref.Failure,"校园网需要登录");
                    needsLoginSent=true;
                }
                else Report(StateText(state),state==State.Error||state==State.BadCredentials);
                return false;
            }
            if(state==State.Error||state==State.BadCredentials)
            {StopForReview(LocalData.Load(LocalData.FileName),StateText(state));return false;}
            if(state==State.Login)return true;
            Report(StateText(state),false);
            return false;
        }
        async void Inspect(bool automatic)
        {
            if(closed || maintaining || (automatic&&!timer.Enabled))return;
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
            bool timerWasEnabled=timer.Enabled,wasPending=pendingLink!=null;
            int id=generation;
            try
            {
                if(!automatic)
                {
                    string main,backup;
                    if(!Sites(out main,out backup))return;
                    var check=new Watch(main,backup,(int)ui.TimeoutSeconds.Value);
                    Status("正在检测网络和校园网认证状态…");
                    ui.Diagnostics.Text="正在核对网络连接、代理配置和学校认证状态…";
                    Portal.InvalidateNetworkCache();
                    string carrier=ui.Carrier.SelectedItem as string,link=Portal.CurrentLink();
                    State detected=State.Unknown;
                    string summary=await check.Diagnose(carrier=="校园网",s=>detected=s);
                    if(id!=generation||closed)return;
                    if(link!=Portal.CurrentLink()){ui.Diagnostics.Text="网络已切换，请重新检测。";Notice(ui.Diagnostics.Text);return;}
                    if(detected==State.Login && link!=null && ui.LoginMode.Checked && carrier!=null)
                    {
                        Status("认证页要求登录，正在检查表单和运营商，不填写账号密码…");
                        string code;
                        try {
                            code=await Browser.Run(ui.Handle,Path.Combine(LocalData.Root,"WebView2"),
                                new Settings{Carrier=carrier},()=>id==generation&&!closed&&link==Portal.CurrentLink(),null);
                        }
                        catch {code="error";}
                        if(id!=generation||closed)return;
                        summary=code=="dry"?"登录表单和运营商已匹配，未验证密码。":ReasonCode(code)+"  "+Browser.Reason(code);
                        if(carrier!=(ui.Carrier.SelectedItem as string) || link!=Portal.CurrentLink())
                            summary="网络或运营商已变化，请重新检测。";
                    }
                    string kind=link==null ? "" : link.Split('|')[0]+"  ";
                    if(id==generation&&!closed)
                    {
                        string prefix=Code(detected);
                        if(prefix!="")summary=prefix+"  "+summary;
                        ShowDiagnostics(detected,kind+summary,true,check);
                        Notice(kind+summary+" 本次仅检测。");
                    }
                    return;
                }
                if(pendingLink!=null){await ConfirmPending(id);return;}
                int epoch=Volatile.Read(ref networkEpoch);
                var originalLink=Portal.CurrentLink();
                var state=await watch.Check(campusOnly,Has(Pref.PreferCampus),!monitorOnly);
                if(!Active(id))return;
                if(!SameConnection(epoch,originalLink)){Status("网络已变化，等待重新检测。");return;}
                if(state==State.Login&&!loss.IsRunning)loss.Start();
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
                    if(!SameConnection(epoch,originalLink)){Status("网络已切换，等待下一轮检测。");return;}
                    state=await watch.Check(campusOnly,Has(Pref.PreferCampus),!monitorOnly);
                    if(!Active(id))return;
                    if(!SameConnection(epoch,originalLink)){Status("网络已变化，等待重新检测。");return;}
                }
                if(!NeedsSignIn(state))return;
                if(DateTime.UtcNow<nextPageCheck)return;
                var data=LocalData.Load(LocalData.FileName);
                if(!data.Enabled||data.NeedsReview||data.MonitorOnly)
                {timer.Stop();StopEvents();RefreshButtons();Status("请核对设置并重新启用。");return;}
                string cooling=CooldownHint(data);
                if(cooling!="")
                {
                    Report("登录冷却中。"+cooling+"需要立即联网可手动登录。",false);return;
                }
                if(originalLink==null||!SameConnection(epoch,originalLink))return;
                bool attempted=false;
                long oldAttempt=data.LastAttempt;
                State finalCheck=State.Unreachable;
                submitting=true;RefreshButtons();
                Report("已连续 "+confirmCount+" 次确认需要登录，正在检查网页表单。",false);
                string result;
                try
                {
                    result=await Browser.Run(ui.Handle,Path.Combine(LocalData.Root,"WebView2"),
                        data,()=>Active(id)&&SameConnection(epoch,originalLink),()=>{
                            // Commit the lock before the first operation that could expose credentials.
                            // Empty preflights and aborted navigations never consume a login attempt.
                            data.LastAttempt=DateTime.UtcNow.Ticks;
                            data.NeedsReview=true;
                            try {LocalData.Save(LocalData.FileName,data);}
                            catch {data.LastAttempt=oldAttempt;data.NeedsReview=false;throw;}
                            attempted=true;
                            Report("登录表单检查通过，正在尝试登录。",false);
                        },async ()=>{
                            Status(campusOnly?"填表前正在复核校园网认证状态…":"填表前正在复查外网和校园网认证状态…");
                            Portal.InvalidateNetworkCache();
                            finalCheck=await watch.Check(campusOnly,Has(Pref.PreferCampus),true);
                            return finalCheck==State.Login && Active(id) && SameConnection(epoch,originalLink);
                        });
                }
                catch {result="error";}
                if(!Active(id))return;
                if(result=="stopped" || (!attempted && !SameConnection(epoch,originalLink)))
                {
                    // "stopped" is returned only before the credential script.
                    if(attempted)
                    {
                        data.LastAttempt=oldAttempt;data.NeedsReview=false;
                        LocalData.Save(LocalData.FileName,data);
                    }
                    Report("网络已切换，未填写密码。等待下一轮检测。",false);
                    return;
                }
                if(!attempted && result=="deferred")
                {
                    displayUntil=DateTime.MinValue;
                    NeedsSignIn(finalCheck);
                    return;
                }
                if(!attempted && result=="network")
                {
                    nextPageCheck=DateTime.UtcNow.AddSeconds(30);
                    Report("E102  认证页暂时无法加载，未填写密码。继续检测，最早 30 秒后再检查页面。",false);
                    return;
                }
                bool refusal=result=="credentials"||result=="challenge"||result=="balance"||
                    result=="provider"||result=="restricted"||result=="devices";
                if(refusal)
                {
                    StopForReview(data,(attempted?"已尝试登录，":"尚未填表，")+ReasonCode(result)+"  "+Browser.Reason(result));
                    return;
                }
                var after=SameConnection(epoch,originalLink)?await Portal.Check():State.OtherNetwork;
                if(!Active(id))return;
                if(attempted && SameConnection(epoch,originalLink) && after!=State.Online && after!=State.BadCredentials && after!=State.Error)
                {
                    await Task.Delay(6000);
                    if(!Active(id))return;
                    after=SameConnection(epoch,originalLink)?await Portal.Check():State.OtherNetwork;
                    if(!Active(id))return;
                }
                bool changed=!SameConnection(epoch,originalLink);
                if(after==State.Online && !changed)
                {
                    await ConfirmOnline(data,id,originalLink,attempted,epoch);
                }
                else if(attempted && (changed||DelayChecks(after)))
                {
                    pendingLink=originalLink;
                    string wait="E302  登录结果待确认。仅复核原网络，不会重复提交。";
                    AdjustInterval(changed?State.OtherNetwork:after);
                    Report(wait,true,Pref.Failure,"登录结果待确认",3);
                    ui.Diagnostics.Text=wait;displayedState=null;
                }
                else if(!attempted && (changed||after==State.NoLink||after==State.Unreachable||
                    after==State.PortalUnavailable||after==State.DnsFailure||after==State.OtherNetwork))
                {
                    NeedsSignIn(changed?State.OtherNetwork:after);
                }
                else
                {
                    string phase=attempted?"已尝试登录，":"尚未填表，";
                    string reason=ReasonCode(result)+"  "+Browser.Reason(result);
                    if(after==State.BadCredentials||(after==State.Error&&result=="clicked"))reason=StateText(after);
                    StopForReview(data,phase+reason);
                }
            }
            catch
            {
                if(!closed&&id==generation)
                {
                    if(automatic){timer.Stop();StopEvents();}
                    Report("E302  本次检测已停止，请检查本机设置。",true);
                }
            }
            finally
            {
                bool refresh=submitting||timerWasEnabled!=timer.Enabled||wasPending!=(pendingLink!=null);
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

