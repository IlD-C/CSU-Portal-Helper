using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Reflection;
using System.Drawing;
using System.Web.Script.Serialization;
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

        // Only the network check runs on a timer. This short-lived, private browser is created
        // after two checks agree. A failed attempt stays paused across application restarts.
        internal static async Task<string> Run(IntPtr owner,string dataPath,Settings request,Func<bool> stillActive)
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
                bool invalid=false, sent=false;
                int navigations=0;
                var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                view.ServerCertificateErrorDetected += (s,e) => {e.Action=CoreWebView2ServerCertificateErrorAction.Cancel;invalid=true;};
                view.BasicAuthenticationRequested += (s,e) => {e.Cancel=true;invalid=true;};
                view.NewWindowRequested += (s,e) => {e.Handled=true;};
                view.PermissionRequested += (s,e) => e.State=CoreWebView2PermissionState.Deny;
                view.DownloadStarting += (s,e) => e.Cancel=true;
                view.LaunchingExternalUriScheme += (s,e) => e.Cancel=true;
                view.ScriptDialogOpening += (s,e) => {invalid=true;};
                view.FrameNavigationStarting += (s,e) => {if (!Portal.Allowed(e.Uri)) e.Cancel=true;};
                view.NavigationStarting += (s,e) => {
                    if (!Portal.Allowed(e.Uri) || (!sent && (!Portal.IsHome(e.Uri) || ++navigations!=1)))
                    { e.Cancel=true; invalid=true; }
                };
                view.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,
                    CoreWebView2WebResourceRequestSourceKinds.All);
                view.WebResourceRequested += (s,e) => {
                    string uri=e.Request.Uri;
                    if (!Portal.Allowed(uri))
                    {
                        e.Response=env.CreateWebResourceResponse(null,403,"Forbidden","Content-Length: 0\r\n");
                        if (sent || e.ResourceContext==CoreWebView2WebResourceContext.Script ||
                            e.ResourceContext==CoreWebView2WebResourceContext.Document) invalid=true;
                    }
                };
                view.NavigationCompleted += (s,e) => loaded.TrySetResult(e.IsSuccess);
                if (!stillActive()) return "stopped";
                view.Navigate(Portal.Url);
                if (!await Limit(loaded.Task,15000) || !Portal.IsHome(view.Source)) return "blocked";
                string script=Script(), check=script+"(\"\", \"\", "+Quote(request.Carrier)+")";
                int ready=0;
                string result="";
                for(int i=0;i<6 && ready<2;i++)
                {
                    await Task.Delay(700);
                    if (!stillActive()) return "stopped";
                    if (invalid || !Portal.IsHome(view.Source)) return "blocked";
                    result=await Limit(view.ExecuteScriptAsync(check),3500);
                    if (result=="\"ready\"") ready++;
                    else {
                        ready=0;
                        if (result!="\"missing\"" && result!="\"carrier\"") break;
                    }
                }
                if (ready<2)
                {
                    if (result=="\"carrier\"") return "carrier";
                    if (result=="\"challenge\"") return "challenge";
                    if (result=="\"unexpected\"") return "unexpected";
                    return "missing";
                }
                if (!stillActive()) return "stopped";
                if (invalid || !Portal.IsHome(view.Source)) return "blocked";
                if (String.IsNullOrEmpty(request.Account) || String.IsNullOrEmpty(request.Password)) return "dry";
                string call=script+"("+Quote(request.Account)+","+Quote(request.Password)+","+Quote(request.Carrier)+")";
                sent=true;
                // This is the only call that can fill a form or click the log-in button.
                result=await Limit(view.ExecuteScriptAsync(call),6500);
                await Task.Delay(5000);
                if (invalid) return "blocked";
                return result=="\"clicked\"" ? "clicked" : "unconfirmed";
            }
            finally { controller.Close(); }
        }

        internal static string Reason(string code)
        {
            switch(code)
            {
                case "challenge": return "需要验证码或额外验证，请手动登录。";
                case "carrier": return "无法匹配所选运营商，请核对选项或手动登录。";
                case "missing": return "无法确认登录表单，请在浏览器中手动登录。";
                case "blocked": return "页面有提示、跳转或连接不符合要求，请手动登录。";
                case "unexpected": return "页面状态发生变化，请打开认证页核实。";
                case "error": return "无法完成网页操作，请检查 WebView2 或手动登录。";
                default: return "未确认登录成功，请核实账号、密码和运营商。";
            }
        }
    }
}

