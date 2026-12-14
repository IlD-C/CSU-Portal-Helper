using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyVersion("0.2.2.0")]
[assembly: AssemblyFileVersion("0.2.2.0")]

namespace CsuAssist
{
    internal sealed class UpdateInfo
    {
        internal string Tag, Notes, PageUrl, Problem, Digest;
        internal int Size;
        internal bool IsNewer;
        internal bool CanInstall { get { return IsNewer && String.IsNullOrEmpty(Problem) && Digest!=null; } }
    }

    // Public GitHub release metadata only. No portal settings, cookies or credentials
    // are read. A GitHub asset digest is a checksum, not an independent signature.
    internal static class Updater
    {
        internal const string Current="v0.2.2";
        const string Repo="IlD-C/CSU-Portal-Helper";
        const string Api="https://api.github.com/repos/"+Repo+"/releases/latest";
        const string Releases="https://github.com/"+Repo+"/releases/";
        const string Package="CsuPortalHelper-win-x64.zip";
        const string Prefix="CsuPortalHelper-win-x64/";
        const string App="校园网助手.exe";
        const string Work=".csu-update";
        const string BackupName="previous.dpapi";
        const int MaxZip=16*1024*1024, MaxFile=24*1024*1024, MaxTotal=48*1024*1024;
        // Commit the executable last. Nothing else in the installation is writable here.
        static readonly string[] Files={"WebView2-LICENSE.txt","使用说明.txt","LICENSE",
            "WebView2Loader.dll","Microsoft.Web.WebView2.Core.dll",App};
        static readonly object StampLock=new object();
        static int inProgress;
        static string readyId;
        internal static string LastCheckFile { get { return Path.Combine(LocalData.Root,"update-check.utc"); } }
        static string Root { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
        static string Backup(string root) { return Path.Combine(root,Work,BackupName); }

        sealed class Problem : Exception
        {
            internal Problem(string message):base(message) {}
        }
        static void Require(bool test,string message)
        {
            if(!test) throw new Problem(message);
        }
        static Version ParseVersion(string tag)
        {
            Version version;
            if(tag==null || !Regex.IsMatch(tag,@"\Av(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z") ||
                !Version.TryParse(tag.Substring(1)+".0",out version) ||
                version.Major>65534 || version.Minor>65534 || version.Build>65534)
                throw new Problem("发布版本号无效，仅接受 v主版本.次版本.修订号 格式的正式版。");
            return version;
        }
        static string Hash(byte[] bytes)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        static bool CheckStamp(bool automatic)
        {
            lock(StampLock)
            {
                try
                {
                    long now=DateTime.UtcNow.Ticks, previous;
                    Directory.CreateDirectory(LocalData.Root);
                    if(automatic && File.Exists(LastCheckFile) &&
                        Int64.TryParse(File.ReadAllText(LastCheckFile),out previous) &&
                        previous>0 && now-previous<TimeSpan.TicksPerDay) return false;
                    File.WriteAllText(LastCheckFile,now.ToString(CultureInfo.InvariantCulture));
                    return true;
                }
                catch { return !automatic; }
            }
        }
        static bool TrustedRedirect(Uri uri)
        {
            return uri!=null && uri.IsAbsoluteUri && uri.Scheme=="https" && uri.IsDefaultPort &&
                uri.UserInfo.Length==0 && uri.Fragment.Length==0 &&
                (uri.Host=="release-assets.githubusercontent.com" || uri.Host=="objects.githubusercontent.com") &&
                uri.AbsolutePath.StartsWith("/github-production-release-asset/",StringComparison.Ordinal);
        }
        static async Task<byte[]> Fetch(string url,bool metadata,int limit)
        {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            using(var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false})
            using(var client=new HttpClient(handler))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("CsuPortalHelper/"+Current.Substring(1));
                client.DefaultRequestHeaders.Accept.ParseAdd(metadata?"application/vnd.github+json":"application/octet-stream");
                client.MaxResponseContentBufferSize=limit;
                client.Timeout=TimeSpan.FromSeconds(metadata?12:60);
                var target=new Uri(url);
                for(int n=0;n<3;n++)
                {
                    using(var response=await client.GetAsync(target,HttpCompletionOption.ResponseContentRead).ConfigureAwait(false))
                    {
                        int status=(int)response.StatusCode;
                        if(!metadata && (status==301||status==302||status==303||status==307||status==308))
                        {
                            target=response.Headers.Location;
                            Require(TrustedRedirect(target),"更新下载已跳转到未认可的地址，已取消。");
                            continue;
                        }
                        Require(status!=429 && status!=403,"GitHub 暂时限制请求，请稍后再试。");
                        Require(status==200,metadata?"无法读取 GitHub 最新正式版，请稍后重试。":"无法获取正式版安装包。");
                        var bytes=await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        Require(bytes.Length>0 && bytes.Length<=limit,"更新数据大小异常。");
                        return bytes;
                    }
                }
            }
            throw new Problem("更新包跳转次数过多，已取消。");
        }
        static string Value(Dictionary<string,object> obj,string key)
        {
            object value;
            return obj.TryGetValue(key,out value)?value as string:null;
        }
        static string AssetUrl(string tag){ return Releases+"download/"+tag+"/"+Package; }
        static UpdateInfo ReadMetadata(byte[] payload)
        {
            var serializer=new JavaScriptSerializer{MaxJsonLength=1024*1024,RecursionLimit=20};
            var release=serializer.DeserializeObject(Encoding.UTF8.GetString(payload)) as Dictionary<string,object>;
            object draft,preview,assets;
            Require(release!=null && release.TryGetValue("draft",out draft) && Object.Equals(draft,false) &&
                release.TryGetValue("prerelease",out preview) && Object.Equals(preview,false),"未找到可用的正式版本。");
            string tag=Value(release,"tag_name"), notes=Value(release,"body")??"";
            bool newer=ParseVersion(tag)>ParseVersion(Current);
            string page=Releases+"tag/"+tag;
            Require(String.Equals(Value(release,"html_url"),page,StringComparison.OrdinalIgnoreCase),
                "发布页与预期仓库不符，已取消。");
            notes=Regex.Replace(notes,@"[\x00-\x08\x0b\x0c\x0e-\x1f\u202a-\u202e\u2066-\u2069]","").Trim();
            if(notes.Length>4000) notes=notes.Substring(0,4000)+"…";
            var info=new UpdateInfo{Tag=tag,Notes=notes.Length==0?"此版本没有附加更新说明。":notes,
                PageUrl=page,IsNewer=newer,Problem=""};
            if(!newer) return info;
            info.Problem="未找到匹配的 Windows x64 更新包，请查看发布页。";
            if(!release.TryGetValue("assets",out assets) || !(assets is object[]))return info;
            var matches=((object[])assets).OfType<Dictionary<string,object>>().Where(
                item=>Value(item,"name")==Package).ToArray();
            if(matches.Length!=1) return info;
            var asset=matches[0];
            object size;
            string digest=Value(asset,"digest");
            if(Value(asset,"state")!="uploaded" || !asset.TryGetValue("size",out size) || !(size is int) ||
                (int)size<=0 || (int)size>MaxZip || !String.Equals(Value(asset,"browser_download_url"),
                AssetUrl(tag),StringComparison.OrdinalIgnoreCase))return info;
            if(digest==null || !Regex.IsMatch(digest,@"\Asha256:[0-9A-Fa-f]{64}\z"))
            {
                info.Problem="GitHub 未提供有效的 SHA-256 摘要，已禁止自动安装。";
                return info;
            }
            info.Digest=digest.Substring(7).ToLowerInvariant();info.Size=(int)size;info.Problem="";
            return info;
        }
        internal static async Task<UpdateInfo> CheckAsync(bool automatic)
        {
            try
            {
                if(!CheckStamp(automatic))return null;
                return ReadMetadata(await Fetch(Api,true,1024*1024).ConfigureAwait(false));
            }
            catch(Problem p) { if(automatic)return null;throw new InvalidOperationException(p.Message); }
            catch { if(automatic)return null;throw new InvalidOperationException("无法检查更新，请检查 GitHub 连接后再试。"); }
        }

