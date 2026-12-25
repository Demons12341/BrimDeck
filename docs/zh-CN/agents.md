# Agent

为本机的 Agent（AI 编程工具）安装钩子后，BrimDeck 可以：

- 在收起的刘海或胶囊上显示各会话的状态：运行中、待审批、待回答、已完成。
- 一轮对话完成时发送一条通知；需要审批或提问时发送一条留在岛上的通知。
- 直接在岛上或通知页中允许、拒绝操作，或回答工具的提问（可以选择选项，也可以输入自己的回答）。

全部在本机处理：钩子通过本机命名管道把会话状态交给 BrimDeck，不经过网络。Claude Code、CodeAgent、Qoder 的钩子会给出会话记录文件的位置，BrimDeck 只在本机读取其中新增的内容，用来得知你在工具中拒绝了操作或中断了本轮对话。

## 开启工具

1. 打开 设置 › 通知 › Agent。
2. 点“查找已安装的工具”。BrimDeck 按各工具的设置目录和程序位置查找，在“本机的工具”表格中列出找到的工具；只列出支持的工具。
3. 打开工具一行右侧的开关，或用“全部开启”“全部关闭”一次处理所有找到的工具。多数工具开启时，BrimDeck 在该工具的设置文件中加入 Hooks（钩子），关闭时删除。豆包，以及 Dola、Grok Bot、小米 MiMo 桌面版的做法不同，见下文。
4. 有的工具开启后还需要在工具中完成一两步，状态一栏显示“还需完成一步”，单击可以查看步骤。工具的第一个会话到达后，状态变为“已连接”。

表格的“审批”“提问”两列写明岛上能做什么：“可在岛上审批”表示岛上和工具内都可以处理，先作出的决定生效；“仅提醒”表示岛上只提醒，需要回到工具内处理；“不提醒”表示该工具不报告这一事件。带箭头的项目可以改为“仅在岛上审批”或“仅在岛上回答”，见下文“审批与提问”。

### Cline、Roo Code、Kilo Code 和 Continue

在“本机的工具”中查找已安装的扩展，分别开启需要的工具。它们默认关闭。开启后，BrimDeck 每 15 秒读取一次对应扩展的本地记录，关闭后停止读取。

Cline、Roo Code 和 Kilo Code 的审批与提问需要在编辑器内处理。Continue 只显示近期会话。

### 查看用量和打开应用窗口

在通知页打开一个会话，标题上方写有模型和推理强度，标题下方列出本轮的用量。待批准或待回答时，用量在命令或问题的下方。

在 设置 › 通知 › Agent 最后的“会话用量”中设置：

- **布局**：“分格”为名称在上、数字在下；“表格”为名称在左、数字在右。
- **显示的项目**：可以选择以下项目，会话中按同样的顺序显示。一个都不选时，不显示用量。

| 分类 | 项目 | 说明 |
| --- | --- | --- |
| 费用 | 本轮预计费用 | 优先采用工具记录的金额，其余按模型价格估算 |
| | 会话累计费用 | 优先采用工具报告的金额，其余为 BrimDeck 记录到的各轮费用之和；有一轮无法计算费用时显示“—” |
| Token | 输入、缓存写入、缓存读取、输出 | 本轮各次回应的合计，输出包含思考 |
| | 缓存命中率 | 缓存读取 ÷（输入 + 缓存写入 + 缓存读取） |
| | 总思考长度、平均思考长度 | 本轮思考的 Token 数，以及平均每次思考的 Token 数；没有思考的回应不计入平均值 |
| 响应 | 速度、回应次数、生成用时 | 模型每回应一次计一次；速度为输出除以生成用时 |
| | 首 Token 时间 | 从发出请求到返回第一个 Token 的平均时间 |
| | 平均思考时间 | 平均每次思考所用的时间 |

已选择但工具没有记录的项目显示“—”。例如 Codex 不记录思考时间，Grok Build 不记录思考 Token。只报告会话合计的工具，在费用、输入和输出的位置显示整个会话的数字。会话没有任何用量数据时，不显示用量。

如果本轮每次回应都有完整的计时数据，生成用时只计算实际输出的时间，否则从发出请求时算起。首 Token 时间只统计有记录的回应。

点击会话详情右下角的“打开”按钮（例如“打开 Codex”），可以返回原来的应用窗口。空间不足时，按钮只显示打开图标。若同一窗口打开了多个对话或终端标签页，仍需在应用内选择对应的标签页。

### 豆包和豆包工作

豆包的插件保存在你的豆包账号中，随账号同步到登录同一账号的豆包和豆包工作，因此表格中只有“豆包”一行。

