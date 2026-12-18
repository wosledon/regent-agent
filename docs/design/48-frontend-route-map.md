# 48 前端页面与路由地图

- 版本：v0.1（待评审）
- 范围：Tenant Dashboard 与 Ops Console 的页面、路由、权限、布局和组件映射
- 关联设计：[35 租户仪表盘信息架构](./35-tenant-dashboard-information-architecture.md)、[41 内部通知中心](./41-internal-notification-center.md)、[前端技术文档](../Regent-Agent-前端技术文档.md)

## 1. 范围

- 两个应用使用独立路由、认证和部署。
- Tenant Dashboard 不包含运营页面。
- Ops Console 不包含租户公司日常页面。
- 路由守卫只改善体验，服务端 API 仍逐次鉴权。
- 两个应用等待服务端 Cookie 会话引导完成后放行；未认证深链接仅保留经校验的同源相对 path/query/hash 返回目标，401 和退出失败清除本地认证外壳与查询缓存。403 保留 PermissionDenied，网络/5xx 保留可重试错误；Ops `/status` 的公开访问不受匿名引导或全局 401 导航影响。
- 运营后台不进入租户导航。
- 开发期组件页 `/dev/components` 不进入生产导航；生产深链接显示仅开发可用提示。组件目录仅展示摘要，选中 Demo 单独挂载。
- 两个应用共享路由无关的 `WorkspaceShell`：桌面为 236px 深色持久导航，移动端为 288px 临时抽屉；导航数据、权限过滤和用户操作仍由各应用提供。顶栏命令面板支持 `Ctrl/Cmd + K`，只检索当前会话已授权的导航项。

## 2. Tenant Dashboard 站点地图

```mermaid
flowchart TB
    Login["登录 / OIDC / 找回"] --> Shell["AppShell"]
    Shell --> Home["总览"]
    Shell --> Projects["项目与交付"]
    Shell --> Organization["组织与员工"]
    Shell --> Messages["消息与协作"]
    Shell --> Models["模型与预算"]
    Shell --> Knowledge["知识与公司志"]
    Shell --> Governance["治理与升级"]
    Shell --> Settings["设置"]

    Projects --> ProjectList["项目列表"]
    Projects --> ProjectDetail["项目详情"]
    ProjectDetail --> Requirements["需求树"]
    ProjectDetail --> Tasks["任务 / 看板"]
    ProjectDetail --> Releases["发布门禁"]

    Organization --> EmployeeList["员工列表"]
    Organization --> EmployeeDetail["员工详情 / 工作时间线"]
    Organization --> Positions["岗位与组织树"]

    Governance --> ActionCenter["行动中心"]
    Governance --> Approvals["升级与审批"]
    Governance --> Incidents["安全事件"]
    Governance --> Audit["审计与合规"]
    Governance --> Reviews["人事事后审查"]

    Settings --> Profile["个人设置"]
    Settings --> Tenant["租户设置"]
    Settings --> Locale["语言与时区"]
    Settings --> Notifications["通知偏好"]
```

## 3. Tenant Dashboard 路由表

