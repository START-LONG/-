# 表盘时钟 (TrayClock)

一个 Windows 桌面悬浮圆形钟表 + 托盘工具，支持高度自定义外观、下班提醒与定时电源操作，并内置 GitHub Releases 在线更新。

## 功能特性

- **悬浮圆形表盘**：逐像素透明窗口，只显示圆形表盘与柔和阴影；支持拖动、锁定位置、Ctrl+滚轮缩放
- **外观自定义**：表盘/刻度/数字/指针/秒针/中心点颜色，12 个位置任意文字，数字与日期可分别设置字体、字号、颜色
- **自定义图片表盘**：选择任意图片作为表盘，圆形抗锯齿裁切、等比铺满
- **配色预设**：经典黑白 / 暗夜 / 复古 / 海军蓝 / 玫瑰金
- **托盘常驻**：双击托盘图标显示/隐藏表盘；可设置开机自启、启动时隐藏到托盘
- **下班提醒**：设定时间提醒，支持提前 N 分钟、自定义提醒内容、弹窗 + 托盘气泡、10 分钟后再提醒
- **电源管理**：每日定时关机/重启/休眠/睡眠（60 秒倒计时可取消）；也可立即执行（带确认）
- **在线更新**：从 GitHub Releases 检查新版本，下载安装包后静默更新并自动重启；默认每天自动检查一次

## 安装

1. 打开 [Releases](../../releases) 页面，下载最新的 `表盘时钟安装包.exe`
2. 双击运行，按向导安装（无需管理员权限）
3. 安装完成后自动在**桌面**和**开始菜单**创建「表盘时钟」快捷方式

- 安装目录：`%LOCALAPPDATA%\Programs\BiaoPanClock`
- 卸载：Windows 设置 → 应用 → 表盘时钟；卸载时可选择是否保留个人设置
- 支持静默安装：`表盘时钟安装包.exe --install`；静默卸载：`Uninstall.exe --uninstall --silent`

## 使用提示

- 表盘上悬停出现 ⚙ / ✕ 悬浮按钮；双击表盘打开设置
- 右键托盘图标：显示/隐藏、置顶、显示秒针、显示日期、锁定位置、检查更新、立即关机/重启/休眠/睡眠、开机自启、退出
- 设置项修改后即时生效并自动保存，配置位于 `%APPDATA%\BiaoPanClock\settings.ini`
- 提醒与定时电源功能需要程序保持运行（可隐藏在托盘）

## 从源码构建

需要 Windows 自带的 .NET Framework 4.8 编译器（`csc.exe`），无需安装任何依赖。

主程序：

```bat
csc /target:winexe /unsafe /codepage:65001 ^
    /win32manifest:src\app.manifest ^
    /win32icon:src\app.ico ^
    /resource:src\app.ico,app.ico ^
    /out:表盘时钟.exe ^
    /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ^
    src\TrayClock.cs
```

安装包（内嵌主程序与配置）：

```bat
csc /target:winexe /codepage:65001 ^
    /win32manifest:src\app.manifest ^
    /win32icon:src\app.ico ^
    /out:安装包\表盘时钟安装包.exe ^
    /resource:表盘时钟.exe,app.exe ^
    /resource:表盘时钟.exe.config,app.exe.config ^
    /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ^
    src\setup.cs
```

> `表盘时钟.exe.config` 用于开启 WinForms 高 DPI 支持，需与 exe 放在同一目录。

## 更新机制

- 应用通过 GitHub Releases API 读取最新发布：`releases/latest`
- 比较发布 tag 与内置版本号（如 `v1.2.0`），有新版本时提示下载
- 下载发布中的安装包资源后，以 `--install --run` 静默更新并自动启动新版本
- 发布新版本时：修改 `src/TrayClock.cs` 中的 `AppVersion`、`src/setup.cs` 中的 `DisplayVersion`，构建后创建对应 tag 的 Release 并附带安装包即可

## 目录结构

```
index.html              早期网页版钟表
src/TrayClock.cs        主程序（表盘、托盘、提醒、电源、更新）
src/setup.cs            安装/卸载程序
src/app.manifest        DPI 清单
src/app.config          高 DPI 运行配置
src/app.ico             应用图标（多尺寸）
src/make_icon.ps1       图标生成脚本
```

## 运行环境

- Windows 10 / 11（x64），.NET Framework 4.8（系统自带）
- 无第三方运行时依赖
