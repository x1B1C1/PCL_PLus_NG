# PCL_Plus NG

PCL_Plus 新一代独立底盘（NG）：壳与内核分离，独立仓库、独立清单与 OTA。

## 当前状态

- 版本：PCL_Plus NG Beta2（Beta 测试版，仍显示 Dev 水印）
- 壳版本：`1.0-Beta.2`（水印 `1.0-Beta(B).2`，对外 `Beta2`）
- LF 内核：`1.6.2`，作为独立 MPL-2.0 载荷接入
- 下载：https://github.com/x1B1C1/PCL_PLus_NG/releases/tag/v1.0.0-beta.2

## 仓库结构

```
PCLPlus.Bootstrap/       自修复启动桩（控制台 UI、完整性校验、隐藏缓存）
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

# 启动桩 + 载荷 + 单文件（输出到 src/dist）
powershell -ExecutionPolicy Bypass -File PCLPlus.Bootstrap/build-payload.ps1 -ProductName "PCL_Plus NG Beta2"
```

启动桩首次运行会把载荷释放到同目录的 `.pcl_cache`，之后走 `.verified` 快路径直接拉起主程序；组件缺失或损坏时才分配控制台做串行补全。

## 与 PCL Living Fork 的关系

- 界面壳基于 PCL Living Fork 1.6.2；差异集中在 `PCLPlus.Core`、启动桩、品牌资源与构建脚本。
- 上游 `DDZmumo` 为 PCL Living Fork 维护者；本仓库由 `x1B1C1` 负责 NG 整合与发布。
- 关于页保留 `DDZmumo` 的「PCL Living Fork 维护者」署名，避免与整合者身份混淆。

## 常见问题

### 为什么包里会有 `LivingPCL`？

主程序程序集名必须保持 `LivingPCL`：OTA 自更新校验 `IsLivingExecutable` 依赖该名称，改名会导致更新被拒。对外显示名与产物名仍是 `PCL_Plus NG Beta2`。

### 为什么源码和上游这么像？

NG 的定位就是「LF 原生壳 + PCL_Plus 业务内核」，壳部分尽量不改上游；差异主要集中在业务内核、启动桩、品牌和构建脚本。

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

- **NGR（稳定版）**：正式 Release，不勾选 pre-release，可标记 Latest。
- **NGB（公开 Beta）**：持续发布，勾选 GitHub pre-release。
- **定向内测**：同样勾选 pre-release，是否可见由 NG 的 OTA/清单逻辑控制，而不是依赖 GitHub 的 pre-release 勾选。