| 路由 | 页面 | 主要 Capability | 布局 | 核心组件 |
|---|---|---|---|---|
| `/login` | 登录 | 匿名 | AuthLayout | 认证方式表单、LocaleSwitch、恢复码/紧急凭据确认 |
| `/auth/callback` | OIDC 回调 | 匿名 | 最小布局 | 状态提示、错误恢复 |
| `/account/recovery` | 恢复码找回 | 匿名 | AuthLayout | 恢复码表单 |
| `/` | Boss 首屏 | `dashboard.read` | AppShell | 公司状态、决策队列、CommandCanvas 指挥图、ActivityChart、阶段分布与首屏卡片 |
| `/projects` | 项目列表 | `project.read` | ListLayout | ProjectListCard、FilterBar、DataTable、ProjectRoadmap |
| `/projects/:projectId` | 项目详情 | `project.read` | DetailLayout | ProjectDetailHeader、ProjectStageStepper |
| `/projects/:projectId/requirements` | 需求树 | `requirement.read` | DetailLayout | RequirementTree、EvidencePanel |
| `/projects/:projectId/tasks` | 任务看板 | `task.read` | DetailLayout | TaskBoard、FilterBar |
| `/projects/:projectId/releases` | 发布门禁 | `release.read` | DetailLayout | ReleaseChecklist、AuditTimeline |
| `/organization` | 组织与员工 | `organization.read` | ListLayout | OrganizationTree、EmployeeStateBadge |
| `/organization/collaboration` | 组织协作可视化 | `effective_access.can_read_collaboration` | WorkspaceLayout | OfficeView、OrgChartView、NetworkView、ActivityTimeline、CoordinationPanel、TracePanel |
| `/organization/employees/:employeeId` | 员工详情 | `employee.read` | DetailLayout | EmployeeWorkTimeline、WorkLedgerTable |
| `/organization/positions` | 岗位管理 | `position.read` | DetailLayout | 岗位树、能力矩阵 |
| `/messages` | Agent 消息只读列表 | `effective_access.can_read_chat` | SplitLayout | ConversationList、NotificationMenu、AgentActorBadge |
| `/messages?conversation=:conversationId` | 会话详情 | `effective_access.can_read_chat` | SplitLayout | 消息流、委派/交接面板 |
| `/workflows` | 工作流 | `workflows.read` | DetailLayout | WorkflowList、WorkflowRunPanel、WorkflowCanvas |
| `/models` | 模型池 | `models.read` | DetailLayout | ModelBindingCard、ProviderRegionSelect |
| `/budget` | 预算与成本 | `budget.read` | DetailLayout | BudgetCostCard、DonutChart、ComparisonBarChart |
| `/billing` | 套餐与计费 | Owner | DetailLayout | PlanQuotaTable、InvoiceTable、BillingLedgerTable |
| `/knowledge` | 知识与记忆 | `memory.read` | DetailLayout | 搜索结果、来源和权限 |
| `/journal` | 公司志 | `journal.read` | DetailLayout | AuditTimeline、RecentDecisionList |
| `/governance/action-center` | 行动中心 | `action_center.read` | ListLayout | ActionCenterList |
| `/governance/approvals` | 升级与审批 | `escalations.read` | DetailLayout | ApprovalPanel |
| `/governance/incidents` | 安全事件 | `incident.read` | DetailLayout | IncidentTimeline |
| `/governance/audit` | 审计与合规 | `audit.read` | DetailLayout | ComplianceStatusCard、AuditTimeline |
| `/governance/performance-reviews` | 人事事后审查 | `performance.review.read` | DetailLayout | 审查列表、证据面板 |
| `/settings/profile` | 个人设置 | `self.manage` | SettingsLayout | 表单、会话管理 |
| `/settings/tenant` | 租户设置 | `tenant.manage` | SettingsLayout | 租户信息、成员和所有权、OIDC 策略、紧急凭据、Owner 数据导出 |
| `/settings/locale` | 语言与时区 | `self.manage` | SettingsLayout | LocaleSelect、DateTimeField |
| `/settings/notifications` | 通知偏好 | `self.manage` | SettingsLayout | 通知级别和静默设置 |
| `/dev/components` | 组件展示页 | 开发环境 | GalleryLayout | ComponentGalleryPage |

## 4. Ops Console 站点地图

```mermaid
flowchart TB
    OpsLogin["Operator 本地演示登录"] --> OpsShell["Ops AppShell"]
    OpsShell --> Overview["运营总览"]
    OpsShell --> Tenants["租户账户"]
    OpsShell --> Support["支持授权"]
    OpsShell --> Backups["备份与恢复"]
    OpsShell --> Audit["运营审计"]
    OpsShell --> Platform["平台状态"]
    OpsShell --> Observability["可观测性"]
    PublicStatus["公开状态 /status"]
```

## 5. Ops Console 路由表

