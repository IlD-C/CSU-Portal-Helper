using System;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CsuAssist
{
    internal partial class Program
    {
        [Flags] enum Pref
        {
            Success=1, Failure=2, Outage=4, Brief=8, Recovery=16, Vpn=32, Update=64,
            Sound=128, PreferCampus=256, CheckVpn=512, WatchLinks=1024, AutoUpdate=2048
        }
        const Pref Defaults=Pref.Success|Pref.Failure|Pref.Outage|Pref.Recovery|Pref.Vpn|
            Pref.Update|Pref.PreferCampus|Pref.CheckVpn|Pref.WatchLinks|Pref.AutoUpdate;
        Pref preferences=Defaults;
        bool Has(Pref flag){return (preferences & flag)!=0;}
        CheckBox[] PreferenceBoxes()
        {
            return new[]{ui.NotifySuccess,ui.NotifyFailure,ui.NotifyOutage,ui.NotifyBrief,
                ui.NotifyRecovery,ui.NotifyVpn,ui.NotifyUpdate,ui.NotifySound,
                ui.PreferCampus,ui.CheckVpn,ui.WatchLinks,ui.AutoUpdate};
        }
        void LoadPreferences(Settings config)
        {
            var boxes=PreferenceBoxes();
            int flags=config.Preferences??(int)Defaults;
            for(int i=0;i<boxes.Length;i++)boxes[i].Checked=(flags&(1<<i))!=0;
        }
        Pref ReadPreferences()
        {
            var boxes=PreferenceBoxes();int flags=0;
            for(int i=0;i<boxes.Length;i++)if(boxes[i].Checked)flags|=1<<i;
            return (Pref)flags;
        }

        int balloonPage,normalSeconds=10,consecutiveFailures,reconnectCount,queuedChange,networkEpoch;
        bool subscribed,longSent,vpnSent,unrecognizedSent,authenticatedWaiting,needsLoginSent;
        string pendingLink;
        State? displayedState;
        readonly Stopwatch loss=new Stopwatch();
        readonly System.Windows.Forms.Timer networkDebounce=new System.Windows.Forms.Timer{Interval=900};

        void SendAlert(Pref category,string title,string text,int page)
        {
            if(closed||quiet||!Has(category))return;
            balloonPage=page;
            try
            {
                tray.ShowBalloonTip(7000,title,text,category==Pref.Failure||category==Pref.Outage?
                    ToolTipIcon.Warning:ToolTipIcon.Info);
                if(Has(Pref.Sound))System.Media.SystemSounds.Asterisk.Play();
            }
            catch { /* A disabled notification service must not stop monitoring. */ }
        }
        void StartEvents()
        {
            if(!Has(Pref.WatchLinks)||subscribed)return;
            try{
                subscribed=true;
                networkDebounce.Tick+=OnChangeSettled;
                NetworkChange.NetworkAddressChanged+=AddressChanged;
                NetworkChange.NetworkAvailabilityChanged+=AvailabilityChanged;
            }
            catch {StopEvents();}
        }
        void StopEvents()
        {
            if(!subscribed)return;
            subscribed=false;
            networkDebounce.Stop();
            networkDebounce.Tick-=OnChangeSettled;
            try{NetworkChange.NetworkAddressChanged-=AddressChanged;}catch{}
            try{NetworkChange.NetworkAvailabilityChanged-=AvailabilityChanged;}catch{}
        }
        void AddressChanged(object sender,EventArgs args){QueueNetworkChange();}
        void AvailabilityChanged(object sender,NetworkAvailabilityEventArgs args){QueueNetworkChange();}
        void QueueNetworkChange()
        {
            // Invalidate the old page immediately, before the UI debounce fires.
            // Unplugging and reconnecting can leave the same adapter and address.
            Interlocked.Increment(ref networkEpoch);
            if(Interlocked.Exchange(ref queuedChange,1)!=0)return;
            try{
                ui.BeginInvoke(new Action(()=>{
                    Interlocked.Exchange(ref queuedChange,0);
                    if(closed||!subscribed||!timer.Enabled)return;
                    networkDebounce.Stop();networkDebounce.Start();
                }));
            }catch(InvalidOperationException){Interlocked.Exchange(ref queuedChange,0);}
        }
        void OnChangeSettled(object sender,EventArgs args)
        {
            networkDebounce.Stop();
            if(closed||!subscribed||!timer.Enabled||maintaining)return;
            Portal.InvalidateNetworkCache();displayedState=null;
            if(busy)
            {
                if(pending!=-1)pending=generation;
                if(confirmation!=null)confirmation.Cancel();
            }
            else Inspect(true);
        }
        void ResetMonitoring()
        {
            StopEvents();pendingLink=null;displayedState=null;
            consecutiveFailures=0;EndLoss();
        }
        void ResetStatistics()
        {
            reconnectCount=0;
            ui.Statistics.Text="本次运行已重连 0 次    ·    最近耗时 —";
            ui.Diagnostics.Text="点“立即诊断”检查网络和认证状态。";
        }
        void EndLoss()
        {
            loss.Reset();longSent=vpnSent=unrecognizedSent=authenticatedWaiting=needsLoginSent=false;
        }
        bool SameConnection(int epoch,string link)
        {
            return epoch==Volatile.Read(ref networkEpoch) && link==Portal.CurrentLink()
                && epoch==Volatile.Read(ref networkEpoch);
        }
        static bool Healthy(State s){return s==State.Internet||s==State.Online||s==State.InternetOnly;}
        static bool DelayChecks(State s)
        {
            return !Healthy(s)&&s!=State.Login&&s!=State.BadCredentials&&s!=State.Error;
        }
        internal static int CheckSeconds(int configured,State state,int failures,bool listen)
        {
            if(!DelayChecks(state))return configured;
            int reduced=failures>=8?60:failures>=5?30:failures>=3?15:5;
            if(state==State.NoLink && listen)reduced=failures==1?30:60;
            return Math.Max(configured,reduced);
        }
        void AdjustInterval(State state)
        {
            consecutiveFailures=DelayChecks(state)?Math.Min(9,consecutiveFailures+1):0;
            int seconds=CheckSeconds(normalSeconds,state,consecutiveFailures,subscribed);
            if(timer.Interval!=seconds*1000){timer.Interval=seconds*1000;RefreshButtons();}
        }
        static string Code(State state)
        {
            switch(state)
            {
                case State.NoLink:case State.OtherNetwork:return "E101";
                case State.Unreachable:case State.PortalUnavailable:case State.ExternalIssue:return "E102";
                case State.ProxyRequired:case State.VpnRoute:case State.DnsMismatch:case State.DnsFailure:
                case State.CertificateError:return "E103";
                case State.BadCredentials:return "E201";
                case State.Unknown:return "E301";
                case State.Error:return "E302";
                default:return "";
            }
        }
        static string ReasonCode(string reason)
        {
            switch(reason)
            {
                case "credentials":return "E201";
                case "provider":return "E202";
                case "devices":return "E203";
                case "restricted":case "balance":return "E204";
                case "challenge":return "E205";
                case "network":return "E102";
                case "certificate":case "proxy":case "httpauth":return "E103";
                case "carrier":case "carrierRequired":case "carrierMissing":case "carrierDisabled":return "E202";
                case "carrierNone":case "carrierHidden":case "carrierOutside":case "carrierCustom":
                case "carrierAmbiguous":case "carrierChanged":case "missing":case "form":
                case "redirect":case "script":case "frame":case "unexpected":return "E301";
                default:return "E302";
            }
        }
        static string StateText(State state)
        {
            var code=Code(state);
            return (code.Length>0?code+"  ":"")+Portal.Describe(state);
        }
        void ShowDiagnostics(State state,string detail,bool manual,Watch inspected=null)
        {
            if(!manual&&state==displayedState)return;
            displayedState=manual?(State?)null:state;
            string hint;
            if(manual||Has(Pref.CheckVpn))hint=Portal.NetworkHint();
            else hint="代理提示已关闭，点“立即诊断”可手动核对。";
            bool? review=(inspected??watch).RouteNeedsReview;
            string route=!review.HasValue?"":review.Value?"路由或代理需复核，已同时检查认证页。":"校园入口与外网探测使用相同接口。";
            ui.Diagnostics.Text=hint+Environment.NewLine+(route==""?"":route+Environment.NewLine)+(detail??StateText(state));
        }
        void ObserveLoss(State state)
        {
            if(!loss.IsRunning)
            {
                loss.Start();
                if(state!=State.Login&&state!=State.Error&&state!=State.BadCredentials)
                    SendAlert(Pref.Brief,"网络连接异常",StateText(state),3);
            }
            if(!vpnSent&&Has(Pref.CheckVpn)&&Has(Pref.Vpn)&&
                (state==State.VpnRoute||state==State.ProxyRequired||
                ((state==State.DnsMismatch||state==State.DnsFailure||state==State.ExternalIssue||state==State.PortalUnavailable)
                    &&Portal.HasProxyOrTunnel())))
            {
                vpnSent=true;
                SendAlert(Pref.Vpn,"请核对代理或 VPN","网络异常，检测到代理或隧道可能影响认证。点此查看诊断。",3);
            }
            if(!longSent && loss.Elapsed.TotalSeconds>=30)
            {
                longSent=true;
                SendAlert(Pref.Outage,"网络仍未恢复",StateText(state)+" 助手将继续检测。",3);
            }
            if(!unrecognizedSent&&state==State.Unknown&&consecutiveFailures>=2)
            {
                unrecognizedSent=true;
                SendAlert(Pref.Failure,"无法识别认证页面","E301  请打开认证页核实。若学校已改版，可检查助手更新。",4);
            }
        }
        string ElapsedText()
        {
            int seconds=Math.Max(1,(int)Math.Round(loss.Elapsed.TotalSeconds));
            return seconds<60?seconds+" 秒":(seconds/60)+" 分 "+(seconds%60)+" 秒";
        }
        void Connected(State state,bool automatic)
        {
            nextPageCheck=DateTime.MinValue;
            AdjustInterval(state);
            ShowDiagnostics(state,null,false);
            if(automatic||loss.IsRunning)
            {
                string duration=ElapsedText();
                if(automatic)
                {
                    reconnectCount++;
                    ui.Statistics.Text="本次运行已重连 "+reconnectCount+" 次    ·    最近耗时 "+duration;
                }
                string message=campusOnly?"校园网认证已恢复。":
                    (state==State.Online?"校园网认证正常，外网探测通过。":"外网检测已恢复。");
                if(automatic)message=campusOnly?"已确认校园网自动登录成功。":"已确认校园网自动登录成功，外网探测通过。";
                else if(authenticatedWaiting)message="校园网已认证，外网检测已恢复。";
                if(state==State.InternetOnly)message=Portal.Describe(state);
                Report(state==State.InternetOnly?message:message+" 自发现异常起约 "+duration+"。",true,
                    automatic?Pref.Success:Pref.Recovery,automatic?"校园网已自动重连":"网络已恢复",3);
                displayUntil=DateTime.UtcNow.AddSeconds(12);
                EndLoss();
            }
            else Report(Portal.Describe(state==State.InternetOnly?state:campusOnly?State.Online:State.Internet),false);
            if(!campusOnly)ConsiderUpdate();
        }

        // Recheck an uncertain submission only on the original interface. Never
        // submit again merely because a timer elapsed or a public site responded.
        async Task ConfirmPending(int id)
        {
            int epoch=Volatile.Read(ref networkEpoch);
            var same=SameConnection(epoch,pendingLink);
            State after=same?await Portal.Check():State.OtherNetwork;
            if(!Active(id))return;
            if(!same||!SameConnection(epoch,pendingLink))
            {
                Waiting(State.OtherNetwork,"连接已变化。等待原网络恢复，或手动核对后重新启用。");return;
            }
            if(after==State.Online)
            {
                var saved=LocalData.Load(LocalData.FileName);
                if(!saved.Enabled||!saved.NeedsReview||saved.MonitorOnly){timer.Stop();StopEvents();return;}
                await ConfirmOnline(saved,id,pendingLink,true,epoch);return;
            }
            if(after==State.Login||after==State.BadCredentials||after==State.Error)
            {
                StopForReview(LocalData.Load(LocalData.FileName),after==State.BadCredentials?
                    "E201  "+Portal.Describe(after):"E302  认证页未确认本次登录，请手动核实后重新启用。");
                return;
            }
            Waiting(after,Portal.Describe(after));
        }
        void Waiting(State state,string detail)
        {
            AdjustInterval(state);
            string text="E302  "+detail+" 仅核对结果，不重复提交。";
            ShowDiagnostics(state,text,false);Report(text,false);
        }
        async Task ConfirmOnline(Settings data,int id,string originalLink,bool attempted,int epoch)
        {
            if(attempted)
            {
                data.NeedsReview=false;LocalData.Save(LocalData.FileName,data);
            }
            pendingLink=null;
            if(campusOnly){Connected(State.Online,attempted);return;}
            bool restored=await watch.HasInternet();
            if(!Active(id))return;
            if(!SameConnection(epoch,originalLink))
            {
                Report("认证后网络已切换，将重新检测当前网络。",false);return;
            }
            if(restored){Connected(State.Online,attempted);return;}
            AdjustInterval(State.ExternalIssue);ShowDiagnostics(State.ExternalIssue,null,false);
            if(attempted)
            {
                reconnectCount++;
                ui.Statistics.Text="本次运行已重连 "+reconnectCount+" 次    ·    最近耗时 "+ElapsedText();
            }
            authenticatedWaiting=true;
            Report("校园网已认证，外网探测尚未通过。将继续检查。",true,attempted?Pref.Success:Pref.Recovery,
                "校园网已认证，外网待恢复",3);
        }
    }
}
