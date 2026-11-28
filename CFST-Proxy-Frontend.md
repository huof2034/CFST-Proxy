# CFST Proxy 前端交接

上游提交为 `1883178b5f1e222b6c6db2782e7a3d989b7cc18f`，前端开发使用本地 Git 标签 `cfst-contracts-v1`。总体需求见 `D:\v3rayn\CFST Proxy 开发计划.md`。Antigravity 决定主题、配色、布局和视觉风格。

## 工作树与构建

如前端工作树尚未建立，在 PowerShell 执行以下命令。项目用项目旁的稳定 .NET 10 SDK。

```powershell
git -C 'D:\v3rayn\src' worktree add -b cfst-frontend 'D:\v3rayn\frontend' cfst-contracts-v1
Set-Location -LiteralPath 'D:\v3rayn\frontend'
git submodule update --init --recursive
& 'D:\v3rayn\.dotnet\dotnet.exe' build '.\v2rayN\v2rayN.Desktop\v2rayN.Desktop.csproj' -c Release -r win-x64 -p:EnableWindowsTargeting=true
```

前端改动集中在 `v2rayN/v2rayN.Desktop` 的视图、主题资源和界面 ViewModel。预览程序生成在该项目的 `bin\Release\net10.0\win-x64\CFSTProxy.exe`，存储位于可执行文件旁的 `data`。此基线的 Windows 预览使用独立数据目录并拦截正式代理启动与系统代理写入。用户本机的 v2rayN 必须全程在线。

## 可引用的服务

契约位置为 `v2rayN/ServiceLib/Cfst/Contracts.cs`，命名空间为 `ServiceLib.Cfst`。

- `IProxySessionService.Snapshot` 描述当前状态、选中节点与实际连接的节点、流量、系统代理归属和 TUN。连接、断开和节点切换使用对应异步方法。
- `ICfOptimizationService` 返回候选模板、当前运行快照和每条线路两次样本。`CfLineRole` 支持组合标记，当前 IP 可以同时通过候选初筛。按 `Rank` 显示有效排名，未入排名的线路仍可展示样本和原因。
- 两个接口的 `SnapshotChanged` 都可能在工作线程触发。Avalonia 界面在 UI 调度器更新。状态消息根据 `CfstIssue.ResourceKey` 查找简体中文文案。
- `PreviewProxySessionService` 提供模拟连接、断开与选节点，`ShowOriginalClientConflict()` 可切换到原版占用示例。`PreviewCfOptimizationService.Show(stage, recommendation)` 展示阶段和结论，覆盖候选胜出、参考缺失、当前 IP 胜出、域名胜出和无合格候选。先展示候选胜出，再重复调用 `AddPreferredAsync` 可依次预览成功和重复添加。
- 从可用模板取得 `ProfileId` 后交给 `StartAsync`。通过 `CanAddPreferred` 控制按钮，取消和添加传入对应的 `RunId`。模拟服务只使用保留的示例域名和测试地址。
