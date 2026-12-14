# GPU Launcher · 核显 / 独显分别调用

[![build](https://github.com/f-engtang/GPU-Launcher/actions/workflows/build.yml/badge.svg)](https://github.com/f-engtang/GPU-Launcher/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/f-engtang/GPU-Launcher)](https://github.com/f-engtang/GPU-Launcher/releases/latest)
[![license](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

> A 40 KB portable Windows tool that lets you choose **which GPU each app runs on** (iGPU vs. discrete GPU), remember the choice, and launch it in one click. No install, no admin rights, no background service.

给每个程序单独指定**核显**还是**独显**，记住设置，一键启动。
不装驱动、不需要管理员权限、没有后台常驻进程，就一个 40 KB 的单文件 exe。

**下载**：[最新版本的 GPU-Launcher.exe](https://github.com/f-engtang/GPU-Launcher/releases/latest)（42 KB，双击即用）

![主界面](docs/screenshot-main.png)

## 为什么需要它

Windows 的「设置 → 显示 → 图形」能给程序指定显卡，但每次加程序都要翻好几层菜单，路径还得自己找。
笔记本/带核显的台式机上，用户常常要来回切：游戏要独显、看视频要核显省电、某些老程序用核显反而更稳。
这个小工具把它变成一次点击，并且能直接扫描出机器上已安装的程序。

## 功能

- **一键切换**：选中程序 → 「设为核显」/「设为独显」/「恢复默认」，下次启动即生效
- **自动扫描已安装程序**：读取开始菜单快捷方式和注册表卸载项，实测 78 个应用约 0.3 秒扫完
- **自动识别显卡**：启动时读取本机 GPU，分别标出核显和独显型号（会跳过 Parsec / GameViewer 之类虚拟显示器）
- **拖放添加**：.exe 直接拖进窗口；也可以右键 .exe → 发送到 → GPU 启动器
- **列表不跳动**：改偏好只更新当前行，滚动位置和选中行保持不变
- **可选提权启动**：「以管理员身份启动」走 UAC，适合需要管理员权限的游戏 / 反作弊程序
- **命令行可用**：适合写进脚本、批处理
- **绿色单文件**：整个程序 40 KB，无运行时依赖（.NET Framework 4.x 系统自带）

## 使用

### 图形界面

1. 点「扫描已安装程序」，用筛选框查找，`Ctrl`/`Shift` 多选后「添加所选」
   或者「添加程序…」手动选 exe、直接把 exe 拖进窗口
2. 选中一行，点「设为核显」/「设为独显」/「恢复默认」
3. 点「启动」（也可双击该行或按 `Enter`）

快捷键：`Enter` 启动 · `Delete` 移除 · `F5` 刷新 · 右键菜单可打开所在文件夹。

![扫描窗口](docs/screenshot-scan.png)

### 命令行

```bat
GPU-Launcher.exe                                  :: 打开图形界面
GPU-Launcher.exe --set dgpu    "C:\path\app.exe"  :: 设为独显（高性能）
GPU-Launcher.exe --set igpu    "C:\path\app.exe"  :: 设为核显（省电）
GPU-Launcher.exe --set default "C:\path\app.exe"  :: 恢复系统默认
GPU-Launcher.exe --launch      "C:\path\app.exe"  :: 按当前偏好启动
GPU-Launcher.exe --list                           :: 列出收藏及偏好
GPU-Launcher.exe --scan                           :: 扫描本机已安装程序
GPU-Launcher.exe --help
```

`--set` 也接受中文：`核显` / `独显` / `默认`。

## 原理

写的就是 Windows 官方那份配置，和「设置 → 系统 → 显示 → 图形」完全同源：

```
HKCU\Software\Microsoft\DirectX\UserGpuPreferences
    值名 = 程序完整路径
    值   = "GpuPreference=1;"   核显（省电）
           "GpuPreference=2;"   独显（高性能）
           （删除该值）          系统默认
```

因此：

- 不需要管理员权限（HKCU）
- 不改驱动、不注入进程
- 在系统设置里看到的偏好与这里一致，可以互相查看
- 偏好对**下次启动**生效，所以程序会先写偏好再启动

收藏列表和选项存在 `%APPDATA%\GpuLauncher\`（`apps.txt`、`settings.txt`），删掉 exe 也不影响。
程序只在启动扫描时读注册表和开始菜单，没有网络访问、没有遥测。

## 编译

需要 Windows 自带的 .NET Framework 4.x（`csc.exe` 随系统提供），无需安装 Visual Studio / .NET SDK：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

产物在 `dist\GPU-Launcher.exe`（另有一份中文名副本 `dist\GPU启动器.exe`）。
`build.ps1` 会先用 `System.Drawing` 生成图标，再调用 `csc` 编译，源码只有一个文件 `src/GpuLauncher.cs`。
每次 push 或手动触发时，GitHub Actions（`.github/workflows/build.yml`）会用同样的方式编译并上传可执行文件。

## 项目结构

```
src/GpuLauncher.cs        全部源码（WinForms，单文件）
build.ps1                 生成图标 + 编译
app.ico                   图标（构建时重新生成）
docs/                     截图
.github/workflows/        CI 编译
```

## 已知限制

- 只处理 `.exe`。UWP / Microsoft Store 应用按 AppUserModelId 记录偏好，本工具不覆盖
- 少数程序会忽略该设置：自带渲染器的游戏、部分老 OpenGL 程序、自己指定 GPU 的引擎
- 显示器插在主板的 HDMI/DP 上时，画面由核显输出、独显只负责渲染；想要「独显直连」需要把显示器接到独显接口，或笔记本打开 MUX —— 这不是软件层能替代的
- 只在 Windows 10 / 11 上测试过

## 许可

[MIT](LICENSE)
