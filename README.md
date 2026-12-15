# 小小桌面

在 Windows 桌面上放一组不进任务栏的浮动窗口，用来收纳桌面图标，并附带一个待办窗口。窗口默认是深色液态玻璃，可以调不透明度。

**拖入分组会移动原文件。** 需要取回时，右键图标选择「移回桌面」。

## 快速开始

需要 Windows 10 或更高版本。同一账户只能开一份。

1. 把 [桌面分组-Windows.zip](./桌面分组-Windows.zip) 解压到一个打算长期保留的文件夹，或直接使用本仓库里的 `DesktopGroups.exe`。
2. 双击 `DesktopGroups.exe`。
3. 第一次打开会在桌面上出现「工作」和「常用」两个分组，通知区域会出现「小小桌面」图标。

## 桌面右键菜单

右键通知区域的「小小桌面」图标，勾选「桌面右键菜单」。在桌面空白处右键，Windows 11 可点「显示更多选项」。在经典菜单的第二栏查找以下两项，具体顺序由 Windows 和已安装的应用决定。

- 「启动小小桌面」会打开程序。如果程序已在运行，会重新显示分组并刷新窗口背景。双击程序或通知区域图标也能找回窗口。
- 「关闭小小桌面」会退出程序，保留分组、已保存的待办和开机自启设置。待办还有未保存的编辑时会先询问。

若菜单没有出现，先关闭已打开的菜单。双击解压目录里的 DesktopGroups.exe，在通知区域取消勾选「桌面右键菜单」再重新勾选，然后重新右键桌面空白处。

此菜单只对当前 Windows 账户生效。移动或删除程序前可取消勾选，换目录后在新位置重新勾选。启动和休眠唤醒后程序会重新应用全局外观。遇到异常时，可查看 %LOCALAPPDATA%\DesktopGroups\diagnostics.log。

## 使用分组

把桌面上的快捷方式、文件或文件夹拖进分组。也可以点分组右上角的「⋯」，选「添加桌面文件…」。通知区域菜单里的「整理桌面文件…」会先让你选一个分组，再挑选要移入的文件。

分组里的图标：

- 双击，或右键选「打开」，用系统关联的程序打开。
- 右键选「移回桌面」，把这一项送回桌面。
- 右键选「删除」，或选中后按 Delete，把这一项送进回收站。分组锁定时不能删。
- 在分组内拖动图标，可以调整顺序。顺序会记住，下次打开仍然一样。
- 拖到另一个分组，就移到那个分组。分组已锁定时，移入和移出都会被拒绝。

标题栏可以拖动分组。拖近另一个分组时，左右或上下挨在一起会留出大约 8 像素；上边缘会跟着右侧最近的那扇窗口对齐。右下角的「⋰」用来改大小，拖动的那条边也会吸附到旁边的窗口，左右同样留出这点空隙。平时宽度按列宽的整数倍变化，吸到另一扇窗口上时以那条边为准。窗口较窄时，锁和折叠按钮会收进「⋯」菜单。

右上角三个按钮：

| 按钮 | 作用 |
| --- | --- |
| 锁 | 固定这个分组。锁定后不能拖动、不能改大小，也不能添加、移出或删除项目。 |
| 箭头 | 收起或展开。双击标题栏效果相同。 |
| ⋯ | 打开这个窗口的菜单。 |

「⋯」菜单里还可以：

- **重命名**
- **图标大小**：可选 32、48、64、72 或 96 像素。改其中一个分组，所有分组一起变。只有小图的快捷方式也会放大到同一格，不再显得特别小。锁定分组也不会挡住这项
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

待办窗口的「⋯」→「字体大小」有四档：标准、较大、大、特大。它只影响这个待办窗口里的文字，并在下次打开时保留。

关掉待办窗口只是隐藏。下次启动是否自动出现，会记住你上次关掉它时的选择。菜单里的「隐藏待办窗口」也是同样的效果。

## 调整外观

每个窗口的「⋯」→「设置」：

- **全局背景不透明度**：拖动滑块，所有分组和待办窗口一起变化。方向键一次调整 1%。100% 是完全不透明。
- **液态玻璃**：所有窗口一起打开或关掉背景模糊。关掉后窗口仍使用同一套透明度，只是不再模糊背后的画面。
- **全局字体颜色**可自选颜色，同时应用到窗口标题、图标名称和待办文字。颜色会随外观设置保存，选「默认」可恢复原来的配色。

「悬浮置顶」是每个窗口单独的。打开后这个窗口会留在其他窗口前面。

