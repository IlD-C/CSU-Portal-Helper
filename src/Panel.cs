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

    // A momentary button, never a toggle. A click or an accessibility "invoke"
    // without a matching press cannot leave the password visible.
    internal sealed class PasswordEye : Button
    {
        bool hot,mouseHeld,keyHeld;
        internal bool Revealing { get { return mouseHeld||keyHeld; } }
        internal event EventHandler RevealChanged;
        internal PasswordEye()
        {
            DoubleBuffered=true; Cursor=Cursors.Hand;
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
            AccessibleRole=AccessibleRole.PushButton;
            AccessibleName="按住核对本次输入的密码";
            AccessibleDescription="按住鼠标左键或空格键显示，松开即隐藏。仅限本次输入，不能查看已保存的密码。";
            SetStyle(ControlStyles.ResizeRedraw,true);
        }
        void Changed()
        {
            Invalidate();
            if(RevealChanged!=null)RevealChanged(this,EventArgs.Empty);
        }
        internal void Conceal()
        {
            if(!Revealing)return;
            mouseHeld=keyHeld=false; Changed();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left && Enabled && Visible && ClientRectangle.Contains(e.Location)
                && (Focused||Focus()) && !Revealing)
            { mouseHeld=true;Changed(); }
        }
        protected override void OnMouseUp(MouseEventArgs e){Conceal();base.OnMouseUp(e);}
        protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hot=false;Conceal();Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(mouseHeld&&!ClientRectangle.Contains(e.Location))Conceal();
            base.OnMouseMove(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(!Capture&&mouseHeld)Conceal();
            base.OnMouseCaptureChanged(e);
        }
        protected override void WndProc(ref Message m)
        {
            // Ignore auto-repeat, including after cancellation while space is still down.
            if(m.Msg==0x100 && m.WParam.ToInt32()==(int)Keys.Space &&
               (m.LParam.ToInt64()&0x40000000L)!=0)return;
            base.WndProc(ref m);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(e.KeyData==Keys.Space)
            {
                e.Handled=true;
                if(Enabled&&Visible&&Focused&&!Revealing){keyHeld=true;Changed();}
                return;
            }
            Conceal();base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if(e.KeyCode==Keys.Space){Conceal();e.Handled=true;return;}
            base.OnKeyUp(e);
        }
        protected override void OnLostFocus(EventArgs e){Conceal();base.OnLostFocus(e);}
        protected override void OnVisibleChanged(EventArgs e){if(!Visible)Conceal();base.OnVisibleChanged(e);}
        protected override void OnEnabledChanged(EventArgs e){if(!Enabled)Conceal();base.OnEnabledChanged(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.Clear(Color.White);
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(Width/34f,Height/32f);
            Color ink=!Enabled?Color.FromArgb(170,184,193):hot||Revealing?MainPanel.Accent:MainPanel.Quiet;
            if(Enabled&&(hot||Revealing))
                using(var path=Surface.Shape(new RectangleF(1,1,32,30),6))
                using(var brush=new SolidBrush(Revealing?Color.FromArgb(211,239,237):Color.FromArgb(235,246,248)))
                    g.FillPath(brush,path);
            using(var pen=new Pen(ink,1.65f))
            using(var brush=new SolidBrush(ink))
            {
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawBezier(pen,7.5f,16f,12f,8f,22f,8f,26.5f,16f);
                g.DrawBezier(pen,7.5f,16f,12f,24f,22f,24f,26.5f,16f);
                if(Revealing)g.FillEllipse(brush,13.6f,12.6f,6.8f,6.8f);
                else g.DrawEllipse(pen,14.25f,13.25f,5.5f,5.5f);
            }
            g.Restore(state);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-2,-2));
        }
    }

    // Paint over the edit instead of changing ES_PASSWORD, recreating its handle
    // or copying secrets into a label, tooltip, accessible name or placeholder.
    internal sealed class PasswordOverlay : Control
    {
        readonly TextBox input;
        readonly PasswordEye eye;
        internal PasswordOverlay(TextBox field,PasswordEye button)
        {
            input=field;eye=button;
            BackColor=Color.White;TabStop=false;Cursor=Cursors.IBeam;
            AccessibleRole=AccessibleRole.None;
            SetStyle(ControlStyles.Selectable,false);
            SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Left&&input.Enabled)input.Focus();
            base.OnMouseDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if(input.TextLength==0)
            {
                float d=Height*.24f;
                using(var brush=new SolidBrush(MainPanel.Quiet))
                {
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    for(int i=0;i<8;i++)e.Graphics.FillEllipse(brush,1+i*d*2,(Height-d)/2,d,d);
                }
            }
            else if(eye.Revealing&&eye.Focused&&eye.Enabled&&input.Enabled)
            {
                // Anchor a long password near the insertion point. Never store the text.
                string current=input.Text;
                const TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|
                    TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
                int caret=input.GetPositionFromCharIndex(input.SelectionStart).X;
                int width=TextRenderer.MeasureText(e.Graphics,current,Font,Size.Empty,flags).Width;
                int offset=0;
                if(width>Width)
                {
                    int cursor=input.SelectionStart;
                    int anchor=cursor>=current.Length?width:
                        TextRenderer.MeasureText(e.Graphics,current.Substring(0,cursor),Font,Size.Empty,flags).Width;
                    offset=Math.Min(width-Width,Math.Max(0,anchor-Math.Max(Width/2,caret)));
                }
                TextRenderer.DrawText(e.Graphics,current,Font,new Rectangle(-offset,0,Math.Max(width,Width),Height),ForeColor,flags);
            }
        }
    }

    internal class MainPanel : Form
    {
        internal event Action TrayStyleChanged;
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Settings, system colours, display, DPI and theme changes. No polling.
            switch(m.Msg)
            {
                case 0x001A: case 0x0015: case 0x007E: case 0x02E0: case 0x031A:
                    var changed=TrayStyleChanged;
                    if(changed!=null && !IsDisposed)changed();
                    break;
            }
        }

        internal readonly TextBox Account=new TextBox(),Password=new TextBox(),Primary=new TextBox(),Secondary=new TextBox();
        internal readonly ComboBox Carrier=new ComboBox();
        internal readonly CheckBox Startup=new CheckBox(),HideOnClose=new CheckBox(),Notify=new CheckBox();
        internal readonly CheckBox NotifySuccess=new CheckBox(),NotifyFailure=new CheckBox(),
            NotifyOutage=new CheckBox(),NotifyBrief=new CheckBox(),NotifyRecovery=new CheckBox(),
            NotifyVpn=new CheckBox(),NotifyUpdate=new CheckBox(),NotifySound=new CheckBox(),
            PreferCampus=new CheckBox(),CheckVpn=new CheckBox(),WatchLinks=new CheckBox(),AutoUpdate=new CheckBox();
        internal readonly RadioButton LoginMode=new RadioButton(),MonitorMode=new RadioButton();
        internal readonly ActionButton EnableButton=new ActionButton(),PauseButton=new ActionButton(),
            ClearButton=new ActionButton(),CheckButton=new ActionButton(),PortalButton=new ActionButton(),
            TrayButton=new ActionButton(),HistoryButton=new ActionButton(),TestFirst=new ActionButton(),
            TestSecond=new ActionButton(),ResetSites=new ActionButton(),ResetPolicy=new ActionButton();
        internal readonly Label Status=new Label(),Saved=new Label(),ResultFirst=new Label(),ResultSecond=new Label();
        internal readonly Label Diagnostics=new Label(),Statistics=new Label(),UpdateStatus=new Label();
        internal readonly ActionButton DiagnoseButton=new ActionButton(),CheckUpdate=new ActionButton(),
            InstallUpdate=new ActionButton(),ReleaseNotes=new ActionButton(),GitHub=new ActionButton(),
            Rollback=new ActionButton();
        internal readonly NumericUpDown Interval=new NumericUpDown(),TimeoutSeconds=new NumericUpDown(),
            ConfirmCount=new NumericUpDown(),ConfirmDelay=new NumericUpDown(),Cooldown=new NumericUpDown();
        internal int IntervalSeconds {get{return (int)Interval.Value;} set{Interval.Value=value<1||value>3600?10:value;}}
        readonly Panel[] pages=new Panel[5];
        readonly ActionButton[] tabs=new ActionButton[5];
        internal static readonly Color Ink=Color.FromArgb(24,47,61),Quiet=Color.FromArgb(84,105,117),
            Accent=Color.FromArgb(0,111,120),Edge=Color.FromArgb(207,220,226);
        static readonly Color Tint=Color.FromArgb(234,247,246),Paper=Color.FromArgb(247,250,251);
        readonly Font normal,small,bold,section;
        readonly Label hint=new Label();
        readonly Label passwordState=new Label();
        readonly PasswordEye eye=new PasswordEye();
        PasswordOverlay passwordOverlay;
        string savedAccount="",editingAccount="";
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
            Help("查看当前运行模式和实际检测间隔。\n实际检测间隔可能随网络状态自动调整。\n修改选项后，请点“保存并启用”应用新设置。",Saved);
            Help("查看最近的检测结果、登录进度或暂停原因。\n检测站点可达只代表该站可访问。\n如有异常，可打开认证页核实或查看运行记录。",band,Status);
            Help("按当前输入检测一次网络和认证页，不填写账号密码。\n若需要登录，选择自动登录和运营商后，\n还会检查网页表单与运营商是否匹配。\n后台监测仍按原设置运行，必要时请先暂停。",CheckButton);
            var nav=new[]{"账号与连接","网络检测","登录策略","通知与诊断","关于与更新"};
            Line(this,24,221,708);
            for(int i=0;i<tabs.Length;i++)
            {
                int index=i;
                tabs[i]=new ActionButton();
                ButtonAt(this,tabs[i],nav[i],24+i*144,174,132,47,4);
                tabs[i].Click+=(s,e)=>SelectPage(index);
                tabs[i].Font=bold;
            }
            for(int i=0;i<pages.Length;i++)
            {
                pages[i]=new Panel { BackColor=Color.White };
                Put(this,pages[i],24,229,708,300);
            }
            Help("选择自动登录或只提醒，设置运营商、启动和通知。\n切换标签页不会保存改动。",tabs[0]);
            Help("设置外网检测网址、检测间隔和超时时间。\n可以先单独测试网址，再保存。",tabs[1]);
            Help("设置登录前的确认次数、复核间隔和登录冷却。\n这些设置可减少网络短暂中断时的误操作。",tabs[2]);
            Help("选择要接收的通知，配置网卡和代理检查。\n可手动诊断连接并查看本次运行的重连统计。",tabs[3]);
            Help("查看本机版本和 GitHub 发布说明，检查更新。\n安装和回退都需要手动操作。",tabs[4]);
            BuildAccount(pages[0]); BuildNetwork(pages[1]); BuildPolicy(pages[2]);
            BuildDiagnostics(pages[3]); BuildUpdates(pages[4]);
            var bar=new Panel {BackColor=Paper};
            Put(this,bar,0,533,756,69);Line(bar,0,0,756);
            ButtonAt(bar,TrayButton,"隐藏到托盘",24,15,112,38,0);
            var applyNote=LabelAt(bar,"保存后应用所有页面的设置",158,15,252,38,small,Quiet);
            ButtonAt(bar,PauseButton,"暂停",475,15,95,38,0);
            ButtonAt(bar,EnableButton,"保存并启用",585,15,147,38,1);
            EnableButton.Font=bold;
            Help("隐藏窗口，保留当前运行状态。未保存的密码会清空。\n双击托盘图标可返回，右键可暂停或退出。",TrayButton);
            Help("停止定时检查和后续自动登录，保留设置和当前连接。\n已发出的登录请求无法撤回。点“保存并启用”恢复。",PauseButton);
            Help("一次保存所有页面的设置，随后开始检测。\n选择自动登录后，满足登录条件就会尝试登录。\n若只想查看连接状态，请点“仅检测”。",EnableButton,applyNote);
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
            var passwordLabel=LabelAt(p,"密码",258,54,50,23,normal,Ink);
            passwordState.Font=small;passwordState.TextAlign=ContentAlignment.MiddleRight;
            passwordState.AccessibleName="密码保存状态";
            Put(p,passwordState,308,54,179,23);
            var carrierLabel=LabelAt(p,"运营商",508,54,194,23,normal,Ink);
            Input(p,Account,"统一身份认证账号",0,81,237);
            Password.UseSystemPasswordChar=true;
            Input(p,Password,"统一身份认证密码",258,81,229);
            Password.Width=181;
            passwordOverlay=new PasswordOverlay(Password,eye){Visible=false};
            Put(Password.Parent,passwordOverlay,9,8,181,Password.Height);
            passwordOverlay.BringToFront();
            Put(Password.Parent,eye,193,2,34,32);
            eye.RevealChanged+=(s,e)=>RefreshCover();
            Deactivate+=(s,e)=>eye.Conceal();
            Resize+=(s,e)=>{if(WindowState==FormWindowState.Minimized)eye.Conceal();};
            VisibleChanged+=(s,e)=>{if(!Visible)eye.Conceal();};
            Password.GotFocus+=(s,e)=>{eye.Conceal();RefreshCover();};
            Password.LostFocus+=(s,e)=>RefreshCover();
            Password.EnabledChanged+=(s,e)=>RefreshPasswordState();
            Password.TextChanged+=(s,e)=>RefreshPasswordState();
            Account.TextChanged+=(s,e)=>{
                string next=Account.Text.Trim();
                if(next==editingAccount)return;
                bool clear=editingAccount.Length>0 && Password.TextLength>0;
                editingAccount=next;
                if(clear)Password.Clear();
                RefreshPasswordState();
            };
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
            Help("首次登录或更换账号时需填写学校统一身份认证密码。\n固定的八个圆点表示已保存，与密码长度无关。\n同一账号留空可沿用，输入新密码并保存即可更新。",passwordLabel,passwordState,Password,Password.Parent,passwordOverlay);
            Help("按住鼠标左键，或用 Tab 选中后按住空格键，\n即可核对本次输入。松开或移开鼠标就会隐藏。\n已保存的密码不能在此查看。",eye);
            Help("选择本人已绑定的运营商。助手会识别“中国电信”\n和“校园电信”等同一运营商的名称。\n有多个对应项时不会猜选。仅当网页没有运营商\n选项时才选“无需选择”。选“校园网”只检查认证页。",carrierLabel,Carrier);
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
            Help("通知总开关，默认开启。请在“通知与诊断”页\n单独选择通知类型和声音，保存后生效。\n取消勾选后仍可在窗口或运行记录中查看状态。",Notify);
            Help("账号和密码由当前 Windows 用户加密保存在本机。\n仅在核对学校 HTTPS 认证页后才会自动填表。\n请只在自己的电脑上使用本人账号。",privacy);
        }
        void UpdateLoginHelp()
        {
            eye.Conceal();
            Account.Enabled=Password.Enabled=LoginMode.Checked;
            RefreshPasswordState();
        }
        internal void SetSavedPassword(string account,bool hasPassword)
        {
            savedAccount=hasPassword?(account??"").Trim():"";
            RefreshPasswordState();
        }
        bool HasSavedPassword {get{return savedAccount.Length>0 && savedAccount==Account.Text.Trim();}}
        void RefreshPasswordState()
        {
            if(passwordOverlay==null||Disposing||IsDisposed)return;
            eye.Conceal();
            bool saved=HasSavedPassword,typed=Password.TextLength>0,active=LoginMode.Checked;
            bool changed=savedAccount.Length>0&&!saved&&Account.Text.Trim().Length>0;
            eye.Enabled=active&&typed&&Password.Enabled;
            string status,guide;
            if(!active)
            {
                status=typed?"新输入未保存 · 不使用":saved?"已保存 · 不使用":"未保存 · 无需填写";
                guide="只提醒模式无需密码。已保存的凭据会保留，助手不会提交登录表单。";
            }
            else if(typed)
            {
                status="新输入未保存";
                guide="按住眼睛图标核对本次输入，松开即隐藏。点“保存并启用”后生效。";
            }
            else if(saved)
            {
                status="已保存 · 留空沿用";
                guide="密码已加密保存。输入新密码后可按住眼睛核对，留空会继续使用已保存的密码。";
            }
            else
            {
                status=changed?"已更换账号 · 需填密码":"未保存";
                guide=changed?"当前账号没有已保存的密码。请重新输入密码，原账号的密码不会用于此账号。":
                    "首次登录请填写统一身份认证密码。选择登录页上常用的运营商。";
            }
            passwordState.ForeColor=!active?Quiet:typed||changed?Color.FromArgb(157,83,31):saved?Accent:Quiet;
            if(passwordState.Text!=status)passwordState.Text=status;
            if(hint.Text!=guide)hint.Text=guide;
            RefreshCover();
        }
        void RefreshCover()
        {
            if(passwordOverlay==null||Disposing||IsDisposed)return;
            bool show=Password.TextLength==0?HasSavedPassword&&!Password.Focused:
                eye.Revealing&&eye.Focused&&eye.Enabled&&Password.Enabled&&LoginMode.Checked;
            passwordOverlay.Visible=show;
            if(show)passwordOverlay.Refresh();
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
            var policyHint=LabelAt(p,"连续确认需要登录后，填表前会再检查一次。外网恢复或认证页不可达时跳过登录。",0,42,706,26,normal,Quiet);
            Help("普通模式下，主站或备用站任一可达就跳过自动登录。\n即使通过其他网卡联网，也不会自动提交。\n选“校园网”时只复查认证页，不访问外网。\n复查时断网或切换网络，不消耗登录冷却。",policyLabel,policyHint);
            Help("只还原本页的登录策略。默认确认 2 次，\n两次间隔 2 秒，登录冷却 30 分钟。\n点“保存并启用”后生效。",ResetPolicy);
            Number(p,ConfirmCount,"连续确认",0,86,2,5,2,"次",
                "含首次检测。每次都确认需要认证才登录或提醒。\n实际填表前还会额外复查一次，不计入此次数。");
            Number(p,ConfirmDelay,"复核间隔",362,86,1,60,2,"秒",
                "发现需要登录后，等待多久再确认一次。\n例如确认 3 次、间隔 2 秒，共等待 4 秒，\n另加实际检测所需时间。");
            Number(p,Cooldown,"登录冷却",0,141,5,180,30,"分钟",
                "两次自动登录尝试之间至少要相隔这么久。\n冷却期间仍可检测网络或手动登录。");
            var coolHint=LabelAt(p,"仅限制自动登录，联网检测照常进行。",362,141,344,39,small,Quiet);
            Help("冷却从自动尝试填表时开始计算。\n只检查页面不消耗冷却时间。重新启用仍会检查冷却。\n急需联网时可点“打开认证页”手动登录。",coolHint);
            var note=new Surface(Paper,Edge,9);
            Put(p,note,0,207,707,82);
            var failureLabel=LabelAt(note,"登录失败后暂停",16,7,490,29,bold,Ink);
            var failureHint=LabelAt(note,"密码错误或需要验证时暂停。提交后断网时只复查结果，不重复登录。",16,37,674,33,normal,Quiet);
            failureLabel.BackColor=failureHint.BackColor=Paper;
            Help("明确失败会暂停，提交后失去连接则只复查原网络。\n请点“打开认证页”完成验证或核对账号和运营商。\n处理后点“保存并启用”恢复监测。",note,failureLabel,failureHint);
        }
        void BuildDiagnostics(Panel p)
        {
            var title=LabelAt(p,"通知类型",0,3,116,29,bold,Ink);
            var summary=LabelAt(p,"",124,3,580,29,small,Quiet);
            summary.TextAlign=ContentAlignment.MiddleRight;
            Action sync=()=>{
                summary.Text=Notify.Checked?"已勾选通知总开关，可在“账号与连接”中更改。":
                    "未勾选通知总开关。请在“账号与连接”中开启并保存。";
                summary.ForeColor=Notify.Checked?Quiet:Color.FromArgb(157,83,31);
            };
            Notify.CheckedChanged+=(s,e)=>sync();sync();
            Help("这里可以分别选择提醒内容和声音。\n“账号与连接”中的“显示状态通知”是总开关。\n点“保存并启用”生效，系统通知设置也会影响提醒。",title,summary);

            CheckAt(p,NotifySuccess,"自动登录成功",0,33,168);
            CheckAt(p,NotifyFailure,"登录失败",180,33,168);
            CheckAt(p,NotifyOutage,"持续断网",360,33,168);
            CheckAt(p,NotifyBrief,"短暂断网",540,33,168);
            CheckAt(p,NotifyRecovery,"网络恢复",0,64,168);
            CheckAt(p,NotifyVpn,"代理或 VPN 提醒",180,64,168);
            CheckAt(p,NotifyUpdate,"发现新版本",360,64,168);
            CheckAt(p,NotifySound,"通知提示音",540,64,168);
            NotifySuccess.Checked=NotifyFailure.Checked=NotifyOutage.Checked=true;
            NotifyRecovery.Checked=NotifyVpn.Checked=NotifyUpdate.Checked=true;
            Help("自动登录后，认证页确认已登录时提醒。\n默认开启。校园网认证成功后，外网仍可能暂不可用。",NotifySuccess);
            Help("自动登录失败或需要手动处理时提醒。默认开启。\n关闭提醒不会取消登录失败后的保护措施。",NotifyFailure);
            Help("持续异常达到 30 秒后，在下一轮检测时提醒一次。\n默认开启。外网不通时仍会核对学校认证状态。",NotifyOutage);
            Help("首次发现网络连接异常时立即提醒，默认关闭。\n适合排查短时断网，恢复通知可独立设置。",NotifyBrief);
            Help("断网后检测到网络恢复时提醒，默认开启。\n无需重新登录也可能恢复联网。",NotifyRecovery);
            Help("发现代理或 VPN 可能影响连接时提醒，默认开启。\n下方的“检查代理和 VPN”负责检测，\n此项只控制是否发送提醒。",NotifyVpn);
            Help("检测到可用的新版本时提醒，默认开启。\n检查频率由“关于与更新”页设置，提醒不会安装更新。",NotifyUpdate);
            Help("为已开启的通知另外播放提示音，默认关闭。\nWindows 自带通知音和静音仍由系统控制。",NotifySound);

            Line(p,0,102,708);
            var network=LabelAt(p,"网卡与诊断",0,109,128,32,bold,Ink);
            var safety=LabelAt(p,"始终校验学校认证页身份和 HTTPS 证书。",132,109,440,32,small,Quiet);
            ButtonAt(p,DiagnoseButton,"立即诊断",595,108,111,34,0);
            Help("多网卡、代理或 VPN 可能改变流量使用的网络。\n这些选项不会修改 Windows 路由或代理设置。\n学校认证页身份和证书检查无法关闭。",network,safety);
            Help("立即检查当前连接、路由、代理和认证状态。\n仅诊断，不提交账号密码。后台监测仍按原设置运行。",DiagnoseButton);
            CheckAt(p,PreferCampus,"优先核对校园网卡",0,145,221);
            CheckAt(p,CheckVpn,"检查代理和 VPN",240,145,221);
            CheckAt(p,WatchLinks,"网络变化时立即检测",480,145,225);
            PreferCampus.Checked=CheckVpn.Checked=WatchLinks.Checked=true;
            Help("多张网卡同时联网时，核对访问校园网认证页\n和外网检测站点时使用的网络接口是否一致。\n默认开启，不会修改系统网卡优先级。",PreferCampus);
            Help("检查代理或 VPN 可能造成的连接异常，默认开启。\n仅作提示，不会关闭代理或断开 VPN。\n不想收到提醒可单独取消“代理或 VPN 提醒”。",CheckVpn);
            Help("网络连接发生变化时尽快重新检测，默认开启。\n关闭后仍会定时检查，连续故障时放慢频率。\n暂停监测期间不会触发自动登录。",WatchLinks);

            var summaryBox=new Surface(Paper,Edge,9);
            Put(p,summaryBox,0,183,707,111);
            Diagnostics.AccessibleName="当前网络诊断结果";
            Diagnostics.Text="点“立即诊断”查看当前连接、路由、代理和校园网认证状态。";
            Diagnostics.UseMnemonic=false;Diagnostics.BackColor=Paper;
            Diagnostics.TextAlign=ContentAlignment.MiddleLeft;
            Put(summaryBox,Diagnostics,14,5,679,68);
            Line(summaryBox,15,75,676);
            Statistics.AccessibleName="本次运行的重连统计";
            Statistics.Text="本次运行已重连 0 次    ·    最近耗时 —";
            Statistics.UseMnemonic=false;Statistics.BackColor=Paper;
            Statistics.Font=small;Statistics.ForeColor=Accent;
            Statistics.TextAlign=ContentAlignment.MiddleLeft;
            Put(summaryBox,Statistics,14,78,679,28);
            Help("查看最近一次网络诊断摘要。切换网卡或调整代理后，\n可点“立即诊断”重新检查。",summaryBox,Diagnostics);
            Help("本次打开助手以来的重连次数和最近一次耗时。\n退出程序后重新启动，统计会重新开始。",Statistics);
        }
        void BuildUpdates(Panel p)
        {
            var version=LabelAt(p,"校园网助手  v0.2.2",0,6,175,34,section,Ink);
            var badge=new Surface(Tint,Color.Transparent,12);
            Put(p,badge,181,10,100,26);
            var local=LabelAt(badge,"正式版",10,3,80,20,small,Accent);
            local.TextAlign=ContentAlignment.MiddleCenter;local.BackColor=Tint;
            var caption=LabelAt(p,"从 GitHub 获取正式版更新。安装前请查看发布说明并保存设置。",0,43,704,25,small,Quiet);
            Help("这里显示当前运行的版本。\n可点击“检查更新”与 GitHub 上的最新正式版比较。",version,badge,local,caption);
            ButtonAt(p,GitHub,"GitHub 项目",465,7,119,34,2);
            ButtonAt(p,ReleaseNotes,"发布说明",598,7,108,34,0);
            Help("在默认浏览器打开 GitHub 项目主页，\n查看源码、用法和公开的项目信息。",GitHub);
            Help("在浏览器查看 GitHub 发布说明，了解版本变化。\n查看说明不会安装更新。",ReleaseNotes);

            var updates=new Surface(Paper,Edge,9);
            Put(p,updates,0,80,707,124);
            CheckAt(updates,AutoUpdate,"自动检查更新",16,7,152);
            AutoUpdate.BackColor=Paper;AutoUpdate.Checked=true;
            var frequency=LabelAt(updates,"每天最多自动检查一次，安装前需要你确认。",177,7,510,31,small,Quiet);
            frequency.BackColor=Paper;
            Help("默认开启，监测到可联网后每 24 小时最多查询一次。\n只检查版本，不会自动安装。仅校内模式不自动查询。\n关闭后仍可手动检查。",AutoUpdate,frequency);
            Line(updates,15,44,676);
            UpdateStatus.Text="尚未检查更新。";
            UpdateStatus.AccessibleName="更新检查结果";
            UpdateStatus.UseMnemonic=false;UpdateStatus.BackColor=Paper;
            UpdateStatus.TextAlign=ContentAlignment.MiddleLeft;
            Put(updates,UpdateStatus,14,48,432,70);
            ButtonAt(updates,CheckUpdate,"检查更新",459,64,108,37,0);
            ButtonAt(updates,InstallUpdate,"安装更新",580,64,111,37,1);
            CheckUpdate.BackColor=InstallUpdate.BackColor=Paper;
            InstallUpdate.Enabled=false;
            Help("这里显示检查结果、可用版本或更新进度。\n本机版本较新时，无需安装较早的公开版本。",updates,UpdateStatus);
            Help("立即向 GitHub 查询公开版本并与本机比较。\n手动检查无需启用自动检查，不会直接安装。",CheckUpdate);
            Help("有可用更新时才能安装。请先查看发布说明。\n安装前会核对项目 GitHub 正式版的 SHA-256、\n版本和文件清单，校验失败时停止安装。",InstallUpdate);
            var backup=LabelAt(p,"备份与回退",0,212,184,30,bold,Ink);
            var details=LabelAt(p,"安装前核对项目 GitHub 正式版的 SHA-256、版本和文件清单，备份当前版本。\n更新和回退都会保留本机账号与设置。",0,243,551,49,normal,Quiet);
            ButtonAt(p,Rollback,"回退上一版",570,238,136,37,0);
            Rollback.Enabled=false;
            Help("有可用备份时，可以恢复上一次更新前的程序版本。\n回退不会恢复旧密码，也不会清除当前设置。",backup,details,Rollback);
        }
        internal void SelectPage(int index)
        {
            eye.Conceal();
            for(int i=0;i<pages.Length;i++)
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

