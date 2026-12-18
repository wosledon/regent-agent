# Regent-Agent 前端技术文档

- 版本：v0.1（待评审）
- 范围：React 19、TypeScript、MUI、应用设计、主题、组件封装、状态管理、SignalR、安全和测试
- 读者：前端研发、设计、QA、架构
- 关联文档：[后端技术文档](./Regent-Agent-后端技术文档.md)、[租户仪表盘信息架构](./design/35-tenant-dashboard-information-architecture.md)、[国际化与本地化](./design/37-internationalization-and-localization.md)、[内部通知中心](./design/41-internal-notification-center.md)、[前端页面与路由地图](./design/48-frontend-route-map.md)

> 当前 React workspace、UI.Shared、组件展示页、Tenant Dashboard 全部 32 个路由和 Ops Console 当前路由页面已完成 Regent Cockpit 视觉与交互重设计；自动化 axe WCAG 2.2 AA 与 best-practice 扫描已覆盖 Tenant、Ops 和匿名页面，真实 Provider 状态、生产发布和人工 WCAG 2.2 AA 审计仍在后续阶段。

### 当前本地实现

- Tenant Dashboard 已提供组织管理、项目交付闭环、管家问答与报告、安全治理、数据生命周期、模型池、成本调度、评测 QA、合规、通知、消息、工作流、记忆、绩效和设置页面。
- `/organization/collaboration` 提供办公室、组织图、协作网络和过程时间线四种可切换视图；员工、群聊和项目可下钻到工作、消息、回复、@、证据与审计哈希，并只读展示委派、交接、求助和打断状态及检查点包。当前数据库 Owner/CoOwner 无 employee identity 时以 `observer` 范围只读观察 Company/Project/Topic 共享内容；Direct/private 内容不进入页面。
- 消息页只读展示 Agent 群成员、创建信息、回复、@ 和证据引用；群聊创建、成员管理和消息发送由员工 Agent 通过 `/agent/v1` 完成，控制面不代行。消息选中项只能从当前授权会话列表派生，未知 URL 会话 ID 不触发消息请求。
- Ops Console 已提供六卡片运营总览、公开状态页、运营状态刷新、租户列表/详情与启停、支持访问审批/撤销、备份、审计和可观测性页面；租户状态写操作带必填原因和版本条件，支持授权展示完整生命周期并禁止自批准。备份页默认进入 Profile 工作区，恢复审批与组件作业通过标签切换，`workspace=all` 保留完整审阅模式；Profile 长表单使用有界区内滚动，保存、启停和恢复操作保持可见。支持授权在桌面分屏展示申请与历史，移动端拆分申请、历史和审批工作区，长列表使用区内滚动。状态页区分健康快照、最近真实检查与响应生成时间，匿名公开页保持脱敏只读；运营页支持事件发布预览、确认、证据绑定解决和时间线详情。可观测性默认进入活跃告警，SLO、遥测和历史通过标签切换，`workspace=all` 保留完整审阅模式；页面覆盖 Elasticsearch 集群健康、版本、数据流文档数、SLO 定义与显式评估、告警历史和静默生命周期，遥测 Profile 对具备写能力的 Operator 也只读展示，并明确提示修改外部配置后重启 Operations。
- 运营总览的六张卡片为部署配置、整体状态、活跃告警、待审批、备份覆盖和租户；只将已确认的 `Degraded`/`Down` 组件计入异常，`Unknown` 组件单独以中性未知文案展示。待审批摘要缺失或无效时使用未知/default tone，只有校验后的正数或零分别使用警告或成功。规范锚点为 `/platform#incidents`、`/observability#alerts` 和 `/observability#slos`。
- Tenant Dashboard 已提供招聘面试/申诉/公平审计、绩效动作/员工改进、Agent 运行时、任务治理、Prompt/Skill 和 Tool 披露页面。
- `UI.Shared` 已提供 `WorkspaceShell`、`CommandPalette`、`ContentContainer`、`PageHeader`、`SectionHeader`、`Stack`、`Grid`、`Surface`、`FormField`、`FormGroup`、`CheckboxField`、`Card`、`MetricCard`、`DetailList`、`DataTable`、`FilterBar`、`AppDialog`、`ConfirmDialog`、`DetailDrawer`、`AlertMessage`、`ScrollRegion`、`ProgressBar`、`CanvasSurface`、`DonutChart`、`ComparisonBarChart`、`ActivityChart`、`ProjectRoadmap`、`CommandCanvas` 以及按钮、文本、输入、选择、状态、头像、分段视图控制器、SVG 图 canvas 和时间线组件，并进入组件注册表；`AuthLayout` 与 `LocaleSwitch` 作为 Candidate 组件提供可交互默认 Demo。
- 两个应用使用同一套 Regent Cockpit 深色设计令牌和 `createAppTheme({ appKind })` 主题工厂，但创建独立 Theme 实例；桌面共享深色持久导航，移动端共享临时抽屉，业务权限和导航数据仍由各应用提供。顶栏提供 `Ctrl/Cmd + K` 命令面板，只搜索当前会话已授权的导航项。
- Tenant 首屏以状态轨、Agent 无限画布、决策队列、活动面积图和项目阶段流组成；画布支持节点拖动、空白区平移、指针中心缩放、类型筛选、关系高亮、缩略图和键盘节点检查。Ops 总览使用真实组件健康拓扑；可观测性长列表使用有界区内滚动，避免整页无限增长。
- 两个应用的 Funnel Display、Funnel Sans 与 DM Mono 字体及 OFL 许可证均自托管，运行时不请求 Google Fonts，符合同源 CSP 和离线部署要求。
- API 类型从 `contracts/openapi/controlplane.json` 生成；新增页面使用 TanStack Query 和共享加载、错误、空状态组件。
- Playwright 覆盖登录、项目、员工、工作流、消息、评测、合规、运营台、审批幂等，以及组织/交付/安全/生命周期/模型/成本页面；协作专项覆盖四种视图切换、员工下钻、Agent 建群/发消息、非成员拒绝和移动端无横向溢出。
- 知识页提供 claim 捕获、混合召回分数、冲突/待复核提示、投毒 Finding、隔离/申诉/解封、独立纠错和影响图操作。
- 交付页提供缺陷修复证据、复测轮次和两轮上限状态；研究阶段拆分研究发现、产品简报和证据记录子步骤，不再同时堆叠四张表单与记录表。验收、发布、回滚与复盘操作继续使用同一份权威交付状态。
- 工作流页提供个人捕获、提名、采纳/试点/拒绝和运行；绩效页提供改进审查及申诉维持/反转操作。
- 知识页增加候选发布复核队列和归档操作，个人记忆仅作者可见。
- Agent 治理页提供带审批记录的任务改派操作，以及 Prompt 类型、入职基线和公共资产发布。
- 组织页提供经 Boss 批准的再入职操作，并明确私有记忆不会自动恢复。
- 设置页持久化语言、IANA 时区和 ISO 币种，保存后同步切换界面语言。
- 组织页支持章程模板和候选人 JD；招聘页提供候选人状态、拒绝与重试操作。
- 知识页支持个人记忆向上提名和候选发布复核。
- 模型页支持从 models.dev 同步并搜索目录、接入任意 OpenAI-compatible/Anthropic-compatible 供应商（API 密钥只经 ControlPlane 写入 Gateway 密钥库，页面只显示不透明引用）、批量导入该供应商模型、手工添加、轮换和安全删除，并展示绑定恢复状态；Catalog、Providers、Employee bindings、Unavailable events 分区展示，供应商表可查看模型、断开接入并清理该供应商密钥与模型，绑定表从员工列表选择 Controller 等员工、要求模型已定价并支持移除绑定。新增模型使用独立表单状态，不再复用选中模型的草稿字段。
- 当前本地页面以容器运行并连接真实 Postgres、RustFS 和 Elasticsearch；真实模型 Provider、生产身份系统、完整升级/回滚和 24 小时 soak 仍未执行。

