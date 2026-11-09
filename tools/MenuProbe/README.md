# MenuProbe —— 真实右键菜单探针

用 Windows Shell 的 `IContextMenu` 把某个文件**在资源管理器里真的会看到的右键菜单**列出来（含子菜单），
用来验证「注册表写进去的 verb 到底有没有出现在菜单里」。本项目的 v1.0.5 修复就是靠它定位和验证的。

```bash
# 构建
dotnet build tools/MenuProbe/MenuProbe.csproj -c Release

# 用（参数是任意文件/文件夹路径，可一次给多个）
tools/MenuProbe/bin/Release/net10.0-windows/MenuProbe.exe "D:\some\file.zip" "D:\some\file.7z"
```

输出形如：

```
=== D:\some\file.zip
  [0] 打开(&O)          <灰显>
  [1] 解压到同名文件夹   <灰显>
  [2] 解压到当前文件夹   <灰显>
  [3] 解压到指定文件夹… <灰显>
  [4] 其他压缩命令       <灰显>   (子菜单)
    [0] 添加到高压缩比 7Z 压缩包
    ...
```

## 两个踩过的坑（别再踩）

1. **`GetCommandString` 一调用就 AV 崩溃**：本机实测（Windows 11 26200）对静态 verb 调用它会让进程
   直接访问违例，已从代码里彻底移除。要看命令行，直接读注册表。
2. **级联子菜单是惰性填充的**：`ExtendedSubCommandsKey` 指向的子菜单如果不先给 `IContextMenu2`
   发 `WM_INITMENUPOPUP (0x0117)`，枚举出来永远是 1 个空项。本工具对每个子菜单都会补发这条消息。

## 用它验证过的结论（v1.0.5）

- 当 `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\<ext>\UserChoiceLatest`
  指定了默认程序时，`Software\Classes\.<ext>\shell` 里的扩展名级 verb **不会显示**；
  写进 `Software\Classes\SystemFileAssociations\.<ext>\shell` 则始终显示（与默认程序无关）。
- 同名的 verb 同时写这两处**只显示一次**；但两处子键名不一致会重复显示 —— 所以必须同名。
- 静态 verb 的菜单顺序只由子键名的字典序决定（`zzzip.01.xxx` 严格按号排）；
  `Position=Top/Bottom` 负责置顶/置底；`CommandFlags` 的分隔符标志对静态 verb 无效。

> 输出里的 `<灰显>` 是探针进程没有窗口焦点时的正常现象，不影响判断。
