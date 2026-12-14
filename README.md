# DesktopMemo · 桌面备忘录

把便签和待办清单放在 Windows 桌面上。可以分开摆放，也可以叠在一起，滑动切换。内容保存在本机，无需账号或网络连接。

[下载 Windows x64 免安装版](https://github.com/zhou-mmxx/DesktopMemo/releases/latest/download/DesktopMemo-win-x64.zip) · [版本记录](https://github.com/zhou-mmxx/DesktopMemo/releases) · [使用说明](使用说明.txt)

![四张便签和待办卡片依次滑动切换](滑动切换.gif)

## 开始使用

1. 在 Windows 11 x64 上下载并解压 `DesktopMemo-win-x64.zip`，双击 **备忘录.exe**。发布包已包含 .NET 运行时。
2. 点击便签正文直接输入。在待办卡片中输入后按回车添加一项，点击圆圈标记完成。
3. 拖动标题旁的空白区域移动卡片，拖动边缘调整大小。点击图钉可置顶，按 Win+D 可回到桌面。
4. 右键卡片可新建、隐藏或移到「最近删除」。右键系统托盘里的黄色图标可找回卡片、设置开机启动或退出。

源码压缩包用于开发。只想使用程序时，请在 [Releases](https://github.com/zhou-mmxx/DesktopMemo/releases/latest) 的 Assets 中选择 `DesktopMemo-win-x64.zip`。

## 叠放卡片

便签和待办可以任意组合，不设固定张数上限。拖动标题栏，让卡片重叠至少一半后松开即可合并，也能合并两组。通过右键菜单可在当前组中直接添加便签或待办、取出当前卡片或全部拆开。鼠标移入时可看到当前序号和总张数。

上滑、左滑、点击顶部纸边、按 Ctrl+Tab 都会切到下一张。下滑、右滑或按 Ctrl+Shift+Tab 切到上一张。滚轮也可切换，长正文和待办列表优先滚动内容。托盘的「我的卡片」可以直接跳到指定页。

升级时会把 1.1 的双卡关系转换为有序列表。SQLite 的 stack_members 表保存每张卡片所属的组及顺序，cards.selected_index 保存组内当前页。内容和独立位置仍随每张卡片保存。已拆开的组合不会在启动时重新合并。

## 数据和备份

数据保存在 `%LOCALAPPDATA%\DesktopMemo\memo.db`，默认不加密。备份前请从托盘正常退出，再复制数据库文件。更新时保留该目录，替换程序文件即可。

| 快捷键 | 操作 |
| --- | --- |
| Ctrl+N / Ctrl+Shift+N | 新建便签 / 新建待办 |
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
- `DesktopMemo/CardWindow.xaml`、`CardFace.xaml` 和 `Styles.xaml` 定义窗口、卡片编辑区和外观。
- `DesktopMemo/CardFace.xaml.cs` 处理就地编辑和勾选。每组复用两个编辑区来显示当前页面和滑动中的相邻页。
- `DesktopMemo/Memo.Stack.cs` 处理组内的排序、合并、拆分和首尾循环。
- `DesktopMemo/CardWindow.xaml.cs` 处理拖动、缩放和菜单。
- `DesktopMemo/CardWindow.Stack.cs` 处理叠放时的手势、页面切换和滑动动画。
- `DesktopMemo/Desktop.cs` 处理工作区与 DPI 换算、显示器变化和窗口层级。
- `DesktopMemo/Storage.cs` 通过 Microsoft.Data.Sqlite 和系统自带的 winsqlite3 访问本地数据库。卡片与相应的待办按事务写入。
- `Memo.Tests` 运行真实 WPF 窗口、托盘菜单和数据库检查，在 `build/checks` 生成不同尺寸的界面图。

## 桌面行为

每个独立卡片或叠放组使用一个可聚焦的无边框工具窗口。桌面获得焦点时程序会调整卡片层级，离开桌面时将未置顶且未激活的卡片放回其他应用后方。卡片没有挂接到资源管理器的私有子窗口。对替换了 Windows 外壳的环境，可通过托盘或再次运行程序召回卡片。

勾选、删除、调整大小和移动后立即保存，文字编辑采用 400 毫秒延时保存。开机启动由当前用户的 Run 注册表项控制，默认关闭。

第三方依赖及许可见 [licenses](licenses/NOTICE.txt)。