- **开启**：如果账号中还没有插件，BrimDeck 会先询问。确认后，BrimDeck 打开豆包，依次进入“插件 · 技能 › 添加 › 上传插件”并选择插件文件，约需 10 秒，期间请勿操作豆包窗口。请先在豆包中登录。安装后，在工作模式中发送一条消息，状态变为“已连接”。
- **自动安装未完成时**（豆包未登录，或界面与 BrimDeck 已知的不同），状态显示“需要手动上传”，单击后按步骤操作：在豆包中按 Ctrl+Shift+S 打开“插件 · 技能”，单击“添加 › 上传插件 › 选择文件”，选择 `brimdeck-status.zip`。“显示插件文件”可在资源管理器中找到这个文件。
- **更新插件**时，单击豆包一行的“需要更新”，选择“更新插件”，也可以选择“全部更新”。确认账号后，BrimDeck 会在豆包中上传新版插件。更新会同步到使用同一账号的其他设备。
- 插件只在**工作模式**中运行，通过 Windows 的 `brim.exe` 把每轮的提示词和最后一条回复交给本机 BrimDeck，按通知历史设置保留。安装程序会将 BrimDeck 文件夹加入 PATH，方便豆包找到 `brim.exe`。如果显示“找不到 brim”，可在那里加入。刚安装 BrimDeck 时，请重新启动豆包，让它读到新的 PATH。审批和提问仍在豆包中处理。
- **关闭**：BrimDeck 不再显示豆包的会话，插件仍留在账号中，再次开启时无需重新安装。如需卸载，请在豆包的“插件 · 技能 › 管理”中单击“BrimDeck 会话状态”，再单击右下角的“…”，选择“卸载”；“打开插件管理”会打开管理页面。插件随账号同步，卸载后其他电脑上的 BrimDeck 也不会再收到豆包的会话。

### Dola、Grok Bot、小米 MiMo 桌面版

这三个工具没有可以写入 Hooks 的设置，BrimDeck 改为只读取它们在本机写下的记录，不修改工具，开启时也不需要确认。BrimDeck 只读取开启之后新增的内容，不保存对话内容。客户端更新或没有写入记录时，状态可能缺失。

- Dola 工作模式通过本地任务事件显示开始、结束和待回答提醒。提醒可持续到任务结束。
- Grok Bot 通过本地代理日志识别在这台电脑执行的用户请求。云端任务不在范围内。
- 小米 MiMo 通过只读查询识别桌面版会话，支持会员模型和自定义模型（如智谱 Coding Plan）。岛上显示任务运行、等待回答、完成或出错的状态。MiMo 写入待审批记录时，岛上也会提醒。请在 MiMo 中回答问题或审批。每次只按编号读取新增和尚未结束的几条记录，不会随历史增多而变慢。MiMo Code 命令行仍使用独立的插件。

## 通过 Hooks 接入的工具

几个应用共用同一个设置文件时算作一个工具。例如 Claude Code CLI、Claude 桌面版和 IDE 扩展都读取 `%USERPROFILE%\.claude\settings.json`，安装一次即可。

安装会修改该工具的用户设置文件：

- 只添加 BrimDeck 自己的条目，命令为 BrimDeck 目录中的 `brim.exe hook ...`。文件中原有的设置和其他钩子保持不变。
- 首次修改前，在同一目录保留一份 `<文件名>.brimdeck-backup` 副本。
- 卸载只删除 BrimDeck 添加的条目。
- 文件不是有效的 JSON 时不作修改，并在设置页说明。
- BrimDeck 的安装位置、钩子或插件内容发生变化时，受影响的工具会显示“需要更新”。单击后选择“更新 Hooks”或“更新插件”，也可以在列表上方单击“全部更新”。DeepSeek Harness 会同时检查插件和加载它的配置。更新后请按提示重启工具或新建会话。

## 支持的工具

表中列出默认位置。TRAE 和 Grok Build 的 `--user-data-dir` 只改变编辑器数据目录，全局 Hook 仍在用户主目录下。BrimDeck 检测运行中的编辑器时会检查数据目录，安装、检查和卸载 Hook 时始终使用工具的全局配置文件。

- OpenCode 优先使用 `OPENCODE_CONFIG_DIR\plugins`，其次是 `XDG_CONFIG_HOME\opencode\plugins`。
- MiMo Code 优先使用 `MIMOCODE_HOME\config\plugins`，其次是 `XDG_CONFIG_HOME\mimocode\plugins`。
- WorkBuddy 和 WorkBuddy AI 支持 `WORKBUDDY_CONFIG_DIR`，未设置时检查 `CODEBUDDY_CONFIG_DIR`。BrimDeck 根据目录中客户端生成的产品快照区分国内版和国际版。无法确认归属时，两者各自使用默认目录。会话统计和 Hook 使用相同的目录规则。
- CodeBuddy 的三个应用共用一个开关。`CODEBUDDY_CONFIG_DIR` 可以指定配置目录。若产品快照将该目录标为 WorkBuddy 或 WorkBuddy AI，CodeBuddy 使用默认目录。

