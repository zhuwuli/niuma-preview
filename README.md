# 努力搬砖

本项目改编自 [feiyuaq/niuma（牛马脱敏器）](https://github.com/feiyuaq/niuma)，原作者：[feiyuaq](https://github.com/feiyuaq)。保留原项目的 [MIT 许可证和版权声明](LICENSE)。

这是一个 Windows 桌面的实时计薪挂件，包含出勤月历、批量调休与补班、月度心愿和可定制的悬浮窗显示。

## 下载使用

在 [Releases](https://github.com/zhuwuli/niuma-preview/releases) 下载 Windows 单文件 EXE，双击运行，无需安装。支持 Windows 10 / 11 与 .NET Framework 4.8。升级时先从托盘退出当前版本，再打开新 EXE；已有设置和出勤记录会继续使用。

- 主窗显示今日金额、工作状态、倒计时、工时进度和今日／本月心愿。秒、分钟、小时赚钱速度、发薪倒计时和语录可以分别开关。
- 点击「出勤月历」，选日期查看班次、午休、请假扣除和计薪工时。可编辑请假时段，并多选不连续日期统一调休或补班；批量操作默认跳过已记录的日期。
- 本月心愿按截至今天的月累计换算数量，也可指定一个大额目标查看进度。
- 支持迷你模式、置顶、鼠标穿透、防窥、托盘和贴边收起。贴边收起后，点击把手展开，拖动把手解除贴边。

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
