using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CsuAssist
{
    internal partial class Program
    {
        const string ProjectUrl="https://github.com/IlD-C/CSU-Portal-Helper";
        UpdateInfo available;
        bool maintaining,checkingVersion;
        int updateSequence;
        string previousVersion="",announcedTag;
        DateTime checkAfter=DateTime.MinValue;

        void InitUpdates()
        {
            ui.GitHub.Click+=(s,e)=>BrowseProject(ProjectUrl);
            ui.ReleaseNotes.Click+=(s,e)=>BrowseProject(ProjectUrl+"/releases");
            ui.CheckUpdate.Click+=(s,e)=>CheckVersion(false);
            ui.InstallUpdate.Click+=(s,e)=>ChangeVersion(false);
            ui.Rollback.Click+=(s,e)=>ChangeVersion(true);
            previousVersion=Updater.BackupVersion;
            RefreshUpdateButtons();
        }
        void BrowseProject(string url)
        {
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch{ui.UpdateStatus.Text="无法打开系统浏览器，请从 GitHub 查看项目。";}
        }
        void ResetUpdates()
        {
            updateSequence++;available=null;checkingVersion=false;announcedTag=null;
            checkAfter=DateTime.MinValue;ui.UpdateStatus.Text="尚未检查更新。";
        }
        void RefreshUpdateButtons()
        {
            if(closed)return;
            bool enabled=!checkingVersion&&!maintaining;
            ui.CheckUpdate.Enabled=enabled;
            ui.InstallUpdate.Enabled=enabled&&!submitting&&available!=null&&available.CanInstall;
            ui.Rollback.Enabled=enabled&&!submitting&&previousVersion!="";
        }
        void ConsiderUpdate()
        {
            if(!Has(Pref.AutoUpdate)||checkingVersion||maintaining||DateTime.UtcNow<checkAfter)return;
            // Clock is checked only after a successful network observation. No idle timer.
            checkAfter=DateTime.UtcNow.AddHours(1);
            CheckVersion(true);
        }
        async void CheckVersion(bool automatic)
        {
            if(closed||checkingVersion||maintaining)return;
            int seq=++updateSequence;
            checkingVersion=true;RefreshUpdateButtons();
            if(!automatic)ui.UpdateStatus.Text="正在检查 GitHub 正式版…";
            try{
                var info=await Updater.CheckAsync(automatic);
                if(closed||seq!=updateSequence||info==null)return;
                available=info;
                if(info.IsNewer)
                {
                    ui.UpdateStatus.Text="发现新版本 "+info.Tag+Environment.NewLine+
                        (info.CanInstall?"点“安装更新”查看说明并确认。":info.Problem);
                    if(automatic&&announcedTag!=info.Tag&&Has(Pref.AutoUpdate))
                    {
                        announcedTag=info.Tag;
                        SendAlert(Pref.Update,"校园网助手有新版本","发现 "+info.Tag+"，点击查看更新。",4);
                    }
                }
                else ui.UpdateStatus.Text=info.Tag==Updater.Current?"已是最新正式版 "+info.Tag+"。":
                    "本机 "+Updater.Current+" 高于当前公开版 "+info.Tag+"。"+Environment.NewLine+"无需降级。";
            }
            catch(InvalidOperationException e){if(!automatic&&!closed&&seq==updateSequence)ui.UpdateStatus.Text=e.Message;}
            catch{if(!automatic&&!closed&&seq==updateSequence)ui.UpdateStatus.Text="暂时无法检查更新，网络监测不受影响。";}
            finally
            {
                if(!closed&&seq==updateSequence){checkingVersion=false;RefreshUpdateButtons();
                    if(!automatic)ui.ClearButton.Enabled=File.Exists(Updater.LastCheckFile)||File.Exists(LocalData.FileName)||File.Exists(LocalData.Link);}
            }
        }
        async void ChangeVersion(bool rollback)
        {
            if(closed||maintaining||checkingVersion||submitting)return;
            if(busy){ui.UpdateStatus.Text="正在核对网络，请等本轮检测结束再操作。";return;}
            if(rollback?previousVersion=="":available==null||!available.CanInstall)return;
            string tag=rollback?previousVersion:available.Tag;
            string title=rollback?"回退到 "+tag:"安装 "+tag;
            string notes=rollback?"将还原本机备份的程序版本。":available.Notes??"";
            if(notes.Length>480)notes=notes.Substring(0,480)+"…";
            string prompt=title+" 并重启助手？\r\n已保存的设置将保留，尚未保存的输入会丢失。\r\n\r\n"+notes;
            maintaining=true;RefreshButtons();
            bool exiting=false;
            try
            {
                if(MessageBox.Show(ui,prompt,"校园网助手",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                ui.UpdateStatus.Text=rollback?"正在校验本机备份…":"正在下载并核对更新包…";
                if(rollback)await Updater.RollbackAsync();else await Updater.InstallAsync(available);
                exitRequested=true;exiting=true;ui.Close();
            }
            catch(InvalidOperationException e){if(!closed)ui.UpdateStatus.Text=e.Message;}
            catch{if(!closed)ui.UpdateStatus.Text="未能完成更新，当前版本会继续运行。";}
            finally{if(!exiting&&!closed){maintaining=false;RefreshButtons();}}
        }
    }
}