| 工具 | 设置文件 | 岛上能做的事 |
|---|---|---|
| Claude Code（CLI、桌面版、IDE 扩展） | `%USERPROFILE%\.claude\settings.json`（或 `CLAUDE_CONFIG_DIR`） | 显示状态、完成通知、审批（允许、拒绝，以及 Claude Code 提供的总是允许等选项）、回答提问 |
| Codex（CLI、桌面版） | `%USERPROFILE%\.codex\hooks.json`（或 `CODEX_HOME`） | 显示状态、完成通知、审批（允许、拒绝；需打开开关）；计划模式提问时提醒 |
| Antigravity（桌面版、IDE、CLI） | `%USERPROFILE%\.gemini\config\hooks.json` | 显示状态、完成通知；提问时提醒 |
| Grok Build（桌面版） | `%USERPROFILE%\.cursor\hooks.json` | 显示状态、子代理活动、完成通知、审批（允许、拒绝；需打开开关） |
| Grok Build（CLI 2.x） | `%USERPROFILE%\.grok\hooks\brimdeck.json` | 显示状态、子代理活动、完成和失败通知，审批在终端中处理 |
| GitHub Copilot（桌面版、CLI、VS Code） | `%USERPROFILE%\.copilot\hooks\brimdeck.json`（或 `COPILOT_HOME`） | 显示状态、子代理活动、完成/出错通知、审批（允许、拒绝；需打开开关） |
| Windsurf（Cascade） | `%USERPROFILE%\.codeium\windsurf\hooks.json` | 显示状态、完成通知、审批（允许、拒绝，退出码 2 阻断；需打开开关） |
| Gemini CLI | `%USERPROFILE%\.gemini\settings.json`（或 `%GEMINI_CLI_HOME%\.gemini\settings.json`） | 显示状态、完成通知、审批（允许、拒绝；需打开开关） |
| Augment Code（IDE 扩展、CLI） | `%USERPROFILE%\.augment\settings.json` | 显示状态、完成通知、审批（允许、拒绝，退出码 2 阻断；需打开开关） |
| Kiro（编辑器、CLI） | 独立钩子文件 `%USERPROFILE%\.kiro\hooks\brimdeck.json` | 显示状态、完成通知、审批（允许、拒绝，退出码 2 阻断；需打开开关） |
| CodeAgent CLI | `%USERPROFILE%\.cac\settings.json`（或 `CODEAGENT3_CONFIG_DIR`） | 显示状态、完成通知、审批、回答提问（需打开开关） |
| Qoder（CLI、桌面版、IDE） | `%USERPROFILE%\.qoder\settings.json` | 显示状态、完成通知、审批（IDE 需打开开关）、回答提问（桌面版需打开开关；IDE 提问时提醒） |
| Qoder CN（CLI、桌面版、IDE） | `%USERPROFILE%\.qoder-cn\settings.json` | 显示状态、完成通知、审批（IDE 需打开开关）、回答提问（桌面版需打开开关；IDE 提问时提醒） |
| 千问办公（OpenCode 引擎） | `%USERPROFILE%\.qwenworkcn\settings.json` | 显示状态和完成通知，提问时提醒，请在千问办公内回答 |
| WorkBuddy | `%USERPROFILE%\.workbuddy\settings.json` | 显示状态、完成通知、审批（允许、拒绝；需打开开关） |
| WorkBuddy AI | `%USERPROFILE%\.workbuddy-ai\settings.json` | 显示状态、完成通知、审批（允许、拒绝；需打开开关）；提问时提醒 |
| CodeBuddy 命令行 | `%USERPROFILE%\.codebuddy\settings.json` | 会话状态和完成通知。可选择在岛上审批，提问仅提醒 |
| CodeBuddy 国际版 IDE（Craft） | 同上 | 会话状态和完成通知。提问仅提醒，在 IDE 中审批 |
| CodeBuddy 国内版 IDE | 同上 | 会话状态和完成通知。审批和提问在 IDE 中处理 |
| ZCode（自带的代理） | `%USERPROFILE%\.zcode\cli\config.json` | 显示状态、完成通知、审批、回答提问（需打开开关） |
| OpenCode（CLI、桌面版） | 插件 `%USERPROFILE%\.config\opencode\plugins\brimdeck.js` | 显示状态、完成通知、审批（允许一次、总是允许、拒绝）；1.x 还可以回答提问，2.x 提问时提醒 |
| MiMo Code（CLI） | 插件 `%USERPROFILE%\.config\mimocode\plugins\brimdeck.js` | 显示状态、完成通知、审批、回答提问 |
| Command Code（CLI、桌面版） | 插件 `%USERPROFILE%\.commandcode\mods\brimdeck.ts` | 显示状态、完成通知、审批（允许、拒绝）、回答提问（均需打开开关） |
| DeepSeek Harness（桌面版、Web、Headless） | 插件 `%USERPROFILE%\.dsh\brimdeck.mjs`（或 `DSH_HOME`），并在同目录的 `cordis.patch.yml` 中加入一行 | 显示状态、完成通知、审批（允许、拒绝）、回答提问（均需打开开关） |
| Kimi Code（桌面版、CLI） | `%USERPROFILE%\.kimi-code\config.toml`（或 `KIMI_CODE_HOME`） | 显示状态、完成通知；待审批、待回答时提醒 |
| TRAE（含 TRAE SOLO） | `%USERPROFILE%\.trae\hooks.json` | 显示状态、完成通知；待审批、待回答时提醒 |
| TRAE CN（含 TRAE SOLO CN） | `%USERPROFILE%\.trae-cn\hooks.json` | 显示状态、完成通知；待审批、待回答时提醒 |

