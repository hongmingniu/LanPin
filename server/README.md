# LanPin 0.6 协调与中继服务

使用 Node.js 标准库实现房间配对、UDP 地址交换和有界二进制中继。客户端仍进行端到端 TLS/PIN 验证；服务器不接收 PIN，也不解密 Minecraft 数据。

这是实验版本；默认限制 16 个房间、64 个 WebSocket 连接。创建房间需要服务器访问码；访客仅需加入方生成的分享信息。请只向可信使用者发放访问码。

## 本地验证

需要 Node.js 22 或更高版本，无需 npm install。

```powershell
$access = node -e "process.stdout.write(require('crypto').randomBytes(32).toString('hex'))"
$env:LANPIN_ACCESS_SHA256 = node -e "process.stdout.write(require('crypto').createHash('sha256').update(process.argv[1]).digest('hex'))" $access
$env:LANPIN_PUBLIC_IPV4 = '127.0.0.1'
node coordinator.cjs
```

将变量 `$access` 的值私下提供给创建房间的一方，不要提交到仓库。本地客户端可填写 `ws://127.0.0.1:39182/connect`。非回环地址必须使用 `wss://`。

## 已有 Linux 服务器部署

需要已有公网 IPv4、域名、有效 TLS 证书、Node.js 22+ 和反向代理。这里不创建云资源或启用按量付费服务。公网流量可能占用原有套餐配额，请先核对。

1. 将本目录放到例如 `/opt/lanpin`，以独立低权限用户运行。
2. 私下生成 32 字节随机访问码，将其 SHA-256 十六进制摘要写到权限 600 的环境文件。原始码提供给可信创建者，摘要不能代替原始码登录。
3. 设置下列变量，启动 `node /opt/lanpin/coordinator.cjs`，检查回环 `/health`。
4. 将示例 location 合并到已有 HTTPS server 块，先检查配置再重载，不要覆盖已有网站配置。
5. 在已有主机防火墙和云防火墙中允许实际 UDP 端口。TCP 39182 只绑定回环，无需公网放行；WSS 走现有 HTTPS 入口。

```ini
LANPIN_ACCESS_SHA256=REPLACE_WITH_64_HEX_DIGEST
LANPIN_PUBLIC_IPV4=REPLACE_WITH_EXISTING_SERVER_PUBLIC_IPV4
LANPIN_HTTP_PORT=39182
LANPIN_UDP_PORT=38433
LANPIN_PUNCH_MS=5000
LANPIN_MAX_ROOM_BYTES=268435456
```

```nginx
location = /lanpin/connect {
    proxy_pass http://127.0.0.1:39182/connect;
    proxy_http_version 1.1;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection "upgrade";
    proxy_set_header Host $host;
    proxy_read_timeout 75s;
    proxy_send_timeout 75s;
    proxy_buffering off;
}
```

客户端示例地址为 `wss://your-domain.example/lanpin/connect`，不要关闭证书验证。使用自己的进程管理器设置异常重启和日志轮转；公开前按规模加入入口限速和监控。

## 行为和限制

- 未配对房间 10 分钟失效，已配对房间 1 小时后关闭；任一端断开即销毁房间，当前没有会话恢复。
- UDP 注册需要房间票据 HMAC；候选地址通过已建立的 WebSocket 返回，不向任意 UDP 来源回发数据。
- 双端确认收到对端认证探测才选择 P2P；到期或明确请求回退则选择中继。
- 中继默认累计双向二进制载荷 256 MiB，包含端点协议开销；超额关闭房间。`LANPIN_MAX_ROOM_BYTES` 可调整正整数上限。
- 仅转发已配对房间的数据，设有帧、消息、缓冲和连接数限制。
- `LANPIN_DIAGNOSTIC=1` 额外记录地址映射元数据，不要公开这些日志。
- 实现尚未经历独立安全审计；公网运行仍需维护 TLS、系统更新、访问策略和容量。

源码适用随附 GPL v3.0，无第三方 Node 包依赖。客户端不包含实际服务器地址或凭据。
