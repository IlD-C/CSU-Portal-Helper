using System;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Collections.Generic;

namespace CsuAssist
{
    [DataContract]
    internal class Settings
    {
        [DataMember] internal string Account;
        [DataMember] internal string Password;
        [DataMember] internal string Carrier;
        [DataMember] internal bool Enabled;
        [DataMember] internal int IntervalSeconds;
        [DataMember] internal string PrimarySite;
        [DataMember] internal string SecondarySite;
        [DataMember] internal int TimeoutSeconds;
        [DataMember] internal int ConfirmCount;
        [DataMember] internal int ConfirmDelay;
        [DataMember] internal int Cooldown;
        [DataMember] internal bool MonitorOnly;
        [DataMember] internal bool HideOnClose;
        [DataMember] internal bool QuietMode;
        [DataMember(EmitDefaultValue=false)] internal int? Preferences;

        internal void Defaults()
        {
            if (String.IsNullOrWhiteSpace(PrimarySite)) {
                PrimarySite=Probe.First; SecondarySite=Probe.Second;
            }
            if (SecondarySite==null) SecondarySite="";
            if (IntervalSeconds<1 || IntervalSeconds>3600) IntervalSeconds=10;
            if (TimeoutSeconds<1 || TimeoutSeconds>15) TimeoutSeconds=2;
            if (ConfirmCount<2 || ConfirmCount>5) ConfirmCount=2;
            if (ConfirmDelay<1 || ConfirmDelay>60) ConfirmDelay=2;
            if (Cooldown<5 || Cooldown>180) Cooldown=30;
        }
        [DataMember] internal long LastAttempt;
        [DataMember] internal bool NeedsReview;
    }