“需打开开关”的含义见下文“审批与提问”。

说明：

- **Claude Code** 的提问与审批一样经过审批钩子：Claude Code 自己的提问框照常显示，岛上也可以回答，先回答的一方生效。
- **Codex** 只运行用户审阅过的钩子。安装后，在 Codex 中输入 `/hooks`（桌面版在“设置 › 钩子”中），审阅并信任 BrimDeck 的钩子后才会生效。钩子内容改变（例如“更新”之后）需要重新审阅。Codex 确认框中的“允许类似命令”不能由钩子选择；打开“在岛上审批”后，需要时点岛上的“在 Codex 中处理”，回到 Codex 中选择。Codex 选择“帮我批准”（自动审查）时，审批由 Codex 的自动审查处理，岛上不显示。Codex 桌面版每轮结束后自己发出的后台请求不会显示为会话。
- **Antigravity** 的桌面版、IDE 与 CLI 读取同一个钩子文件，算作一个工具。它的钩子没有审批事件，审批仍在 Antigravity 中进行；提问时岛上显示一条提醒，在 Antigravity 中回答后自动收起。
- **Grok Build 桌面版**通过 `beforeShellExecution` 钩子支持命令允许/拒绝审批（需在设置中打开“仅在岛上审批”，交回或超时返回 `{"permission":"ask"}`），并通过 `postToolUse`、`afterFileEdit`、`afterShellExecution`、`afterMCPExecution`、`subagentStart`、`subagentStop` 上报执行与子代理活动。
- **GitHub Copilot** 使用 `~/.copilot/hooks/brimdeck.json`。开启后请新建会话。桌面版、Copilot CLI 和 VS Code 的 Copilot 模式会自动加载用户钩子。使用 VS Code 本地模式时，可在 `chat.hookFilesLocations` 中加入 `~/.copilot/hooks`。
- **Windsurf、Augment Code、Kiro** 的执行前钩子通过退出码 `2` 拒绝操作（关闭或超时时采用 fail-closed 退出码 `2` 直接拦截，不会误放行，也不提供“在工具中处理”交回按钮）；**Gemini CLI** 严格通过 stdout JSON 返回 `{"decision":"allow|deny"}`（拒绝会立即拦截，通过钩子不覆盖 Gemini CLI 原生 `ASK_USER` 终端确认策略）。四者均默认“仅提醒”，勾选后在岛上审批。
- **ACP** 需要编辑器或插件将同一条连接中双向传递的消息复制给同一个 `brim hook acp` 进程。通过标准输入按原顺序写入，每行一条 UTF-8 编码的 JSON-RPC 消息。BrimDeck 根据请求编号匹配会话创建和任务结束的回复。审批只在岛上提醒，仍由原工具处理。仅需上报会话状态时，也可以使用下文的 `brim agent report`。
- **Grok Build** 的桌面版与 CLI 共用一个开关。先开启桌面版、后安装 CLI 时，在这一行选择“更新 Hooks”。在交互式 CLI 中，只有项目文件夹受信任后，钩子才会运行。设置了 `GROK_HOME` 时，CLI 的钩子位于该目录下的 `hooks\brimdeck.json`。Grok Build 也会读取 Claude Code 的钩子，BrimDeck 会忽略这部分重复上报。
- **CodeAgent、Qoder、Qoder CN** 的钩子格式与 Claude Code 相同，BrimDeck 按 Claude Code 的格式安装和回复。Qoder 与 Qoder CN 的命令行在提问时，自己的提问框与岛上同时有效；桌面版与 CodeAgent 在岛上等待期间不显示提问框。开启 Qoder 或 Qoder CN 时，BrimDeck 还会为当前用户设置环境变量 `QODER_EXPOSE_TOKEN_USAGE=1`（Qoder CN 为 `QODERCN_EXPOSE_TOKEN_USAGE=1`），也就是 设置 › 配额与统计 中的“CLI 与桌面版 Token”开关，让命令行和桌面版记录 Token 数，用于会话的输出速度和 Token 统计；关闭时不改动这个开关。开启时已经在运行的 Qoder 命令行和桌面版需要重新打开才开始记录，命令行要在新打开的终端中启动。
- **Qoder IDE、Qoder CN IDE** 与桌面版读取同一个设置文件，但钩子行为不同：IDE 先等待钩子返回，再显示自己的审批卡片和提问，所以审批默认只在岛上提醒，打开“在岛上审批（Qoder IDE）”后在岛上审批；提问时岛上只提醒，在 IDE 中回答。IDE 每轮结束都会结束会话，岛上的会话保留为空闲。
- **WorkBuddy、WorkBuddy AI** 的钩子不能添加“总是允许”规则，也不能回答提问（提问的钩子在你回答之后才运行），所以岛上只有“允许”“拒绝”，提问仍在应用中回答。两者默认直接运行命令、不请求审批，这时岛上不会出现审批；沙箱规则要求的确认（例如“写入文件命中询问规则，需要确认”）不经过钩子，也只在应用中出现。WorkBuddy AI 提问时岛上显示一条提醒，在 WorkBuddy AI 中回答后自动收起。
- **OpenCode** 没有命令钩子。BrimDeck 在它的插件目录中写入插件 `brimdeck.js`，OpenCode 启动时自动加载；卸载时删除这个文件。安装后需要重新启动 OpenCode。OpenCode 自己的确认框与岛上的按钮同时有效，先回答的一方生效；在 OpenCode 中先回答后，岛上的通知随之关闭。同一个文件适用于 OpenCode 2.x 与 1.18.29 及以上的 1.x。OpenCode 桌面版是否加载这个插件尚未验证。OpenCode 2.x 的插件不能回答提问：提问时岛上显示一条提醒，在 OpenCode 中回答后提醒自动收起。
- **MiMo Code** 基于 OpenCode 1.x，用同样的插件接入。Xiaomi MiMo 桌面版每次启动都会清空自己的插件目录，不加载用户插件；桌面版在表格中单独列为“小米 MiMo”，通过本机记录接入。
- **Command Code** 的命令钩子没有审批事件，BrimDeck 改为写入插件（mod）`brimdeck.ts`，CLI 与桌面版在新的会话中自动加载；卸载时删除这个文件。Command Code 先等待插件、再显示自己的确认框，所以审批与提问默认只在岛上提醒；打开开关后先在岛上等待，交回后由 Command Code 照常询问。Command Code 出于安全强制询问的操作不接受插件的“允许”，始终在 Command Code 中确认。
- **DeepSeek Harness** 没有命令钩子。BrimDeck 写入插件 `brimdeck.mjs`，并在同目录的 `cordis.patch.yml`（DeepSeek Harness 的个人启动配置，桌面版、Web 与 Headless 都读取）末尾加入加载这个插件的一行；卸载时删除这一行和插件文件。安装后需要重新启动 DeepSeek Harness。DeepSeek Harness 先等待插件、再显示自己的审批卡片和提问卡片，所以审批与提问默认只在岛上提醒；打开开关后先在岛上等待，交回后由 DeepSeek Harness 照常询问。用于审阅计划或授权的提问不经过岛上，直接在 DeepSeek Harness 中回答。子代理不单独显示，它的工作算在发起它的会话上；DeepSeek Harness 不允许子代理申请审批或提问，这类申请会被直接拒绝，岛上和 DeepSeek Harness 中都不会出现。
- **Kimi Code** 的钩子写在 `config.toml` 末尾的 `[[hooks]]` 表中，安装后需要重新启动 Kimi Code。它的钩子不能作出决定：需要审批或提问时，岛上显示一条留在岛上的提醒，在 Kimi Code 中处理后提醒自动收起。
- **TRAE、TRAE CN** 各有自己的 `hooks.json`，分别安装。安装后，还需要在 TRAE 的“设置 › Hooks”中打开“已配置的 Hooks”，并把“Hooks 命令运行方式”从默认的“沙箱运行”改为“本地自动运行”：在沙箱中钩子不会运行，也没有任何提示。它的钩子不能回答 TRAE 自己的确认框：TRAE 等待审批或回答时，岛上显示一条留在岛上的提醒，在 TRAE 中处理后提醒自动收起。在 TRAE 中中断时没有任何钩子事件，会话会一直显示为运行中，30 分钟没有消息后移除。
- **ZCode** 的配置文件钩子默认关闭。安装时 BrimDeck 在该文件的 `hooks` 中打开 `enabled`，卸载时只在其中没有其他钩子时一并移除。安装只作用于 ZCode 自带的代理；在 ZCode 中选用的 Claude Code、Codex 等内置代理使用各自的配置，不受影响。
- Codex、Antigravity、Grok Build、GitHub Copilot、Windsurf、Gemini CLI、Augment Code 与 Kiro 没有可由钩子回答的提问，它们的提问仍在工具中回答。
- Antigravity、Kimi Code 通过命令行运行钩子。BrimDeck 的安装路径带空格时，写入的是它的短路径（例如 `C:\PROGRA~1\BrimDeck\brim.exe`），这些工具才能正确运行。Codex 通过 PowerShell 运行钩子，路径带空格时写成 `& 'C:\Program Files\BrimDeck\brim.exe' hook codex`。