## 1. 范围与原则

- 前端使用 **React 19 + TypeScript + MUI（Material Design）**。
- 不使用 Blazor、Razor 或 C# 前端。
- 两个独立应用：
  - `Tenant Dashboard`：租户股东和管理者。
  - `Ops Console`：提供方运营人员。
- 实时通信使用 SignalR TypeScript 客户端。
- 两个应用不共享认证状态、租户上下文、权限或业务 API 客户端。
- 只共享 `UI.Shared` TypeScript 包中的主题、基础组件和工具类型。
- 服务端是权限、业务状态和新鲜度的权威源。

## 2. 技术栈

| 领域 | 技术 | 用途 |
|---|---|---|
| UI 框架 | React 19 | 组件、并发渲染和 Server/Client Component 之外的常规 SPA |
| 语言 | TypeScript strict | 类型安全和 API 契约 |
| 设计系统 | MUI（Material Design） | 组件、主题、图标和交互基线 |
| 样式 | MUI `ThemeProvider`、共享组件内部 `sx`、Emotion | 主题令牌和共享实现；业务页面使用语义属性 |
| 路由 | React Router | 页面、嵌套路由和权限守卫 |
| 服务端状态 | TanStack Query | 请求、缓存、失效、重试和分页 |
| 本地状态 | React State/Context | 仅主题、locale、弹层和短期 UI 状态 |
| 表单 | React Hook Form + Zod | 表单状态和运行时校验 |
| 表格逻辑 | TanStack Table | 排序、筛选、列和分页，MUI 负责呈现 |
| 图表 | UI.Shared 可访问 SVG 图表 | 预算分配、项目预算对比；不额外引入图表运行时 |
| 实时通信 | `@microsoft/signalr` | 增量推送、重连和快照补齐 |
| API 客户端 | OpenAPI 生成的 TypeScript Client | 类型安全的内部 API 调用 |
| 国际化 | i18next + react-i18next | zh-CN/en-US 资源和回退 |
| 构建 | Vite | 开发、构建和代码分割 |
| 包管理 | pnpm workspace | 两个应用和一个共享包 |
| 单元/组件测试 | Vitest + Testing Library | Hook、组件和交互测试 |
| 接口 Mock | MSW | 不依赖真实后端的 UI 测试 |
| E2E | Playwright（TypeScript） | 登录、仪表盘、审批和设置 |

依赖原则：

- React 固定 19 大版本，其他依赖在实现时锁定兼容版本。
- 不引入 Redux 作为默认全局状态库。
- 不直接调用数据库、Gateway 数据面或模型 Provider。
- 不使用浮动 CDN 脚本和未固定版本的 UI 依赖。

## 3. 应用结构

```text
frontend/
├─ apps/
│  ├─ tenant-dashboard/
│  └─ ops-console/
└─ packages/
   └─ ui-shared/
```

### 3.1 Tenant Dashboard

- 用户：Boss、Co-Owner、租户管理者。
- 内容：组织、项目、预算、模型、消息、知识、治理、合规和设置。
- 认证：租户 Cookie 会话、CSRF、OIDC 跳转。
- API：Tenant API。
- 实时：SignalR 租户作用域 Hub。

### 3.2 Ops Console

- 用户：Operator 会话的 canonical role claim 值为 `SRE`、`Ops Viewer`、`OperationsAdmin`、`TenantAdmin`、`SecurityAuditor`、`BillingAdmin`、`BreakGlassOperator`，必须按 `Ordinal` 精确匹配；完整角色与能力矩阵见 [07 运营平台](./design/07-operations-platform.md)。
- 内容：租户账户、支持授权、备份、运营审计、平台状态和可观测性；资源池、独立事件与值班、运营设置暂缓。导航、直接路由和页面动作使用服务端派生的领域能力：Ops Viewer 只读全部当前非审计领域，TenantAdmin 仅租户读/写，SecurityAuditor 只读支持/平台/可观测性调查和审计，BillingAdmin 当前无业务数据入口，BreakGlassOperator 仅有效紧急会话获得完整能力。
- 租户列表使用 URL 保存搜索、状态、排序、方向和分页；详情路由 `/tenants/:tenantId` 展示账户、授权历史与最近安全审计摘要，并按服务端解析的 `tenant_id` 包含租户恢复审计。支持授权规范路由为 `/support-grants`，旧 `/support` 安全替换跳转。
- 审计页消费 `GET /ops/audit` 的服务端过滤和有界 keyset 分页，筛选、排序与游标保存在 URL；详情使用 `GET /ops/audit/{id}`，只展示安全摘要、`reason_recorded`、`reason_sha256` 和封闭类型证据。前端不得请求或渲染原始 reason、Details、BeforeState、AfterState；备份目标只显示哈希，未知证据显示 Unknown。当前本地 JSON 存储不提供 WORM、哈希链、访问审计或完整导出，页面不得宣称这些能力。
- 租户状态变更和支持授权审批/撤销使用稳定写意图；错误时对话框保持打开，成功后关闭。409/412 使用本地化恢复文案，移动端列表使用卡片和全宽 44px 操作。
- 备份 Profile 保存发送完整配置、`expectedVersion`、变更原因和强 `If-Match`，dirty 状态可重置且只有共享校验通过才能保存；启停与运行作业均需确认。启用确认只说明配置将启用且组件任务可手动运行，不声称会恢复计划任务或恢复演练。总览与备份页共享 Profile 解析策略：`/backups?profileId=:profileId` 必须通过非空、长度和精确匹配校验；多个 Profile 未指定 ID 时要求显式选择，绝不回退到第一个；已认证部署 ID 已知时，`deploymentId` 不匹配会拒绝加载工作区并显示明确错误。总览只为唯一且部署匹配的 Profile 保留 `profileId` 下钻链接。
- 作业和恢复按所选 Profile 使用有界游标分页，后台失败保留缓存并显示 stale。失效游标先重置到第一页，只有第一页重新查询成功后才提示快照过期；第一页查询失败时显示真实错误并保留分页控件，选择新游标或 Profile 时清除提示。运行备份按返回的 `BackupJob[]` 逐组件判断，只有全部作业为 `Completed` 才显示成功；`Blocked`/`Failed` 显示未完成组件摘要。
- Full 恢复要求当前组件全覆盖，Tenant 恢复要求显式租户和匹配的 `Scope=Tenant` 证据；审批固定 `isolated-manifest`，禁止自批准并持久化结论与证据引用。请求绑定的备份 ID 不得重复，每个选中的 `Completed` 作业必须具有非空 `manifestRef` 和 `sha256`，否则审批证据不完整并 fail closed。
- 平台状态消费 `snapshot_at`、`last_refreshed_at`、`generated_at` 与可空 `checked_at`；健康新鲜度只取真实组件检查时间，响应生成时间不替代健康检查。`Operational` 为成功，`Degraded`/`Unknown` 为警告，`MajorOutage`/`Down` 为错误，过期或后台读取失败覆盖为警告。公开状态仅消费匿名脱敏 DTO，运营状态使用完整事件分页和详情；事件指标 tone 取完整状态快照中的活动事件，而不是当前游标页。
- 事件发布分离内部消息与公开影响，展示公开预览并在确认后使用稳定写意图；解决要求恢复结论和证据，SEV1/SEV2 还要求复盘跟进引用。确认、解决和详情时间线保留 Operator、请求 ID 与证据，错误时对话框不关闭。移动端事件和告警使用卡片及全宽 44px 操作。
- SLO 评估保留可空实际值、通过状态和错误预算；无样本显示未知而不是失败，并展示评估时间与告警同步状态。GET 评估只读，显式评估需确认和稳定幂等键。SLO 保存发送 `expectedVersion` 与强 `If-Match`，删除发送强 `If-Match`；412 后只更新编辑器基础版本并保留未保存草稿，不通过重挂载丢弃编辑内容。
- 告警展示活跃与已解决历史，详情包含租户、服务、指纹、Runbook、Trace、操作者和历史；解决发送 JSON `{ resolution }` 并保留原始影响消息。告警、SLO 定义、SLO 评估和静默使用有界游标分页与显式“加载更多”；服务端总数用于全局数量，缺少分类摘要时明确标注“已加载页”数量与 tone。静默使用专用对话框、明确原因和可选到期时间，同一指纹存在活动静默时禁止重复创建，撤销需确认。
- 状态、告警、评估、Profile、Elasticsearch 与静默使用有界前台轮询和焦点刷新；后台失败保留缓存并显示 stale，初始错误只替换对应区域。Profile 只展示缓存加载时间，不声称服务端修改时间；告警历史动作和子操作全部使用 `zh-CN`/`en-US` 领域资源，DataTable 的 aria 与 loading 文案由 Ops 调用点本地化，所有新增文案通过本地化审计。
- 认证：独立 Operator Cookie；本地 demo 不含 MFA，生产 SSO/MFA/step-up 仍后置。`/ops/auth/me` 的完整载荷必须通过角色、紧急上下文、能力集合和布尔标记一致性校验；普通请求 403 不清除全局缓存或触发登出。
- API：Ops API。
- 实时：SignalR 运营作用域 Hub。

