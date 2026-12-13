<p align="center"><img src="docs/mark.png" width="74" height="74" alt="小钥"></p>

<h1 align="center">小钥 · XiaoYao</h1>

<p align="center">Windows 本地密码库，支持为 Codex 等 MCP 客户端逐项授权。</p>

<p align="center">
  <a href="https://github.com/Colence123/XiaoYao/releases/download/v3.3.0/XiaoYao-3.3.0-windows.zip"><strong>下载 Windows 便携包</strong></a>　·　
  <a href="https://github.com/Colence123/XiaoYao/releases/download/v3.3.0/XiaoYao-3.3.0.exe">单文件 EXE</a>　·　
  <a href="https://github.com/Colence123/XiaoYao/releases/tag/v3.3.0">版本与校验值</a>　·　
  <a href="src/使用说明.md">使用说明</a>
</p>

<p align="center">v3.3.0　／　Windows 10、11　／　C# · WPF　／　MIT</p>

![小钥主界面，左侧按标签筛选，中间搜索凭据，右侧查看详情。图中均为虚构数据。](docs/home.png)

## 两分钟上手

1. 准备 .NET Framework 4.8 和 GnuPG 2.x。可选 [Gpg4win](https://www.gpg4win.org/) 或带 GPG 的 [Git for Windows](https://gitforwindows.org/)。**下载包不含 GPG**。
2. 将 ZIP 解压到自己可写的私有文件夹，双击 **小钥.exe**。默认打开同目录的 `keys.gpg`。已有其他库可选「打开其他库」。
3. 首次使用时输入两次至少 12 位的主密码，点「创建密码库」。请妥善保管主密码，并在「密码库设置」里另存一份加密备份。

程序未做代码签名。请从本仓库的 [Releases](https://github.com/Colence123/XiaoYao/releases) 下载，用 PowerShell 的 `Get-FileHash .\XiaoYao-3.3.0-windows.zip` 对照 [SHA256SUMS.txt](https://github.com/Colence123/XiaoYao/releases/download/v3.3.0/SHA256SUMS.txt)。升级前先做备份并关闭旧版，只替换程序文件，保留原来的库和备份。

## 日常使用

| 要做的事 | 操作 |
| --- | --- |
| 快速找到一项凭据 | 按 `Ctrl+F` 输入标题、账户、网址或标签，用方向键选择，按 `Ctrl+D` 复制密码或密钥。 |
| 区分相似账户 | 点击凭据图标，选择 24 个图案和 8 种颜色，或导入本地图片、获取网站图标。 |
| 清理标签 | 左栏「标签 → 管理」显示受影响的条目数。删除标签会保留全部凭据。 |
| 一起保存多项更改 | 编辑后点「暂存」，按 `Ctrl+S` 写入。保存时校验加密回读，并保留上一版密文。 |
| 离开电脑 | `Ctrl+L` 立即锁定。默认空闲 5 分钟自动锁定。锁定会放弃未保存的修改和暂存项。 |

### 3.3 新增自定义图标

点击详情或编辑页的图标，切到「自定义」。支持 PNG、JPEG、ICO、GIF、BMP，原图最大 6 MiB。小钥将缩略图与凭据一起加密，移走原图也能显示。滚轮每格的移动距离调低了 20%。

只有点「获取网站图标」才会请求该站点。小钥从输入的网址提取域名，通过 HTTPS 查找图标，不发送原网址路径、参数、Cookie 或库中凭据。访问会向目标站点和网络服务暴露连接信息。内网站点或只提供 SVG、站外图标的网站可改用本地导入。

<p align="center"><img src="docs/custom.png" width="760" alt="自定义图标弹窗，支持导入本地图片和获取网站图标"></p>

## 给 Agent 一次授权

本地代理默认关闭。打开「Agent 授权 → 接入配置」，复制客户端配置，按[接入说明](src/使用说明.md)启动代理并核对配对码。你在桌面选择一项凭据、允许的动作和有效期。以 GitHub 为例，可让 Codex 先执行这条指令。

> 调用 vault_connect，把配对码给我，等待我在小钥里授权。授权后用 vault_status 获取编号，用 vault_verify 检查 GitHub 认证，只报告是否成功。

| 工具 | 用途 |
| --- | --- |
| `vault_connect` / `vault_status` | 建立配对、查询当前连接的授权。 |
| `vault_verify` | 代办 GitHub、OpenAI 或 DeepSeek 的认证检查。 |
| `vault_chat` | 用批准的模型发送消息。请求会发往所选服务，可能产生费用。 |
| `vault_configure` | 按桌面授权写入代理配置，另有需明确确认的明文兼容模式。 |

**权限边界**　安全代理生成的配置含本地地址和临时访问码。授权期间，持码的本地应用也可消耗额度。明文兼容模式会把真实密钥写入文件，撤销授权后文件仍然存在。同一 Windows 账户下有桌面或进程控制权的软件可能取得明文。只授权可信客户端，高风险场景请使用独立账户和短期凭据。详见[安全说明](SECURITY.md)。

## 从源码构建

在 64 位 Windows 上安装 .NET SDK 8 或更新版本、.NET Framework 4.8、PowerShell 7.2 或更新版本，并准备系统自带的 `tar`。在项目根目录运行以下命令。

```powershell
pwsh -File .\src\build.ps1
pwsh -File .\src\build.ps1 -Test
.\src\.build\check.exe
```

第一步生成根目录的 `小钥.exe`，还原依赖并校验 SHA-256。测试使用临时库和模拟外部服务，运行前请先关闭本账户正在使用的小钥代理。联网图标测试、样例预览及离线构建方式见[使用说明](src/使用说明.md)。

## 许可与反馈

小钥采用 [MIT 许可](LICENSE)。内嵌依赖 [YamlDotNet 16.3.0](src/YamlDotNet.LICENSE.txt) 保留其原始许可。程序内可以从「密码库设置 → 查看开源许可」阅读两份声明。

可在 [Issues](https://github.com/Colence123/XiaoYao/issues) 反馈问题。请只用虚构样例复现，勿上传密码库、备份、主密码、密钥、配对码或含个人数据的截图。