以下工具暂不支持，查找时不会列出：

| 工具 | 原因 |
|---|---|
| QwenWork 国际版 | 只在部分对话引擎下运行用户钩子，且钩子不能回答审批 |

## 审批与提问

工具请求审批或提问时，岛上出现一条留在岛上的通知；收起栏中该会话显示为“待批准”或“待回答”。之后在哪里回答，取决于工具在钩子等待期间是否显示自己的确认框。

### 工具与岛上同时可答

适用于 Claude Code、CodeAgent、Qoder 与 Qoder CN 的桌面版和命令行、ZCode、OpenCode、MiMo Code 的审批，以及 Claude Code、Qoder 命令行、Qoder CN 命令行、MiMo Code 的提问。工具自己的确认框照常显示，岛上也可以回答，先回答的一方生效：

1. 岛上的通知直接带按钮：审批显示“允许”“拒绝”；只有一个问题、只能选一项且选项不超过 3 个的提问，每个选项各显示一个按钮，点一下即作为回答提交；其他提问（多个问题、可多选、选项更多或文字放不下）显示“去回答”，点它打开通知页回答。不论展开方式如何设置，岛上都显示这些按钮；悬停展开时，鼠标停在通知上至少 0.5 秒才展开，留出点按钮的时间。
2. 需要其他选择时，悬停或单击岛，展开到通知页。审批显示要运行的命令或要修改的文件，以及“允许”“拒绝”按钮。工具在审批时提供了其他允许方式的，岛上为每一种各显示一个按钮，并写明范围，例如“总是允许 echo OK *（本项目）”“允许访问 D:\Projects（本会话）”，点哪个就只应用哪一个。目前 Claude Code、CodeAgent、Qoder 与 Qoder CN 的桌面版和命令行、OpenCode、MiMo Code 会提供这些方式；Claude Code 处于默认模式或自动接受编辑模式时，还可以选“允许并切换到自动模式（本会话）”；ZCode 可以选“总是允许 <命令>（本项目）”。ZCode 的“允许，并切换为”等选项钩子不能选择，需要时在 ZCode 自己的确认框中选择。提问显示每个问题和选项，下方的输入框可以输入自己的回答。
3. 在岛上回答后，工具立即继续运行。
4. 在工具中先回答后，岛上的通知自动收起。多数工具在该操作运行结束、你发出新的指令或本轮结束时收起；Claude Code、CodeAgent、Qoder 在工具中拒绝或中断时，BrimDeck 从会话记录文件得知，几秒内收起。