### 3.3 UI.Shared

- MUI 主题和设计令牌。
- 基础布局、表单、反馈和数据展示组件。
- 通用 Hook 和纯函数。
- 不包含：
  - 登录状态。
  - 租户或 Operator 上下文。
  - 业务 API 客户端。
  - 权限判断。
  - 页面路由。

## 4. 应用架构

```mermaid
flowchart TB
    subgraph Apps["应用层"]
        TD["Tenant Dashboard<br/>React 19 SPA"]
        OC["Ops Console<br/>React 19 SPA"]
    end

    subgraph Features["功能模块"]
        Pages["Pages / Routes"]
        FeaturesNode["Features<br/>Dashboard / Projects / Governance / Ops"]
        Hooks["Feature Hooks"]
    end

    subgraph SharedUI["UI.Shared"]
        Theme["MUI Theme / Tokens"]
        Components["基础与领域组件"]
        Utils["格式化 / 校验 / 纯工具"]
    end

    subgraph Data["数据层"]
        Query["TanStack Query"]
        Api["OpenAPI TypeScript Client"]
        SignalR["SignalR Client"]
        I18n["i18next Resources"]
    end

    TD --> Pages
    OC --> Pages
    Pages --> FeaturesNode
    FeaturesNode --> Hooks
    Hooks --> Query
    Query --> Api
    SignalR -.->|事件触发失效 / 增量更新| Query
    Pages --> Theme
    FeaturesNode --> Components
    Pages --> I18n
    Components --> Utils
    TD -.-> Components
    OC -.-> Components
    TD -.-> Theme
    OC -.-> Theme
```

## 5. 视觉与交互设计

### 5.1 Regent Cockpit 视觉基线

- 使用 MUI 组件和交互作为实现基线，视觉语言是“深色运行观测台”，强调关系、趋势、状态和证据，不以卡片堆叠代替信息架构。
- 近黑绿色内容底、薄荷绿主操作、蓝色信息态、琥珀警告态与珊瑚错误态构成统一语言；Funnel Display 展示标题与 Funnel Sans 操作界面保持清晰层级，发丝级分隔线、克制的阴影和等宽数字排版保持治理工作台的证据感。
- 仪表盘使用 `GET /v1/dashboard/insights` 的真实只读投影构建公司指挥图：员工、项目和决策节点支持无限画布平移、节点独立拖动、指针中心缩放、类型筛选、关系高亮、缩略图、键盘选择与详情查看；14 天审计活动使用可交互面积图，项目阶段使用分布流。运营总览使用 `GET /ops/status` 的组件状态、延迟和检查时间构建可选择的健康拓扑。
- 预算页按原币种展示分配环图和项目对比条图；项目列表支持表格/路线图切换；工作流运行使用可缩放、可键盘选择的步骤画布；组织图画布支持拖动、滚轮缩放和适配。
- 信息层级优先暴露权威、新鲜度、责任人、证据和下一步动作；状态不能只依赖颜色，同时提供图标和文本。
- 页面不直接写散落的十六进制颜色和像素间距，统一读取 `designTokens` 或 MUI 主题语义令牌。
- 危险动作使用共享 `ConfirmDialog`，明确影响、范围和不可逆性，不靠悬停才能发现。

### 5.2 设计令牌

| 令牌 | 当前值/示例 | 用途 |
|---|---|---|
| `color.primary` | `#82E6B5` | 主按钮、选中态、链接 |
| `color.accent` | `#79BDEA` | Agent/编排强调，不用于普通次级按钮 |
| `color.success` | `#82E6B5` | OnTrack、通过、健康 |
| `color.warning` | `#E8BC74` | AtRisk、Stale、待处理 |
| `color.error` | `#F09388` | Blocked、Failed、违规 |
| `color.info` | `#79BDEA` | 提示、只读状态 |
| `color.background` | `#0A0F0D` | AppShell 内容区 |
| `color.surface` | `#121A17` | 卡片、表格、Dialog、Menu |
| `color.navBackground` | `#080D0B` | 桌面导航和移动抽屉 |
| `text.primary/secondary` | `#EDF4F0` / `#A3B4AB` | 标题、正文、辅助说明 |
| `border.subtle/default` | `#223029` / `#35483E` | 分隔线与控件边界 |
| `font.display/sans` | Funnel Display；Funnel Sans，带系统回退 | 展示标题与操作界面 |
| `spacing` | 2/4/6/8/12/16/20/24/32/40/48/64 | 布局和组件间距 |
| `radius` | 3/6/10/16/999 | 状态、控件、卡片、对话框、胶囊 |
| `typography` | pageTitle clamp 32–44、sectionTitle 30、cardTitle 16、body 15/24 | 标题和数据层级 |
| `layout.sidebarWidth` | 236px | 桌面持久导航宽度 |
| `layout.contentMaxWidth` | 1500px | 默认内容最大宽度 |
| `motion` | 120/180/260ms | 悬停、进入、抽屉和对话框 |

### 5.3 页面布局

```text
WorkspaceShell（UI.Shared，路由无关）
├─ Desktop SideNavigation / Mobile Drawer
│  ├─ 品牌
│  ├─ 分组导航 + active indicator
│  └─ 用户与环境上下文
├─ Top Bar
│  ├─ 移动菜单
│  ├─ 租户或运营上下文
│  ├─ 连接/新鲜度状态
│  ├─ LocaleSwitch
│  └─ 用户操作
└─ ContentContainer
   ├─ PageHeader
   ├─ Page Content
   └─ Detail Drawer / Dialog
```

