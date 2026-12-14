using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Reflection;
using System.Drawing;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace CsuAssist
{
    internal static class Browser
    {
        static string Script()
        {
            using (var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("form.js"))
            using (var reader=new StreamReader(source,Encoding.UTF8)) return reader.ReadToEnd();
        }
        static string Quote(string s) { return new JavaScriptSerializer().Serialize(s); }
        static async Task<T> Limit<T>(Task<T> task,int timeout)
        {
            if (await Task.WhenAny(task,Task.Delay(timeout))!=task) throw new TimeoutException();
            return await task;
        }

        static string Failure(CoreWebView2WebErrorStatus error)
        {
            switch(error)
            {
                case CoreWebView2WebErrorStatus.ConnectionAborted:
                case CoreWebView2WebErrorStatus.ConnectionReset:
                case CoreWebView2WebErrorStatus.Disconnected:
                case CoreWebView2WebErrorStatus.Timeout:
                case CoreWebView2WebErrorStatus.ServerUnreachable:
                case CoreWebView2WebErrorStatus.CannotConnect:
                case CoreWebView2WebErrorStatus.HostNameNotResolved: return "network";
                case CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired: return "proxy";
                case CoreWebView2WebErrorStatus.ValidAuthenticationCredentialsRequired: return "httpauth";
                case CoreWebView2WebErrorStatus.RedirectFailed: return "redirect";
                case CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect:
                case CoreWebView2WebErrorStatus.CertificateExpired:
                case CoreWebView2WebErrorStatus.ClientCertificateContainsErrors:
                case CoreWebView2WebErrorStatus.CertificateRevoked:
                case CoreWebView2WebErrorStatus.CertificateIsInvalid: return "certificate";
                default: return "navigation";
            }
        }
        // Only return fixed categories. Never log a portal message, URL or request.
        internal static string DialogReason(string text)
        {
            string s=text??"";
            if(Regex.IsMatch(s,"验证码|动态码|动态口令|短信验证|二次验证|人机验证|captcha",RegexOptions.IgnoreCase))return "challenge";
            if(Regex.IsMatch(s,@"(?:账号|帐号|账户|用户名)(?:或密码)?(?:有误|错误|不正确|不存在)|用户名或口令错误|invalid username or password",RegexOptions.IgnoreCase))return "credentials";
            if(Regex.IsMatch(s,"欠费|余额不足|费用不足|流量用尽"))return "balance";
            if(Regex.IsMatch(s,"终端数量|在线数量|上限|同时在线|设备数|多终端"))return "devices";
            if(Regex.IsMatch(s,"运营商|未绑定|绑定失败"))return "provider";
            if(Regex.IsMatch(s,"锁定|冻结|禁用|停用|过期"))return "restricted";
            if(Regex.IsMatch(s,"密码错误|密码不正确|密码不匹配|密码有误|用户不存在|账号不存在|用户名错误|口令错误|密码为空|incorrect password|invalid password",RegexOptions.IgnoreCase))return "credentials";
            return "dialog";
        }
        // Inspect only the visible error panel. Return an enum, never the text,
        // markup, entered data, cookies, or a server response to the host.
        const string InlineResult=@"(()=>{
            if(window.top!==window||location.protocol!=='https:'||location.hostname!=='portal.csu.edu.cn')return '';
            const visible=e=>{
                if(!e.getClientRects().length)return false;
                for(let n=e;n;n=n.parentElement){
                    const style=getComputedStyle(n);
                    if(n.hidden||n.inert||n.getAttribute('aria-hidden')==='true'||style.display==='none'||
                        style.visibility!=='visible'||Number(style.opacity)===0)return false;
                }
                return true;
            };
            const notices=document.querySelectorAll('[role=alert],[role=alertdialog],.layui-layer-content,.error,.error-msg,.error-message,#errorMsg,#error_message,.el-message__content');
            for(const n of [...notices].slice(0,25)){
                if(!visible(n))continue;
                const t=(n.innerText||'').replace(/\s+/g,'');
                if(!t||t.length>150)continue;
                if(/验证码|动态码|二次验证|短信验证/.test(t))return 'challenge';
                if(/^(?:(?:登录|认证|登陆)失败[：:,，。！!]?)?(?:(?:用户名?|账[户号]|帐号)(?:或(?:密码|口令))?|密码|口令)(?:有误|错误|不正确|不匹配|不存在)[。！!]?$/i.test(t)||
                    /^(?:incorrectpassword|invalidpassword|invalidusernameorpassword)[.!]?$/i.test(t))return 'credentials';
                if(/欠费|余额不足|流量用尽/.test(t))return 'balance';
                if(/设备数.{0,8}上限|在线数量.{0,6}上限|超出.{0,6}终端数量/.test(t))return 'devices';
                if(/运营商.{0,8}(未绑定|绑定失败|错误)|未绑定运营商|请选择运营商/.test(t))return 'provider';
                if(/账号.{0,5}(锁定|已冻结|已过期|已停用)/.test(t))return 'restricted';
            }
            return '';
        })()";
        static async Task<string> InlineFailure(CoreWebView2 view)
        {
            if(!Portal.Allowed(view.Source))return null;
            try
            {
                string code=await Limit(view.ExecuteScriptAsync(InlineResult),1500);
                switch(code)
                {
                    case "\"credentials\"":return "credentials";
                    case "\"challenge\"":return "challenge";
                    case "\"balance\"":return "balance";
                    case "\"provider\"":return "provider";
                    case "\"devices\"":return "devices";
                    case "\"restricted\"":return "restricted";
                    default:return null;
                }
            }
            catch {return null;}
        }
        static string FormCode(string result)
        {
            switch(result)
            {
                case "\"carrier\"":return "carrier";
                case "\"carrierRequired\"":return "carrierRequired";
                case "\"carrierNone\"":return "carrierNone";
                case "\"carrierHidden\"":return "carrierHidden";
                case "\"carrierOutside\"":return "carrierOutside";
                case "\"carrierCustom\"":return "carrierCustom";
                case "\"carrierMissing\"":return "carrierMissing";
                case "\"carrierDisabled\"":return "carrierDisabled";
                case "\"carrierAmbiguous\"":return "carrierAmbiguous";
                case "\"carrierChanged\"":return "carrierChanged";
                case "\"challenge\"":return "challenge";
                case "\"unexpected\"":return "unexpected";
                case "\"blocked\"":return "form";
                case "\"missing\"":return "missing";
                case "\"clicked\"":return "clicked";
                default:return "unconfirmed";
            }
        }

        // A manual inspection supplies no credentials and no beforeFill callback.
        internal static async Task<string> Run(IntPtr owner,string dataPath,Settings request,Func<bool> stillActive,
            Action beforeFill,Func<Task<bool>> confirmNetwork=null)
        {
            var env=await Limit(CoreWebView2Environment.CreateAsync(null,dataPath,null),15000);
            var opts=env.CreateCoreWebView2ControllerOptions();
            opts.IsInPrivateModeEnabled=true;
            var controller=await Limit(env.CreateCoreWebView2ControllerAsync(owner,opts),15000);
            try
            {
                controller.IsVisible=false;
                controller.Bounds=new Rectangle(0,0,1280,860);
                var view=controller.CoreWebView2;
                var settings=view.Settings;
                settings.IsPasswordAutosaveEnabled=false;
                settings.IsGeneralAutofillEnabled=false;
                settings.IsWebMessageEnabled=false;
                settings.AreHostObjectsAllowed=false;
                settings.AreDevToolsEnabled=false;
                settings.AreDefaultScriptDialogsEnabled=false;
                settings.AreDefaultContextMenusEnabled=false;
                string failure=null;
                bool sent=false;
                ulong? initial=null;
                var loaded=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                Action<string> stop=code=>{
                    if(failure==null)failure=code;
                    loaded.TrySetResult(failure);
                };
                view.ServerCertificateErrorDetected += (s,e) => {e.Action=CoreWebView2ServerCertificateErrorAction.Cancel;stop("certificate");};
                view.BasicAuthenticationRequested += (s,e) => {e.Cancel=true;stop("httpauth");};
                view.NewWindowRequested += (s,e) => {e.Handled=true;};
                view.PermissionRequested += (s,e) => e.State=CoreWebView2PermissionState.Deny;
                view.DownloadStarting += (s,e) => e.Cancel=true;
                view.LaunchingExternalUriScheme += (s,e) => e.Cancel=true;
                view.ScriptDialogOpening += (s,e) => stop(DialogReason(e.Message));
                view.FrameNavigationStarting += (s,e) => {if (!Portal.Allowed(e.Uri)) e.Cancel=true;};
                view.NavigationStarting += (s,e) => {
                    if (!Portal.Allowed(e.Uri) || (!sent && !Portal.IsHome(e.Uri)))
                    { e.Cancel=true;stop("redirect");return; }
                    if(sent)return;
                    if(initial.HasValue){e.Cancel=true;stop("refresh");return;}
                    initial=e.NavigationId;
                };
                view.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,
                    CoreWebView2WebResourceRequestSourceKinds.All);
                view.WebResourceRequested += (s,e) => {
                    string uri=e.Request.Uri;
                    if (!Portal.Allowed(uri))
                    {
                        e.Response=env.CreateWebResourceResponse(null,403,"Forbidden","Content-Length: 0\r\n");
                        // Deny every non-portal request, even images and fonts. A denied
                        // cosmetic request alone does not describe the login result.
                        if(e.ResourceContext==CoreWebView2WebResourceContext.Script)stop("script");
                        else if(e.ResourceContext==CoreWebView2WebResourceContext.Document)stop("frame");
                        else if(sent && e.ResourceContext!=CoreWebView2WebResourceContext.Image &&
                            e.ResourceContext!=CoreWebView2WebResourceContext.Font &&
                            e.ResourceContext!=CoreWebView2WebResourceContext.Stylesheet)
                            stop("resource");
                    }
                };
                view.NavigationCompleted += (s,e) => {
                    if(e.NavigationId!=initial||sent)return;
                    if(e.HttpStatusCode>=500 || e.HttpStatusCode==408)stop("network");
                    else if(!e.IsSuccess)stop(Failure(e.WebErrorStatus));
                    else if(e.HttpStatusCode!=200)stop("navigation");
                    else loaded.TrySetResult(null);
                };
                if (!stillActive()) return "stopped";
                view.Navigate(Portal.Url);
                try { await Limit(loaded.Task,15000); }
                catch(TimeoutException){return failure??"network";}
                if(!stillActive())return "stopped";
                if(failure!=null)return failure;
                if(!Portal.IsHome(view.Source))return "redirect";
                string script=Script(), check=script+"(\"\", \"\", "+Quote(request.Carrier)+")";
                int ready=0;
                string result="";
                for(int i=0;i<6 && ready<2;i++)
                {
                    await Task.Delay(700);
                    if (!stillActive()) return "stopped";
                    if(failure!=null)return failure;
                    if(!Portal.IsHome(view.Source))return "redirect";
                    result=await Limit(view.ExecuteScriptAsync(check),3500);
                    if(failure!=null)return failure;
                    if (result=="\"ready\"") ready++;
                    else {
                        ready=0;
                        if (result!="\"missing\"" && !FormCode(result).StartsWith("carrier",StringComparison.Ordinal)) break;
                    }
                }
                if(ready<2)
                {
                    if(result=="\"blocked\"")return await InlineFailure(view)??"form";
                    return ready==1?"missing":FormCode(result);
                }
                if (!stillActive()) return "stopped";
                if(failure!=null)return failure;
                if(!Portal.IsHome(view.Source))return "redirect";
                if(beforeFill==null)return "dry";
                if(String.IsNullOrEmpty(request.Account)||String.IsNullOrEmpty(request.Password))return "empty";
                // WebView startup and page rendering can outlast a temporary outage.
                // No credential script or durable attempt lock until fresh evidence agrees.
                if(confirmNetwork==null)return "deferred";
                bool allowed=await confirmNetwork();
                if(!stillActive())return "stopped";
                if(!allowed)return "deferred";
                if(failure!=null)return failure;
                if(!Portal.IsHome(view.Source))return "redirect";
                // The page may have changed while the network checks were in flight.
                result=await Limit(view.ExecuteScriptAsync(check),3500);
                if(!stillActive())return "stopped";
                if(failure!=null)return failure;
                if(!Portal.IsHome(view.Source))return "redirect";
                if(result!="\"ready\"")
                {
                    if(result=="\"blocked\"")return await InlineFailure(view)??"form";
                    return FormCode(result);
                }
                string call=script+"("+Quote(request.Account)+","+Quote(request.Password)+","+Quote(request.Carrier)+")";
                beforeFill();
                if(!stillActive())return "stopped";
                sent=true;
                // This is the only call that can fill a form or click the log-in button.
                result=await Limit(view.ExecuteScriptAsync(call),6500);
                await Task.Delay(5000);
                if(failure!=null && failure!="dialog")return failure;
                return await InlineFailure(view)??failure??FormCode(result);
            }
            finally { controller.Close(); }
        }

        internal static string Reason(string code)
        {
            switch(code)
            {
                case "challenge": return "需要验证码或额外验证，请手动登录。";
                case "carrierRequired": return "页面要求选择运营商，请将“无需选择”改为实际运营商。";
                case "carrierNone": return "未找到运营商控件。请打开认证页核对，确认没有选项时才选“无需选择”。";
                case "carrierHidden": return "运营商下拉框不可见，请打开认证页查看。";
                case "carrierOutside": return "无法确认运营商下拉框属于当前登录面板，请手动核对。";
                case "carrierCustom": return "页面使用了暂不支持的自定义运营商控件，请手动登录。";
                case "carrierMissing": return "页面有运营商选项，但没有所选运营商的明确对应项，请核对。";
                case "carrierDisabled": return "页面中对应的运营商选项不可用，请手动核对。";
                case "carrierAmbiguous": return "检测到多个对应的运营商选项，无法确定唯一选项，请手动登录。";
                case "carrierChanged": return "页面在填表时更改了运营商选项，已停止提交，请手动核对。";
                case "carrier": return "无法识别运营商选项名称，请核对网页上的选项。";
                case "missing": return "无法确认登录表单，请在浏览器中手动登录。";
                case "stopped": return "网络已切换，请重新检测。";
                case "network": return "认证页连接中断或超时，请检查网络。";
                case "proxy": return "代理要求身份验证，请检查系统代理。";
                case "httpauth": return "网页要求额外的 HTTP 身份验证，请手动核对。";
                case "certificate": return "认证页证书验证失败，请检查系统时间和网络。";
                case "navigation": return "浏览器未能加载认证页，请点“打开认证页”核对。";
                case "redirect": return "页面跳转到未允许的地址，已拦截。请手动核对。";
                case "refresh": return "登录页在填表前重新加载，请点“仅检测”复查。";
                case "script": return "已拦截非认证站点的脚本，请打开认证页核对。";
                case "frame": return "已拦截非认证站点的子页面，请手动核对。";
                case "resource": return "已拦截发往非认证站点的请求，请手动核对登录结果。";
                case "dialog": return "认证页弹出提示，请点“打开认证页”查看并手动处理。";
                case "credentials": return "认证页提示账号或密码有误，请核对后再启用。";
                case "provider": return "认证页提示运营商或绑定问题，请核对所选运营商。";
                case "devices": return "认证页提示在线设备数量受限，请检查已登录设备。";
                case "restricted": return "认证页提示账号状态受限，请手动查看。";
                case "balance": return "认证页提示费用或流量不足，请手动查看。";
                case "empty": return "本机缺少账号或密码，请重新填写并保存。";
                case "form": return "页面提示异常，或登录表单不符合要求，请手动核对。";
                case "unexpected": return "页面状态发生变化，请打开认证页核实。";
                case "error": return "无法完成网页操作，请检查 WebView2 或手动登录。";
                default: return "未确认登录成功，请核实账号、密码和运营商。";
            }
        }
    }
}