### 等待期间工具不显示确认框

适用于 Codex、Grok Build、GitHub Copilot、Windsurf、Gemini CLI、Augment Code、Kiro、WorkBuddy、WorkBuddy AI、Qoder IDE、Qoder CN IDE 的审批，Command Code、DeepSeek Harness 的审批与提问，CodeAgent、Qoder 桌面版、Qoder CN 桌面版、ZCode 的提问。这些工具先等待钩子返回，再显示自己的确认框或提问框（或按钩子退出码决定放行/拒绝）。

- 默认：岛上只提醒，不带按钮和选项；工具照常显示自己的确认框，在工具中处理后提醒自动收起。
- 在 设置 › 通知 › Agent 的表格中，把该工具的“审批”或“提问”一项从“仅提醒”改为“仅在岛上审批”或“仅在岛上回答”后：改为在岛上回答，期间工具不显示自己的确认框。以下情况交回工具，按工具原来的方式确认：
  - 30 分钟内没有处理。提示离开岛（闪动结束或常驻到达最长停留时间）不会交回：工具继续等待，收起栏显示“待批准”或“待回答”，展开后在通知页中处理。
  - 这个时刻在提示样式中设为“不提示”。此时工具直接显示自己的确认框。
  - 关闭这条通知，或点“在 <工具名> 中处理”“在 <工具名> 中回答”，例如“在 Codex 中处理”。Codex 的“允许类似命令”、Command Code 的“在此会话 / 此项目中允许”等选项钩子不能选择，需要时用这个按钮回到工具中选择。
  - BrimDeck 没有运行。此时钩子立即结束，工具不会等待。
  - **Windsurf、Augment Code、Kiro 例外**：三者采用退出码 `2` fail-closed 机制，不提供“在 <工具名> 中处理”交回按钮；关闭通知或等待超时会返回退出码 `2` 直接拒绝该操作，不会交回原生确认框。
  - **Gemini CLI 说明**：点击“通过钩子”仅向钩子返回 `{"decision":"allow"}`，若 Gemini CLI 自身策略仍要求确认（`ASK_USER`），终端仍会再次询问；点击“拒绝”会立即拦截。

