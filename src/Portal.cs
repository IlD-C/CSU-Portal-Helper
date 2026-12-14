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

    internal enum State { Online, Login, Unreachable, Unknown, OtherNetwork, Error, Internet, ExternalIssue }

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
            try
            {
                // No connection or adapter enumeration. Always query again, including
                // during confirmation and before a form submission (no saved route).
                var dest=new InetAddress {Family=2,V4=Destination};
                RouteRow route;
                InetAddress local;
                uint error=GetBestRoute2(IntPtr.Zero,0,IntPtr.Zero,ref dest,0,out route,out local);
                if(error==1168 || error==1231) return null;
                if(error!=0 || route.Luid==0 || local.Family!=2) return ManagedLink();
                var nic=new InterfaceRow{Luid=route.Luid};
                // MibIfEntryNormalWithoutStatistics: no traffic counters required.
                if(GetIfEntry2Ex(2,ref nic)!=0 || nic.Id==Guid.Empty || nic.Status==0 || nic.Type==0)
                    return ManagedLink();
                if(nic.Luid!=route.Luid || nic.Index!=route.Index) return null;
                var ip=new IPAddress((long)local.V4);
                var kind=LinkKind(nic.Type,nic.Status,ip);
                if(kind==null)return null;
                return kind+"|"+nic.Id.ToString("B").ToUpperInvariant()+"|"+ip;
            }
            catch(EntryPointNotFoundException) {return ManagedLink();}
            catch(DllNotFoundException) {return ManagedLink();}
            catch {return null;}
        }
        internal static string ManagedLink()
        {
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
                    var kind=LinkKind(adapter.NetworkInterfaceType,adapter.OperationalStatus,source);
                    if(kind==null) continue;
                    if(adapter.GetIPProperties().UnicastAddresses.Any(a=>source.Equals(a.Address)))
                        return kind+"|"+adapter.Id+"|"+source.ToString();
                }
            }
            catch { }
            return null;
        }
        internal static bool PortalAddresses(IPAddress[] addresses)
        {
            return addresses!=null && addresses.Length>0 && addresses.All(ip=>PortalIp.Equals(ip));
        }
        internal static async Task<bool> NetworkMatches()
        {
            var link=CurrentLink();
            if(link==null) return false;
            var lookup=Dns.GetHostAddressesAsync("portal.csu.edu.cn");
            if(!lookup.IsCompleted)
            {
                using(var timer=new CancellationTokenSource())
                {
                    if(await Task.WhenAny(lookup,Task.Delay(4000,timer.Token)).ConfigureAwait(false)!=lookup)
                        return false;
                    timer.Cancel();
                }
            }
            return PortalAddresses(await lookup.ConfigureAwait(false)) && link==CurrentLink();
        }
        internal static State Classify(string html)
        {
            string title=Regex.Match(html,@"(?is)<title\b[^>]*>\s*([^<]{1,100})</title>").Groups[1].Value.Trim();
            bool vendor=Regex.IsMatch(html,@"(?i)Dr\.COM(?:1\.0)?WebLoginID_\d\.htm");
            if (!vendor) return State.Unknown;
            if (Regex.IsMatch(title,@"注销|下线|已登录|登录成功|已在线") ||
                Regex.IsMatch(html,@"(?i)<!--\s*Dr\.COM(?:1\.0)?WebLoginID_[13]\.htm\s*-->"))
                return State.Online;
            if (Regex.IsMatch(title,@"失败|认证错误|验证码|异常|密码错误|拒绝") ||
                Regex.IsMatch(html,@"(?i)<!--\s*Dr\.COM(?:1\.0)?WebLoginID_2\.htm\s*-->"))
                return State.Error;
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
        internal static async Task<State> Check()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                if (!await NetworkMatches()) return State.OtherNetwork;
                var link=CurrentLink();
                if(link==null)return State.OtherNetwork;
                var client=PortalClient(link);
                using (var res=await client.GetAsync(Url))
                {
                    if(res.StatusCode!=HttpStatusCode.OK || !IsHome(res.RequestMessage.RequestUri.AbsoluteUri))
                        return State.Unknown;
                    var raw=await res.Content.ReadAsByteArrayAsync();
                    var type=res.Content.Headers.ContentType;
                    string enc=(type==null || String.IsNullOrWhiteSpace(type.CharSet)) ? "" : type.CharSet.Trim('"');
                    bool gb=enc.StartsWith("gb",StringComparison.OrdinalIgnoreCase)
                        || (enc=="" && Regex.IsMatch(Encoding.ASCII.GetString(raw),@"(?i)charset\s*=\s*['""]?gb"));
                    return Classify((gb ? Encoding.GetEncoding(936) : Encoding.UTF8).GetString(raw));
                }
            }
            catch { return State.Unreachable; }
        }
        internal static string Describe(State state)
        {
            switch(state) {
                case State.Internet: return "外网探测正常，无需重新登录。";
                case State.ExternalIssue: return "外网检测未通过，但校园网仍已认证，已跳过重登。";
                case State.Online: return "校园网已认证，无需重新登录。";
                case State.Login: return "认证页要求登录。";
                case State.Unreachable: return "暂时无法验证认证页，请检查网络和系统时间。";
                case State.OtherNetwork: return "未识别到使用 10.1.1.1 的校园有线网或 Wi-Fi，已跳过。";
                case State.Error: return "页面提示错误或需要验证，请手动处理。";
                default: return "页面无法识别或发生跳转，请手动查看认证页。";
            }
        }
    }
}