| 路由 | 页面 | 主要角色 | 布局 | 核心组件 |
|---|---|---|---|---|
| `/login` | Operator 登录 | 匿名 | AuthLayout | 本地/demo Operator 入口、LocaleSwitch、安全错误反馈 |
| `/status` | 公开平台状态 | 匿名 | PublicStatusLayout | 公开健康快照、LocaleSwitch、返回控制台链接 |
| `/` | 运营总览 | 全部当前读领域角色（Ops Viewer、SRE、OperationsAdmin、有效 BreakGlassOperator） | AppShell | 部署配置、真实组件健康拓扑与 5 个运营摘要区：整体状态、活跃告警、待审批、备份覆盖、租户 |
| `/platform` | 运营平台状态 | `platform.read` | AppShell | 健康刷新、组件状态与已发布事件管理 |
| `/platform#incidents` | 已发布事件锚点 | `platform.read` | AppShell | 定位到 `/platform` 的已发布事件卡片 |
| `/tenants` | 租户列表 | `tenants.read` | ListLayout | TenantAccountTable |
| `/tenants/:tenantId` | 租户详情 | `tenants.read` | DetailLayout | 账户元数据、状态/版本/原因、SupportGrant 历史与安全审计摘要；支持授权区域要求 `support.read`，缺少时显示本地化 PermissionDenied，不展示授权记录或空状态；配额展示延后 |
| `/support-grants` | 支持授权 | `support.read` | ListLayout | SupportGrantPanel |
| `/support` | 旧支持授权路由 | `support.read` | 安全替换 | 替换到 `/support-grants` 并保留 query/hash |
| `/backups` | 备份与恢复 | `backups.read` | DetailLayout | Profile 选择、覆盖证据、组件作业、恢复审批与演练 |
| `/backups?profileId=:profileId` | 备份 Profile 深链接 | `backups.read` | DetailLayout | 校验 URL Profile ID 与已认证部署后加载对应工作区 |
| `/audit` | 运营审计 | `audit.read`（SRE、OperationsAdmin、SecurityAuditor、有效 BreakGlassOperator） | ListLayout | OpsAuditTable |
| `/observability` | 可观测性 | `observability.read` | AppShell | 遥测、Elasticsearch、SLO、评估、告警与静默 |
| `/observability#alerts` | 活跃告警锚点 | `observability.read` | AppShell | 定位到 `/observability` 的活跃告警卡片 |
| `/observability#slos` | SLO 定义锚点 | `observability.read` | AppShell | 定位到 `/observability` 的 SLO 定义卡片 |

运营总览包含部署配置、组件健康拓扑和五个运营摘要区。拓扑使用完整状态快照中的组件、延迟与检查时间，支持键盘选择和详情查看；整体状态只将已确认的 `Degraded`/`Down` 组件计入异常数量，`Unknown` 组件以中性“状态未知”单独展示，不计入异常。待审批摘要缺失或无效时使用未知/default tone；只有校验后的正数显示警告、校验后的零显示成功。

备份页与总览共享同一 Profile 解析策略：`/backups?profileId=:profileId` 必须是非空且匹配可用 Profile 的 ID；存在多个 Profile 且 URL 未指定时要求显式选择，绝不静默使用第一个。已认证部署 ID 已知时，Profile 的 `deploymentId` 必须匹配，否则拒绝加载工作区并显示部署不匹配；总览仅在唯一 Profile 且部署匹配时保留其 `profileId` 下钻链接。

以下路由为暂缓项，不属于当前 Ops Console 实现：

- `/resources`：Runner/Gateway 资源池，暂缓。
- `/incidents`：独立事件与值班路由，暂缓；当前规范入口为 `/platform#incidents`。
- `/settings`：运营设置，暂缓。