WorkBuddy 与 WorkBuddy AI 的这一行为来自对程序代码的核对，尚未在真实会话中验证。

### 只提醒

Kimi Code、TRAE、TRAE CN 的审批与提问，以及 Antigravity、OpenCode 2.x、Codex（计划模式）、Qoder IDE、Qoder CN IDE、WorkBuddy AI 的提问，钩子不能作出决定或回答格式尚未确认：岛上显示一条留在岛上的提醒，在工具中处理后自动收起。

## 提示样式

设置 › 通知 › Agent 的“提示样式”决定各个时刻在岛上怎样提示。一个样式包含四个时刻：开始处理指令、本轮完成、等待审批、等待回答。“开始处理指令”在工具每收到一条新指令时提示，并显示这条指令；会话的第一条指令标为“会话开始”。每个时刻可以选择：

- 不提示：不在岛上提示。通知仍然保留在通知页。
- 仅显示文字：岛上显示几秒图标和文字，不闪动，不播放提示音；形态与停留时间同通知“通用”页中的轻提示。
- 通用样式 · 闪动、通用样式 · 常驻：使用 设置 › 通知 › 通用 中“闪动”或“常驻”的设置。
- 单独设置 · 闪动、单独设置 · 常驻：为这个时刻单独设置停留时间、效果、辉光颜色和提示音。

“默认”样式中，开始处理指令仅显示文字；本轮完成、等待审批、等待回答都单独设置为闪动 3 秒，形态为“液态”并开启辉光，与应用的通知区分开：本轮完成为绿色辉光与提示音“完成”，等待审批为琥珀色辉光与提示音“请求”，等待回答为蓝色辉光与提示音“提问”。每个工具使用一个样式，新开启的工具使用“默认”。需要让某个工具与其他工具不同时，点“新建样式”，再在“使用此样式的工具”右侧点“添加工具”选择这个工具；要让它改回“默认”，点它名称后的 ×。关闭或卸载的工具不在列表中显示，重新开启后仍使用原来的样式。删除一个样式后，使用它的工具改用“默认”。只有“默认”一个样式时，不显示样式的标签和工具列表。

每个时刻最右侧的播放按钮（发送示例）向岛上发送一条与该时刻相同的示例提示，用来查看效果。

页面右上角的“恢复默认”把“默认”样式换回上述设置，删除新建的样式，所有工具改用“默认”，“仅在岛上审批”“仅在岛上回答”改回“仅提醒”。已开启的工具保持开启。

## 收起栏

刘海和胶囊的“通知”部件默认也显示 Agent 的会话：每个活动会话一个圆形图标，用工具自己的程序图标（没有安装桌面版时显示首字母）；同一工具开了几个会话就叠几个，最多叠 5 个，最需要处理的会话排在最右。每个图标的外圈表示它自己的状态：蓝色转动为运行中；黄色外圈、图标轻晃并带“!”或“?”为等待批准或回答；绿色外圈带对勾为已完成。后面的文字说明状态：只有一个会话在运行时显示它已运行的时间，多个时显示数量。没有活动会话时不显示。单击打开通知页。

在 设置 › 收起外观 › 显示内容 中可以关闭“通知”，或拖动调整位置；在 设置 › 通知 › 提示方式 › 通知 中可以关闭“显示 Agent”，或打开“合并为一组”，让会话图标和未读通知的应用图标叠在同一组里。完成后的会话显示 10 分钟；30 分钟没有任何消息的运行中会话视为已结束。

## 连接其他工具

不在列表中的工具也可以接入。在设置页“其他工具”一节点“查看连接方法”，按工具的情况选择下面两种方式之一：填入工具的名称后，窗口给出可以直接复制的配置或命令，并在收到该工具的第一个会话后显示“已连接”。

### 钩子格式与 Claude Code 相同的工具

如果工具的钩子从标准输入接收 JSON，其中含有 `hook_event_name`、`session_id`，并使用 Claude Code 的事件名称（`SessionStart`、`UserPromptSubmit`、`PostToolUse`、`Stop`、`PermissionRequest`、`PreToolUse` 等），把下面的命令填为它的钩子命令：

