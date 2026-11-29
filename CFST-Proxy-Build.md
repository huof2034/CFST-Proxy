# CFST Proxy 构建与运行

CFST Proxy 为 Windows x64 便携客户端。打开 `CFST Proxy.exe` 进入未连接状态，独立数据位于程序旁的 `data`。首次启动发现原版数据时会通过 SQLite 快照迁移。原版运行时，首页会阻止新版建立正式代理，节点管理和独立测速仍可使用。

在「优选 IP」页选中通过两轮代理实测的候选 IP，点击「导入为新节点」。应用会按本轮模板创建节点并在节点列表中定位，当前连接保持不变。首页显示当前连接的上下行速率和本次会话累计流量。

## 重建

使用 .NET SDK 10.0.115 或同一功能区间内兼容的稳定修补版。从源码目录执行以下命令，将输出放到一个空目录。`-RuntimeBin` 可指向交付包的 `portable\bin`，也可指向含所列内核的原版 v2rayN `bin`。

```powershell
.\Build-CfstProxy.ps1 -Destination 'D:\CFST-Proxy-rebuild' -RuntimeBin 'D:\CFST-Proxy\portable\bin'
```

源码交付包含固定版本的 GlobalHotKeys 文件。从 Git 获取源码时，需要先执行 `git submodule update --init --recursive`。也可通过 `-DotNet` 指定 SDK 的 dotnet.exe。生成的 `manifest.json` 列出 SDK 和交付文件的 SHA-256。

## 上游源码与许可证

- 客户端包含 [v2rayN 7.25.6](https://github.com/2dust/v2rayN/tree/1883178b5f1e222b6c6db2782e7a3d989b7cc18f) 和 [GlobalHotKeys](https://github.com/2dust/GlobalHotKeys/tree/162d401dfe0140b41d1fa349b9aadb4060e739b1)。
- 优选使用 [CloudflareSpeedTest v2.3.5](https://github.com/XIU2/CloudflareSpeedTest/tree/v2.3.5)，附带的 IPv4 列表来自 [Cloudflare 官方清单](https://www.cloudflare.com/ips-v4)。
- 本机内核对应 [Xray 26.11.9](https://github.com/XTLS/Xray-core/tree/676eaf6)、[sing-box v1.14.4](https://github.com/SagerNet/sing-box/tree/v1.14.4)、[Mihomo v1.19.29](https://github.com/MetaCubeX/mihomo/tree/v1.19.29) 和 [Mihomo v1.19.34](https://github.com/MetaCubeX/mihomo/tree/v1.19.34)。
- Geo 规则资源对应 [v2ray-rules-dat](https://github.com/Loyalsoldier/v2ray-rules-dat)、[meta-rules-dat](https://github.com/MetaCubeX/meta-rules-dat) 和 [sing-box-rules](https://github.com/2dust/sing-box-rules)。许可证位于 `bin` 对应子目录及 `licenses`。
