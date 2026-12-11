# 努力搬砖 · 试用版

本项目改编自 [feiyuaq/niuma（牛马脱敏器）](https://github.com/feiyuaq/niuma)，原作者：[feiyuaq](https://github.com/feiyuaq)。保留原项目的 [MIT 许可证和版权声明](LICENSE)。

这是一个 Windows 桌面实时计薪挂件。试用版新增出勤月历、批量调休与补班、月度心愿和可定制的悬浮窗显示；设置和月历记录独立于原版。

## 试用版源码与构建

- 源码位于 [src](src)，自动检查位于 [tests](tests)。
- 在 Windows 的项目目录运行 `powershell -ExecutionPolicy Bypass -File .\build.ps1`，生成 `NiuMaPreview.exe`。
- 构建、测试和计薪口径说明见 [PREVIEW.md](PREVIEW.md)。本地薪资设置与月历数据不随源码发布。

## 原项目说明

以下为原版说明。原版截图与发布包请访问上方的原项目链接。

一个 Windows 桌面悬浮窗小工具：实时显示你今天上班已经赚了多少钱，数字平滑滚动，精确到小数点后 5 位。

上班摸鱼时看一眼，每一秒都在到账。


## 功能

- **实时薪资**：按日薪或月薪、上下班时间计算今日已赚，数字平滑递增，无跳变
- **状态显示**：还没上班 / 上班中 / 午休中 / 加班中 / 已下班 / 休息日，附下班倒计时
- **工时进度条**、当前赚钱速度（每秒 / 每分钟）、时薪、本月累计、距离发薪日天数
- **心愿单**：「今天已经赚到一件 T 恤了」，可自定义物品和价格
- **毒鸡汤语录**：每 10 分钟轮换一条，可自定义
- **原生悬浮窗**：可置顶、拖动、贴边吸附、托盘图标
- **迷你模式**：双击窗口切换
- **防窥**：一键隐藏金额，显示为 `****`
- **鼠标穿透**：窗口不挡点击
- **自适应分辨率**：窗口高度约占屏幕一半，1080p / 2K / 4K、任意系统缩放、多显示器都按当前屏幕自动适配
- **可自定义**：软件名称、背景图片、背景 / 信息卡 / 整体透明度、界面大小、小数位数、货币符号、工作日、午休、加班倍率、发薪日、开机自启、上下班提醒
- **临时调休**：右键菜单可把今天标记为请假或补班

## 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl + Alt + M` | 显示 / 隐藏窗口 |
| `Ctrl + Alt + H` | 隐藏 / 显示金额 |
| `Ctrl + Alt + T` | 开关鼠标穿透 |
| 双击窗口 | 切换迷你模式 |
| 右键窗口 | 打开菜单 |

## 下载使用

到 [Releases](../../releases) 页面下载 `牛马脱敏器.exe`，双击运行即可，无需安装。

系统要求：Windows 10 / 11（自带 .NET Framework 4.8）。

## 从源码编译

不需要安装 Visual Studio，系统自带的 .NET Framework 编译器就够了。在项目目录打开 PowerShell，运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

编译完成后，项目目录下会生成 `牛马脱敏器.exe`。`beij.png` 和 `src\app.ico` 会被打包进 exe。

## 项目结构

```
├── build.ps1              编译脚本
├── beij.png               默认背景图
└── src
    ├── App.cs             程序入口、单实例、通用 UI 工具
    ├── Engine.cs          薪资与时间计算
    ├── MainWindow.cs      悬浮窗主界面、托盘、快捷键
    ├── Odometer.cs        滚轮翻牌数字控件
    ├── Settings.cs        设置项的读写
    ├── SettingsWindow.cs  设置窗口
    ├── app.ico            图标
    └── app.manifest       DPI 感知声明
```

## 设置文件

设置保存在 `%APPDATA%\NiuMaTuoMinQi\settings.ini`。删除这个文件即可恢复默认设置。

## 许可证

[MIT](LICENSE)
