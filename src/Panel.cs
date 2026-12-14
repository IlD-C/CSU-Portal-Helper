using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CsuAssist
{
    internal sealed class Surface : Panel
    {
        internal Color Fill, Stroke;
        internal int Radius;
        internal Surface(Color fill,Color stroke,int radius)
        {
            Fill=fill; Stroke=stroke; Radius=radius;
            DoubleBuffered=true;
            SetStyle(ControlStyles.ResizeRedraw,true);
        }
        internal static GraphicsPath Shape(RectangleF r,float radius)
        {
            var p=new GraphicsPath();
            float d=Math.Min(2*radius,Math.Min(r.Width,r.Height));
            p.AddArc(r.Left,r.Top,d,d,180,90);
            p.AddArc(r.Right-d,r.Top,d,d,270,90);
            p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            p.CloseFigure();
            return p;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=Shape(new RectangleF(.5f,.5f,Width-1,Height-1),Radius))
            using(var b=new SolidBrush(Fill))
            using(var p=new Pen(Stroke))
            {
                e.Graphics.FillPath(b,path);
                if(Stroke.A>0) e.Graphics.DrawPath(p,path);
            }
            base.OnPaint(e);
        }
    }

    internal sealed class ActionButton : Button
    {
        bool hot;
        internal int Kind;
        internal bool Selected;
        internal ActionButton()
        {
            DoubleBuffered=true;
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            UseMnemonic=false;
            Cursor=Cursors.Hand;
            SetStyle(ControlStyles.ResizeRedraw,true);
        }
        protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            bool hover=hot && Enabled;
            Color fill=hover ? Color.FromArgb(235,246,248) : Color.White;
            Color edge=MainPanel.Edge;
            Color text=MainPanel.Ink;
            if(Kind==1) {fill=hover? Color.FromArgb(4,98,109):MainPanel.Accent;edge=fill;text=Color.White;}
            if(Kind==2 || Kind==3 || Kind==4) {
                edge=Color.Transparent; fill=hover?Color.FromArgb(236,247,248):BackColor;
                text=Kind==3?Color.FromArgb(174,66,61):MainPanel.Accent;
            }
            if(Kind==4) text=Selected?MainPanel.Accent:MainPanel.Quiet;
            if(!Enabled) {text=Color.FromArgb(144,157,166); if(Kind<=1) {fill=Color.FromArgb(242,245,247); edge=MainPanel.Edge;}}
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            using(var path=Surface.Shape(new RectangleF(.5f,.5f,Width-1,Height-1),7))
            using(var brush=new SolidBrush(fill))
            using(var pen=new Pen(edge))
            {g.FillPath(brush,path); if(edge.A>0) g.DrawPath(pen,path);}
            if(Kind==4 && Selected)
                using(var brush=new SolidBrush(MainPanel.Accent))g.FillRectangle(brush,0,Height-3,Width,3);
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,text,TextFormatFlags.HorizontalCenter|
                TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),text,fill);
        }
    }

    internal class MainPanel : Form
    {
        internal readonly TextBox Account=new TextBox(),Password=new TextBox(),Primary=new TextBox(),Secondary=new TextBox();
        internal readonly ComboBox Carrier=new ComboBox();
        internal readonly CheckBox Startup=new CheckBox(),HideOnClose=new CheckBox(),Notify=new CheckBox();
        internal readonly RadioButton LoginMode=new RadioButton(),MonitorMode=new RadioButton();
        internal readonly ActionButton EnableButton=new ActionButton(),PauseButton=new ActionButton(),
            ClearButton=new ActionButton(),CheckButton=new ActionButton(),PortalButton=new ActionButton(),
            TrayButton=new ActionButton(),HistoryButton=new ActionButton(),TestFirst=new ActionButton(),
            TestSecond=new ActionButton(),ResetSites=new ActionButton(),ResetPolicy=new ActionButton();
        internal readonly Label Status=new Label(),Saved=new Label(),ResultFirst=new Label(),ResultSecond=new Label();
        internal readonly NumericUpDown Interval=new NumericUpDown(),TimeoutSeconds=new NumericUpDown(),
            ConfirmCount=new NumericUpDown(),ConfirmDelay=new NumericUpDown(),Cooldown=new NumericUpDown();
        internal int IntervalSeconds {get{return (int)Interval.Value;} set{Interval.Value=value<1||value>3600?10:value;}}
        readonly Panel[] pages=new Panel[3];
        readonly ActionButton[] tabs=new ActionButton[3];
        internal static readonly Color Ink=Color.FromArgb(24,47,61),Quiet=Color.FromArgb(84,105,117),
            Accent=Color.FromArgb(0,111,120),Edge=Color.FromArgb(207,220,226);
        static readonly Color Tint=Color.FromArgb(234,247,246),Paper=Color.FromArgb(247,250,251);
        readonly Font normal,small,bold,section;
        readonly Label hint=new Label();
        readonly ToolTip tips=new ToolTip {
            ShowAlways=true,InitialDelay=500,ReshowDelay=120,AutoPopDelay=16000,StripAmpersands=false
        };

        // Register fixed help once. Never copy an input, URL, status message or password into it.
        void Help(string text,params Control[] targets)
        {
            var wrapped=new System.Text.StringBuilder();
            int width=0;
            foreach(char ch in text)
            {
                if(ch=='\r')continue;
                int step=ch<128?1:2;
                if(ch=='\n'||width+step>54)
                {
                    wrapped.AppendLine();width=0;
                    if(ch=='\n'||ch==' ')continue;
                }
                wrapped.Append(ch);width+=step;
            }
            string caption=wrapped.ToString();
            foreach(Control target in targets)
                if(target!=null)tips.SetToolTip(target,caption);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing&&tips!=null)tips.Dispose();
            base.Dispose(disposing);
        }
        internal MainPanel()
        {
            SuspendLayout();
            Text="校园网助手  ·  中南大学";
            normal=new Font("Microsoft YaHei UI",9.75f);
            small=new Font(normal.FontFamily,9f);
            bold=new Font(normal.FontFamily,9.75f,FontStyle.Bold);
            section=new Font(normal.FontFamily,11f,FontStyle.Bold);
            Font=normal; BackColor=Color.White; ForeColor=Ink;
            FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi; AutoScroll=true; DoubleBuffered=true;
            ClientSize=new Size(756,602);
            PictureBox mark=null;
            var stream=typeof(MainPanel).Assembly.GetManifestResourceStream("app.ico");
            if(stream!=null)
            {
                using(stream)
                using(var icon=new Icon(stream,48,48)){
                    Icon=(Icon)icon.Clone();
                    mark=new PictureBox {Image=icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom};
                    Put(this,mark,24,15,46,46);
                }
            }
            var title=LabelAt(this,"校园网助手",82,11,270,32,new Font(normal.FontFamily,15.5f,FontStyle.Bold),Ink);
            var subtitle=LabelAt(this,"中南大学   /   有线与 Wi-Fi",83,40,300,23,small,Quiet);
            Help("个人工具，适用于中南大学宿舍有线网和\n使用同一认证入口的 Wi-Fi，如 CSU-Student。\n公共区域的 CSU-WIFI 使用其他入口。",mark,title,subtitle);
            ButtonAt(this,HistoryButton,"运行记录",512,22,92,34,2);
            ButtonAt(this,PortalButton,"打开认证页",620,22,110,34,0);
            Help("按时间从新到旧查看最近 150 次状态变化。\n记录不含账号、密码或自定义检测网址。",HistoryButton);
            Help("用默认浏览器打开学校认证页，查看状态或手动登录。\nhttps://portal.csu.edu.cn/\n如需主动注销，请先暂停监测。",PortalButton);
            var band=new Surface(Tint,Color.Transparent,11);
            Put(this,band,24,78,708,86);
            Saved.BackColor=Tint; Saved.ForeColor=Accent; Saved.Font=section; Saved.TextAlign=ContentAlignment.MiddleLeft;
            Status.BackColor=Tint; Status.ForeColor=Ink; Status.TextAlign=ContentAlignment.MiddleLeft;
            Status.UseMnemonic=false;Saved.UseMnemonic=false;
            Put(band,Saved,17,7,547,29);Put(band,Status,18,35,555,45);
            ButtonAt(band,CheckButton,"仅检测",590,24,100,38,0); CheckButton.BackColor=Tint;
            Help("这里显示生效中的运行模式和检测间隔。\n修改选项后，请点“保存并启用”应用新设置。",Saved);
            Help("查看最近的检测结果、登录进度或暂停原因。\n检测站点可达只代表该站可访问。\n如有异常，可打开认证页核实或查看运行记录。",band,Status);
            Help("按当前输入检查一次网络和认证页，不提交登录。\n选“校园网”时只核对学校认证页。\n已启用的后台监测仍按原设置运行。",CheckButton);
            var nav=new[]{"账号与连接","网络检测","登录策略"};
            Line(this,24,221,708);
            for(int i=0;i<3;i++)
            {
                int index=i;
                tabs[i]=new ActionButton();
                ButtonAt(this,tabs[i],nav[i],24+i*130,174,118,47,4);
                tabs[i].Click+=(s,e)=>SelectPage(index);
                tabs[i].Font=bold;
                pages[i]=new Panel { BackColor=Color.White,TabIndex=10+i };
                Put(this,pages[i],24,229,708,300);
            }
            Help("选择自动登录或只提醒，设置运营商、启动和通知。\n切换标签页不会保存改动。",tabs[0]);
            Help("设置外网检测网址、检测间隔和超时时间。\n可以先单独测试网址，再保存。",tabs[1]);
            Help("设置登录前的确认次数、复核间隔和登录冷却。\n这些设置可减少网络短暂中断时的误操作。",tabs[2]);
            BuildAccount(pages[0]); BuildNetwork(pages[1]); BuildPolicy(pages[2]);
            var bar=new Panel {BackColor=Paper};
            Put(this,bar,0,533,756,69);Line(bar,0,0,756);
            ButtonAt(bar,TrayButton,"隐藏到托盘",24,15,112,38,0);
            var applyNote=LabelAt(bar,"保存后应用所有页面的设置",158,15,252,38,small,Quiet);
            ButtonAt(bar,PauseButton,"暂停",475,15,95,38,0);
            ButtonAt(bar,EnableButton,"保存并启用",585,15,147,38,1);
            EnableButton.Font=bold;
            Help("隐藏窗口，保留当前运行状态。未保存的密码会清空。\n双击托盘图标可返回，右键可暂停或退出。",TrayButton);
            Help("停止定时检查和后续自动登录，保留设置和当前连接。\n已发出的登录请求无法撤回。点“保存并启用”恢复。",PauseButton);
            Help("一次保存三个页面的设置，随后开始检测。\n选择自动登录后，满足登录条件就会尝试登录。\n若只想查看连接状态，请点“仅检测”。",EnableButton,applyNote);
            SelectPage(0);ResumeLayout(true);
        }
        void BuildAccount(Panel p)
        {
            var modeLabel=LabelAt(p,"需要登录时",0,10,115,31,bold,Ink);
            LoginMode.Text="自动登录"; MonitorMode.Text="只提醒我";
            LoginMode.Checked=true;
            Put(p,LoginMode,120,10,114,31);Put(p,MonitorMode,250,10,125,31);
            ButtonAt(p,ClearButton,"清除设置",612,10,96,31,3);
            var accountLabel=LabelAt(p,"统一身份认证账号",0,54,236,23,normal,Ink);
            var passwordLabel=LabelAt(p,"密码",258,54,210,23,normal,Ink);
            var carrierLabel=LabelAt(p,"运营商",508,54,194,23,normal,Ink);
            Input(p,Account,"统一身份认证账号",0,81,237);
            Password.UseSystemPasswordChar=true;
            Input(p,Password,"统一身份认证密码",258,81,229);
            Carrier.DropDownStyle=ComboBoxStyle.DropDownList;
            Carrier.AccessibleName="运营商";
            Carrier.Items.AddRange(new object[]{"中国电信","中国联通","中国移动","校园网","无需选择"});
            Carrier.SelectedIndex=-1;
            Put(p,Carrier,508,85,198,30);
            hint.ForeColor=Quiet; hint.Font=small; hint.TextAlign=ContentAlignment.MiddleLeft;
            Put(p,hint,0,121,706,29);
            LoginMode.CheckedChanged+=(s,e)=>UpdateLoginHelp();UpdateLoginHelp();
            Help("默认选中“自动登录”，首次打开时尚未启用。\n选择处理方式后，点“保存并启用”生效。",modeLabel,hint);
            Help("连续确认需要认证后，在学校网页尝试登录一次。\n需填写本人账号、密码并选好运营商。\n遇到验证码或无法确认成功时会暂停。",LoginMode);
            Help("保存后只检测并提醒，不提交登录，也无需填写密码。\n原来保存的账号密码仍会保留。\n需要托盘提醒时，请勾选“显示状态通知”。",MonitorMode);
            Help("确认后停止监测，删除本工具保存的账号、密码、\n设置、运行记录和自启快捷方式。此操作无法撤销。\n当前校园网连接不受影响。",ClearButton);
            Help("自动登录时填写本人学校统一身份认证账号，\n通常为学号。更换账号时需要重新填写密码。\n只提醒模式无需填写此项。",accountLabel,Account,Account.Parent);
            Help("使用学校统一身份认证密码。首次或换账号时必填。\n同一账号留空可沿用已保存的密码。\n改密后，请填入新密码再点“保存并启用”。",passwordLabel,Password,Password.Parent);
            Help("按学校登录页选择已绑定的运营商。\n网页没有运营商选项时才选“无需选择”。\n选“校园网”时，定时检测和“仅检测”只查认证页。",carrierLabel,Carrier);
            Line(p,0,164,708);
            var runLabel=LabelAt(p,"运行选项",0,178,135,29,bold,Ink);
            CheckAt(p,Startup,"随 Windows 登录启动",0,214,213);
            CheckAt(p,HideOnClose,"关闭窗口时隐藏到托盘",237,214,216);
            CheckAt(p,Notify,"显示状态通知",491,214,195);
            Notify.Checked=true;
            var privacy=LabelAt(p,"自动登录仅使用 https://portal.csu.edu.cn/。账号和密码由当前 Windows 用户加密保存。",0,254,706,31,small,Quiet);
            Help("设置启动、关闭窗口和状态通知的行为。\n修改后点“保存并启用”生效。",runLabel);
            Help("默认关闭。勾选并保存后，登录 Windows 时\n助手会通过当前用户的启动快捷方式在托盘启动。\n取消勾选并保存即可关闭自启。",Startup);
            Help("默认关闭窗口就退出。勾选并保存后，\n点右上角的关闭按钮会隐藏窗口，监测可继续。\n如需退出，请右键点击托盘图标选择“退出”。",HideOnClose);
            Help("默认开启。窗口隐藏时，重要状态变化可触发提醒。\n取消勾选并保存后仍可在窗口或运行记录中查看。\nWindows 通知设置也会影响提醒。",Notify);
            Help("账号和密码由当前 Windows 用户加密保存在本机。\n仅在核对学校 HTTPS 认证页后才会自动填表。\n请只在自己的电脑上使用本人账号。",privacy);
        }
        void UpdateLoginHelp()
        {
            Account.Enabled=Password.Enabled=LoginMode.Checked;
            hint.Text=LoginMode.Checked?"首次或更换账号时填写密码，之后留空可沿用。请选择登录页上常用的运营商。":
                "只提醒模式无需密码。已保存的凭据会保留，助手不会提交登录表单。";
        }
        void BuildNetwork(Panel p)
        {
            var netLabel=LabelAt(p,"联网检测网址",0,6,160,29,bold,Ink);
            ButtonAt(p,ResetSites,"恢复默认",608,4,100,32,2);
            var mainLabel=LabelAt(p,"主站",0,47,56,35,normal,Ink);
            var backupLabel=LabelAt(p,"备用",0,95,56,35,normal,Ink);
            Input(p,Primary,"主检测网址",62,47,415);
            Input(p,Secondary,"备用检测网址，可留空",62,95,415);
            ButtonAt(p,TestFirst,"测试",489,47,65,35,0);
            ButtonAt(p,TestSecond,"测试",489,95,65,35,0);
            ConfigureResult(p,ResultFirst,47);ConfigureResult(p,ResultSecond,95);
            Primary.TextChanged+=(s,e)=>ResultFirst.Text="";
            Secondary.TextChanged+=(s,e)=>ResultSecond.Text="";
            var siteHint=LabelAt(p,"支持 HTTPS 公网域名或路径。备用可留空，测试不提交账号密码。",0,135,706,27,small,Quiet);
            Help("检测站点用于判断外网是否可达，保存后生效。\n检测不会发送校园网账号、密码或 Cookie。\n站点可以看到请求来源的公网地址。",netLabel);
            Help("主站必填。输入稳定的公网域名或 HTTPS 地址，\n例如 www.baidu.com，省略协议会自动补上 HTTPS。\n默认使用小米的联网检测地址。",mainLabel,Primary,Primary.Parent);
            Help("可留空，或填一个与主站不同的公网 HTTPS 地址。\n默认备用站由华为提供。主站失败而备用站可达时，\n接下来 5 分钟优先检查备用站。",backupLabel,Secondary,Secondary.Parent);
            Help("仅接受公网域名的 HTTPS 地址，端口为 443。\n请勿填写 IP、内网域名、账号密码、令牌、\n查询参数或 # 片段。建议使用允许定期访问的小页面。",siteHint);
            const string testHelp="使用当前超时设置，校外也可测试。\n不会保存设置、跟随跳转或提交登录。\n选了“校园网”时，点此按钮仍会访问该站。";
            Help("匿名访问主站一次。\n"+testHelp,TestFirst);
            Help("匿名访问备用站一次。\n"+testHelp,TestSecond);
            const string resultHelp="显示响应码和耗时（毫秒），或失败原因。\n内置站点须返回 204，自定义站点接受 200 至 299。\n若返回 301 或 302，请改填跳转后的 HTTPS 地址。";
            Help("主站测试结果\n"+resultHelp,ResultFirst);
            Help("备用站测试结果\n"+resultHelp,ResultSecond);
            Help("只还原本页的两个检测网址和检测时间。\n默认每 10 秒检查一次，单站超时 2 秒。\n点“保存并启用”后应用到后台监测。",ResetSites);
            Line(p,0,172,708);
            Number(p,Interval,"检测间隔",0,189,1,3600,10,"秒",
                "决定多久发起一轮检查。上轮未结束时跳过本轮。\n间隔越短，请求越多。1 秒适合短时排查。");
            Number(p,TimeoutSeconds,"单次超时",362,189,1,15,2,"秒",
                "每个外网站点最多等待多久，包含域名解析时间。\n网络慢时可调高。手动测试使用当前输入值。");
            var timing=LabelAt(p,"可输入 1 至 3600 秒。建议日常用 10 秒，短间隔会增加请求量。上次检测未结束时会跳过本轮。",0,248,706,45,small,Quiet);
            Help("可直接输入整数，或点数字框右侧的上下箭头。\n检测、复核和登录均需要时间，实际恢复时间\n可能超过一个检测间隔。",timing);
        }
        void BuildPolicy(Panel p)
        {
            var policyLabel=LabelAt(p,"何时尝试登录",0,6,229,32,bold,Ink);
            ButtonAt(p,ResetPolicy,"恢复默认",608,4,100,32,2);
            var policyHint=LabelAt(p,"检测站点不可达时，助手会向校园网认证页核实。只有连续确认需要登录才会操作。",0,42,706,26,normal,Quiet);
            Help("外网检测都未通过时，助手会检查学校认证页。\n选“校园网”时直接检查认证页。\n网络切换或认证状态不明确时会跳过本次登录。",policyLabel,policyHint);
            Help("只还原本页的登录策略。默认确认 2 次，\n两次间隔 2 秒，登录冷却 30 分钟。\n点“保存并启用”后生效。",ResetPolicy);
            Number(p,ConfirmCount,"连续确认",0,86,2,5,2,"次",
                "含首次检测。每次都确认需要认证才登录或提醒。\n次数越多，越能避开短暂断网，但等待更久。");
            Number(p,ConfirmDelay,"复核间隔",362,86,1,60,2,"秒",
                "发现需要登录后，等待多久再确认一次。\n例如确认 3 次、间隔 2 秒，共等待 4 秒，\n另加实际检测所需时间。");
            Number(p,Cooldown,"登录冷却",0,141,5,180,30,"分钟",
                "两次自动登录尝试之间至少要相隔这么久。\n冷却期间仍可检测网络或手动登录。");
            var coolHint=LabelAt(p,"仅限制自动登录，联网检测照常进行。",362,141,344,39,small,Quiet);
            Help("冷却从上一次自动尝试开始计算。\n重新启用监测仍会检查冷却时间。\n急需联网时可点“打开认证页”手动登录。",coolHint);
            var note=new Surface(Paper,Edge,9);
            Put(p,note,0,207,707,82);
            var failureLabel=LabelAt(note,"登录失败后暂停",16,7,490,29,bold,Ink);
            var failureHint=LabelAt(note,"如遇验证码、密码错误或未确认登录成功，请手动处理，再点“保存并启用”。",16,37,674,33,normal,Quiet);
            failureLabel.BackColor=failureHint.BackColor=Paper;
            Help("自动登录未确认成功时，助手会暂停，避免反复提交。\n请点“打开认证页”完成验证或核对账号和运营商。\n处理后点“保存并启用”恢复监测。",note,failureLabel,failureHint);
        }
        internal void SelectPage(int index)
        {
            for(int i=0;i<3;i++)
            {
                pages[i].Visible=index==i; tabs[i].Selected=index==i; tabs[i].Invalidate();
            }
            pages[index].BringToFront();
        }
        void Number(Control p,NumericUpDown field,string title,int x,int y,int min,int max,int val,string unit,string explanation)
        {
            var nameLabel=LabelAt(p,title,x,y,92,39,normal,Ink);
            field.Minimum=min;field.Maximum=max;field.Value=val;field.TextAlign=HorizontalAlignment.Center;
            field.Font=section; field.AccessibleName=title+"（"+unit+"）";
            Put(p,field,x+97,y+4,100,32);
            var unitLabel=LabelAt(p,unit,x+208,y,50,39,normal,Ink);
            var rangeLabel=LabelAt(p,min+" – "+max,x+253,y,90,39,small,Quiet);
            string text=title+"可设 "+min+" 至 "+max+" "+unit+"，默认 "+val+" "+unit+"。\n"
                +explanation+"\n点“保存并启用”后应用到后台监测。";
            Help(text,field,nameLabel,unitLabel,rangeLabel);
            // NumericUpDown has separate native windows for the text and the arrows.
            foreach(Control part in field.Controls) tips.SetToolTip(part,tips.GetToolTip(field));
        }
        void ConfigureResult(Control p,Label field,int y)
        {
            field.ForeColor=Quiet;field.Font=small;field.AutoEllipsis=true;
            field.TextAlign=ContentAlignment.MiddleLeft;Put(p,field,568,y,139,35);
        }
        void CheckAt(Control p,CheckBox c,string text,int x,int y,int w)
        {
            c.Text=text; c.Cursor=Cursors.Hand; Put(p,c,x,y,w,31);
        }
        void Input(Control p,TextBox field,string access,int x,int y,int w)
        {
            var outline=new Surface(Color.White,Edge,6);
            Put(p,outline,x,y,w,36);
            field.AccessibleName=access;field.BorderStyle=BorderStyle.None;
            field.GotFocus+=(s,e)=>{outline.Stroke=Accent;outline.Invalidate();};
            field.LostFocus+=(s,e)=>{outline.Stroke=Edge;outline.Invalidate();};
            Put(outline,field,9,8,w-18,24);
        }
        void Line(Control p,int x,int y,int w) {Put(p,new Panel{BackColor=Edge},x,y,w,1);}
        void Put(Control p,Control child,int x,int y,int w,int h)
        {
            child.SetBounds(x,y,w,h); child.TabIndex=p.Controls.Count; p.Controls.Add(child);
        }
        Label LabelAt(Control p,string t,int x,int y,int w,int h,Font font,Color color)
        {
            var label=new Label{Text=t,Font=font,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            Put(p,label,x,y,w,h);return label;
        }
        void ButtonAt(Control p,ActionButton b,string text,int x,int y,int w,int h,int kind)
        {
            b.Text=text;b.Kind=kind;b.BackColor=p.BackColor;
            Put(p,b,x,y,w,h);
        }
    }
}