- Tenant Dashboard 导航最多两级。
- `WorkspaceShell` 持有唯一的 `ContentContainer`；页面内的 `ContentContainer` 作为嵌套容器不再重复添加左右留白和上下节奏，避免双重 gutter。
- 同一业务域拆成多个路由时，侧栏只保留一个入口，页内使用 `WorkspaceTabs` 切换，路由仍可直接深链：Organization（People / Charter & positions）、Performance（Overview / Actions & appeals）、Budget（Project budgets / Cost ledger & scheduling）、Approvals（Approvals / Action center / Notifications）、Security（Security / Security incidents）。
- Ops Console 使用独立导航，不进入租户导航。
- 表单输入统一使用 `FormField` + 外置标签；独立 `TextInput` 根据 `label` 或其可访问名称自动生成同样的外置标签，已有 `FormField` 时不会重复渲染。`Select` 不再使用 MUI 浮动标签，独立使用时也渲染与 `TextInput` 相同的外置标签、40px 控件高度、错误/提示位置和圆角。普通 Select 通过 `renderValue` 显示空字符串对应的选项文本，筛选场景默认最小宽度 160px；搜索型 Select 在未选择时显示标签提示。箭头、选中值、输入文本、输入图标和弹出选项统一使用深色主题前景/表面令牌，弹出项在粗指针移动设备上保持 44px 高。
- 详情页使用 DetailLayout + 标签页 + 右侧证据/审计面板。
- 高风险审批使用固定底部操作栏，明确显示 SLA 和影响。

### 5.4 Boss 首屏

顺序：

1. 公司状态。
2. 待我处理。
3. 项目健康。
4. 预算成本。
5. 组织产能。
6. 风险审计。
7. 最近决策。

规则：

- 每张卡片必须可下钻。
- 卡片独立加载，单卡片失败不阻塞整页。
- 显示数据时间、采集延迟和新鲜度。
- Stale/Unknown 不使用绿色健康状态。
- 不展示全部日常任务、消息、原始日志和无行动含义的图表。

### 5.5 响应式

- 移动端支持首屏、告警确认和升级审批；顶栏在窄屏隐藏次要上下文和连接文案，只保留菜单、品牌、语言和用户操作。
- 复杂组织、项目和数据表编辑以桌面为主。
- 断点使用 MUI 主题断点（`xs/sm/md/lg/xl`），不手写设备宽度判断。
- `lg` 以下将持久导航转为 280px 临时 Drawer，导航后自动关闭。
- 宽表格在容器内横向滚动，不压缩到不可读；页面本身不得出现横向溢出。
- 模型、设置、治理、组织、知识、预算调度和交付生命周期等多面板页面使用 `SegmentedControl` 工作区切换，只挂载当前工作区，避免把全部表单、表格和长列表堆成超长页面。
- 四列 `Grid` 在 `xs` 保持两列，在 `md` 恢复四列；两列和三列表单/卡片仍按单列堆叠，避免移动端控件过窄。
- 指标卡使用带色调的图标块和“标签—数值—提示”层级，避免图标与数值争夺注意力。
- 移动端触控目标至少 44×44 CSS px，关键操作不能仅悬停出现。

## 6. 主题、国际化与格式化

### 6.1 MUI 主题

- `ThemeProvider` 包裹每个应用，`CssBaseline` 统一基础样式。
- 两个应用共享 `designTokens` 和 `createAppTheme({ appKind })` 工厂，但各自创建独立 Theme 实例；Tenant 与 Ops 可在密度和组件覆盖上演进而不共享运行时状态。
- 当前默认使用深色主题；字体加载失败时回退系统无衬线栈，不阻塞应用启动。
- 展示标题使用 Funnel Display，操作界面使用 Funnel Sans，ID、哈希和版本使用 DM Mono/系统等宽字体；金额、数量和表格使用 tabular numerals。
- MUI 和 `sx` 只留在 `UI.Shared` 实现内部；业务页面和 feature 通过组件显式属性调整方向、间距、宽度、弹性和状态，不直接导入框架原语、不写原生表单控件或页面级 `sx`。ESLint 对业务源码强制执行该边界，测试夹具除外。

### 6.2 国际化

- 第一梯队支持 `zh-CN` 和 `en-US`。
- 登录页当前按“已保存的展示偏好 `regent.ui.locale` → 浏览器语言 → `zh-CN`”解析；租户语言策略仍由服务端权威决定，语言切换只改变展示，不修改租户、权限、认证或 API 数据。
- Tenant Dashboard 与 Ops Console 分别拥有 `auth.*` 资源；i18next 使用 `initialLocale()` 初始化，并通过 `languageChanged` 持久化偏好和更新 `document.documentElement.lang`。
- 所有登录页文案使用资源 key，不硬编码；服务端错误仅按稳定 HTTP status/code 映射为安全本地化提示，不渲染原始异常文本。
- 缺失翻译回退 `zh-CN`，不显示资源 key。
- 可见数量使用 i18next `one`/`other` 资源和共享 `localizedCount`：原始数字用于复数选择，`Intl` 格式化后的值用于展示；多数量句拆分为独立复数片段。
- 仪表盘卡片与行动项通过共享 `dashboardPresentation` 解析稳定 key、结构化金额/百分比/时间戳；公司名称、审批/项目标题和审计事件类型保持领域数据，未知 key 回退旧服务端文案。
- 安全、法务、审批和合规文案必须人工复核。
- 切换语言保留当前路由、筛选和返回位置。

### 6.3 时间、数字和币种

- API 时间为 RFC 3339 UTC。
- 展示使用 IANA 时区和 `Intl`/CLDR。
- 相对时间同时提供准确时间。
- 日期、数字、百分比和排序按 locale 格式化。
- 币种显式使用 ISO 4217，不能从语言推断。
- 金额使用最小货币单位整数，前端不做浮点运算。
- 不同币种分别展示，不自动换算或相加。

## 7. 路由、认证与权限

### 7.1 路由

- 使用 React Router 嵌套路由。
- 页面按功能模块懒加载。
- 路由守卫只负责体验，不替代服务端鉴权。
- 无权限页面显示 PermissionDenied，不泄露资源是否存在。
- 深链接恢复页面、筛选和返回位置。
- 开发期组件页使用 `/dev/components`，由 feature flag 控制，不进入生产导航；组件目录只显示摘要，选中项单独挂载 Demo，避免 Loading/Error 示例常驻影响页面就绪判断。

### 7.2 认证

