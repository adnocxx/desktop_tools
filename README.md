# 桌面分组

## 给 AI 的部署提示词

把下面这一段交给负责部署的 AI：

```
你在 Windows 上部署「桌面分组」。这是一个不进任务栏的桌面工具：用浮动窗口收纳桌面图标，并带一个待办窗口。源码是 DesktopGroups.cs、DesktopPanel.cs、TodoPanel.cs、GlassMaterial.cs 和 DesktopGroups.manifest。

按这个顺序做：
1. 确认系统是 Windows 10 或更高版本，并且存在 C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe。不要安装额外运行时，也不要修改 git 配置。
2. 在仓库目录编译：
   C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /utf8output /win32manifest:DesktopGroups.manifest /out:DesktopGroups.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Xml.Linq.dll,Microsoft.VisualBasic.dll DesktopGroups.cs DesktopPanel.cs TodoPanel.cs GlassMaterial.cs
3. 运行 DesktopGroups.exe --self-test。退出码必须是 0。自测只使用临时目录，不要改用户的真实桌面，也不要读写 %LOCALAPPDATA%\DesktopGroups。
4. 把 DesktopGroups.exe 留在用户会长期保留的目录。这个文件若正在运行，先让它正常退出再覆盖。覆盖程序时保留用户数据。
5. 启动 DesktopGroups.exe。同一 Windows 账户只能有一个实例。第一次运行会创建「工作」和「常用」两个分组，并在通知区域显示「桌面分组」。
6. 不要把桌面文件复制进分组，程序会自己移动它们。分组中的文件位于 %LOCALAPPDATA%\DesktopGroups\<分组 ID>\items。禁止删除 %LOCALAPPDATA%\DesktopGroups。
7. 只有用户明确要求登录后自动打开时，才为这个 exe 建立快捷方式并放进 shell:startup。

全局外观写在 %LOCALAPPDATA%\DesktopGroups\appearance.xml。opacity 是 0 到 100 的背景不透明度，glass 是 true 或 false，表示所有窗口共用的液态玻璃开关。这两项不要拆回各个窗口单独保存。
```

在 Windows 桌面上放一组不进任务栏的浮动窗口，用来收纳桌面图标，并附带一个待办窗口。窗口默认是深色液态玻璃，可以调不透明度。

拖进分组的是**移动**，不是复制。原文件会离开桌面，进到当前用户的数据目录里。需要时可以再移回桌面。

## 准备

需要 Windows 10 或更高版本。同一账户只能开一份。

1. 把 `桌面分组-Windows.zip` 解压到一个打算长期保留的文件夹，或直接使用本仓库里的 `DesktopGroups.exe`。
2. 双击 `DesktopGroups.exe`。
3. 第一次打开会在桌面上出现「工作」和「常用」两个分组，通知区域会出现「桌面分组」图标。

双击通知区域图标，可以重新显示所有分组。

## 使用分组

把桌面上的快捷方式、文件或文件夹拖进分组。也可以点分组右上角的「⋯」，选「添加桌面文件…」。通知区域菜单里的「整理桌面文件…」会先让你选一个分组，再挑选要移入的文件。

分组里的图标：

- 双击，或右键选「打开」，用系统关联的程序打开。
- 右键选「移回桌面」，把这一项送回桌面。
- 拖到另一个分组，就移到那个分组。分组已锁定时，移入和移出都会被拒绝。

标题栏可以拖动分组。右下角的「⋰」用来改大小；宽度会按整列图标对齐。窗口较窄时，锁和折叠按钮会收进「⋯」菜单。

右上角三个按钮：

| 按钮 | 作用 |
| --- | --- |
| 锁 | 固定这个分组。锁定后不能拖动、不能改大小，也不能添加或移出项目。 |
| 箭头 | 收起或展开。双击标题栏效果相同。 |
| ⋯ | 打开这个窗口的菜单。 |

「⋯」菜单里还可以：

- **重命名**
- **图标列数**：按列数改变宽度
- **全部移回桌面**：先解锁，再把这一组里的项目都送回桌面
- **新建分组**
- **待办事项**
- **删除空分组**：里面还有项目时不能删，需要先移走

## 使用待办

从分组的「⋯」或通知区域菜单打开「待办事项」。

1. 在输入框里写内容。
2. 需要截止日期时，点输入框右侧的日历选一天。日历下方可以清除日期。窗口较窄时，这里只显示日历图标。
3. 点「+」添加。回车同样会添加。

同一天的事项放在一起，日期从早到晚排列，没有截止日期的排在最后。勾选一项会把它记为完成，底部会显示剩余数量和完成进度。

选中一项后：

- **编辑**把内容放回输入框，可以改文字和日期，再点「保存」。编辑过程中点「取消」，或按 Esc，会恢复原来的输入。
- **删除**去掉这一项。选中后按 Delete 也可以。
- 按 F2 开始编辑。

关掉待办窗口只是隐藏。下次启动是否自动出现，会记住你上次关掉它时的选择。菜单里的「隐藏待办窗口」也是同样的效果。

## 调整外观

每个窗口的「⋯」→「设置」：

- **全局背景不透明度**：拖动滑块，所有分组和待办窗口一起变化。方向键一次调整 1%。100% 是完全不透明。
- **液态玻璃**：所有窗口一起打开或关掉背景模糊。关掉后窗口仍使用同一套透明度，只是不再模糊背后的画面。

「悬浮置顶」是每个窗口单独的。打开后这个窗口会留在其他窗口前面。

这两项全局设置会用于新建的窗口，并在下次启动时保留。系统开了高对比度，或在个性化设置里关掉了透明效果时，滑块和液态玻璃不可用，窗口保持不透明。

## 文件放在哪里

布局、待办和已经移入分组的文件都在：

```
%LOCALAPPDATA%\DesktopGroups
```

每个分组是一个单独的文件夹，里面的 `items` 就是这一组的文件。待办写在 `todos.xml`。不要直接删除这个目录，否则分组里的文件会一起被删掉。想拿回文件，用窗口里的「移回桌面」或「全部移回桌面」。

## 登录后自动打开

1. 给解压后的 `DesktopGroups.exe` 建一个快捷方式。
2. 按 `Win + R`，输入 `shell:startup`，回车。
3. 把快捷方式放进打开的文件夹。

以后登录这个账户就会自动启动。要退出程序，右键通知区域的「桌面分组」，选择「退出」。关掉某个分组窗口不会退出程序。

## 从源码编译

源码是四个 C# 文件，目标框架是随 Windows 提供的 .NET Framework 4。在仓库目录中执行：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /utf8output /win32manifest:DesktopGroups.manifest /out:DesktopGroups.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Xml.Linq.dll,Microsoft.VisualBasic.dll DesktopGroups.cs DesktopPanel.cs TodoPanel.cs GlassMaterial.cs
```

`DesktopGroups.exe --self-test` 会在临时目录里检查移动文件、分组布局和待办，不改动真实桌面。
