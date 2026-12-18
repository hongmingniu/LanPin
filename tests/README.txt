从发布包根目录运行：
dotnet run --project tests/LanPin.Tests.csproj -c Release
需要 .NET SDK 10 和 PATH 中的 Node.js 22+，或通过 LANPIN_NODE 设置 node 路径。
测试仅使用本机回环、模拟丢包传输、局域网组播格式和 TCP 回显，不连接公网服务器。
--smart-only 参数只运行协调配对、打洞、中继与回退测试。
