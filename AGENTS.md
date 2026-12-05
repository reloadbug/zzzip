# 给接手这个仓库的编码代理的约定

## 发布

- 发布只用官方脚本：`bash scripts/publish.sh`（本机 bash 不在 PATH，用
  `C:\Program Files\Git\bin\bash.exe`）。
- 产物落在 `dist/`：`dist/zzzip-win-x64/`（绿色目录）+ `dist/zzzip-<版本>-win-x64.zip`。
  `dist/` 里**只保留最新一版**，脚本打包前会清掉历史 zip。
- 脚本末尾会把同一份覆盖安装到本机 `D:\Program Files\zzzip`（可用 `ZZZIP_INSTALL_DIR` 改）。
  **本机长期运行的就是这一份**，右键菜单的动词命令指向它，所以以后再打不用重新注册菜单。
- 脚本还会往 `D:\Program Files` **根目录**再放一份 `zzzip.exe`（连同 7z 引擎），
  替换上一版（路径可用 `ZZZIP_ROOT_DEPLOY_DIR` 改）。用户要求「每次更新都这样做」。
- 版本号只在 `src/zzzip.App/zzzip.App.csproj` 的 `<Version>` 里改。
- **每次完成一个可交付的改动，提交后直接 `git push origin main`（用户已授权，不必再问）。**

## 构建与测试

- 构建：`dotnet build zzzip.slnx`（应为 0 警告 0 错误）。
- 自测：`dotnet src\zzzip.SelfTest\bin\Release\net10.0-windows\zzzip.SelfTest.dll --work=<目录>`
  —— 必须用 `dotnet <dll>` 启动。**用 apphost 的 exe 启动在本机写不了注册表**
  （`UnauthorizedAccessException`，与审批无关），`dotnet` 托管 DLL 才可以。
- 自测收尾会还原它改动前的注册表状态，跑完通常是「卸载」状态，**之后要重新注册**：
  `.workbuddy\regtool` 里的 regtool（`dotnet regtool.dll register "D:\Program Files\zzzip\zzzip.exe"`），
  或者直接跑 `"D:\Program Files\zzzip\zzzip.exe" --register`。

## 代码风格

- 源文件是 **UTF-8 无 BOM、LF 换行**（`core.autocrlf=false`）。用脚本写文件时务必
  `[System.IO.File]::WriteAllText($p, $t.Replace("`r`n","`n"), New-Object System.Text.UTF8Encoding($false))`，
  否则整文件会显示成「全改」。
- 中文注释照常写，但 PowerShell 脚本若含中文会被控制台编码搞坏：要么只用 ASCII，要么给
  .ps1 补 UTF-8 BOM 后用 `powershell -NoProfile -ExecutionPolicy Bypass -File` 跑。
- 文档是 `README.md`（用户向）+ `docs/01-项目设计说明书.md`、`docs/02-技术方案.md`、`docs/03-开发任务拆解.md`，
  改功能时同步更新（03 里按 6.x 编号追加条目）。

## 右键菜单的硬约束（踩过的坑）

- 键名带两位序号（`zzzip.01.add`…），菜单顺序只由子键名字典序决定。
- 扩展名级解压动词必须**双挂载**：`Software\Classes\.<ext>\shell` +
  `Software\Classes\SystemFileAssociations\.<ext>\shell`，且两处子键名必须完全一致，
  否则当用户把 zzzip 设为该扩展名的默认程序（`FileExts\<ext>\UserChoiceLatest` 生效）时菜单会消失、
  或者两处不一致时重复显示。
- 多选压缩靠进程合批（`ShellBatchQueue` + `ShellVerbRunner.MergeSelection`），
  不要指望 `MultiSelectModel` 让资源管理器一次传入全部文件。
