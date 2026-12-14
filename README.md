<p align="center">
  <img src="docs/icon.png" width="88" height="88" alt="校园网助手图标">
</p>
<h1 align="center">中南大学校园网助手</h1>
<p align="center">
  <a href="https://github.com/IlD-C/CSU-Portal-Helper/releases/latest/download/CsuPortalHelper-win-x64.zip"><b>下载 Windows x64 版</b></a>
  · <a href="https://github.com/IlD-C/CSU-Portal-Helper/releases">版本与校验值</a>
  · <a href="使用说明.txt">使用说明</a>
</p>

适用于中南大学宿舍有线网和 CSU-Student 的非官方 Windows 工具。网络中断时，助手会核对学校认证页。你可以选择接收提醒并手动登录，也可以让助手使用本人账号自动登录。

![网络检测页示例，包含主站、备用站、检测间隔与超时设置](docs/network.png)

## 使用方法

1. 从 Releases 下载 `CsuPortalHelper-win-x64.zip`，完整解压，双击 **校园网助手.exe**。请保留同目录两个 DLL。
2. 先点 **仅检测**。希望自己操作登录时，选择 **只提醒我**，无需填写密码。
3. 如要自动登录，请在自己的电脑上填写本人统一身份认证账号、密码和常用运营商。点击 **保存并启用**，再按需隐藏到托盘。
4. 将鼠标停在设置项上即可查看解释。想主动注销或切换设备时，请先暂停监测。

详见[使用说明](使用说明.txt)。请遵守学校网络使用规定。正处于正常连接时无需为测试主动注销。

## 适用范围

| 环境 | 说明 |
| --- | --- |
| Windows 10 22H2 x64 | 已在有线网络下验证程序运行、检测和界面 |
| Windows 11 x64 | 预期兼容，尚无实机验证 |
| 32 位 Windows、Windows ARM64 | 未提供对应原生版本，未验证 ARM64 仿真 |
| macOS、Linux、手机系统 | 当前没有相应版本 |

使用 [Microsoft .NET Framework 4.8 或 4.8.1](https://learn.microsoft.com/zh-cn/dotnet/framework/get-started/system-requirements)。自动登录需要可用且保持更新的 [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。压缩包包含加载器和托管组件，不包含完整运行时。程序为未签名的 x64 构建。

- 学校认证域名 `portal.csu.edu.cn` 需解析到 `10.1.1.1`。有线网还要求接口地址位于 `100.64.0.0/10`。无线连接需已取得有效的 IPv4 地址。
- [宿舍 CSU-Student](https://nic.csu.edu.cn/info/1086/1613.htm) 使用该入口。[公共区域 CSU-WIFI](https://nic.csu.edu.cn/info/1086/1612.htm) 使用另一入口，不在本工具覆盖范围内。学校网页变动、验证码、运营商选择项变化可能导致需要手动登录。
- 当前版本未对真实账号执行掉线重登测试。Wi-Fi 切换、登录点击和失败处理采用模拟场景验证。
- 不绑定特定 CPU、主板、硬盘序列号或网卡型号。使用 Windows IP Helper 获取到门户的路由和活动网卡，部分接口不可用时回退到系统网卡枚举。CPU 占用受设备、网络时延及检测间隔影响。

## 常用设置

| 设置 | 默认值 | 可选范围 |
| --- | --- | --- |
| 检测间隔 | 10 秒 | 1 至 3600 秒 |
| 单次超时 | 2 秒 | 1 至 15 秒 |
| 连续确认 | 2 次 | 2 至 5 次 |
| 复核间隔 | 2 秒 | 1 至 60 秒 |
| 登录冷却 | 30 分钟 | 5 至 180 分钟 |

日常使用建议先保留默认值。1 秒间隔适合短时排查。若上一轮尚未完成，助手会跳过本次定时检测。

## 检测和隐私

- 外网正常时每轮只访问一个检测站。默认主站为 `connect.rom.miui.com`，备用站为 `connectivitycheck.platform.hicloud.com`。可以更换为允许定时访问的 HTTPS 公网网址。站点能看到访问者的出口 IP 与请求时间，检测请求不附带校园网凭据。避免使用带有个人信息的路径。
- 选择运营商“校园网”后，定时检查只访问认证门户。手动点击“测试”会访问选定的站点。仅在连续确认需要认证后才会尝试登录。失败时暂停，验证码需自行完成。
- 账号、密码和设置由 Windows 当前用户的 DPAPI 加密保存。它不能抵御以同一用户身份运行的恶意程序。请勿在共享账号下保存密码。切换到“只提醒我”会保留先前的本地设置，若需删除请用 **清除设置**。
- 配置、最近 150 条状态变化和独立的 WebView2 数据目录位于 `%LOCALAPPDATA%\CsuPortalHelper`。清除设置会删除加密配置、运行记录和本工具的自启快捷方式。需要移除 WebView2 本地数据时，退出后再清理该数据目录。
- 请不要在 Issue、截图或附件中公开账号、密码、学号、完整 IP、MAC 地址、Cookie、认证请求、日志原文或加密配置。反馈时可提供系统版本、接入方式、问题发生步骤和脱敏后的提示。

## 从源码构建

在 Windows x64 上使用 PowerShell 5.1 或更高版本，于源码根目录运行

```powershell
.\build.ps1
```

构建脚本使用 Windows 自带的 .NET Framework 64 位 C# 编译器，首次构建从 NuGet 获取固定版本 [Microsoft.Web.WebView2 1.0.4370.26](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26)，校验 SHA-256 后提取所需组件。结果保存在 `bin\win-x64`。如已下载该版本的官方包，可离线指定其路径

```powershell
.\build.ps1 -LocalPackage '.\microsoft.web.webview2.1.0.4370.26.nupkg'
```

## 署名与许可

编写者 **青岚** 是 AI 编程助手在本项目中使用的笔名。本项目按 [MIT 许可证](LICENSE) 发布。随附的 Microsoft WebView2 组件适用其[第三方许可证](WebView2-LICENSE.txt)。
