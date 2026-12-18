# LanPin 1.0

面向 Minecraft Java 的 Windows 联机工具。正式版采用蓝橙马卡龙配色、原生 WinUI 3 与 HarmonyOS Sans SC，重点改进首页、状态卡片和外观设置的层次及操作体验。

## 下载

[1.0 正式版](https://github.com/hongmingniu/LanPin/releases/tag/v1.0.0) · [网站下载与宣传片](https://www.kwaima.cn/projects/lanpin/) · [历史版本](https://github.com/hongmingniu/LanPin/releases)

Windows 10 22H2 / Windows 11 x64。完整解压后运行 LanPin.exe，随附 .NET 10 与 WinUI 运行文件，程序尚未签名。

## 功能

- 原生 WinUI、自绘标题栏、原生窗口拖动与圆角、柔和缓动、减少动效。
- 默认浅色蓝橙马卡龙，保留深色／跟随系统、三种默认色调、桌面玻璃、自定义背景、模糊／混合／遮罩／面板透明度与图片适配。背景不上传，不修改原图。
- 自研 IPv4 UDP 打洞与可靠复用传输；直连成功后游戏数据不经中继，减少额外绕行。
- 建立连接前加密中继回退、仅中继、IPv4 / IPv6 直接连接。
- PIN 配对、端到端 TLS 和证书绑定；Minecraft Java 局域网存档自动发现、备用地址、手动存档端点及网卡选择。

## 使用

1. 想加入世界的人选“加入方”，选择连接方式，生成完整分享信息并私下发给朋友。自动／中继需先配置自建协调服务与访问码。
2. 存档所在内网的一方选“存档接入方”，粘贴完整分享信息连接；实际游戏电脑需“对局域网开放”并保持世界运行。
3. 加入方在 Minecraft 多人游戏列表选择带〈LanPin〉前缀的世界。双方版本、模组和登录身份需兼容。

直连模式由加入方监听，默认 TCP 38443；公网 IPv4 需要可达地址及正确端口映射。Minecraft 实际存档端口与隧道端口不同。

[完整使用说明](docs/LanPin-1.0-使用说明.txt) · [验证范围](docs/LanPin-1.0-验证范围.txt) · [自建协调服务](server/README.md)

## 边界

正式版为应用发布阶段，IPv4 打洞仍属实验功能。本版已完成本机 P2P／中继／回退、真实组播格式、TLS/PIN 和并发回显验证；未完成真实 Minecraft 异地双机、全部 NAT、公网延迟或竞品基准，不承诺打洞成功或最低延迟。
默认配对等待 10 分钟、房间上限 1 小时、中继累计 256 MiB；不支持断线自动重连或会话中途无缝切换。软件只代理 Minecraft Java 存档，不安装虚拟网卡或开放整段内网。
历史 docs 中旧版 PDF 对应当时版本，1.0 请使用上面的完整说明。

## 构建与许可

需要 .NET SDK 10、Visual Studio C++ 工具和 Windows SDK。

```powershell
dotnet publish src/LanPin/LanPin.csproj -c Release -p:Platform=x64 -o build/LanPin
dotnet run --project tests/LanPin.Tests.csproj -c Release
```

自测默认使用回环；系统不支持回环组播时，可设置 `LANPIN_TEST_INTERFACE` 为本机选定网卡的 IPv4。测试会临时监听模拟游戏端口，并在结束后释放。
源码适用 GPL v3.0；WinUI、运行库、HarmonyOS Sans 及其他组件保留各自许可与版权。见 LICENSE 与 src/LanPin/Licenses。
