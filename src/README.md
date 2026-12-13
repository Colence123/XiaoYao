# 源码导览

从[项目根目录](../README.md)构建，保留根目录的 LICENSE。使用方法见[使用说明](使用说明.md)。

- Main.cs、UI.cs、Style.xaml、Chrome.cs 和 Picker.cs 负责 WPF 界面、对话框和文件选择。
- Store.cs 负责 GnuPG 进程、YAML 读写、保存校验和加密备份。
- IconPicture.cs 和 SiteIcon.cs 处理缩略图、网站地址校验和主动获取。
- Bridge.cs、Broker.cs、Operations.cs、Proxy.cs 和 AgentUI.cs 负责 MCP、授权、代办操作和本地代理。
- Checks.cs 和 AgentChecks.cs 包含样例数据和回归检查。build.ps1 生成桌面程序或测试程序，icon.ps1 生成应用图标。
