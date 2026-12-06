# PCL_PLus NG

PCL_Plus 新一代独立底盘（NG）：壳与内核分离，独立仓库、独立清单与 OTA。

## 当前状态

- 样机：PCL_Plus NG v1 Beta1（Beta 测试版，仍显示 Dev 水印）
- 壳版本：`1.0.0-beta.1`（对外 `v1 Beta1`）
- LF 内核：`1.6.0`，作为独立 MPL-2.0 载荷接入
- 下载：https://github.com/x1B1C1/PCL_PLus_NG/releases/tag/v1.0.0-beta.1

## 许可

- 本仓库 NG 自有代码：MIT，见 `LICENSE`。
- PCL Living Fork 内核：MPL-2.0，仅覆盖其原创独立源码；继承的 PCL 代码仍受《PCL 分发有限许可》约束，不因本仓库的 MIT 声明而改变。
- 未引入 PCL Lite：其许可证为 MIT + 传染性附加条款 + 地域限制，与本仓库 MIT-only 不兼容。

详见 `NOTICE.md`。

## 上游

- PCL：https://github.com/Meloong-Git/PCL
- PCL Living Fork：https://github.com/DDZmumo/PCL-Living-Fork

## 版本规则

- **NGR（稳定版）**：正式 Release，不勾选 pre-release，可标记 Latest。
- **NGB（公开 Beta）**：持续发布，勾选 GitHub pre-release。
- **定向内测**：同样勾选 pre-release，是否可见由 NG 的 OTA/清单逻辑控制，而不是依赖 GitHub 的 pre-release 勾选。