全局外观设置会用于新建的窗口，并在下次启动时保留。系统开了高对比度，或在个性化设置里关掉了透明效果时，滑块和液态玻璃不可用，窗口保持不透明。

## 文件放在哪里

布局、待办和已经移入分组的文件都在：

```
%LOCALAPPDATA%\DesktopGroups
```

每个分组是一个单独的文件夹，里面的 `items` 就是这一组的文件。待办写在 `todos.xml`。不要直接删除这个目录，否则分组里的文件会一起被删掉。想拿回文件，用窗口里的「移回桌面」或「全部移回桌面」。

## 登录后自动打开

在任意分组或待办窗口的「⋯」→「设置」中勾选「开机自启」，以后登录当前 Windows 账户时会自动打开小小桌面。再次点击可关闭自启。

已有指向当前程序的启动快捷方式会显示为已勾选。移动程序目录前可先关闭自启，移动后再勾选。

## 更新与恢复

- 更新版本前先退出小小桌面，再用新版覆盖原目录中的 DesktopGroups.exe。保留数据目录即可沿用分组、待办和外观。
- 启动时会重新应用背景颜色，减少半透明窗口泛白。休眠唤醒或资源管理器重启后，程序会检查窗口是否落到桌面后方。
- 如果窗口仍未出现，选择「启动小小桌面」。遇到意外退出时，可查看 %LOCALAPPDATA%\DesktopGroups\diagnostics.log 中记录的异常时间和调用栈。

## 从源码编译

源码是四个 C# 文件和 AppIcon.ico，目标框架是随 Windows 提供的 .NET Framework 4。在仓库目录中执行：

```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /utf8output /win32manifest:DesktopGroups.manifest /win32icon:AppIcon.ico /resource:AppIcon.ico,AppIcon.ico /out:DesktopGroups.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Xml.Linq.dll,Microsoft.VisualBasic.dll DesktopGroups.cs DesktopPanel.cs TodoPanel.cs GlassMaterial.cs
```

`DesktopGroups.exe --self-test` 会在临时目录里检查移动文件、分组布局和待办，不改动真实桌面。

## 给 AI 的部署提示词

把下面这一段交给负责部署的 AI：

```
你在 Windows 上部署「小小桌面」。这是一个不进任务栏的桌面工具：用浮动窗口收纳桌面图标，并带一个待办窗口。源码是 DesktopGroups.cs、DesktopPanel.cs、TodoPanel.cs、GlassMaterial.cs、DesktopGroups.manifest 和 AppIcon.ico。程序文件名仍然是 DesktopGroups.exe，数据目录仍然是 %LOCALAPPDATA%\DesktopGroups。通知区域显示的名字是「小小桌面」，图标用 AppIcon.ico。

按这个顺序做：
1. 确认系统是 Windows 10 或更高版本，并且存在 C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe。不要安装额外运行时，也不要修改 git 配置。
2. 在仓库目录编译：
   C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /utf8output /win32manifest:DesktopGroups.manifest /win32icon:AppIcon.ico /resource:AppIcon.ico,AppIcon.ico /out:DesktopGroups.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Xml.Linq.dll,Microsoft.VisualBasic.dll DesktopGroups.cs DesktopPanel.cs TodoPanel.cs GlassMaterial.cs
3. 运行 DesktopGroups.exe --self-test。退出码必须是 0。自测只使用临时目录，不要改用户的真实桌面，也不要读写 %LOCALAPPDATA%\DesktopGroups。
4. 把 DesktopGroups.exe 留在用户会长期保留的目录。这个文件若正在运行，先让它正常退出再覆盖。覆盖程序时保留用户数据。
5. 启动 DesktopGroups.exe。同一 Windows 账户只能有一个实例。第一次运行会创建「工作」和「常用」两个分组，并在通知区域显示「小小桌面」。已经在运行时再启动一次，会把窗口重新显示出来，而不是再开一份。
6. 不要把桌面文件复制进分组，程序会自己移动它们。分组中的文件位于 %LOCALAPPDATA%\DesktopGroups\<分组 ID>\items。禁止删除 %LOCALAPPDATA%\DesktopGroups。
7. 用户可以在「⋯」→「设置」中勾选「开机自启」。这个选项使用当前账户的启动文件夹。

全局外观写在 %LOCALAPPDATA%\DesktopGroups\appearance.xml。opacity 是 0 到 100 的背景不透明度，glass 是 true 或 false，表示所有窗口共用的液态玻璃开关。这两项不要拆回各个窗口单独保存。
```