- 租户和运营会话使用 HttpOnly、Secure、SameSite Cookie。
- 前端不把长期 Token 写入 localStorage。
- Tenant AuthProvider 以 `GET /auth/me`、Ops AuthProvider 以 `GET /ops/auth/me` 为认证事实源，显式维护 checking/authenticated/anonymous/permission-denied/error；仅 401 视为匿名，403 保留 PermissionDenied，网络/5xx 保留可重试错误且登录后的重新认证不得把非 401 失败报告为成功。Tenant 会话摘要必须映射类型化的 `restricted`、`allowedActions`、`effectiveAccess.canReadChat`、`effectiveAccess.canReadCollaboration` 和 `effectiveAccess.collaborationScope`（`none|participant|observer`）；缺失、类型错误或语义不一致时 fail closed 为全部拒绝。普通能力以服务端 `restricted` 为权威，同时非 Standard `sessionKind` 继续 fail closed；SSO 恢复还要求 Owner/CoOwner 和 Ordinal 精确匹配的 `sso.restore` allowlist 动作，不能仅凭 Emergency kind 推断。登录、租户切换和重新认证都会刷新 `/auth/me` 并清空 Query 缓存。完整刷新和新标签页都通过 Cookie 重新引导，sessionStorage 不作为认证依据。
- API Client 对 401 分发独立应用事件，AuthProvider 清除本地摘要与 QueryClient 缓存并跳转登录；Ops 公共 `/status` 豁免该导航。只有 `/ops/auth/me` 引导期间的 403 映射为全局 PermissionDenied；普通 Ops API 的 403 保持请求级 `ApiError`，由受影响面板显示安全错误，不清除 QueryClient 缓存、写能力外壳，也不派发全局权限失败事件。退出请求失败也在 finally 清理，避免残留已登录外壳和重定向循环。
- 路由守卫等待引导完成，并仅保留同源相对 path/query/hash 返回目标；只有精确根路径 `/` 被省略，`/?tab=overview#summary` 等安全根 query/hash 目标会保留。绝对地址、protocol-relative、反斜杠、控制字符、跨源和归一化登录路径回环目标均拒绝。
- Tenant AppShell 的打开导航、退出登录、顶栏面包屑和侧栏账户身份，以及两个应用路由守卫的会话检查标签均使用 `zh-CN`/`en-US` 资源；显示名称、角色值和 API 标识不翻译。
- `UI.Shared.createUuidV4()` 优先使用 `crypto.randomUUID`，否则用 `crypto.getRandomValues` 生成 RFC 4122 v4；没有 CSPRNG 时失败关闭，浏览器遥测不得因此抛异常。
- 生产构建登录页默认 Password，不提供 Local development；开发构建可显示开发登录入口，但服务端仍要求显式 opt-in。
- 两个登录页共用响应式 `AuthLayout`：桌面展示品牌/营销面板，移动端展示移动品牌、语言切换、表单和页脚；页面不在 `Paper` 内嵌套 `Card`，只使用共享组件。
- Tenant 登录页覆盖会话检查、提交、已登录 Continue/Logout、密码、注册和紧急访问状态；注册恢复码与轮换后的紧急凭据必须先确认展示，再允许继续。两个 demo 登录开关都默认 `false`：Tenant 需 `Development` 加 `Identity:AllowDemoLogin=true`，Ops 需 `Development` 加 `Operations:AllowDemoLogin=true`，否则返回 404。CI e2e 只对临时 Development 进程显式启用；本地 Compose override 只启用 Operations demo，生产配置不启用。Ops 登录页不宣称生产 MFA。
- OIDC 使用重定向流程，前端不接触 client secret。
- 设置页提供 required SSO、Provider 激活、组能力映射/刷新和紧急凭据生命周期；登录页的紧急入口只展示轮换凭据并进入 15 分钟受限恢复会话。
- 两个前端共享浏览器遥测 SDK，发送脱敏页面路径、Core Web Vitals、API 状态和匿名错误信号；生产摄入密钥只能由反向代理注入。初始刷新与重试定时器分离，`pagehide` 不得清除或提前触发 pending 批量的指数退避或 `Retry-After` 截止时间。
- Tenant Dashboard 新增 `/billing` 套餐/配额/发票/账本页面；设置页提供 Owner 数据导出、下载和校验，不展示凭据或 KeyVault 内容。
- CSRF Token 仅用于写请求，不进入日志。
- SignalR 连接复用同一 Cookie 认证，并使用独立 Hub 权限校验；首次连接失败按有界指数退避重试，恢复后失效查询快照。

### 7.3 权限呈现

- 服务端返回 Capability 和可见导航；Operations 的每个端点要求一个显式领域能力。前端只信任 `/ops/auth/me` 的完整 `capabilities`，并独立重算角色/紧急上下文映射；`can_write` 与 `can_read_audit` 只作为兼容聚合标记。缺失、畸形、未知/重复能力或标记不一致时 fail closed。
- Tenant Dashboard 根据 `effective_access.can_read_chat` 隐藏 `/messages` 导航并守卫直接路由，根据 `effective_access.can_read_collaboration` 隐藏 `/organization/collaboration` 导航并守卫直接路由；拒绝状态使用 `zh-CN`/`en-US` 资源，不泄露资源细节。
- `CollaborationPage`、`CoordinationPanel`、`TracePanel` 和 `MessagesPage` 的查询与跨链接必须受有效访问开关控制；Trace 的消息查询和消息链接还要求 `canReadChat`。观察者空状态说明共享范围与私聊边界，不出现发送、创建或成员管理指导。
- `/employees` 是可选增强查询，只有有效 Standard 会话且角色为 Owner/CoOwner 或具备 `employees.read` 时才请求。消息和协作页不得等待或传播员工查询失败，名称不可用时回退稳定员工 ID；评测页保持 suites/runs/QA 可读，绩效动作页保持动作和改进列表可读，仅禁用依赖员工选择的表单并显示本地化权限反馈。
- 未知审批动作的 `approval.` 前缀匹配保持后端 `StartsWith("approval.", OrdinalIgnoreCase)` 语义，不 Trim 原始 capability：前导空白拒绝，尾随空白仍匹配。
- 前端根据 Capability 隐藏或禁用入口；Ops Viewer 的只读边界由服务端强制，前端禁用写操作只改善体验。
- 每次 API 调用仍由服务端重新鉴权。
- 菜单隐藏不是安全边界。
- 个人绩效、私人记忆和秘密不进入通用卡片。

## 8. 状态管理与数据流

### 8.1 服务端状态

- 使用 TanStack Query 管理 API 数据。
- Query Key 必须包含租户、资源类型、筛选和分页。
- 默认缓存只用于减少重复请求，不作为业务真相。
- 写操作使用 Mutation，并携带 `Idempotency-Key`。
- 需要版本条件的更新发送 `If-Match`。
- 401 跳转登录，403 显示权限不足，429 显示重试时间。
- 5xx 使用有界退避，不无限自动重试。

### 8.2 SignalR

- SignalR 只推送增量，Postgres 仍是权威源。
- 连接状态分为 `connected`、`reconnecting`、`disconnected`。
- 重连使用指数退避和最大间隔。
- 重连成功后按 `after_id` 或游标补齐增量。
- 事件只触发 Query 失效或精确增量更新，不直接修改权威状态。
- 高频事件节流和合并，避免界面抖动。
- Hub 方法不接收密钥、完整 Prompt 或未脱敏 PII。

### 8.3 本地状态

- React State 用于弹层、步骤、选中项和临时输入。
- Context 只用于主题、locale、会话摘要和通知偏好。
- 不在 Context 中缓存大型列表、账本或项目数据。
- URL 保存可分享的筛选、分页和当前标签页。

### 8.4 表单

- React Hook Form 管理表单状态。
- Zod 校验结构、枚举、金额和日期。
- 服务端错误映射到字段或表单级错误。
- 危险操作需要二次确认。
- SecretRefInput 只接收引用，不接收明文模型密钥。

### 8.5 页面状态

每个数据区域必须覆盖：

- Loading。
- Empty。
- Error。
- Stale。
- Unknown。
- PermissionDenied。
- Success/Undo（如适用）。

空状态必须解释下一步，不能显示误导性的“零风险”。

### 8.6 前端推进方式

采用“先骨架、再纵向闭环、后补组件”的方式：

1. 先实现主题、AppShell、路由、认证、API Client 和 SignalR。
2. 再实现通用 MUI 封装组件和 Boss 首屏。
3. 选择一条纵向链路：登录 → 首屏 → 项目详情 → 员工工作 → 审批。
4. 根据真实页面补齐领域组件、状态和交互。
5. 每完成一个页面，更新组件清单、Story/测试和文档。

不在实现前一次性锁死所有业务组件 Props；先定义职责和边界，页面落地时细化。

## 9. 封装组件清单

### 9.1 MUI 通用封装组件

