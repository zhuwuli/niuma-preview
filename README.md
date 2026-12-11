# 努力搬砖

本项目改编自 [feiyuaq/niuma（牛马脱敏器）](https://github.com/feiyuaq/niuma)，原作者：[feiyuaq](https://github.com/feiyuaq)。保留原项目的 [MIT 许可证和版权声明](LICENSE)。

这是一个 Windows 桌面的实时计薪挂件，包含出勤月历、批量调休与补班、月度心愿和可定制的悬浮窗显示。

## 下载使用

在 [Releases](https://github.com/zhuwuli/niuma-preview/releases) 下载 Windows 单文件 EXE，双击运行，无需安装。支持 Windows 10 / 11 与 .NET Framework 4.8。升级时先从托盘退出当前版本，再打开新 EXE；已有设置和出勤记录会继续使用。

每个版本解决的问题和使用说明见 [更新记录](CHANGELOG.md)。

- 主窗显示今日金额、工作状态、倒计时、工时进度和今日／本月心愿。秒、分钟、小时赚钱速度、发薪倒计时和语录可以分别开关。
- 点击「出勤月历」，选日期查看班次、午休、请假扣除和计薪工时。可编辑请假时段，并多选不连续日期统一调休或补班；批量操作默认跳过已记录的日期。
- 本月心愿按截至今天的月累计换算数量，也可指定一个大额目标查看进度。
- 支持迷你模式、置顶、鼠标穿透、防窥、托盘和贴边收起。贴边收起后，点击把手展开，拖动把手解除贴边。
- 在「设置 → 底部贴边位置」可选避开任务栏的工作区底边（默认），或屏幕物理底边。选择后者时，仅吸附会让整个挂件贴底，可能与任务栏重叠；自动收起时，若任务栏盖住把手，只有把手会自动移到任务栏上沿，原设置不变。展开的面板仍在任务栏上方。

## 解决了哪些问题

| 版本 | 问题 | 改动后的行为 |
| --- | --- | --- |
| [v1.5.2](https://github.com/zhuwuli/niuma-preview/releases/tag/v1.5.2) | 物理底边的收起把手可能被 Windows 任务栏盖住，点击落在任务栏上，打不开挂件 | 检测到遮挡后，把手移到任务栏上沿，仍可点击展开；不改变已保存的底边位置选项 |
| [v1.5.1](https://github.com/zhuwuli/niuma-preview/releases/tag/v1.5.1) | 左右把手展开后不能可靠地收回；沿侧边拖把手会被当成脱离 | 鼠标离开可见面板后回到原边；在同一侧边附近松手会保留吸附，拖离边缘才脱离 |
| [v1.5.0](https://github.com/zhuwuli/niuma-preview/releases/tag/v1.5.0) | 底部仅能贴任务栏上沿 | 可以选择屏幕物理底边；自动收起时把手贴底，展开避开任务栏 |
| [v1.4.1](https://github.com/zhuwuli/niuma-preview/releases/tag/v1.4.1) | 设置写入失败仍关窗；无效日期或旧草稿可能误改出勤 | 写入失败保留原设置，拦截无效日期和冲突草稿，提示旧开机启动路径；主窗恢复大字状态，月历可查工时明细 |
| [v1.3](https://github.com/zhuwuli/niuma-preview/releases/tag/v1.3) | 临时调休只能保存一天；大额心愿难展示；防窥和设置取消不完整 | 可按日期保存并多选调休或补班，显示每日／月度心愿及数量，防窥覆盖通知与战报，取消或按 Esc 可不保存关窗 |

每个 Release 只列该版本对应的问题、行为变更和升级方式。逐版详情见 [更新记录](CHANGELOG.md)。

## 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl + Shift + F9` | 显示 / 隐藏窗口 |
| `Ctrl + Shift + F10` | 隐藏 / 显示金额 |
| `Ctrl + Shift + F11` | 开关鼠标穿透 |
| 双击挂件空白处 | 切换迷你模式 |
| 右键窗口 | 打开菜单 |

## 从源码编译

源码位于 [src](src)，自动检查位于 [tests](tests)。在 Windows 的项目目录运行 `powershell -ExecutionPolicy Bypass -File .\build.ps1`，会生成 `NiuMa.exe`。不需要安装 Visual Studio。构建和测试说明见 [开发文档](PREVIEW.md)。

## 本地数据与计薪口径

- 设置和月历记录保存在 `%LOCALAPPDATA%\NiuMaAttendancePreview`。目录名沿用之前的版本，升级时不需要迁移，也不会读取或覆盖原作者版的数据。
- 工时和月累计按薪资、班次和出勤记录估算，不是打卡或工资单。已过且未登记的排班日按满勤估算，月累计不含加班，当前不支持跨午夜班次。

## 许可证

[MIT](LICENSE)
