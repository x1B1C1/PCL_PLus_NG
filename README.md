# PCL_Plus NG

PCL_Plus 新一代独立底盘（NG）：

## 当前状态

- 版本：PCL_Plus NG V1.0R（稳定版）
- LF 内核：`1.8.0-pre-1`，作为独立 MPL-2.0 载荷接入

## 仓库结构

```
PCLPlus.Core/            PCL-Plus 业务内核（HWID 已移除，保留更新/联机/设置/诊断）
PCLPlusUITest/           Living Fork 1.6.2 界面壳、PCLCS、MeloongCore 等
  modern/Main/           主程序（AssemblyName = LivingPCL）
  PCLCS/                 业务基础层
  presentation/          宿主生命周期与窗口契约
dist/                    本地构建产物（gitignore）
```

## 构建

要求 .NET 10 SDK 与 Windows x64。

```powershell
# 主程序（框架依赖）
dotnet build PCLPlusUITest/modern/Main/PCL-Living-Fork.Modern.csproj -c Release

# 无启动柱 Slim 发布（与 LF 1.8 公开包路径一致；输出到指定新目录）
powershell -ExecutionPolicy Bypass -File PCLPlusUITest/scripts/Build-Release.ps1 -Slim -OfficialRelease -OutputPath dist
```

`OutputPath` 必须是尚不存在的新目录。Slim 发布使用 LF 的托管更新桥封装框架依赖单文件主程序，生成版本化的公开 EXE 与 ZIP；运行需要 .NET 10 Windows Desktop Runtime。构建不再生成或依赖 `PCLPlus.Bootstrap` 启动柱，也不使用 `.pcl_cache` 启动目录。

## 与 PCL Living Fork 的关系

- 界面壳基于 PCL Living Fork 1.6.2；差异集中在 `PCLPlus.Core`、品牌资源与构建脚本。
- 上游 `DDZmumo` 为 PCL Living Fork 维护者；本仓库由 `x1B1C1` 负责 NG 整合与发布。
- 关于页保留 `DDZmumo` 的「PCL Living Fork 维护者」署名，避免与整合者身份混淆。

## 常见问题

### 为什么包里会有 `LivingPCL`？

主程序程序集名必须保持 `LivingPCL`：OTA 自更新校验 `IsLivingExecutable` 依赖该名称，改名会导致更新被拒。对外显示名与产物名仍是 `PCL_Plus NG V1.0R`（Slim 公开发布文件名为 `PCL_Plus_NG_V1.0R.exe`）。

### 为什么源码和上游这么像？

NG 的定位就是「LF 原生壳 + PCL_Plus 业务内核」，壳部分尽量不改上游；差异主要集中在业务内核、品牌和构建脚本。

## 许可

- 本仓库 NG 自有代码：MIT，见 `LICENSE-MIT`。
- PCL 衍生代码：受《PCL 分发有限许可》与《PCL 存储库合理使用指南》约束，见 `LICENSE`；本仓库不会将其重新许可为 MIT。
- PCL Living Fork 内核：MPL-2.0，仅覆盖其原创独立源码；继承的 PCL 代码仍受《PCL 分发有限许可》约束。
- 基岩版相关来源：PCL-Symbio-Edition（Apache-2.0，`LICENSE-APACHE`）与 BedrockLauncher（MIT，`LICENSE-BEDROCKLAUNCHER-MIT`）。
- 陶瓦联机：运行期按需下载，不随包分发；Terracotta 为 AGPL-3.0（`LICENSE-AGPL-3.0`），依其例外条款不覆盖启动器。
- 未引入 PCL Lite：其许可证为 MIT + 传染性附加条款 + 地域限制，与 NG 的 MIT 兼容分发不兼容；`LICENSE-PCL-LITE` 仅存档。

详见 `NOTICE.md`。

## 上游

- PCL：https://github.com/Meloong-Git/PCL
- PCL Living Fork：https://github.com/DDZmumo/PCL-Living-Fork

## 版本规则

版本是一个字符串，由大版本、类型与可选后缀组成：

- 稳定版：`V1.0R`（类型 `R`，不带小版本号和后缀），GitHub Release 不勾选 pre-release。
- 测试版：`V1.0 Beta 2`，可带后缀如 `V1.0 Beta 2(f)`；GitHub Release 勾选 pre-release。
- 更新时先比较大版本；同一大版本下带类型的构建优先于不带类型的构建，稳定版优先于 Beta，Beta 小版本号和可选后缀继续参与排序。
- 旧版本标签 `1.0.0-beta.x` 保留兼容解析；更新发布通道仅使用 GitHub Releases。
