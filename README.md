# JLUiCourse

> [!NOTE]
> **架构封版 · 同步阻塞式架构（Sync-Blocking Architecture）最终版：`v1.5.0-selective`**
>
> `v1.0.0-selective` 至 `v1.5.0-selective` 属于**同步阻塞式抢课架构**：每条通道按「发一次 `addxk` → 等待完整响应（单次超时 5s）→ 分类 → 退避 → 再发下一条」串行循环，发送节奏受响应阻塞（服务器卡顿时最慢约 5–6 秒才发出下一条）。
>
> **`v1.5.0-selective` 为该架构的最终版，就此封版**，源码与安装包不再改动；后续针对卡顿/高并发场景的架构调整将以新版本线发布，不在本架构上继续迭代。v1.0.0 ~ v1.5.0 全部保留。
>
> `v1.6.0-sb-test` 为同步阻塞式架构的 1s 超时测试版（仅将单次请求超时从 5s 收紧到 1s），用于对照验证。
>
> `v1.7.0-sb-aggressive` 为同步阻塞式架构的 0.5s 激进测试版：在 v1.6 基础上将单次请求超时收紧到 0.5s、激进模式网络退避封顶从 1s 降到 0.5s，使服务器几乎不响应时单通道周期约 1s（0.5s 超时 + 0.5s 退避）、双通道合计约 **0.5s 一次点击**（v1.6 为 1s 一次、v1.5 为 3s 一次）。勾选「稳态低速」时仍为贴近手点的慢速档，不受影响。

> [!NOTE]
> **新架构 · 发送与等待解耦的流水线架构（Pipeline Architecture）：`v2.0.0-pipeline`**
>
> 针对高峰卡顿下「服务器越慢、程序发得越慢」的负反馈，把「发送请求」与「等待响应」拆开：
> - **发送循环**按模式节奏独立投递 `addxk`，不等响应完成；
> - **回收循环**在后台 `await` 每条已发请求的响应，进行分类、写实时滚动日志、更新汇总状态，成功即停；
> - **护栏**：每门课在途上限、全局并发上限、限流退避、未知响应累计，避免无节制并发；
> - **节奏**：复用「稳态低速」勾选 —— 不勾为激进节奏（40–100ms），勾选贴近手点（200–500ms，单发送/单在途）。
>
> 结果展示保留汇总表并新增「是否已选中」标签（复用分类器成功判定）与实时滚动日志区（按收到顺序滚动，高峰下不一定对应最近一次发送）。旧同步阻塞引擎完整保留用于回归对照；v1.0.0 ~ v1.6.0 全部保留。

---