`/ops/auth/me` 返回权威 `operator_id`、`roles`、`capabilities`、`can_write`、`can_read_audit` 和必填可空的 `emergency`。前端按 `Ordinal` 精确校验 canonical role 并重算角色/紧急上下文能力；导航和直接路由分别要求 `tenants.read`、`support.read`、`backups.read`、`platform.read`、`observability.read`、`audit.read`，页面动作要求对应写能力。Ops Viewer 可读取全部当前非审计领域但无写入口；TenantAdmin 仅租户读/写；SecurityAuditor 仅支持、平台、可观测性调查读和审计读；BillingAdmin 当前无业务数据路由；BreakGlassOperator 只有有效紧急会话才获得完整能力。前端禁用或隐藏入口只改善体验，不替代服务端授权。

`/support-grants` 是支持授权规范路由，旧 `/support` 仅保留安全替换跳转。`/tenants/:tenantId` 展示账户元数据、状态/版本/原因、支持授权生命周期和最近运营操作；最近审计只消费安全摘要，包含按已解析 `tenant_id` 归属的租户恢复审计，不展示原始 reason 或 Details，也不展示尚未实现的 Billing 或 quota 结论。租户列表的搜索、状态、排序、方向和页码写入 URL；状态变更对话框必须填写原因、展示目标与影响、携带稳定写意图和 `If-Match` 版本，错误时保持打开，仅在成功后关闭，并对 409/412 提供本地化恢复指引。租户与支持授权列表在移动端使用卡片和全宽 44px 操作；支持授权禁止大小写不敏感的自批准，Pending/Active 到期后按 Expired 展示且不计入活跃数。

`/audit` 消费 `GET /ops/audit` 的有界 keyset 分页，筛选、排序和游标写入 URL；详情使用 `GET /ops/audit/{id}`，只展示安全摘要、`reason_recorded`、`reason_sha256` 和封闭类型证据。前端不得请求、缓存或渲染原始 reason、Details、BeforeState、AfterState；备份目标只显示哈希，未知证据显示 Unknown。当前本地 JSON 存储不提供 WORM、哈希链、访问审计或完整导出，页面不得据此宣称这些能力。

两个登录页的 demo 入口都要求服务端显式 opt-in：Tenant 使用默认 `false` 的 `Identity:AllowDemoLogin`，Ops 使用默认 `false` 的 `Operations:AllowDemoLogin`，且必须同时处于 `Development`。CI e2e 只对临时 Development 进程启用，生产配置不启用。

## 6. 页面布局类型

| 布局 | 适用页面 | 结构 |
|---|---|---|
| `AuthLayout` | 登录、OIDC、找回 | 桌面品牌/营销侧栏 + 移动品牌 + 语言切换 + 表单 + 页脚 |
| `WorkspaceShell` | 大多数业务页面 | 桌面深色侧栏/移动抽屉 + 顶栏 + ContentContainer |
| `ListLayout` | 项目、员工、行动中心 | PageHeader + FilterBar + DataTable |
| `DetailLayout` | 项目、员工、审批 | PageHeader + 状态条 + DetailList/证据区 + 操作区 |
| `SplitLayout` | 消息、支持工单 | 响应式列表 → 详情 |
| `SettingsLayout` | 租户和个人设置 | 分区卡片 + 紧凑表单/表格 |
| `GalleryLayout` | 组件页 | 分类 + 搜索 + 摘要目录 + 选中 Demo |
| `WorkspaceLayout` | 组织协作可视化 | 视图切换 + 图/办公室/时间线 + 追溯面板 |

所有布局由 `UI.Shared` 的语义组件组成。业务页面不直接导入 MUI，不使用原生按钮/输入控件，也不通过 `sx` 覆盖布局；响应式方向、比例、宽度、间距、滚动和状态通过组件显式 Props 调整。`Grid` 使用 `minmax(0, 1fr)` 约束收缩，三列及以上指标在移动端使用双列，`DetailList` 使用自然内容高度，弹窗与分页操作共享 44px 移动触控基线。短表单与长表格并排时使用 `alignItems="start"`，不把短内容强制拉伸到相邻长内容的高度。可观测性、备份、支持授权和研究交付按任务组织工作区，默认只展示当前步骤；Ops 工作区通过 `workspace` 查询参数深链，`workspace=all` 提供完整审阅模式，长表单和列表在固定区域内滚动。

