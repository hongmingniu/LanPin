# LanPin

在 Windows 上和朋友一起玩 Minecraft Java 版。LanPin 把朋友对局域网开放的存档显示在你的多人游戏列表中，无需安装虚拟网卡。

[下载 1.1 预览版](https://github.com/hongmingniu/LanPin/releases/tag/v1.1.0-preview.2) · [下载 1.0 正式版](https://github.com/hongmingniu/LanPin/releases/tag/v1.0.0) · [官网与宣传片](https://www.kwaima.cn/projects/lanpin/) · [历史版本](https://github.com/hongmingniu/LanPin/releases)

适用于 Windows 10 22H2 和 Windows 11 x64。完整解压 ZIP，运行根目录的 \`LanPin.exe\`。已包含 .NET 10 和 WinUI 运行文件，程序尚未签名。

## 1.1 预览版更新

- 在首页选择「加入世界」或「接入存档」。底部导航可打开存档列表、外观、指南和日志。
- 连接成功后显示传输路径、连接时长与发现的存档数量。计时从身份验证成功后开始。
- 针叶林光影铺满首页。打开「外观」可预览晨光、晴昼、落日与星夜，或导入自己的图片。
- 连接协议沿用 1.0，已有协调服务无需升级。

## 怎么联机

1. 想进入朋友世界的人点「加入世界」。选好连接方式，生成并私下发送完整分享信息。
2. 存档所在局域网的一方点「接入存档」，按对应模式粘贴分享信息或填写 IP、端口和 PIN。开着世界的玩家在游戏中选择「对局域网开放」，保持世界运行。
3. 加入方在多人游戏列表里选择带〈LanPin〉标记的世界。找不到时，从「存档」复制备用地址直接连接。

请使用不同的玩家身份，确认两边的游戏版本和模组兼容。分享信息内含配对凭据，请勿公开。

## 连接方式

| 模式 | 游戏流量经过的中继节点 | 使用条件 |
| --- | --- | --- |
| 自动连接 | 直连成功为 0 个，回退时为 1 个 | 需自建协调服务。先尝试自研 IPv4 UDP 打洞，建连前失败时转用加密中继 |
| 仅使用加密中继 | 1 个 | 需自建协调服务，适合 UDP 不可用的网络 |
| 直接连接 | 0 个 | 加入方的 IPv4 或 IPv6 地址和 TCP 端口可达，默认端口为 38443 |

游戏连接使用端到端 TLS 和证书绑定的 PIN 验证。UDP 打洞仍为实验功能，实际延迟受网络影响。默认配对等待 10 分钟，协调服务的房间上限为 1 小时，中继累计上限为 256 MiB。中途断线后需手动重连。

[1.1 使用说明](docs/LanPin-1.1-preview.2-使用说明.txt) · [1.1 验证范围](docs/LanPin-1.1-preview.2-验证范围.txt) · [自建协调服务](server/README.md) · [1.0 使用说明](docs/LanPin-1.0-使用说明.txt)

## 验证范围

通过 52 项原生界面检查。首次模拟阻断 UDP 并回退至中继后，测试流提前结束，原因尚未定位。随后两轮完整回归各通过 36 项检查。测试使用本机模拟存档，未进行真实 Minecraft 异地双机或公网延迟对测。

## 构建与许可

需要 .NET SDK 10、Visual Studio C++ 工具和 Windows SDK。

```powershell
dotnet publish src/LanPin/LanPin.csproj -c Release -p:Platform=x64 -o build/LanPin
dotnet run --project tests/LanPin.Tests.csproj -c Release
```

自测默认使用回环；系统不支持回环组播时，可设置 `LANPIN_TEST_INTERFACE` 为本机选定网卡的 IPv4。测试会临时监听模拟游戏端口，并在结束后释放。
源码适用 GPL v3.0；WinUI、运行库、HarmonyOS Sans 及其他组件保留各自许可与版权。见 LICENSE 与 src/LanPin/Licenses。

内置截图按窗口比例裁切，叠加文字渐变。来源与 CC BY 4.0 许可见 src/LanPin/Licenses/Taiga-CC-BY-4.0.txt。