| 组件 | MUI 基础 | 统一职责与关键属性 |
|---|---|---|
| `Button` | Button | `tone`、`variant`、`loading`、`disabled`、`startIcon` |
| `IconButton` | IconButton | `label`、`tone`、`selected`、`disabled` |
| `ButtonGroup` | ButtonGroup | 操作分组、尺寸和禁用状态 |
| `Icon` | SvgIcon | 统一尺寸、颜色、语义名称和无障碍标签 |
| `Card` | Card | `padding`、`elevation`、`header`、`actions` |
| `Text` | Typography | 单行/多行文本、标题层级、颜色、截断和换行 |
| `Input` | Input | 单行输入、前后缀、错误和禁用状态 |
| `TextField` | TextField | label、helper text、多行、必填和错误 |
| `SearchInput` | InputAdornment | 搜索、清空、防抖和提交 |
| `Select` | Select | options、value、onChange、loading、error |
| `MultiSelect` | Select | 多选、标签展示和清空 |
| `Autocomplete` | Autocomplete | 异步选项、搜索、加载和空状态 |
| `Checkbox` | Checkbox | 受控值、不确定态和错误 |
| `Radio` | RadioGroup | 单选项组、方向和禁用 |
| `Switch` | Switch | 布尔开关、label 和禁用 |
| `Slider` | Slider | 数值范围、步长、marks 和禁用 |
| `Tooltip` | Tooltip | 辅助说明、placement、延迟和键盘触发 |
| `Chip` | Chip | 状态、标签、删除和点击 |
| `Avatar` | Avatar | 用户/员工头像、文字回退和尺寸 |
| `Badge` | Badge | 未读数量、圆点和上限 |
| `Tabs` | Tabs | 标签页、路由同步和徽标 |
| `Accordion` | Accordion | 折叠分组、默认展开和禁用 |
| `Dialog` | Dialog | 通用模态框、焦点、Escape 和尺寸 |
| `Drawer` | Drawer | 左右侧栏、临时/持久和遮罩 |
| `Menu` | Menu | 操作菜单、键盘导航和禁用项 |
| `Popover` | Popover | 轻量浮层、锚点和定位 |
| `Breadcrumbs` | Breadcrumbs | 层级路径、返回和当前项 |
| `Divider` | Divider | 分组分隔、方向和间距 |
| `Link` | Link | 内部/外部链接和安全属性 |
| `LinearProgress` | LinearProgress | 顶部或卡片加载进度 |
| `CircularProgress` | CircularProgress | 局部加载和按钮进度 |
| `Skeleton` | Skeleton | 文本、矩形和圆形骨架 |
| `Pagination` | Pagination | 页码、每页数量和总数 |
| `List` | List | 通用列表、密度和分隔 |
| `ListItem` | ListItem | 主副文本、图标、操作和选中 |
| `FormControl` | FormControl | label、error、required 和布局 |
| `FormLabel` | FormLabel | 标签、必填和禁用 |
| `FormHelperText` | FormHelperText | 帮助和错误文案 |
| `Stack` | Stack | 间距、方向和换行 |
| `Grid` | Grid | 响应式列、断点和间距 |

通用组件规则：

- 页面和 feature 不得直接散写 MUI Button、Typography、TextField、Select、Tooltip、Card 等原语，必须使用统一封装。
- 相同呈现或交互第二次出现时必须抽取组件。
- 使用语义属性，如 `tone="danger"`，不在业务页面直接散落 MUI color。
- 所有异步组件统一 `loading`、`empty`、`error` 和 `disabled`。
- Tooltip 只放辅助说明，不隐藏关键操作或唯一状态。
- Input、Select 和表单组件必须支持 label、错误和键盘操作。
- Card、Dialog、Drawer 和 Popover 使用统一圆角、阴影和间距令牌。
- 通用组件不包含租户权限判断和业务 API 调用。

### 9.2 基础与布局组件

| 组件 | 封装内容 | 关键属性/行为 |
|---|---|---|
| `WorkspaceShell` | 路由无关的桌面侧栏、移动抽屉、顶栏和内容容器 | `brand`、`navigation`、`currentPath`、`onNavigate`、`user`、`headerActions`、`userActions` |
| `ContentContainer` | 页面最大宽度、响应式 gutter 和垂直节奏 | `maxWidth` |
| `PageHeader` | 页面唯一 h1、说明、eyebrow、meta 和操作 | `title`、`description`、`eyebrow`、`meta`、`actions` |
| `SectionHeader` | 分区标题、说明和行内操作 | `title`、`description`、`action` |
| `Card` | 统一表面、响应式标题/操作、状态 rail、页脚和语义标题级别 | `title`、`description`、`action`、`footer`、`tone`、`padding`、`headingLevel`、`fill`、`clipped` |
| `DetailList` | 只读键值详情；移动端纵向内容使用自然高度，桌面才应用列 basis | `items`、`columns`、`dense` |
| `Surface` | 无业务语义的分区表面、边界、背景和间距 | `padding`、`background`、`border`、`radius`、`interactive` |
| `ScrollRegion` | 长数据区的有界局部滚动 | `maxHeight`、`label` |
| `CanvasSurface` | 图形画布的图例、悬浮工具栏和检查器页脚 | `label`、`legend`、`toolbar`、`footer`、`height` |

### 9.3 数据展示组件

| 组件 | 封装内容 | 关键属性/行为 |
|---|---|---|
| `MetricCard` | 响应式指标字号、提示、语义 tone、图标和操作 | `label`、`value`、`hint`、`icon`、`tone`、`action` |
| `ProgressBar` | 可访问的归一化进度和语义状态色 | `label`、`value`、`maximum`、`tone` |
| `StatusChip` | 语义状态、图标和文本，默认 soft/outlined | `tone`、`soft`、`icon`、`label` |
| `FreshnessBadge` | Live/Fresh/Stale/Unknown，可注入本地化 label | `freshness`、`label` |
| `DataTable` | typed 表格、toolbar、density、loading/error/empty、sticky header | `rows`、`columns`、`getRowId`、`toolbar`、`density`、`loading`、`loadingLabel`、`error`、`ariaLabel` |
| `FilterBar` | 搜索、筛选、排序和重置的响应式容器 | `children`、`action` |
| `DetailList` | 只读字段和复杂状态值 | `items`、`columns`、`dense` |
| `AuditTimeline` | 审计事件、操作者和证据 | `events`、`emptyText` |
| `Timeline` | 通用时间线容器、顺序和密度 | `items`、`order`、`density` |
| `TimelineItem` | 时间、标题、描述、状态、操作者和证据 | `timestamp`、`status`、`evidenceRefs` |
| `TimelineGroup` | 按日期或阶段分组、折叠和空状态 | `label`、`items`、`collapsible` |
| `CostBreakdownChart` | 原币成本、项目和员工分布 | `currency`、`series` |
| `EmptyState` | 空状态和下一步动作 | `title`、`description`、`action` |
| `ErrorState` | 请求失败和重试 | `error`、`onRetry` |
| `SkeletonBlock` | 卡片、表格和详情骨架 | `variant`、`lines` |

### 9.4 表单与反馈组件

| 组件 | 封装内容 | 关键属性/行为 |
|---|---|---|
| `FormDialog` | MUI Dialog + 表单提交状态 | `open`、`title`、`onSubmit` |
| `AppDialog` | 通用模态框、焦点、Escape、响应式正文与全宽移动操作区 | `open`、`title`、`description`、`actions`、`loading`、`width` |
| `ConfirmDialog` | 基于 AppDialog 的危险动作确认、pending 防重复、关闭后重置输入确认 | `open`、`title`、`description`、`confirmLabel`、`cancelLabel`、`tone`、`loading`、`requireText` |
| `FormGroup` | 统一字段组间距与 fieldset 原子禁用 | `disabled` |
| `CheckboxField` | 共享复选框、可见标签、焦点和触控状态 | `label`、`checked`、`onChange`、`disabled` |
| `AlertMessage` / `InlineLoading` | 统一行内反馈、请求重试和紧凑加载状态 | `tone`、`action`、`compact` / `label` |
| `ApprovalPanel` | 审批选项、影响、SLA 和证据 | `approval`、`onDecision` |
| `SecretRefInput` | 只输入 `secret_ref` | `value`、`onChange` |
| `ProviderRegionSelect` | Provider/模型/区域选择 | `providers`、`allowedRegions` |
| `MoneyInput` | 最小货币单位金额输入 | `currency`、`value` |
| `DateTimeField` | UTC 值与 IANA 时区展示 | `value`、`timezone` |
| `LocaleSelect` | zh-CN/en-US 和租户默认 | `value`、`onChange` |
| `AlertBanner` | 全局或页面级提示 | `severity`、`message` |
| `SnackbarHost` | 成功、失败和撤销 | `notifications` |
| `ErrorBoundary` | React 渲染错误兜底 | `fallback`、`onReset` |
| `PermissionDenied` | 无权限和返回操作 | `resource` |

