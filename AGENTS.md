# AGENTS.md：SeaAbove（仓库名 UpsideDownFishing）

这是一个 PICO 混合现实（MR，透视）钓鱼游戏的 Unity 项目。用中文回复用户。

## 1. 按任务查阅项目资料

- 新会话先只读查看 `README.md` 和 `.pico-cli/config.json`，了解玩法、目录结构和设备配置。
- 项目使用 `picoxr` 模式，目标平台始终是 Android，设备是 PICO Swan。`pico_unity_init_completed=true`，不要再运行初始化。禁止手改 `Packages/manifest.json` 或编造 SDK API。
- 涉及 Unity MCP、PICO CLI 或 PICO SDK 时，查阅 `PICO-UNITY-AGENTIC-TOOLS.AGENTS.md`、`docs/pico-agents/mcp-and-cli.md` 和 `.claude/skills/` 下与本次任务相关的 `SKILL.md`。按需读取相关章节和引用资料。

## 2. 项目要点

- Unity 6000.0.85f2，URP，PICO Unity SDK（XR，picoxr 模式），包名 `com.zhao.seaabove`
- 唯一场景是 `Assets/UpsideDownFishing/Scenes/Main.unity`。所有系统都由 `Scripts/Core/GameBootstrap.cs` 在运行时用代码搭起来，场景里基本没有预制的 UI 对象
- UI 全部是世界空间（world-space），用 legacy TextMesh 加 quad 拼出来，没有用 uGUI Canvas 或 TMP。相关代码（都在 `Assets/UpsideDownFishing/` 下）：
  - `Scripts/UI/GameHUD.cs`：提示、捕获卡片、整体 HUD
  - `Scripts/UI/CollectionBook.cs`：图鉴
  - `Scripts/UI/FightGauges.cs`：鱼的体力条和弧形线张力表
  - `Scripts/UI/RarityBadge.cs`、`Scripts/UI/LanguageWindow.cs`
  - `Scripts/Core/Loc.cs`：多语言和字体（Fredoka，放在 `Resources/Fonts`）
  - `Shaders/`：图标、发光等 UI 用的 shader；`Resources/UDF/`：材质、图标和 Tripo 模型
- 编辑器菜单在 `Editor/` 下：UpsideDownFishing → Setup Project / Build Android APK (Development)，输出 `Builds/Android/SeaAbove.apk`
- 编辑器里可以用键鼠模拟器试玩：Y 打开图鉴，H 让最近的鱼上钩，L 直接上岸一条鱼，WASD 加右键拖动是移动和看。完整按键见 README

## 3. 美术和性能约束

- 这是 MR 游戏，只能改虚拟层，不能试图给真实房间重新上色或打光（只能做叠加效果）
- 风格是明亮、饱和的热带浅海，卡通风格；避免暗色、雾蒙蒙的效果。天花板代表海面，不要出现倒挂的海底（沙子、岩石）
- PICO Swan 是 GPU 瓶颈（全屏透明的天花板水面最耗性能）。少用大面积透明叠加和全屏后处理，新增的开销要从别处省回来
- VR 里的文字要够大、对比度要够；世界空间 UI 的尺寸以米为单位，注意离玩家的距离和可读性
- 文案走 `Loc.cs` 的多语言机制，不要硬编码只有一种语言的字符串

## 4. 工具

开始修改前，逐个确认本次工作需要用到的工具可用。所需工具不可用时，直接告诉用户，不要绕过。

### Unity MCP（unity-mcp）

- 配置在 `~/.codex/config.toml`（`relay_win.exe --mcp`）。需要 Unity Editor 打开这个项目（`unity open "E:\xicheng\UpsideDownFishing" --build-target Android`，或用 Unity Hub 打开），并且 Edit > Project Settings > AI > Unity MCP 里 bridge 状态是 Running
- 可以用它读控制台日志、查场景和对象、进出 Play 模式、截图。`pico_xr_*` 系列工具用来开关 PICO 功能块（VST、手柄等），除非任务明确需要，不要调用；调用前先读 `.claude/skills/pico-unity-buildingblocks/SKILL.md`
- MCP 不可用时，不要手改 `.unity` / `.prefab` 的 YAML
- Unity 窗口在后台时，Play 模式几乎不走帧，脚本改完也不会触发重新编译。测试前先用 PowerShell 把 Unity 切到前台：
  ```powershell
  $p = Get-Process Unity | ? MainWindowTitle | select -First 1; Add-Type -AssemblyName Microsoft.VisualBasic; [Microsoft.VisualBasic.Interaction]::AppActivate($p.Id)
  ```
- **等待**：编译或构建启动后，优先等工具返回完成结果。Unity 重编译期间若 MCP 报 `Unity not detected`，约 20 秒后再查一次。仍未恢复时，检查编译和桥接状态，避免连续短间隔重试。
- **日志**：改完脚本先确认编译完成且控制台没有编译错误，再进 Play 模式验证。优先读取本轮重编译后的新增错误，合并重复报错，首轮最多回传 20 条。需要定位问题时再查相关完整堆栈和其他日志。
- **截图**：有可见改动时，默认回传 1 张低分辨率截图作为 Play 模式验证。检查文字或局部细节时优先截图该区域，整体验收需要时再取全尺寸图。截图能说明结果时，附在交付回复里。
- 测试钩子：`FishingRod.DebugLand()`、`FishCarrier.SimulatedGrip`、`EditorSimulator.LeftHandWorldOverride`

### pico-cli（已在 PATH）

- 先跑 `pico-cli --help` 了解有哪些命令族
- 可以用来连头显、装 APK、看日志、截图、测帧率（perf）。装 APK 或改设备状态前先问用户
- PICO SDK 的 API 问题查 pico-dev-knowledge MCP（`query_graph`），它由 `npx -y @picoxr/pico-cli knowledge:server` 启动；不要凭记忆编 API

### Tripo CLI（已在 PATH）

- 用来做 3D 模型生成（文字或图片转 3D）。`tripo --help` 看用法，`tripo balance` 查余额
- 每次生成都要花积分（一个模型大约 100 多积分）。生成任何东西之前，必须先告诉用户要生成什么、预计花多少，等用户同意
- 生成的模型放在 `Resources/UDF/Models/` 下，导入设置见 `Editor/UDFModelImport.cs`

## 5. 工作规则

- 工作区里可能有用户没提交的改动，不要回滚、不要 `git checkout` / `git reset`，也不要格式化不相关的文件
- 不要 commit 或 push，除非用户明确要求
- 尽量通过 GameBootstrap 的运行时代码改 UI，不要在场景里手动加对象；如果改了场景，要保存并告诉用户保存的结果
- 每次改完，告诉用户改了哪些文件、做了哪些验证。涉及可见改动时，说明在编辑器里怎么看到效果，并按上面的截图规则附图。
- 一个功能验收完成后，如果下一项是独立任务，用几行记录改动文件、验证结果和待办，供新会话接续工作。
