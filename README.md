# DesktopMemo · Windows 10 / 11 x64 兼容测试版

> 本预发布版面向 Windows 10 22H2 和 Windows 11 的 64 位系统。已在 Windows 11 完成 203 项自动检查，尚未在 Windows 10 实机验证。发布包内置 .NET 10 和 SQLite 3.54.0。

在笔记本里整理笔记和待办，把常用的页面放到 Windows 桌面。笔记本和桌面卡片共用同一份内容，任何一边的编辑都会同步。内容保存在本机，无需账号或网络连接。

[下载 Windows 10 x64 兼容测试版](https://github.com/zhou-mmxx/DesktopMemo/releases/download/v1.6.0-win10.1/DesktopMemo-Win10-x64-1.6.0.zip) · [版本记录](https://github.com/zhou-mmxx/DesktopMemo/releases) · [使用说明](使用说明.txt)

![笔记本首页，使用示例内容](笔记本主页.png)

## 开始使用

1. 下载并解压 `DesktopMemo-Win10-x64-1.6.0.zip`，双击 **备忘录.exe**。发布包已包含 .NET 运行时。
2. 在首页点「新建笔记」或「新建待办」。单击笔记在主页打开，双击可在独立窗口编辑。点击编辑页左上角的笔记本名称可移动笔记。
3. 在笔记上点「放到桌面」，或点击首页缩略卡片的显示器图标。点击桌面卡片右上角的箭头可回到对应笔记。
4. 「从桌面移除」只撤下卡片。需要删除整篇笔记时，选择「移到回收站」，也可以从回收站恢复。
5. 关闭笔记本后，独立窗口和桌面卡片仍可使用。双击托盘图标或再次运行程序打开主页。开机启动只恢复桌面卡片。

源码压缩包用于开发。只想使用程序时，请在 [Releases](https://github.com/zhou-mmxx/DesktopMemo/releases/tag/v1.6.0-win10.1) 的 Assets 中选择 `DesktopMemo-Win10-x64-1.6.0.zip`。

## 主题与外观

点击右上角的 **主题**，或按 **Ctrl+Shift+T** 打开主题选择器。先选「跟随系统」「浅色模式」或「夜间模式」，再点击任意缩略图预览。点击「应用主题」会记住选择，按 Esc 或点击「取消」会恢复之前的外观。

![主题选择器，夜间模式](主题选择.png)

[查看浅色主题预览](浅色主题.png)

| 主题 | 浅色 | 夜间 |
| --- | --- | --- |
| 原版 | 暖纸 | 月夜 |
| GitHub | Light | Dark |
| Nord | Snow Storm | Polar Night |
| Solarized | Light | Dark |
| Catppuccin | Latte | Mocha |
| Rosé Pine | Dawn | Main |
| Tokyo Night | Day | Night |
| Dracula | Alucard | Dark |
| Atom One | One Light | One Dark |

这 8 组新增主题参考各项目公开色板，为阅读、书写和桌面卡片调整了背景、强调色与文字对比度。全部主题随程序离线提供。[配色来源与许可](licenses/Theme-Palettes.txt)

### 夜间模式

点击笔记本右上角的月亮开关，或在笔记本、独立编辑窗口和桌面卡片中按 **Ctrl+Shift+L**，即可切换浅色和夜间模式。所有打开的窗口会一起更新，选区、草稿和卡片位置都会保留。

首次启动跟随 Windows 的应用颜色。使用右上角开关旁的下拉箭头或托盘菜单的「外观」，可以选择「跟随系统」「浅色模式」或「夜间模式」。切换明暗只会更换当前主题的对应配色。主题和模式会分别保存在本机。

![夜间模式下的笔记本主页，使用示例内容](夜间模式.png)

## 独立编辑窗口

双击首页、列表、搜索结果或「最近编辑」中的笔记和待办，可分别打开独立窗口并排编辑。再次双击同一篇会切回原窗口。编辑页右上角的弹出按钮、右键菜单和 Ctrl+Shift+O 也可以打开独立窗口。独立窗口与主页、桌面卡片共享同一篇笔记，内容同步并自动保存。

## 笔记本与回收站

右键左侧的笔记本名称，选择「重命名笔记本」。原来的「默认笔记本」也能改名或移除。改名会同步更新回收站内的笔记归属。移除笔记本会保留其中的笔记，最后一本移除后，笔记归入「未分类」。

进入回收站后，点击绿色箭头恢复笔记，点击红色垃圾桶永久删除单篇笔记。顶部「清空回收站」会列出全部将被删除的笔记数量，包含搜索或筛选时未显示的项目。两种永久删除操作均需确认，完成后无法在应用中撤销。

## 编辑笔记

笔记正文支持常用 Markdown 标记。在行首输入 `/`，可插入标题、项目列表、复选框、引用或分隔线。点「预览」阅读排版后的内容，预览中的复选框也可以勾选。桌面卡片直接编辑同一份纯文本。

![笔记阅读视图，使用示例内容](笔记阅读.png)

## 叠放卡片

![四张便签和待办卡片依次滑动切换](滑动切换.gif)

便签和待办可以任意组合，不设固定张数上限。拖动标题栏，让卡片重叠至少一半后松开即可合并，也能合并两组。通过右键菜单可在当前组中直接添加便签或待办、取出当前卡片或全部拆开。鼠标移入时可看到当前序号和总张数。

上滑、左滑、点击顶部纸边、按 Ctrl+Tab 都会切到下一张。下滑、右滑或按 Ctrl+Shift+Tab 切到上一张。滚轮也可切换，长正文和待办列表优先滚动内容。托盘的「我的卡片」可以直接跳到指定页。

升级时会把 1.1 的双卡关系转换为有序列表。SQLite 的 stack_members 表保存每张卡片所属的组及顺序，cards.selected_index 保存组内当前页。内容和独立位置仍随每张卡片保存。已拆开的组合不会在启动时重新合并。

## 数据和备份

数据保存在 `%LOCALAPPDATA%\DesktopMemo\memo.db`，默认不加密。备份前请从托盘正常退出，再复制数据库文件。更新时保留该目录，替换程序文件即可。

| 快捷键 | 操作 |
| --- | --- |
| Ctrl+N / Ctrl+Shift+N | 新建便签 / 新建待办 |
| Ctrl+H | 打开笔记本首页 |
| Ctrl+O | 从桌面卡片打开对应笔记 |
| Ctrl+Shift+O | 从编辑页或桌面卡片在独立窗口打开 |
| Ctrl+Shift+L | 在浅色模式与夜间模式间切换 |
| Ctrl+Shift+T | 打开主题与外观 |
| Ctrl+W | 关闭当前独立编辑窗口 |
| Ctrl+K / Ctrl+F | 在笔记本里搜索 |
| Ctrl+E | 在笔记正文编辑与预览之间切换 |
| Ctrl+B / Ctrl+I | 标记粗体 / 斜体 |
| Ctrl+Tab / Ctrl+Shift+Tab | 切换到下一张 / 上一张 |
| Ctrl+P | 切换置顶 |
| Ctrl+S | 立即保存 |
| Shift+F10 | 打开卡片菜单 |

## 构建

开发环境使用 Windows、.NET 10 SDK 和 PowerShell。脚本会优先使用当前用户目录下的 `%LOCALAPPDATA%\DesktopMemoBuild\dotnet`，也可以直接使用系统 PATH 中的 .NET 10 SDK。第一次还原需要访问 NuGet。

在项目目录运行以下命令。若已有程序在运行，请先从托盘退出后再覆盖根目录的 EXE。

```powershell
.\build.ps1 -Test
```

脚本先执行独立临时数据库的测试，再生成自包含的单文件程序和 Windows x64 压缩包。省略 `-Test` 可只打包。使用 `-DesktopTest` 会在交互式桌面上额外发送两次 Win+D，检查桌面层和窗口遮挡，运行期间会暂时收起其他窗口。

## 代码结构

- `DesktopMemo/App.xaml.cs` 管理单实例、托盘、开机启动、自动保存及窗口生命周期。
- `DesktopMemo/App.Appearance.cs` 管理外观偏好、实时预览和系统配色变化。`DesktopMemo/Themes` 存放基础配色、主题色板和插画，`DesktopMemo/ThemePicker.xaml` 提供主题选择器。
- `DesktopMemo/App.Notebook.cs` 管理笔记本和桌面卡片的关联。单一的 Memo 实例保存页面数据。
- `DesktopMemo/NotebookWindow.xaml`、`NotebookWindow.Library.cs` 和 `PageEditor.xaml` 提供目录、搜索、收藏、编辑与预览。
- `DesktopMemo/NoteWindow.xaml` 为每篇笔记提供独立编辑窗口，复用同一套编辑器。
- `DesktopMemo/CardWindow.xaml`、`CardFace.xaml` 和 `Styles.xaml` 定义窗口、卡片编辑区和外观。
- `DesktopMemo/CardFace.xaml.cs` 处理就地编辑和勾选。每组复用两个编辑区来显示当前页面和滑动中的相邻页。
- `DesktopMemo/Memo.Stack.cs` 处理组内的排序、合并、拆分和首尾循环。
- `DesktopMemo/CardWindow.xaml.cs` 处理拖动、缩放和菜单。
- `DesktopMemo/CardWindow.Stack.cs` 处理叠放时的手势、页面切换和滑动动画。
- `DesktopMemo/Desktop.cs` 处理工作区与 DPI 换算、显示器变化和窗口层级。
- `DesktopMemo/Storage.cs` 通过 Microsoft.Data.Sqlite 和随程序打包的 e_sqlite3 访问本地数据库。卡片与相应的待办按事务写入。
- `Memo.Tests` 运行真实 WPF 窗口、托盘菜单和数据库检查，在 `build/checks` 生成不同尺寸的界面图。

## 桌面行为

每个独立卡片或叠放组使用一个可聚焦的无边框工具窗口。桌面获得焦点时程序会调整卡片层级，离开桌面时将未置顶且未激活的卡片放回其他应用后方。卡片没有挂接到资源管理器的私有子窗口。对替换了 Windows 外壳的环境，可通过托盘或再次运行程序召回卡片。

勾选、删除、调整大小和移动后立即保存，文字编辑采用 400 毫秒延时保存。开机启动由当前用户的 Run 注册表项控制，默认关闭。

第三方依赖及许可见 [licenses](licenses/NOTICE.txt)。