### 9.5 租户领域组件

| 组件 | 功能 |
|---|---|
| `CompanyStatusCard` | 当前目标、运行状态、里程碑和更新时间 |
| `PendingActionsCard` | 待我处理数量、严重度、SLA 和负责人 |
| `ProjectHealthCard` | 项目阶段、健康状态和下一里程碑 |
| `BudgetCostCard` | 已用、预算、燃烧速率、预测、Unallocated 和异常 |
| `OrganizationCapacityCard` | 在岗、可用、过载、异常和招聘中 |
| `RiskAuditCard` | 未关闭事件、审计、删除和许可异常 |
| `RecentDecisionList` | 决定、理由摘要、结果和证据 |
| `ActionCenterList` | 去重行动项、严重度、负责人和下一步 |
| `ProjectStageStepper` | 项目工作流阶段和门禁 |
| `OrganizationTree` | 动态岗位、员工和汇报关系 |
| `EmployeeStateBadge` | Active/Busy/Sleeping 等状态和原因 |
| `ModelBindingCard` | 模型、版本、推理强度、协议和状态 |
| `NotificationMenu` | 站内通知、已读、确认和归档 |
| `ButlerPanel` | 只读摘要、证据链接和不确定性提示 |
| `ComplianceStatusCard` | ComplianceProfile、必需控制和违规 |
| `JudgeAssignmentCard` | Judge 员工、模型独立性和校准状态 |

### 9.6 运营领域组件

| 组件 | 功能 |
|---|---|
| `TenantAccountTable` | 租户状态、配额和资源使用 |
| `RunnerPoolPanel` | Runner/Gateway 容量、版本和 drain |
| `IncidentTimeline` | SEV 事件、IC、处置和恢复 |
| `SupportGrantPanel` | 授权范围、有效期、审批和撤销 |
| `BackupStatusCard` | 组件开关、最近成功和有效 RPO/RTO |
| `OpsAuditTable` | 运营操作者、动作、目标和证据 |

### 9.7 项目与员工页面候选组件

以下组件先确定职责，具体 Props 在对应页面实现时冻结。

| 组件 | 功能与设计要点 |
|---|---|
| `ProjectListCard` | 项目名称、阶段、健康、负责人、下一里程碑和预算偏差 |
| `ProjectDetailHeader` | 项目目标、状态、负责人、截止时间、关键操作和返回 |
| `RequirementTree` | 需求层级、验收标准、任务覆盖和展开状态 |
| `TaskBoard` | 按状态或看板展示任务、WIP、优先级和认领人 |
| `TaskDetailDrawer` | 任务类型、能力、依赖、检查点、证据和成本 |
| `DependencyGraph` | 任务依赖、阻塞关系和关键路径 |
| `ReviewFindingsList` | 评审 findings、严重度、作者、状态和证据 |
| `DefectList` | 缺陷严重度、复测状态、责任人和关联需求 |
| `ReleaseChecklist` | 测试、安全、许可、权利、迁移和回滚门禁 |
| `EvidencePanel` | DoneEvidence、Artifact、测试、审计和来源 |
| `EmployeeWorkTimeline` | 按时间显示员工任务、阶段、检查点、成果、成本和异常 |
| `WorkLedgerTable` | 任务类型、权重、质量、能力匹配、成本和证据 |

`EmployeeWorkTimeline` 规则：

- 使用 `Timeline`、`TimelineItem` 和 `TimelineGroup` 组合。
- 支持按员工、项目、任务类型和时间范围筛选。
- 每个事件显示发生时间、任务、状态、动作和下一步。
- 成果和证据通过授权链接下钻，不在时间线内展示秘密。
- 成本使用原币，异常与正常事件使用不同状态标记。
- SignalR 增量更新不得重复插入同一事件。
- 时间线是展示投影，不替代任务、账本或审计权威记录。

### 9.8 组件展示页组件

| 组件 | 功能 |
|---|---|
| `ComponentGalleryPage` | 组件目录路由、分类、搜索和预览 |
| `ComponentCategoryNav` | 按 MUI、布局、数据、表单、租户、运营、项目分类 |
| `ComponentSearch` | 按名称、描述和标签搜索 |
| `ComponentCatalog` | 从注册表渲染组件摘要卡片和状态，不重复挂载所有 Demo |
| `ComponentDemo` | 挂载选中的真实组件并展示默认示例，宽内容在容器内横向滚动 |
| `ComponentStateMatrix` | 展示 loading、empty、error、disabled、Stale 等状态 |
| `ComponentPropsPlayground` | 仅调整安全的纯 UI 属性 |
| `ComponentStatusBadge` | Stable、Candidate、Deprecated 状态 |

## 10. 工程目录与代码组织

```text
frontend/apps/tenant-dashboard/src/
├─ app/                 # 应用启动、Provider、路由
├─ pages/               # 路由页面
├─ features/            # 业务功能模块
│  ├─ dashboard/
│  ├─ projects/
│  ├─ organization/
│  ├─ models-budget/
│  ├─ governance/
│  └─ settings/
├─ components/          # 应用私有组件
├─ hooks/               # 应用私有 Hook
├─ lib/
│  ├─ api-client/       # OpenAPI 生成客户端
│  ├─ signalr/          # Hub 连接和事件
│  ├─ i18n/             # 语言资源
│  └─ format/           # 日期、数字、币种
├─ theme/               # 应用主题扩展
└─ types/               # 应用类型

frontend/apps/ops-console/src/
└─ 与 Tenant Dashboard 相同分层，但功能域独立

frontend/packages/ui-shared/src/
├─ components/
├─ component-gallery/
│  ├─ component-registry.ts
│  ├─ demos/
│  └─ gallery/
├─ theme/
├─ tokens/
├─ hooks/
├─ utils/
└─ types/
```

规则：

- `features` 之间不直接引用对方内部组件。
- 跨功能复用组件提升到 `UI.Shared` 或应用级 `components`。
- API 类型由 OpenAPI 生成，不手写重复 DTO。
- 页面组件负责组合，不承载复杂业务算法。
- 组件文件保持单一职责，样式和测试就近放置。

## 11. 组件 API 规范

### 11.1 属性设计

- 所有公开组件使用 TypeScript `interface` 或 `type` 导出 Props。
- 属性名使用业务语义，不暴露 MUI 实现细节。
- 受控组件通过 `value + onChange` 工作。
- 非受控组件必须明确默认值和回调时机。
- 异步操作暴露 `loading`、`error` 和 `onRetry`。
- 列表组件使用稳定 `id`，不使用数组索引作为 Key。
- 组件不直接调用 API，由页面或 Feature Hook 注入数据。

### 11.2 示例

```tsx
interface MetricCardProps {
  title: string;
  value: string;
  unit?: string;
  delta?: number;
  freshness: 'live' | 'fresh' | 'stale' | 'unknown';
  dataAt: string;
  href?: string;
  loading?: boolean;
}
```

### 11.3 MUI 使用规范

- 组件内部使用 MUI 作为呈现基础。
- 主题通过 `useTheme` 或 `sx` 令牌取值。
- 不把 MUI 组件类型暴露为业务 Props。
- 允许通过 `slotProps` 或明确扩展点定制，不无限转发所有属性。
- 不用嵌套 `Box` 表达所有间距，优先使用 Stack/Grid。
- 图表、表格和复杂表单必须支持加载、空和错误状态。

### 11.4 可访问性基础