        // Open only exact allow-listed names and keep all archive bytes bounded.
        // No entry path, symlink or other filesystem attribute is ever extracted.
        static Dictionary<string,byte[]> Unpack(byte[] bytes)
        {
            const string Invalid="更新包文件列表或压缩数据无效，未进行替换。";
            Require(bytes.Length>0 && bytes.Length<=MaxZip,Invalid);
            var result=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            using(var stream=new MemoryStream(bytes,false))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read,false,Encoding.UTF8))
            {
                Require(zip.Entries.Count<=Files.Length+1,Invalid);
                bool wrapper=zip.Entries.Any(e=>e.FullName.StartsWith(Prefix,StringComparison.Ordinal));
                bool directory=false;
                long total=0;
                foreach(var entry in zip.Entries)
                {
                    string name=entry.FullName;
                    if(wrapper)
                    {
                        Require(name.StartsWith(Prefix,StringComparison.Ordinal),Invalid);
                        name=name.Substring(Prefix.Length);
                        if(name=="") {Require(!directory && entry.Length==0,Invalid);directory=true;continue;}
                    }
                    Require(Files.Contains(name) && !result.ContainsKey(name) && entry.Length>0 &&
                        entry.Length<=MaxFile && (total+=entry.Length)<=MaxTotal,Invalid);
                    var data=new byte[(int)entry.Length];
                    using(var source=entry.Open())
                    {
                        int offset=0;
                        while(offset<data.Length)
                        {
                            int n=source.Read(data,offset,data.Length-offset);
                            Require(n>0,Invalid);offset+=n;
                        }
                        Require(source.ReadByte()==-1,Invalid);
                    }
                    result.Add(name,data);
                }
            }
            foreach(string file in Files)Require(file=="LICENSE" || result.ContainsKey(file),Invalid);
            return result;
        }
        static void Plain(string path)
        {
            Require((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"程序或更新目录含链接，已停止替换。");
        }
        static void SafeRoot(string root)
        {
            var dir=new DirectoryInfo(root);
            Require(!dir.FullName.StartsWith(@"\\",StringComparison.Ordinal) && dir.Parent!=null,
                "请将程序完整解压到本机普通文件夹，再安装更新。");
            for(;dir!=null;dir=dir.Parent)Plain(dir.FullName);
            foreach(string name in Files)
            {
                string item=Path.Combine(root,name);
                if(File.Exists(item))Plain(item);
                else Require(name=="LICENSE" && !Directory.Exists(item),"当前程序文件不完整，请完整解压发布包。");
            }
            if(Directory.Exists(Path.Combine(root,Work)))Plain(Path.Combine(root,Work));
            if(File.Exists(Backup(root)))Plain(Backup(root));
        }
        static void WriteNew(string path,byte[] data)
        {
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {f.Write(data,0,data.Length);f.Flush(true);}
        }
        static void VerifyExe(string file,string tag)
        {
            var assembly=AssemblyName.GetAssemblyName(file);
            Require(assembly.Name==Path.GetFileNameWithoutExtension(App) &&
                assembly.ProcessorArchitecture==ProcessorArchitecture.Amd64 &&
                assembly.Version==ParseVersion(tag),"程序名称、平台或版本与发布说明不符，已取消替换。");
        }
        static byte[] Snapshot(string root)
        {
            using(var stream=new MemoryStream())
            {
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true,Encoding.UTF8))
                    foreach(string file in Files)
                    {
                        string path=Path.Combine(root,file);
                        if(file=="LICENSE" && !File.Exists(path))continue;
                        Require(new FileInfo(path).Length<=MaxFile,"原程序文件过大，无法建立回退备份。");
                        using(var entry=zip.CreateEntry(file).Open())
                        using(var src=File.OpenRead(path))src.CopyTo(entry);
                    }
                byte[] bytes=stream.ToArray();
                Unpack(bytes);
                return bytes;
            }
        }
        static byte[] Salt(string root)
        {
            return Encoding.UTF8.GetBytes("CsuPortalHelper/rollback-v1/"+Path.GetFullPath(root).ToUpperInvariant());
        }
        static byte[] ProtectBackup(string root,string tag,byte[] bytes)
        {
            using(var buffer=new MemoryStream())
            using(var writer=new BinaryWriter(buffer))
            {
                writer.Write(tag);writer.Write(bytes);writer.Flush();
                return ProtectedData.Protect(buffer.ToArray(),Salt(root),DataProtectionScope.CurrentUser);
            }
        }
        static byte[] ReadBackup(string root,out string tag)
        {
            string path=Backup(root);
            SafeRoot(root);
            Require(File.Exists(path) && new FileInfo(path).Length<MaxZip+65536,"没有可用的本地回退备份。");
            var plain=ProtectedData.Unprotect(File.ReadAllBytes(path),Salt(root),DataProtectionScope.CurrentUser);
            using(var buffer=new MemoryStream(plain,false))
            using(var reader=new BinaryReader(buffer))
            {
                tag=reader.ReadString();
                Require(ParseVersion(tag)<ParseVersion(Current),"没有早于当前版本的回退备份。");
                return reader.ReadBytes((int)(buffer.Length-buffer.Position));
            }
        }
        internal static string BackupVersion
        {
            get
            {
                try {if(!File.Exists(Backup(Root)))return "";string tag;ReadBackup(Root,out tag);return tag;}
                catch {return "";}
            }
        }
        internal static bool CanRollback { get { return BackupVersion!=""; } }

        // The maintenance copy cannot take target paths, URLs or arbitrary deployment
        // instructions. It accepts data from this exact running app via a local pipe.
        const string Maintenance="maintenance.exe";
        const string JobPrefix="session-";
        const string ReadyPrefix=@"Local\CsuPortalHelper.Ready.";
        const string PipePrefix="CsuPortalHelper.Install.";
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint pid);

        internal static Task InstallAsync(UpdateInfo info)
        {
            return Task.Run(async delegate
            {
                if(Interlocked.CompareExchange(ref inProgress,1,0)!=0)throw new InvalidOperationException("已在处理另一个更新请求。");
                try
                {
                    Require(info!=null && info.CanInstall && ParseVersion(info.Tag)>ParseVersion(Current) &&
                        info.Size>0 && info.Size<=MaxZip,"未找到可安全安装的较新版本。");
                    byte[] package=await Fetch(AssetUrl(info.Tag),false,info.Size).ConfigureAwait(false);
                    Require(package.Length==info.Size && Hash(package)==info.Digest,"更新包 SHA-256 或长度不符，已取消安装。");
                    Prepare(info.Tag,package,false);
                }
                catch(Problem p){Interlocked.Exchange(ref inProgress,0);throw new InvalidOperationException(p.Message);}
                catch{Interlocked.Exchange(ref inProgress,0);throw new InvalidOperationException("无法下载或准备更新。请检查网络、磁盘空间和程序目录写入权限。");}
            });
        }

        internal static Task RollbackAsync()
        {
            return Task.Run(delegate
            {
                if(Interlocked.CompareExchange(ref inProgress,1,0)!=0)throw new InvalidOperationException("已在处理另一个更新请求。");
                try
                {
                    string tag;var package=ReadBackup(Root,out tag);
                    Prepare(tag,package,true);
                }
                catch(Problem p){Interlocked.Exchange(ref inProgress,0);throw new InvalidOperationException(p.Message);}
                catch{Interlocked.Exchange(ref inProgress,0);throw new InvalidOperationException("回退备份不可用。请核对当前 Windows 用户和程序目录。");}
            });
        }
        static string Job(string root,string id)
        {
            Require(Regex.IsMatch(id,@"\A[0-9a-f]{32}\z"),"无效更新会话。");
            return Path.Combine(root,Work,JobPrefix+id);
        }
        static void Prepare(string tag,byte[] bytes,bool rollback)
        {
            string root=Root;
            Require(Path.GetFileName(Application.ExecutablePath)==App,"请保留发布包中的程序原名后再更新。");
            SafeRoot(root);VerifyExe(Application.ExecutablePath,Current);
            var contents=Unpack(bytes);
            string id=Guid.NewGuid().ToString("N"), job=Job(root,id);
            string worker=Path.Combine(job,Maintenance);
            bool sent=false;
            try
            {
                Directory.CreateDirectory(job);SafeRoot(root);Plain(job);
                string stage=Path.Combine(job,"new");
                Directory.CreateDirectory(stage);Plain(stage);
                foreach(var part in contents)WriteNew(Path.Combine(stage,part.Key),part.Value);
                VerifyExe(Path.Combine(stage,App),tag);
                File.Copy(Application.ExecutablePath,worker,false);
                using(var pipe=new NamedPipeServerStream(PipePrefix+id,PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous))
                using(var helper=Process.Start(new ProcessStartInfo(worker,"--csu-maintenance"){
                    UseShellExecute=false,WorkingDirectory=job,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden}))
                {
                    var connect=pipe.BeginWaitForConnection(null,null);
                    Require(connect.AsyncWaitHandle.WaitOne(12000),"无法连接更新程序，未修改现有版本。");
                    pipe.EndWaitForConnection(connect);
                    uint pid;
                    Require(GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid) && pid==helper.Id,
                        "更新程序身份未通过校验。");
                    var writer=new BinaryWriter(pipe);
                    writer.Write(tag);writer.Write(rollback);writer.Write(Hash(bytes));
                    writer.Write(bytes.Length);writer.Write(bytes);writer.Flush();
                    byte[] response=new byte[1];
                    var ack=pipe.BeginRead(response,0,1,null,null);
                    Require(ack.AsyncWaitHandle.WaitOne(18000) && pipe.EndRead(ack)==1 && response[0]==1,
                        "更新程序未能安全准备备份。请检查安装目录权限和完整性。");
                    // The UI caller is responsible for closing only after this handoff.
                    pipe.WriteByte(1);pipe.Flush();pipe.WaitForPipeDrain();sent=true;
                }
            }
            finally { if(!sent) Clean(job); }
        }
        static void Clean(string job)
        {
            try
            {
                Plain(job);
                foreach(string folder in new[]{"new","old"})
                {
                    string dir=Path.Combine(job,folder);
                    if(!Directory.Exists(dir))continue;
                    Plain(dir);
                    foreach(string file in Files)File.Delete(Path.Combine(dir,file));
                    Directory.Delete(dir,false);
                }
                File.Delete(Path.Combine(job,"snapshot.dat"));
                File.Delete(Path.Combine(job,"prior.dat"));
                File.Delete(Path.Combine(job,Maintenance));
                Directory.Delete(job,false);
            }
            catch { } // A running maintenance copy will be removed by the restarted app.
        }
        static void Put(string input,string output,string previous)
        {
            Plain(input);
            if(!File.Exists(output))File.Move(input,output);
            else {Plain(output); File.Replace(input,output,previous);}
        }
        static bool StartAndWait(string root)
        {
            string id=Guid.NewGuid().ToString("N");
            using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset,ReadyPrefix+id))
            using(var app=Process.Start(new ProcessStartInfo(Path.Combine(root,App),"--csu-verify "+id){
                UseShellExecute=false,WorkingDirectory=root}))
            {
                var clock=Stopwatch.StartNew();
                while(clock.ElapsedMilliseconds<30000 && !app.HasExited)
                    if(signal.WaitOne(200))return !app.WaitForExit(1200);
                if(!app.HasExited)
                {
                    // Only the child just started from the replacement package, before
                    // it acknowledged UI startup. Never terminate another process by name.
                    app.CloseMainWindow();
                    if(!app.WaitForExit(3000)) {app.Kill();app.WaitForExit(5000);}
                }
                return false;
            }
        }
        static bool Apply(string root,string job,Dictionary<string,byte[]> incoming,
            string tag,bool rollback,Func<string,bool> launch)
        {
            string stage=Path.Combine(job,"new"),old=Path.Combine(job,"old");
            var touched=new List<string>();
            SafeRoot(root);Plain(job);Plain(stage);Plain(old);
            try
            {
                foreach(string file in Files)
                {
                    if(!incoming.ContainsKey(file))continue;
                    string path=Path.Combine(stage,file);
                    Plain(path);
                    Require(File.ReadAllBytes(path).SequenceEqual(incoming[file]),"暂存文件已更改，取消更新。");
                    Put(path,Path.Combine(root,file),Path.Combine(old,file));
                    touched.Add(file);
                }
                VerifyExe(Path.Combine(root,App),tag);
                if(!launch(root))throw new Problem("新版本启动失败。");
                return true;
            }
            catch
            {
                touched.Reverse();
                foreach(string file in touched)
                {
                    string saved=Path.Combine(old,file),dest=Path.Combine(root,file);
                    if(File.Exists(saved))Put(saved,dest,null);
                    else if(file=="LICENSE")File.Delete(dest);
                    else throw new Problem("回退时缺少原始文件。");
                }
                VerifyExe(Path.Combine(root,App),Current);
                return false;
            }
        }
        static void Maintain()
        {
            string job=Root;
            var folder=new DirectoryInfo(job);
            if(Path.GetFileName(Application.ExecutablePath)!=Maintenance ||
               !folder.Name.StartsWith(JobPrefix,StringComparison.Ordinal) ||
               folder.Parent==null || folder.Parent.Name!=Work || folder.Parent.Parent==null)return;
            string id=folder.Name.Substring(JobPrefix.Length);
            string root=folder.Parent.Parent.FullName;
            if(Job(root,id)!=job)return;
            Plain(job);SafeRoot(root);
            string installed=Path.Combine(root,App),snapshot=Path.Combine(job,"snapshot.dat");
            bool canClean=false,exited=false;
            try
            {
                using(var pipe=new NamedPipeClientStream(".",PipePrefix+id,PipeDirection.InOut,
                    PipeOptions.None,System.Security.Principal.TokenImpersonationLevel.Identification))
                {
                    pipe.Connect(8000);
                    uint pid;
                    if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out pid))return;
                    using(var original=Process.GetProcessById((int)pid))
                    {
                        if(!String.Equals(original.MainModule.FileName,installed,StringComparison.OrdinalIgnoreCase) ||
                            Hash(File.ReadAllBytes(installed))!=Hash(File.ReadAllBytes(Application.ExecutablePath)))return;
                        VerifyExe(installed,Current);
                        canClean=true;
                        var reader=new BinaryReader(pipe);
                        string tag=reader.ReadString();
                        bool rollback=reader.ReadBoolean();
                        string digest=reader.ReadString();
                        int length=reader.ReadInt32();
                        if(length<=0 || length>MaxZip)return;
                        byte[] bytes=reader.ReadBytes(length);
                        if(bytes.Length!=length || Hash(bytes)!=digest)return;
                        if(rollback)
                        {
                            string version;byte[] previousBytes=ReadBackup(root,out version);
                            if(version!=tag || !previousBytes.SequenceEqual(bytes))return;
                        }
                        else if(ParseVersion(tag)<=ParseVersion(Current))return;
                        var contents=Unpack(bytes);
                        VerifyExe(Path.Combine(job,"new",App),tag);
                        string old=Path.Combine(job,"old");
                        Directory.CreateDirectory(old);Plain(old);
                        if(!rollback)WriteNew(snapshot,ProtectBackup(root,Current,Snapshot(root)));
                        pipe.WriteByte(1);pipe.Flush();
                        if(pipe.ReadByte()!=1 || !original.WaitForExit(45000))return;
                        exited=true;
                        // Save the previous release before swapping the executable so the
                        // new UI can advertise rollback as soon as its first frame appears.
                        string prior=Path.Combine(job,"prior.dat");
                        if(!rollback)Put(snapshot,Backup(root),prior);
                        canClean=false;
                        bool success=Apply(root,job,contents,tag,rollback,StartAndWait);
                        if(!success && !rollback)
                        {
                            if(File.Exists(prior))Put(prior,Backup(root),null);
                            else File.Delete(Backup(root));
                        }
                        canClean=true;
                        if(!success)
                        {
                            Process.Start(new ProcessStartInfo(installed,"--csu-restored"){
                                UseShellExecute=false,WorkingDirectory=root});
                        }
                    }
                }
            }
            catch
            {
                if(exited)
                {
                    if(canClean)
                    {
                        try { Process.Start(new ProcessStartInfo(installed,"--csu-restored"){
                            UseShellExecute=false,WorkingDirectory=root});return; }
                        catch { }
                    }
                    MessageBox.Show("更新未完成，原文件仍保留在程序目录的 .csu-update 中。请检查程序目录权限，必要时重新解压正式版。","校园网助手");
                }
            }
            finally { if(canClean)Clean(job); }
        }

        internal static bool HandleArguments(string[] args)
        {
            if(args.Length==1 && args[0]=="--csu-maintenance")
            {
                try {Maintain();}catch { }
                return true;
            }
            if(args.Length==2 && args[0]=="--csu-verify" && Regex.IsMatch(args[1],@"\A[0-9a-f]{32}\z"))
                readyId=args[1];
            else if(args.Length==1 && args[0]=="--csu-restored")
                MessageBox.Show("更新未完成，已恢复原程序。账号和设置保持不变。","校园网助手");
            return false;
        }
        internal static void SignalReady()
        {
            if(readyId!=null)
            {
                try {using(var ready=EventWaitHandle.OpenExisting(ReadyPrefix+readyId))ready.Set();}
                catch { }
                readyId=null;
            }
            // Clean only stale maintenance executables in reserved session folders.
            // Never remove backups or recurse through directories here.
            Task.Run(async delegate {
                try
                {
                    string root=Root,work=Path.Combine(root,Work);
                    if(!Directory.Exists(work))return;
                    await Task.Delay(5000).ConfigureAwait(false);
                    SafeRoot(root);
                    foreach(var path in Directory.GetDirectories(work,JobPrefix+"*"))
                    {
                        if(!Regex.IsMatch(Path.GetFileName(path),@"\Asession-[0-9a-f]{32}\z"))continue;
                        try
                        {
                            Plain(path);
                            if(Directory.GetDirectories(path).Length!=0)continue;
                            File.Delete(Path.Combine(path,Maintenance));
                            Directory.Delete(path,false);
                        }
                        catch { }
                    }
                }
                catch { }
            });
        }
    }
}
