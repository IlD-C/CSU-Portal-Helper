using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace CsuAssist
{
    // A probe is always anonymous. Never send portal data to a connectivity endpoint.
    internal static class Probe
    {
        internal const string First = "https://connect.rom.miui.com/generate_204";
        internal const string Second = "https://connectivitycheck.platform.hicloud.com/generate_204";
        static readonly HttpClient Client = CreateClient();

        static readonly string[] LocalNames = {
            "localhost", "local", "localdomain", "home", "lan", "corp", "internal", "intranet",
            "test", "invalid", "example", "arpa", "onion", "alt", "csu.edu.cn"
        };

        // No DNS or network traffic while editing the settings.
        internal static bool Normalize(string raw, out string canonical, out string error)
        {
            canonical = "";
            string s = (raw ?? "").Trim();
            error = "请输入检测网址。";
            if (s.Length == 0) return false;
            error = "请输入有效的公网域名或 HTTPS 网址。";
            if (s.Length > 2048 || s.Contains("\\") || s.Any(c => Char.IsControl(c) || Char.IsWhiteSpace(c)))
                return false;
            if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (s.Contains("://")) { error = "检测网址只支持 HTTPS。"; return false; }
                s = "https://" + s;
            }
            if (s.Contains("?") || s.Contains("#"))
            {
                error = "请移除网址中的查询参数和片段。";
                return false;
            }
            string authority = s.Substring(8).Split('/')[0];
            if (authority.Contains("@")) { error = "网址中不能包含账号或密码。"; return false; }
            if (authority.EndsWith(":443", StringComparison.Ordinal))
                authority = authority.Substring(0, authority.Length - 4);
            if (authority.Contains(":")) { error = "请使用公网域名和默认 HTTPS 端口。"; return false; }
            if (authority.Length == 0 || authority.Contains("%")) return false;
            string host;
            try { host = new IdnMapping { UseStd3AsciiRules=true }.GetAscii(authority).ToLowerInvariant(); }
            catch (ArgumentException) { return false; }
            string[] labels = host.Split('.');
            if (host.Length > 253 || labels.Length < 2 || labels.Any(x => x.Length == 0 || x.Length > 63) ||
                labels.Last().Length < 2 || !labels.Last().Any(Char.IsLetter) ||
                Uri.CheckHostName(host) != UriHostNameType.Dns ||
                LocalNames.Any(x => host == x || host.EndsWith("." + x, StringComparison.Ordinal)))
            {
                error = "请使用学校以外的公网域名，不能使用 IP 地址或内网域名。";
                return false;
            }
            int slash = s.IndexOf('/', 8);
            Uri uri;
            if (!Uri.TryCreate("https://" + host + (slash < 0 ? "/" : s.Substring(slash)), UriKind.Absolute, out uri) ||
                uri.Host != host || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0) return false;
            canonical = uri.AbsoluteUri;
            error = "";
            return true;
        }

        internal static bool PublicAddress(IPAddress address)
        {
            if (address == null || IPAddress.IsLoopback(address)) return false;
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            byte[] b = address.GetAddressBytes();
            if (b.Length == 4)
            {
                // Private, shared, loopback, link-local, documentation, test and reserved ranges.
                return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224 ||
                    (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||
                    (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                    (b[0] == 192 && (b[1] == 168 || (b[1] == 0 && (b[2] == 0 || b[2] == 2)) ||
                        (b[1] == 88 && b[2] == 99))) ||
                    (b[0] == 198 && (b[1] == 18 || b[1] == 19 || (b[1] == 51 && b[2] == 100))) ||
                    (b[0] == 203 && b[1] == 0 && b[2] == 113));
            }
            // Global unicast only, excluding special-use, documentation and 6to4 prefixes.
            return b.Length == 16 && (b[0] & 0xe0) == 0x20 && address.ScopeId == 0 &&
                !(b[0] == 0x20 && b[1] == 1 && (b[2] < 2 || (b[2] == 0x0d && b[3] == 0xb8))) &&
                !(b[0] == 0x20 && b[1] == 2) &&
                !(b[0] == 0x3f && b[1] == 0xff && (b[2] & 0xf0) == 0);
        }

        // .NET Framework resolves names again when opening a socket. Recheck that address too.
        static IPEndPoint CheckPeer(ServicePoint point, IPEndPoint peer, int attempt)
        {
            if (peer == null || !PublicAddress(peer.Address)) throw new InvalidOperationException();
            return null;
        }

        static HttpClient CreateClient()
        {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var handler = new HttpClientHandler {
                AllowAutoRedirect=false, UseCookies=false, UseProxy=false,
                UseDefaultCredentials=false, PreAuthenticate=false
            };
            var http=new HttpClient(handler);
            http.Timeout=Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue {
                NoCache=true, NoStore=true
            };
            return http;
        }

        sealed class Result
        {
            internal readonly bool Ok;
            internal readonly string Text;
            internal readonly IPAddress[] Targets;
            internal Result(string text, bool ok=false,IPAddress[] targets=null)
            { Text=text; Ok=ok; Targets=targets; }
        }

        internal static bool Accept(string url, int code)
        {
            return (url == First || url == Second) ? code == 204 : code >= 200 && code < 300;
        }

        static async Task<Result> Request(Uri uri, CancellationToken token)
        {
            try
            {
                var elapsed = Stopwatch.StartNew();
                var ips = await Dns.GetHostAddressesAsync(uri.Host).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (ips.Length == 0) return new Result("域名解析失败");
                if (!ips.All(PublicAddress)) return new Result("域名解析到了非公网地址");
                var point = ServicePointManager.FindServicePoint(uri, null);
                point.BindIPEndPointDelegate = CheckPeer;
                using (var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false))
                {
                    int code = (int)response.StatusCode;
                    if (response.RequestMessage.RequestUri.AbsoluteUri != uri.AbsoluteUri ||
                        (code >= 300 && code < 400)) return new Result(code + " · 跳转");
                    if (Accept(uri.AbsoluteUri, code))
                        return new Result(code + " · " + elapsed.ElapsedMilliseconds + " ms", true,ips);
                    return new Result(code + (code >= 200 && code < 300 ? " · 预期 204" : " · 请求未通过"));
                }
            }
            catch (OperationCanceledException) { return new Result("超时"); }
            catch (System.Net.Sockets.SocketException) { return new Result("域名解析失败"); }
            catch (Exception ex)
            {
                for (Exception e = ex; e != null; e = e.InnerException)
                {
                    var web = e as WebException;
                    if (web == null) continue;
                    if (web.Status == WebExceptionStatus.Timeout) return new Result("超时");
                    if (web.Status == WebExceptionStatus.NameResolutionFailure) return new Result("域名解析失败");
                    if (web.Status == WebExceptionStatus.TrustFailure || web.Status == WebExceptionStatus.SecureChannelFailure)
                        return new Result("HTTPS 安全连接失败");
                }
                return new Result("连接失败");
            }
        }

        static async Task<Result> Measure(string url, int timeoutSeconds)
        {
            string canonical, error;
            if (!Normalize(url, out canonical, out error)) return new Result(error);
            return await MeasureUri(new Uri(canonical),timeoutSeconds).ConfigureAwait(false);
        }

        // Build URI objects once when a saved pair of sites is applied. DNS and
        // the concrete destination address are still verified for every request.
        internal static Func<string,Task<bool>> Prepare(string main,string backup,int timeoutSeconds,
            Action<IPAddress[]> observe=null)
        {
            var a=new Uri(main);
            var b=String.IsNullOrEmpty(backup) ? null : new Uri(backup);
            return async site=>{
                var address=site==main ? a : (site==backup ? b : null);
                if(address==null) return false;
                var result=await MeasureUri(address,timeoutSeconds).ConfigureAwait(false);
                if(observe!=null)observe(result.Targets);
                return result.Ok;
            };
        }
        static async Task<Result> MeasureUri(Uri target,int timeoutSeconds)
        {
            using (var cancel = new CancellationTokenSource())
            {
                // Bound the whole check, including DNS which cannot be cancelled on .NET Framework.
                var deadline = Task.Delay(1000*Math.Max(1, Math.Min(15, timeoutSeconds)), cancel.Token);
                var request = Request(target, cancel.Token);
                if (await Task.WhenAny(request, deadline).ConfigureAwait(false) == request)
                {
                    var result=await request.ConfigureAwait(false);
                    cancel.Cancel();
                    return result;
                }
                cancel.Cancel();
                return new Result("超时");
            }
        }

        internal static async Task<string> Test(string url, int timeoutSeconds)
        {
            return (await Measure(url, timeoutSeconds).ConfigureAwait(false)).Text;
        }
        internal static Task<bool> Reach(string url) { return Reach(url, 2); }
        internal static async Task<bool> Reach(string url, int timeoutSeconds)
        {
            return (await Measure(url, timeoutSeconds).ConfigureAwait(false)).Ok;
        }
    }

    internal sealed class Watch
    {
        readonly Func<Task<State?>> networkIssue;
        readonly Func<bool> verifyRoute;
        readonly Func<string,Task<bool>> probe;
        readonly Func<Task<State>> portal;
        readonly string primary, secondary;
        readonly Func<DateTime> utcNow;
        DateTime tryPrimaryAt;
        internal bool? RouteNeedsReview {get;private set;}
        internal Watch() : this(Probe.First,Probe.Second,2) { }
        internal Watch(string primary,string secondary,int timeoutSeconds)
            : this(primary,secondary,null,null,Portal.Check,() => DateTime.UtcNow)
        {
            IPAddress[] targets=null;
            this.networkIssue=Portal.NetworkIssue;
            this.probe=Probe.Prepare(this.primary,this.secondary,timeoutSeconds,ips=>targets=ips);
            this.verifyRoute=()=>Portal.NeedsPortalCheck(targets);
        }
        internal Watch(Func<Task<bool>> matches, Func<string,Task<bool>> probe, Func<Task<State>> portal)
            : this(Probe.First,Probe.Second,matches,probe,portal,() => DateTime.UtcNow) { }
        internal Watch(string primary, string secondary, Func<Task<bool>> matches, Func<string,Task<bool>> probe,
            Func<Task<State>> portal, Func<DateTime> utcNow,Func<bool> verifyRoute=null)
        {
            string error;
            if (!Probe.Normalize(primary, out this.primary, out error)) throw new ArgumentException(error);
            if (!String.IsNullOrWhiteSpace(secondary) && !Probe.Normalize(secondary, out this.secondary, out error))
                throw new ArgumentException(error);
            if (this.primary == this.secondary) this.secondary = null;
            if(matches!=null)this.networkIssue=async ()=>await matches()?(State?)null:State.OtherNetwork;
            this.verifyRoute=verifyRoute??(()=>true);
            this.probe=probe; this.portal=portal;
            this.utcNow=utcNow;
        }
        internal async Task<bool> HasInternet()
        {
            if (secondary == null) return await probe(primary);
            var remaining = tryPrimaryAt - utcNow();
            if (remaining > TimeSpan.Zero && remaining <= TimeSpan.FromMinutes(5))
            {
                if (await probe(secondary)) return true;
                tryPrimaryAt = DateTime.MinValue;
                return await probe(primary);
            }
            tryPrimaryAt = DateTime.MinValue;
            if (await probe(primary)) return true;
            if (!await probe(secondary)) return false;
            tryPrimaryAt = utcNow().AddMinutes(5);
            return true;
        }
        internal Task<State> Check(bool campusOnly) {return Check(campusOnly,false);}
        internal async Task<State> Check(bool campusOnly,bool preferCampus,bool skipIfReachable=false)
        {
            RouteNeedsReview=null;
            try
            {
                var issue=await networkIssue();
                if(issue.HasValue)return issue.Value;
                if (campusOnly) return await portal();
                if (await HasInternet())
                {
                    if(!preferCampus)return State.Internet;
                    RouteNeedsReview=verifyRoute();
                    if(!RouteNeedsReview.Value)return State.Internet;
                    // A healthy public endpoint on another interface is not proof of campus login.
                    State campus=await portal();
                    // A successful public probe vetoes automatic submission even
                    // when the campus portal on another route still shows a form.
                    return skipIfReachable && campus==State.Login ? State.InternetOnly : campus;
                }
                State state=await portal();
                return state==State.Online ? State.ExternalIssue : state;
            }
            catch { return State.Unreachable; }
        }
        // "Check only" always looks at the portal and never initiates sign-in.
        internal async Task<string> Diagnose(bool campusOnly,Action<State> observe=null)
        {
            RouteNeedsReview=null;
            try
            {
                var issue=await networkIssue();
                if(issue.HasValue)
                {
                    if(observe!=null)observe(issue.Value);
                    return Portal.Describe(issue.Value);
                }
                var status=portal();
                bool reachable=!campusOnly && await HasInternet();
                if(reachable)RouteNeedsReview=verifyRoute();
                var state=await status;
                if(observe!=null)observe(state);
                if(campusOnly)return Portal.Describe(state);
                if (!reachable && state==State.Online) return Portal.Describe(State.ExternalIssue);
                return (reachable ? "外网探测正常。" : "外网探测未通过。")+Portal.Describe(state);
            }
            catch { return Portal.Describe(State.Unreachable); }
        }
    }
}