```
"C:\Program Files\BrimDeck\brim.exe" hook claude --name "工具名称"
```

- `--name` 是在 BrimDeck 中显示的名称；`--id` 可另外指定标识，不填时由名称生成。
- `--icon` 可指定会话显示的图标，用法与下文 `brim agent report` 的 `--icon` 相同。
- 审批事件（`PermissionRequest`）和提问（`PreToolUse` 中的 `AskUserQuestion`）需要等待回答，钩子超时应设为 30 分钟以上；其他事件可以设为后台运行。
- 工具能否接受钩子返回的审批结果和回答，取决于工具本身。
- 输出速度：BrimDeck 不读取这类工具的会话记录（不知道记录在哪里、是什么格式）。工具的事件输入中带有 `turn_speed` 时显示速度，没有则不显示：

  ```json
  "turn_speed": { "output_tokens": 1840, "gen_ms": 19200, "responses": 3, "input_tokens": 12, "cache_write": 0, "cache_read": 88000 }
  ```

  各项含义与[报告输出速度](#报告输出速度)中同名的选项相同：`output_tokens` 与 `gen_ms` 必填，填这一轮到目前为止的累计值。速度随该事件的报告记到会话的最后一轮上；BrimDeck 不处理的事件中的速度不会被使用，建议放在 `PostToolUse` 与 `Stop` 中。

### 其他工具：在脚本中报告状态

在工具的钩子、插件或你自己的脚本中运行：

```
brim agent report --tool "工具名称" --session 会话ID --state working --project 项目名
```

`--state` 可取：

| 值 | 含义 |
|---|---|
| `started` | 会话开始 |
| `working` | 正在处理 |
| `approval` | 等待审批 |
| `question` | 等待回答 |
| `paused` | 已暂停 |
| `done` | 本轮完成 |
| `failed` | 执行失败 |
| `interrupted` | 已被中断 |
| `idle` | 空闲，等待下一条指令 |
| `disconnected` | 连接已断开 |
| `ended` | 会话结束，从收起栏移除 |

可选：`--title` 为当前任务，`--message` 为最后一条回复，`--icon` 为会话图标；扩展元数据支持 `--workspace`、`--host-app`、`--env`、`--remote-host`、`--tool-name`、`--parent-session`、`--model`、`--read-only`（详见 `brim --help`）。

`--icon` 填本机磁盘上图片文件的路径，支持 PNG、ICO、JPEG 和 BMP，文件不超过 2 MB，每边不超过 1024 像素。不接受网址和网络共享上的文件。BrimDeck 收到后会把图片缩小到每边最多 128 像素，另存一份副本，之后只使用这份副本：原文件被移动或删除，会话的图标不变。同一会话以后的报告不带 `--icon` 时沿用原来的图标；在同一路径换了图片后，下一次带 `--icon` 的报告会更新图标；填 `none` 则去掉会话的图标。会话没有图标时显示工具名称的首字母。

文件不存在或格式不支持时，命令会提示原因，状态仍然照常报告。

#### 报告输出速度

通知页显示的输出速度（tok/s）也可以由脚本报告：

```
brim agent report --tool "工具名称" --session 会话ID --turn 轮次ID --output-tokens 1840 --gen-ms 19200
```

- `--output-tokens` 为这一轮到目前为止的输出 Token 数，`--gen-ms` 为模型生成这些输出所用的毫秒数（从发出请求到回应完成，运行工具和等待用户的时间不计入）。两项必须同时给出。
- 每次都报告这一轮的累计值，不是新增的部分；重复发送或漏发一次都不会算错。
- 可选：`--responses` 为回应次数，`--input-tokens`、`--cache-write`、`--cache-read` 为输入、缓存写入与缓存读取的 Token 数。给出的数字显示在会话的用量中，没有给出的显示“—”。
- `--turn` 指定是哪一轮：开始新一轮的报告（带 `--state working` 和 `--title`）带上 `--turn` 时，这一轮就以它为编号；报告速度时不带 `--turn`，则记在会话的最后一轮上。
- 只报告速度时可以省略 `--state`，会话的状态不变；也可以和状态一起报告，例如 `--state done` 加上这一轮最终的速度。
- 会话或轮次不存在时，命令以退出码 2 结束并说明原因。
- BrimDeck 自己从会话记录读出的速度，不会覆盖脚本或钩子报告的速度。

需要在岛上审批时，用 `brim notify send` 发送带按钮并等待结果的通知，按输出的按钮键继续：

```
brim notify send "请求运行命令" -b "npm test" -s "工具名称" --action allow=允许 --action deny=拒绝 --timeout 5m
```

退出码为 0 时，标准输出是所选按钮的键；为 4（关闭）或 5（超时）时，交回工具原来的流程。完整的选项见 `brim --help`。
