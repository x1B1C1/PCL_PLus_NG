# 许可与来源说明

本文件汇总 PCL_PLus NG 分发物中的代码、二进制与资源来源。PCL_PLus NG 是**第三方基于 PCL / PCL Living Fork 独立进行的二次创作**，与 PCL 官方（龙腾猫跃）没有隶属关系，也不代表官方立场。

## 一、本仓库

- **PCL_PLus NG 自有代码**（启动桩、构建脚本、清单、品牌资源等）：MIT，全文见 `LICENSE-MIT`。
- **PCL 衍生代码**：PCL_PLus NG 基于 PCL 与 PCL Living Fork，属于《PCL 分发有限许可》定义的「重度使用」，继续受该许可与《PCL 存储库合理使用指南》约束，全文见 `LICENSE`。
- 本仓库不会把 PCL 衍生代码重新许可为 MIT；MIT 仅覆盖 NG 自有部分。

## 二、代码来源

### 1. PCL（Plain Craft Launcher）

- Copyright © 龙腾猫跃（LTCat）及 PCL 贡献者。
- 许可：《PCL 分发有限许可》+《PCL 存储库合理使用指南》，见 `LICENSE`。
- 仓库：https://github.com/Meloong-Git/PCL
- 关系：PCL_PLus NG 是 PCL 的下游衍生作品；保留原许可文件，公开源代码，并在关于页保留原作者与项目来源说明。

### 2. PCL Living Fork

- Copyright © DDZmumo 及其贡献者。
- 仓库：https://github.com/DDZmumo/PCL-Living-Fork
- 原创独立源码：Mozilla Public License 2.0（MPL-2.0）。
- 继承的 PCL 代码：仍受《PCL 分发有限许可》约束，不因本仓库的 MIT 声明而改变。
- NG 的界面壳基于 PCL Living Fork 1.6.2，保留其原有许可、NOTICE 与来源说明。

### 3. PCL_Plus

- Copyright © PCL_Plus 贡献者。
- 仓库：https://github.com/x1B1C1/PCL_Plus
- 许可：沿用《PCL 分发有限许可》，见 `LICENSE`。
- NG 的 `PCLPlus.Core`（更新、联机、设置、诊断等业务内核）与部分资源逻辑来自 PCL_Plus；NG 对其做了裁剪与重新接线。

### 4. PCL-Symbio-Edition

- Copyright © Hydrogen-Peroxide。
- Apache License 2.0，见 `LICENSE-APACHE`；依据其第 4 条，移植部分继续受 Apache-2.0 约束。
- 仓库：https://github.com/Hydrogen-Peroxide/PCL-Symbio-Edition
- NG 的基岩版检测/启动逻辑经 PCL_Plus 间接移植自此项目。

### 5. BedrockLauncher

- Copyright © 2025 Round Studio。
- MIT 许可证，全文见 `LICENSE-BEDROCKLAUNCHER-MIT`。
- 仓库：https://github.com/Round-Studio/BedrockLauncher
- 部分基岩版相关实现参考自此项目。

## 三、随分发物一起提供的二进制组件

### Terracotta（陶瓦联机）

- Copyright © burningtnt。
- GNU Affero General Public License v3.0 or later，附打包与 IPC 例外；全文见 `LICENSE-AGPL-3.0`。
- 仓库：https://github.com/burningtnt/Terracotta
- NG **不随包分发** Terracotta 二进制；仅在用户主动使用陶瓦联机时，由启动器按需下载到本地运行目录并通过其本地接口调用。
- 依其例外条款，NG 不因此被 AGPL 覆盖；界面中保留其版权与来源说明。

## 四、未采用的上游

### PCL Lite

- 仓库：https://github.com/lennney/PCL-Lite（以实际仓库为准）
- 许可证：MIT + 传染性附加条款，并含地域使用限制，全文见 `LICENSE-PCL-LITE`。
- 该附加条款与 NG 的 MIT 兼容分发不兼容，因此 NG **不引入** PCL Lite 代码；保留许可文本仅用于说明与溯源。

## 五、第三方依赖与资源

- MeloongCore、Markdig、NAudio、Newtonsoft.Json、CacheCow、Imazen.WebP 等 NuGet/随包组件分别遵循其自身许可；分发时保留对应 LICENSE/NOTICE。
- 默认壁纸、应用图标等美术资源沿用 PCL 2.x 原作素材，本项目仅搬运，不对其主张著作权；如原作者提出异议会立即替换或移除。
- Mojang Studios、Microsoft、Moonsworth 及其关联公司未批准、授权或背书本项目。

## 六、许可文件索引

| 文件 | 内容 |
|---|---|
| `LICENSE` | 《PCL 分发有限许可》+《PCL 存储库合理使用指南》 |
| `LICENSE-MIT` | 本仓库 NG 自有代码的 MIT 许可证 |
| `LICENSE-PCL-LITE` | PCL Lite 的 MIT + 附加条款（未采用，仅存档） |
| `LICENSE-BEDROCKLAUNCHER-MIT` | BedrockLauncher MIT |
| `LICENSE-APACHE` | Apache License 2.0 |
| `LICENSE-AGPL-3.0` | GNU AGPL v3.0（Terracotta） |