- 完整 WCAG 2.2 AA 支持按 Q-040 后置。
- 当前仍提供语义标签、表单 label、焦点状态和文本状态。
- 图标按钮必须有 `aria-label`。
- 对话框必须管理焦点和 Escape 关闭。
- 颜色不是唯一状态信号。
- 不宣称当前已满足 WCAG 合规。

## 12. 安全与隐私

- 前端不保存模型密钥、Provider Token 或恢复码。
- 模型配置只传 `secret_ref` 和元数据。
- 不在 URL、日志、分析事件或错误边界中传递秘密。
- 不把完整 Prompt、源码、原始日志或密封评测集放入前端状态。
- 外部链接使用 `rel="noopener noreferrer"`。
- 富文本必须净化，禁止直接注入 HTML。
- CSP、HTTPS、Secure Cookie 和 CSRF 由部署和后端共同保证。
- SignalR 事件仍按租户、成员和 Capability 过滤。
- 权限撤销后前端立即清理相关缓存并断开旧订阅。

## 13. 性能、测试与发布

### 13.1 性能

- 页面和重型图表按路由懒加载。
- 首屏使用服务端只读投影，不查询原始日志。
- 列表使用分页和虚拟化。
- SignalR 高频事件节流。
- 使用 React Profiler 定位无意义重渲染。
- 避免在 render 中创建大对象和函数。
- 首屏初始加载 P95 目标 ≤2 秒。
- 生产构建按路由拆包，静态资源启用 gzip 与 immutable 缓存；本地实测首屏 LCP 约 100–160ms，Tenant/Ops 登录页脚本传输约 78/118KB（gzip）。

### 13.2 测试

| 层 | 工具 | 重点 |
|---|---|---|
| 纯函数 | Vitest | 格式化、权限映射、状态展示 |
| 组件 | Testing Library | Props、交互、状态和错误 |
| Hook | Vitest + MSW | 缓存、失效、重试和 SignalR |
| API 契约 | OpenAPI 校验 | 请求/响应类型和错误模型 |
| 视觉回归 | Playwright 截图 | 首屏、卡片、对话框和表格 |
| E2E | Playwright | 登录、仪表盘、审批、设置 |
| 国际化 | Playwright + 伪本地化 | zh-CN/en-US、长文本和格式 |
| 权限 | 组件 + E2E | 隐藏入口、越权 API、缓存清理 |

### 13.3 发布

- pnpm lock file 固定依赖。
- Vite 构建生成静态资源。
- 两个前端独立构建和发布。
- Source Map 不公开发布，保留在受控诊断包。
- 构建时注入公开配置，秘密只在运行时由后端管理。
- CI 执行类型检查、单测、构建、Playwright 和秘密扫描。
- 不在 CI 发布镜像，自托管从 Tag 源码本地构建。

## 14. 组件与页面验收清单

- [ ] React 19 + TypeScript strict + MUI。
- [ ] 两个前端不共享会话、权限或业务 API 客户端。
- [ ] 导航最多两级，运营页面不进入租户导航。
- [ ] Boss 首屏包含七类卡片且均可下钻。
- [ ] Stale/Unknown 不显示为健康绿色。
- [ ] 卡片独立加载，单卡片失败不阻塞整页。
- [ ] SignalR 断线后可按游标恢复。
- [ ] 所有写操作有幂等键和明确反馈。
- [ ] 所有表单覆盖加载、错误和权限状态。
- [ ] zh-CN/en-US 关键流程完整。
- [ ] 时间、数字和币种按 locale 展示。
- [ ] 前端不接触模型密钥或秘密明文。
- [ ] 组件 Props 不暴露 MUI 实现细节。
- [ ] 单元、组件、契约和 Playwright 门禁可执行。
- [ ] `/dev/components` 组件页挂载全部注册组件，生产默认关闭。
- [ ] 完整无障碍支持保持后置，不做虚假合规声明。

## 15. 组件展示页

### 15.1 目标

- 在一个页面查看和试用所有已封装组件。
- 覆盖 MUI 通用组件、布局、数据展示、表单反馈、租户、运营、项目和员工组件。
- 作为开发、设计评审、QA 和视觉回归的统一入口。
- 不进入生产业务导航，不调用真实业务 API。

### 15.2 路由与访问

- 路由：`/dev/components`。
- 通过 `frontend.componentGallery` feature flag 启用。
- 开发和测试环境默认开启，生产默认关闭。
- 深链接：`/dev/components?component=Timeline`。
- 未启用时返回 404 或开发提示，不暴露内部组件目录。

### 15.3 组件注册表

每个组件必须注册：

```ts
interface ComponentRegistryEntry {
  id: string;
  name: string;
  category: ComponentCategory;
  description: string;
  tags: string[];
  status: 'stable' | 'candidate' | 'deprecated';
  demo: ComponentType;
  states?: ComponentDemoState[];
}
```

分类：

- `mui`：MUI 通用封装。
- `layout`：AppShell、PageHeader、DetailLayout 等。
- `data`：表格、卡片、图表、Timeline 等。
- `form-feedback`：表单、对话框、提示和错误状态。
- `tenant`：租户业务组件。
- `operations`：运营组件。
- `project-employee`：项目、员工和时间线组件。

当前认证相关注册项：

| ID | 状态 | Demo |
|---|---|---|
| `auth-layout` | Candidate | 可切换语言的分屏登录布局 |
| `locale-switch` | Candidate | zh-CN/en-US 受控语言切换 |

### 15.4 页面结构

```text
ComponentGalleryPage
├─ ComponentCategoryNav
├─ ComponentSearch
├─ ComponentCatalog
│  └─ ComponentCard
│     ├─ 组件名称 / 分类 / 状态
│     ├─ 默认预览
│     └─ 打开完整 Demo
└─ ComponentDetail
   ├─ ComponentDemo
   ├─ ComponentStateMatrix
   ├─ ComponentPropsPlayground
   └─ 属性、事件和使用说明
```

### 15.5 Demo 规则

- 每个组件至少有一个默认 Demo。
- 异步组件展示 loading、empty、error 和 disabled。
- 状态组件展示 Stale、Unknown、成功、警告和失败。
- 表单组件展示默认、错误、禁用和只读。
- 图表和 Timeline 使用固定的脱敏示例数据。
- 候选组件显示 `Candidate`，不冒充已完成。
- Props Playground 只能调整颜色、尺寸、状态、文本等纯 UI 属性。
- Playground 不能调用 API、读取密钥或修改真实业务数据。

### 15.6 搜索与深链接

- 支持按组件名、中文描述、分类和标签搜索。
- URL 保存分类、搜索词和当前组件。
- 刷新后恢复当前 Demo。
- 组件改名时保留稳定 `id` 和重定向。
- 废弃组件标记 `Deprecated` 并显示替代组件。

### 15.7 注册覆盖校验

- `UI.Shared` 导出的业务组件必须全部注册。
- CI 检查注册表与导出清单差异。
- 新组件未注册时构建或测试失败。
- 注册组件未实现 Demo 时测试失败。
- Demo 快照纳入 Playwright 视觉回归。
- 组件页自身组件也进入注册表。

### 15.8 性能

- 组件预览按需渲染，长目录虚拟化。
- 图表、大型表单和复杂 Timeline 懒加载。
- Props Playground 更新只影响当前 Demo。
- 不在组件页加载真实租户大数据。

### 15.9 验收场景

1. 所有已注册组件都能在组件页找到。
2. 每个组件都有默认 Demo 和必要状态矩阵。
3. 分类、搜索和深链接可用。
4. Candidate 和 Deprecated 状态清晰。
5. 组件页不调用真实业务 API。
6. 新组件未注册或未提供 Demo 时 CI 失败。
7. 组件页生产默认关闭。
8. 视觉回归覆盖关键组件和状态。