[![Build](https://github.com/wzyyyyyyy/JLUiCourse/actions/workflows/dotnet.yml/badge.svg)](https://github.com/wzyyyyyyy/JLUiCourse/actions/workflows/dotnet.yml)
![downloads](https://img.shields.io/github/downloads/wzyyyyyyy/JLUiCourse/total.svg)

JLUiCourse 是一个用于学习和研究的吉林大学选课辅助桌面客户端。当前版本已迁移到 Avalonia，可在 Windows、Linux 和 macOS 上构建运行。
<img width="1960" height="1176" alt="9159c60ec52e71bc0bbd828e26da3f21" src="https://github.com/user-attachments/assets/ccd6e11c-7f66-4308-9580-508992a4648d" />


## 运行

安装 .NET 10 SDK 后执行：

```powershell
dotnet restore
dotnet run --project iCourse/iCourse.csproj
```

## 发布

```powershell
dotnet publish iCourse/iCourse.csproj -c Release -r win-x64 --self-contained false -o publish/win-x64
dotnet publish iCourse/iCourse.csproj -c Release -r linux-x64 --self-contained false -o publish/linux-x64
dotnet publish iCourse/iCourse.csproj -c Release -r osx-x64 --self-contained false -o publish/osx-x64
dotnet publish iCourse/iCourse.csproj -c Release -r osx-arm64 --self-contained false -o publish/osx-arm64
```

## 打包安装包

仓库提供了三平台安装包脚本，GitHub Actions 中的 `Package Installers` workflow 可手动触发，也会在推送 `v*` 标签时运行。

本地打包命令：

```powershell
# Windows: 需要先安装 Inno Setup 6
.\scripts\package\windows.ps1
```

```bash
# Linux: 生成 .deb 和 .tar.gz
bash scripts/package/linux.sh

# macOS: 生成未签名、未公证的 .dmg，包含 arm64 和 x64 两个 app
bash scripts/package/macos.sh
```

macOS 说明：当前没有 Apple Developer ID 证书，因此生成的是 unsigned / not notarized 的 DMG。首次打开时 macOS Gatekeeper 可能提示“不安全”或阻止打开。可以通过右键（或 Control-click）点击应用选择“打开”，或在“系统设置 > 隐私与安全性”中允许打开。要彻底消除该提示，需要 Apple Developer ID 证书签名并完成 notarization。

## 抢课模式

界面左侧的「捡漏模式」勾选框切换两种重试策略，默认关闭（保持原有行为）：

| | 重试间隔 | 遇到「课容量已满」 | 适用场景 |
| --- | --- | --- | --- |
| 默认（开抢） | 40-100 ms | 判定为永久失败，放弃该门课 | 正选开放的瞬间 |
| 捡漏模式 | 200-500 ms | 继续重试，等待他人退课 | 退补选期间长时间挂机 |

勾选状态从下一次重试开始生效，运行中也可以切换。捡漏模式下课程不会因为满员而结束，
需要手动点「停止选课」。长时间挂机请注意登录态可能过期。

左侧「稳态低速」勾选框与捡漏模式正交，可同时开启：开启后每门课只用单通道、200-500 ms
间隔重试，贴近手动点击节奏，降低开抢瞬间被判定「请求过于频繁」而限流的概率。适合学校
平台在开抢高峰容易限流、而手动持续点击反而能熬过去的情况。

针对开抢高峰的临时网关错误（502/503/限流页），保活逻辑只在**连续多次**明确识别到登录页
特征时才认为「可能掉线」，且**绝不自动重启软件**：只会在主界面内嵌一条提示，附带「重启软件」
与「忽略」按钮，由用户自行决定是否重启，抢课过程不会被打断。同时未知响应连续失败阈值调大到
60 次，使请求能持续重试、熬过流量尖峰。

## 选择性抢课

登录并设置批次后，按三步操作（建议提前几分钟完成前两步）：

1. **「缓存收藏课程」**：点一次，联网把收藏课程完整缓存到内存（含 `clazzId` / `secretVal`）。这一步只抓一次列表。
2. **「选择要抢的课程」**：**纯本地**从刚缓存的收藏里勾选要抢的课程（默认全选，支持全选 / 全不选 / 反选、按课程名或教师名搜索）。**不联网，可反复点、反复改**，确认后选中的课程即为本次要抢的范围。
3. **「开始选课」**：到点直接点，只用第 2 步选好的课程发抢课请求，**零收藏列表请求**，彻底避开高峰列表接口超时/限流/空列表导致开不了抢的风险。

左侧「收藏缓存」「抢课范围」会分别显示已缓存的收藏数和已选的抢课数。后台保活仍周期性请求收藏接口，但仅用于维持登录会话，不参与抢课、也不会刷新缓存。

### 缓存持久化与重登自动刷新

- 每次缓存成功都会把完整课程信息（含 `clazzId` / `secretVal`）连同批次写到应用数据目录的 `favorites-cache.json`，并同时保留**上一次**与**本次**两份快照，软件重启后自动恢复，不再丢失。
- 每次登录 / 设置批次成功后，会**自动拉取一次**收藏作为新缓存：成功则把旧缓存移为「上一次」，失败或返回空列表则**沿用上一次缓存**，不覆盖。换批次时两份缓存都会清空。
- 重启或重登后，上次勾选的 ID 会预选；点「选择要抢的课程」从恢复的缓存里快速确认即可，再点「开始选课」开抢。

### 对比两次缓存（测试按钮）

左侧「对比两次缓存」可对比「上一次缓存」与「本次缓存」中各门课的 `secretVal` 是否一致，逐门列出变化明细。典型用法：先缓存收藏 → 重新登录（触发自动刷新）→ 点此按钮，即可验证重登后 `secretVal` 变不变。若还没有两次缓存会给出提示。

这相当于手动"提前进页面把课程加载好、挑好课，开抢时只点抢课按钮"的流程，只是把抓列表和挑课拆成了两个独立按钮。

## 使用前配置

- 在选课网站中将目标课程加入收藏，再使用本软件进行选课。
- 保持网络连接稳定。
- 账号、密码、日志和“下次不再显示免责声明”配置保存在当前系统用户的应用数据目录中。

## 免责声明

本软件完全免费，仅供学习和研究使用。请勿将其用于任何违反学校或相关法律法规的行为。用户需自行承担使用本软件所产生的后果，开发者不对因使用本软件造成的任何直接或间接损失负责。本软件未经吉林大学官方授权，与吉林大学无任何直接或间接关联。

## 星星蹭蹭涨✨
<a href="https://www.star-history.com/?repos=wzyyyyyyy%2FJLUiCourse&type=date&legend=top-left">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/chart?repos=wzyyyyyyy/JLUiCourse&type=date&theme=dark&legend=top-left" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/chart?repos=wzyyyyyyy/JLUiCourse&type=date&legend=top-left" />
   <img alt="Star History Chart" src="https://api.star-history.com/chart?repos=wzyyyyyyy/JLUiCourse&type=date&legend=top-left" />
 </picture>
</a>