## 7. 路由与状态规则

- URL 保存可分享的筛选、分页、标签页和选中对象。
- 下钻保留来源筛选和返回位置。
- 页面刷新后恢复路由和 Query 状态。
- 无权限页面显示 PermissionDenied，不泄露资源细节；普通 Ops API 403 保持请求级错误并由受影响面板显示，只有 `/ops/auth/me` 引导 403 映射为全局 PermissionDenied。
- `/status` 不挂载 Operator 引导，不调用 `/ops/auth/me`，匿名访问与认证导航相互独立；公开状态壳提供 zh-CN/en-US 切换和返回控制台/登录链接。
- 私有 Ops Query Key 包含 `operator_id`，切换身份时清空旧缓存；状态、告警、租户、授权和备份列表使用有界前台轮询，不依赖 SignalR。
- 应用和路由渲染失败由本地化 ErrorBoundary 接管，只显示安全文案、重试和重新加载操作，不展示原始错误消息或堆栈。
- 会话过期返回登录并保存安全的目标路径。
- 两个登录页使用已保存展示偏好 → 浏览器语言 → `zh-CN` 的 locale 解析；切换语言持久化到 `regent.ui.locale` 并更新文档 lang，不改变认证或租户策略。
- 登录页只显示本地化的状态与安全错误；Tenant 已登录状态提供 Continue/Logout，Ops 已登录状态继续按校验后的返回目标重定向。
- 租户切换后清空旧租户 Query 缓存和 SignalR 订阅。
- SignalR 重连后重新拉取当前页面快照。
- 移动端优先支持首屏、告警确认和审批。

## 8. 导航与权限

- `/auth/me` 返回权威 `restricted`、`allowed_actions`、`capabilities` 和 `effective_access`，Tenant Dashboard 客户端从这些值派生可见导航，并使用 `effective_access.can_read_chat`、`effective_access.can_read_collaboration` 与 `effective_access.collaboration_scope`（`none|participant|observer`）。缺失或畸形限制字段必须 fail closed；非 Standard `session_kind` 即使标记为 unrestricted 也不能获得普通能力。
- `/messages` 与 `/organization/collaboration` 必须同时过滤导航并守卫直接路由；缺失或损坏 `effective_access` 时按 `none` 拒绝，显示本地化 PermissionDenied。
- `/employees` 仅用于可选名称增强：Owner/CoOwner 或具备 `employees.read` 的有效 Standard 会话才查询。消息/协作主数据不依赖该查询；评测和绩效页面仅禁用员工相关表单，主列表保持可读。
- `OwnerObserver` 只读展示 Company/Project/Topic 共享会话、图、trace 与消息，不显示私聊，也不显示发送、创建或成员管理指导；`EmployeeMember` 继续使用授权列表并保持成员范围。
- 页面查询和跨链接按有效访问开关禁用；消息页只能从当前授权会话列表派生选中项，未知 URL 会话 ID 不得触发消息请求。租户切换或重新登录时清除访问相关 Query 缓存并刷新 `/auth/me`。
- 前端只做展示过滤，不替代 API 鉴权。
- 租户导航最多两级，当前分组为 Overview、Delivery、Organization & People、Communication、Models & Knowledge、Governance & Compliance、Settings；消息分组仅在 `canReadChat` 时出现。
- Ops Console 使用独立导航树，当前分组为 Operate 与 Assure。
- 个人绩效、私人记忆和秘密不进入通用导航。

## 9. 页面验收

1. Tenant Dashboard 与 Ops Console 路由完全分离。
2. 所有关键页面有明确 Capability。
3. 所有列表页使用统一筛选和分页。
4. 所有详情页支持证据和审计下钻。
5. 员工详情包含工作时间线。
6. 项目详情包含需求、任务和发布门禁。
7. 行动中心和审批入口清晰。
8. 组件页只在开发环境启用。
9. 路由刷新、深链接和租户切换行为可测试。
