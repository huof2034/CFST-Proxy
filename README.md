# CFST Proxy

CFST Proxy 是基于 v2rayN Desktop 7.25.6 的 Windows x64 便携客户端，在同一窗口管理节点、系统代理和 Cloudflare 优选 IP。

## 下载与运行

1. 从 [GitHub Releases](https://github.com/huof2034/CFST-Proxy/releases/latest) 下载 `CFST-Proxy-…-win-x64.zip`，完整解压后打开 `CFST Proxy.exe`。运行时和内核随包提供。
2. 首次运行会把检测到的原版节点、订阅、路由及 DNS 迁移到程序旁的独立 `data` 目录。新版默认未连接。原版运行时仍可管理节点和独立测速，正式代理连接会提示原版占用。
3. 在「优选 IP」中选择 VLESS + WebSocket + TLS 域名模板。程序先用 CFST 筛选官方 IPv4 网段，再经独立 Xray 对候选和基线做两轮 4 MiB 下载。在线路排名中选中通过两轮实测的候选，点击「导入为新节点」。
4. 在「代理设置 → 应用更新」检查版本。有新版时确认下载，校验通过后应用重启。Release 中的 `…-App.exe` 是应用更新资源，首次安装使用 ZIP。内核及 Geo 资源更新位于「内核更新」。

## 源码与许可

使用稳定 .NET 10 Windows x64 SDK 构建。具体命令、运行时清单和上游源码链接见 [构建说明](CFST-Proxy-Build.md)。本项目保留 [v2rayN GPL 许可证](LICENSE)、[上游项目](https://github.com/2dust/v2rayN/tree/7.25.6) 的版权声明，以及 [CloudflareSpeedTest](https://github.com/XIU2/CloudflareSpeedTest) 和随包内核各自的许可证。