    internal static class LocalData
    {
        internal static readonly string Root = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "CsuPortalHelper");
        internal static readonly string FileName = Path.Combine(Root, "settings.dpapi");
        internal static readonly string EventFile = Path.Combine(Root, "events.txt");
        internal static readonly string Link = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.Startup), "CsuPortalHelper.lnk");
        private static readonly byte[] Salt = Encoding.UTF8.GetBytes("CsuPortalHelper/v1");
        internal static Settings Load(string path)
        {
            if (!File.Exists(path)) return new Settings();
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(path),Salt,DataProtectionScope.CurrentUser);
            try
            {
                using (var stream = new MemoryStream(bytes,false))
                    return (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(stream);
            }
            finally { Array.Clear(bytes,0,bytes.Length); }
        }

        internal static void Save(string path,Settings s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] encrypted;
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(Settings)).WriteObject(stream,s);
                var data = stream.ToArray();
                try { encrypted=ProtectedData.Protect(data,Salt,DataProtectionScope.CurrentUser); }
                finally
                {
                    Array.Clear(data,0,data.Length);
                    Array.Clear(stream.GetBuffer(),0,(int)stream.Length);
                }
            }
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp,encrypted);
            if (File.Exists(path)) File.Replace(tmp,path,null);
            else File.Move(tmp,path);
        }
        internal static void SetStartup(bool value)
        {
            if (!value) { if(File.Exists(Link)) File.Delete(Link); return; }
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut = shell.CreateShortcut(Link);
            shortcut.TargetPath = System.Windows.Forms.Application.ExecutablePath;
            shortcut.Arguments = "--tray";
            shortcut.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
            shortcut.Description = "中南大学校园网助手（个人工具）";
            shortcut.Save();
        }
        // Only predefined, non-identifying status messages are passed here.
        internal static void Log(string text)
        {
            try
            {
                Directory.CreateDirectory(Root);
                var events = File.Exists(EventFile) ? File.ReadAllLines(EventFile, Encoding.UTF8) : new string[0];
                var recent = new List<string>(events.Skip(Math.Max(0,events.Length - 149)));
                recent.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text);
                File.WriteAllLines(EventFile,recent,Encoding.UTF8);
            }
            catch { }
        }
    }

    internal enum State
    {
        Online, Login, Unreachable, Unknown, OtherNetwork, Error, Internet, ExternalIssue,
        NoLink, DnsFailure, DnsMismatch, VpnRoute, ProxyRequired, PortalUnavailable,
        CertificateError, BadCredentials, InternetOnly
    }

    internal static class Portal
    {
        internal const string Url = "https://portal.csu.edu.cn/";
        internal static bool IsHome(string url)
        {
            return String.Equals(url,Url,StringComparison.OrdinalIgnoreCase);
        }
        internal static bool Allowed(string url)
        {
            Uri u;
            return Uri.TryCreate(url,UriKind.Absolute,out u) && u.Scheme == "https" &&
                u.Host == "portal.csu.edu.cn" && u.UserInfo.Length==0 &&
                (u.IsDefaultPort || u.Port == 802 || u.Port == 801);
        }
        // Apply the same address and interface checks on both paths.
        internal static string LinkKind(NetworkInterfaceType kind, OperationalStatus status, IPAddress source)
        {
            if (status!=OperationalStatus.Up || source==null || IPAddress.IsLoopback(source)) return null;
            var b=source.GetAddressBytes();
            if (b.Length!=4 || b[0]==0 || b[0]>=224 || (b[0]==169 && b[1]==254)) return null;
            if (kind==NetworkInterfaceType.Wireless80211) return "Wi-Fi";
            if (kind==NetworkInterfaceType.Ethernet || kind==NetworkInterfaceType.GigabitEthernet ||
                kind==NetworkInterfaceType.FastEthernetFx || kind==NetworkInterfaceType.FastEthernetT)
                if (b[0]==100 && b[1]>=64 && b[1]<=127) return "有线";
            return null;
        }
        // Windows SDK netioapi.h. These blittable projections reserve the entire
        // x64 record while only exposing the fields needed to check the route.
        [StructLayout(LayoutKind.Explicit,Size=28)]
        struct InetAddress
        {
            [FieldOffset(0)] public ushort Family;
            [FieldOffset(4)] public uint V4;
            [FieldOffset(8)] public ulong V6First;
            [FieldOffset(16)] public ulong V6Last;
            [FieldOffset(24)] public uint Scope;
        }
        [StructLayout(LayoutKind.Explicit,Size=104)]
        struct RouteRow
        {
            [FieldOffset(0)] public ulong Luid;
            [FieldOffset(8)] public uint Index;
        }
        [StructLayout(LayoutKind.Explicit,Size=1352)]
        struct InterfaceRow
        {
            [FieldOffset(0)] public ulong Luid;
            [FieldOffset(8)] public uint Index;
            [FieldOffset(12)] public Guid Id;
            // GUID end 28 + 2 WCHAR[257] + length + 2 byte[32] + MTU.
            [FieldOffset(1128)] public NetworkInterfaceType Type;
            [FieldOffset(1156)] public OperationalStatus Status;
        }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("iphlpapi.dll",ExactSpelling=true)]
        static extern uint GetBestRoute2(IntPtr luid,uint index,IntPtr source,ref InetAddress destination,
            uint options,out RouteRow route,out InetAddress sourceAddress);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("iphlpapi.dll",ExactSpelling=true)]
        static extern uint GetIfEntry2Ex(int level, ref InterfaceRow row);

        static readonly IPAddress PortalIp=IPAddress.Parse("10.1.1.1");
        static readonly uint Destination=BitConverter.ToUInt32(PortalIp.GetAddressBytes(),0);
        internal static string CurrentLink()
        {
            Guid ignored;
            bool tunnel;
            return ReadLink(out ignored,out tunnel);
        }
        static string ReadLink(out Guid adapterId,out bool tunnel)
        {
            adapterId=Guid.Empty;
            tunnel=false;
            try
            {
                // No connection or adapter enumeration. Always query again, including
                // during confirmation and before a form submission (no saved route).
                var dest=new InetAddress {Family=2,V4=Destination};
                RouteRow route;
                InetAddress local;
                uint error=GetBestRoute2(IntPtr.Zero,0,IntPtr.Zero,ref dest,0,out route,out local);
                if(error==1168 || error==1231) return null;
                if(error!=0 || route.Luid==0 || local.Family!=2) return ManagedLink(out adapterId,out tunnel);
                var nic=new InterfaceRow{Luid=route.Luid};
                // MibIfEntryNormalWithoutStatistics: no traffic counters required.
                if(GetIfEntry2Ex(2,ref nic)!=0 || nic.Id==Guid.Empty || nic.Status==0 || nic.Type==0)
                    return ManagedLink(out adapterId,out tunnel);
                if(nic.Luid!=route.Luid || nic.Index!=route.Index) return null;
                adapterId=nic.Id;
                tunnel=TunnelType(nic.Type);
                var ip=new IPAddress((long)local.V4);
                var kind=LinkKind(nic.Type,nic.Status,ip);
                if(kind==null)return null;
                return kind+"|"+nic.Id.ToString("B").ToUpperInvariant()+"|"+ip;
            }
            catch(EntryPointNotFoundException) {return ManagedLink(out adapterId,out tunnel);}
            catch(DllNotFoundException) {return ManagedLink(out adapterId,out tunnel);}
            catch {return null;}
        }
        internal static string ManagedLink()
        {
            Guid ignored;
            bool tunnel;
            return ManagedLink(out ignored,out tunnel);
        }
        static string ManagedLink(out Guid adapterId,out bool tunnel)
        {
            adapterId=Guid.Empty;
            tunnel=false;
            try
            {
                IPAddress source;
                using(var route=new System.Net.Sockets.UdpClient(System.Net.Sockets.AddressFamily.InterNetwork))
                {
                    route.Connect(PortalIp,443);
                    source=((IPEndPoint)route.Client.LocalEndPoint).Address;
                }
                foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if(!adapter.GetIPProperties().UnicastAddresses.Any(a=>source.Equals(a.Address)))continue;
                    Guid.TryParse(adapter.Id,out adapterId);
                    tunnel=TunnelType(adapter.NetworkInterfaceType);
                    var kind=LinkKind(adapter.NetworkInterfaceType,adapter.OperationalStatus,source);
                    if(kind!=null)return kind+"|"+adapter.Id+"|"+source.ToString();
                    return null;
                }
            }
            catch { }
            return null;
        }
        // Never retain adapter names, SSIDs, proxy addresses, credentials or PAC URLs.
        // The summary is invalidated on a network-change event. No registry polling,
        // proxy auto-discovery or repeated adapter scans on the normal monitoring path.
        internal sealed class NetworkSummary
        {
            internal bool Known, Wired, Wireless, Virtual, Tunnel, ProxyKnown, Proxy;
            internal readonly HashSet<Guid> TunnelIds=new HashSet<Guid>();
            internal int Stamp=Environment.TickCount;
            internal int LastOnlineTick;
            internal ulong ConfirmedInterface;
            internal string Hint()
            {
                var parts=new List<string>();
                if(!Known)parts.Add("网卡状态未知");
                else {
                    if(Wired)parts.Add("有线已连接");
                    if(Wireless)parts.Add("Wi-Fi 已连接");
                    if(!Wired && !Wireless)parts.Add("未检测到活动有线或 Wi-Fi");
                    if(Tunnel)parts.Add("有隧道或疑似 VPN");
                    else if(Virtual)parts.Add("有虚拟网卡");
                }
                parts.Add(!ProxyKnown?"代理状态未知":Proxy?"已配置代理或 PAC":"未检测到手动代理或 PAC");
                return String.Join(" · ",parts);
            }
        }
        static readonly object SummaryLock=new object();
        static NetworkSummary summary;
        internal static void InvalidateNetworkCache()
        {
            lock(SummaryLock) summary=null;
        }
        static bool TunnelType(NetworkInterfaceType type)
        {
            return type==NetworkInterfaceType.Tunnel || type==NetworkInterfaceType.Ppp;
        }
        internal static void AddAdapter(NetworkSummary info,Guid id,NetworkInterfaceType type,
            OperationalStatus status,string description)
        {
            if(status!=OperationalStatus.Up || type==NetworkInterfaceType.Loopback)return;
            string name=description??"";
            if(TunnelType(type) || Regex.IsMatch(name,@"(?i)vpn|wireguard|wintun|tap-windows|tailscale|zerotier|tun adapter|clash|sing-box"))
            {
                info.Tunnel=true;
                if(id!=Guid.Empty)info.TunnelIds.Add(id);
                return;
            }
            if(Regex.IsMatch(name,@"(?i)virtual|hyper-v|vmware|vbox|wi-fi direct|虚拟"))
            {
                info.Virtual=true;
                return;
            }
            if(type==NetworkInterfaceType.Wireless80211)info.Wireless=true;
            else if(type==NetworkInterfaceType.Ethernet || type==NetworkInterfaceType.GigabitEthernet ||
                type==NetworkInterfaceType.FastEthernetFx || type==NetworkInterfaceType.FastEthernetT)info.Wired=true;
        }
        static NetworkSummary ReadSummary()
        {
            var info=new NetworkSummary();
            try
            {
                foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    Guid id;
                    Guid.TryParse(nic.Id,out id);
                    AddAdapter(info,id,nic.NetworkInterfaceType,nic.OperationalStatus,nic.Description);
                }
                info.Known=true;
            }
            catch { }
            // Read explicit WinINet settings only; never fetch or execute a configuration script.
            try
            {
                using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Internet Settings",false))
                {
                    if(key!=null)
                    {
                        info.Proxy=Object.Equals(key.GetValue("ProxyEnable",0),1) ||
                            !String.IsNullOrWhiteSpace(key.GetValue("AutoConfigURL",null,
                                Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
                        info.ProxyKnown=true;
                    }
                }
            }
            catch { }
            return info;
        }
        static NetworkSummary Summary(bool refreshIfOld)
        {
            lock(SummaryLock)
            {
                if(summary==null || unchecked((uint)(Environment.TickCount-summary.Stamp))>=(refreshIfOld?30000u:120000u))
                    summary=ReadSummary();
                return summary;
            }
        }
        internal static string NetworkHint() {return Summary(true).Hint();}
        internal static bool HasProxyOrTunnel()
        {
            var info=Summary(true);
            return info.Proxy || info.Tunnel;
        }
        // IP Helper only calculates the OS route. Never bind, replace routes, or override VPN settings.
        static ulong RouteFor(IPAddress address)
        {
            var bytes=address.GetAddressBytes();
            var dest=new InetAddress();
            if(bytes.Length==4)
            {
                dest.Family=2;
                dest.V4=BitConverter.ToUInt32(bytes,0);
            }
            else
            {
                dest.Family=23;
                dest.V6First=BitConverter.ToUInt64(bytes,0);
                dest.V6Last=BitConverter.ToUInt64(bytes,8);
                dest.Scope=(uint)address.ScopeId;
            }
            RouteRow row;
            InetAddress local;
            return GetBestRoute2(IntPtr.Zero,0,IntPtr.Zero,ref dest,0,out row,out local)==0 ? row.Luid : 0;
        }
        internal static bool MayUseOtherRoute(NetworkSummary info,IPAddress[] targets,Func<IPAddress,ulong> route)
        {
            // Even when the probe succeeded the gateway may be reachable on another interface.
            if(!info.Known || info.Tunnel || targets==null || targets.Length==0 || targets.Length>12)return true;
            ulong local=route(PortalIp);
            if(local==0)return true;
            // The HTTP probes do not use the Windows proxy. When an explicit
            // proxy is configured, require a recent positive portal check on
            // the same adapter, but always compare current routes below.
            if(info.Proxy && (info.ConfirmedInterface!=local ||
                unchecked((uint)(Environment.TickCount-info.LastOnlineTick))>=60000u))return true;
            bool found=false;
            foreach(var target in targets)
            {
                ulong outgoing=route(target);
                if(outgoing==0)continue;
                if(outgoing!=local)return true;
                found=true;
            }
            return !found;
        }
        internal static bool NeedsPortalCheck(IPAddress[] targets)
        {
            try {return MayUseOtherRoute(Summary(false),targets,RouteFor);}
            catch {return true;}
        }
        internal static bool PortalAddresses(IPAddress[] addresses)
        {
            return addresses!=null && addresses.Length>0 && addresses.All(ip=>PortalIp.Equals(ip));
        }
        internal static async Task<bool> NetworkMatches()
        {
            var issue=await NetworkIssue().ConfigureAwait(false);
            return !issue.HasValue;
        }
        internal static State? LinkIssue(NetworkSummary info,string link,Guid id,bool tunnel)
        {
            if(tunnel || info.TunnelIds.Contains(id))return State.VpnRoute;
            if(link!=null)return null;
            if(info.Known && !info.Wired && !info.Wireless && !info.Tunnel)return State.NoLink;
            return State.OtherNetwork;
        }
        internal static State? DnsIssue(IPAddress[] ips)
        {
            if(ips==null || ips.Length==0)return State.DnsFailure;
            if(!PortalAddresses(ips))return State.DnsMismatch;
            return null;
        }
        internal static async Task<State?> NetworkIssue()
        {
            Guid id;
            bool tunnel;
            var link=ReadLink(out id,out tunnel);
            var issue=LinkIssue(Summary(link==null),link,id,tunnel);
            if(issue.HasValue)return issue;
            try
            {
                var lookup=Dns.GetHostAddressesAsync("portal.csu.edu.cn");
                if(!lookup.IsCompleted)
                {
                    using(var timer=new CancellationTokenSource())
                    {
                        if(await Task.WhenAny(lookup,Task.Delay(4000,timer.Token)).ConfigureAwait(false)!=lookup)
                        {
                            ObserveLookup(lookup);
                            return State.DnsFailure;
                        }
                        timer.Cancel();
                    }
                }
                var ips=await lookup.ConfigureAwait(false);
                if(link!=CurrentLink())return State.OtherNetwork;
                return DnsIssue(ips);
            }
            catch {return State.DnsFailure;}
        }
        static void ObserveLookup(Task task)
        {
            // The .NET Framework DNS call can finish after our timeout.
            task.ContinueWith(t=>{var ignored=t.Exception;},CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        }
        static bool CredentialMessage(string text)
        {
            if(String.IsNullOrWhiteSpace(text) || text.Length>120)return false;
            string message=Regex.Replace(WebUtility.HtmlDecode(text),@"\s+","");
            return Regex.IsMatch(message,@"^(?:(?:登录|认证|登陆)失败[：:,，。！!]?|错误[：:])?(?:(?:用户(?:名)?|账[户号]|帐号)(?:或(?:密码|口令))?|密码|口令)(?:有误|错误|不正确|不匹配|不存在)[。！!]?$") ||
                Regex.IsMatch(message,@"(?i)^(?:incorrectpassword|invalidpassword|invalidusernameorpassword)[.!]?$");
        }
        internal static State Classify(string html)
        {
            if(String.IsNullOrWhiteSpace(html))return State.Unknown;
            string title=Regex.Match(html,@"(?is)<title\b[^>]*>\s*([^<]{1,100})</title>").Groups[1].Value.Trim();
            bool vendor=Regex.IsMatch(html,@"(?i)Dr\.COM(?:1\.0)?WebLoginID_\d\.htm");
            if (!vendor) return State.Unknown;
            // A generic failure, help text, script or HTTP rejection is not evidence of a bad password.
            if(CredentialMessage(title))return State.BadCredentials;
            if (Regex.IsMatch(title,@"失败|认证错误|验证码|异常|密码错误|拒绝") ||
                Regex.IsMatch(html,@"(?i)<!--\s*Dr\.COM(?:1\.0)?WebLoginID_2\.htm\s*-->"))
            {
                // Without the browser's computed styles, accept a plain standalone error only.
                // Mixed content, hidden nodes and banks of possible errors stay generic.
                string body=Regex.Replace(html,@"(?is)<!--.*?-->|<(head|title|script|style|template|noscript)\b[^>]*>.*?</\1\s*>","");
                if(!Regex.IsMatch(body,@"(?is)<[^>]*(?:\bhidden\b|display\s*:\s*none|visibility\s*:\s*collapse)") &&
                    CredentialMessage(Regex.Replace(body,@"<[^>]*>"," ")))return State.BadCredentials;
                return State.Error;
            }
            if (Regex.IsMatch(title,@"注销|下线|已登录|登录成功|已在线") ||
                Regex.IsMatch(html,@"(?i)<!--\s*Dr\.COM(?:1\.0)?WebLoginID_[13]\.htm\s*-->"))
                return State.Online;
            if (Regex.IsMatch(html,@"(?i)<!--\s*Dr\.COM(?:1\.0)?WebLoginID_0\.htm\s*-->") ||
                (Regex.IsMatch(title, @"登录|登陆|网络认证|上网认证|中南大学") &&
                 Regex.IsMatch(html,@"(?i)\bpage\.run\(\s*0\s*\)|authuserfield|name\s*=\s*['""]DDDDD")))
                return State.Login;
            return State.Unknown;
        }
        // The portal client never uses cookies, credentials or redirects. Limit its
        // connection pool to the current route to avoid reusing it after roaming.
        static HttpClient portalClient;
        static string portalLink;
        static HttpClient PortalClient(string link)
        {
            if(portalClient!=null && portalLink==link)return portalClient;
            if(portalClient!=null)portalClient.Dispose();
            var handler=new HttpClientHandler {
                AllowAutoRedirect=false, UseCookies=false, UseProxy=false, UseDefaultCredentials=false
            };
            var client=new HttpClient(handler);
            client.Timeout=TimeSpan.FromSeconds(8);
            client.MaxResponseContentBufferSize=256*1024;
            client.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache=true };
            portalLink=link;portalClient=client;
            return client;
        }
        internal static State? HttpIssue(int code)
        {
            if(code==200)return null;
            if(code==407)return State.ProxyRequired;
            if(code==408 || code==429 || (code>=500 && code<600))return State.PortalUnavailable;
            return State.Unknown;
        }
        internal static State RequestIssue(Exception ex)
        {
            for(var e=ex;e!=null;e=e.InnerException)
            {
                if(e is System.Security.Authentication.AuthenticationException)return State.CertificateError;
                var web=e as WebException;
                if(web==null)continue;
                switch(web.Status)
                {
                    case WebExceptionStatus.NameResolutionFailure:return State.DnsFailure;
                    case WebExceptionStatus.ProxyNameResolutionFailure:return State.ProxyRequired;
                    case WebExceptionStatus.TrustFailure:
                    case WebExceptionStatus.SecureChannelFailure:return State.CertificateError;
                }
            }
            return State.PortalUnavailable;
        }
        static IPEndPoint PortalPeer(ServicePoint point,IPEndPoint peer,int attempt)
        {
            if(peer==null || !PortalIp.Equals(peer.Address))throw new InvalidOperationException();
            return null;
        }
        internal static async Task<State> Check()
        {
            try
            {
                var observed=Summary(false);
                observed.ConfirmedInterface=0;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                var issue=await NetworkIssue();
                if(issue.HasValue)return issue.Value;
                var link=CurrentLink();
                if(link==null)return State.OtherNetwork;
                ServicePointManager.FindServicePoint(new Uri(Url),null).BindIPEndPointDelegate=PortalPeer;
                var client=PortalClient(link);
                using (var res=await client.GetAsync(Url))
                {
                    if(link!=CurrentLink())return State.OtherNetwork;
                    if(!IsHome(res.RequestMessage.RequestUri.AbsoluteUri))return State.Unknown;
                    issue=HttpIssue((int)res.StatusCode);
                    if(issue.HasValue)return issue.Value;
                    var raw=await res.Content.ReadAsByteArrayAsync();
                    var type=res.Content.Headers.ContentType;
                    string enc=(type==null || String.IsNullOrWhiteSpace(type.CharSet)) ? "" : type.CharSet.Trim('"');
                    bool gb=enc.StartsWith("gb",StringComparison.OrdinalIgnoreCase)
                        || (enc=="" && Regex.IsMatch(Encoding.ASCII.GetString(raw),@"(?i)charset\s*=\s*['""]?gb"));
                    var status=Classify((gb ? Encoding.GetEncoding(936) : Encoding.UTF8).GetString(raw));
                    if(status==State.Online && observed.Proxy && !observed.Tunnel && link==CurrentLink())
                    {
                        observed.LastOnlineTick=Environment.TickCount;
                        observed.ConfirmedInterface=RouteFor(PortalIp);
                    }
                    return status;
                }
            }
            catch(Exception ex) { return RequestIssue(ex); }
        }
        internal static string Describe(State state)
        {
            switch(state) {
                case State.Internet: return "外网探测正常，无需重新登录。";
                case State.InternetOnly: return "外网可用，校园网仍要求认证。已跳过自动登录，请留意其他网卡或 VPN。";
                case State.ExternalIssue: return "外网检测未通过，但校园网仍已认证，已跳过重登。";
                case State.Online: return "校园网已认证，无需重新登录。";
                case State.Login: return "认证页要求登录。";
                case State.Unreachable: return "暂时无法验证认证页，请检查网络和系统时间。";
                case State.NoLink: return "未检测到活动有线或 Wi-Fi，请检查网线或无线连接。";
                case State.OtherNetwork: return "未识别到校园网连接，请检查接入网络和路由。";
                case State.DnsFailure: return "学校认证域名解析超时或失败，请检查 DNS 和网络。";
                case State.DnsMismatch: return "学校认证域名未仅解析到 10.1.1.1，已跳过登录。";
                case State.VpnRoute: return "认证入口可能经 VPN 或隧道访问，请核对路由。";
                case State.ProxyRequired: return "代理连接失败或要求身份验证，请检查代理设置。";
                case State.PortalUnavailable: return "认证站暂时无响应或服务不可用。";
                case State.CertificateError: return "认证站 HTTPS 校验失败，请检查系统时间与证书。";
                case State.BadCredentials: return "认证页明确提示账号或密码有误，请核对后再启用。";
                case State.Error: return "页面提示错误或需要验证，请手动处理。";
                default: return "页面无法识别或发生跳转，请手动查看认证页。";
            }
        }
    }
}







