# 47 OpenAPI 基线

- 版本：v0.5（备份共享恢复点、证据范围与恢复测量状态契约已修正）
- 范围：内部 HTTP API 的 OpenAPI、认证、幂等、分页、错误、版本、限流和代码生成
- 关联设计：[01 基础契约与状态模型](./01-contracts-and-state.md)、[42 内部 API 与扩展边界](./42-internal-api-and-extension-boundary.md)、[后端技术文档](../Regent-Agent-后端技术文档.md)、[前端技术文档](../Regent-Agent-前端技术文档.md)

## 1. 范围

- OpenAPI 只描述系统内部 HTTP API。
- 不提供公共 REST API、公共 OAuth Client 或公共兼容性承诺。
- Tenant API、Ops API、Gateway Admin API 和 Gateway 数据面使用独立文档或明确分离的 Path/Security Scheme。
- OpenAI 与 Anthropic 数据面保持各自原生协议，不合并为统一 DTO。
- SignalR Hub 方法不写入 OpenAPI，使用单独的 Hub 契约文档和 TypeScript 类型。

## 2. 规范版本

- 使用 OpenAPI 3.1。
- JSON over HTTPS。
- 基础路径 `/v1`。
- Schema 使用 JSON Schema 2020-12 能力。
- 时间使用 RFC 3339 UTC。
- ID 使用 UUID 字符串。
- 枚举使用稳定小写 `snake_case`。
- 金额使用最小货币单位整数，并显式携带 ISO 4217 币种。
- 示例数据必须脱敏，不包含真实租户、密钥、Prompt 或 PII。

## 3. 文档权威源

- ASP.NET Core 端点、路由和 Schema 是 HTTP 契约来源。
- 构建时生成 OpenAPI JSON/YAML。
- TypeScript API Client 从 OpenAPI 生成。
- `RegentAgent.Contracts` 继续保存内部事件、状态引用类型和跨服务消息，不维护重复 HTTP DTO。
- 前端不手写与服务端重复的请求/响应类型。
- OpenAPI 变更进入 PR diff 和契约测试。
- checked-in OpenAPI 与运行时文档都省略环境相关的 `servers`；调用方显式提供 base URL，契约测试拒绝服务器地址漂移。

## 4. 认证与授权

| 调用方 | 认证方式 | 说明 |
|---|---|---|
| 租户浏览器 | HttpOnly Cookie 会话 | CSRF、SameSite、租户上下文 |
| 运营浏览器 | Operator Cookie（生产目标含 MFA/step-up；本地 demo 不含） | 独立 audience |
| Runner/Gateway 服务 | Bearer service token | 独立 audience 和 scope |
| 员工任务 | Assignment token | 单租户、单员工、单任务 |
| 支持访问 | SupportGrant token | operator、tenant、scope、有效期 |
| OIDC 用户 | Authorization Code 跳转 | 前端不接触 client secret |

规则：

- 租户 Token 不能访问 Ops API。
- Operator Token 不能直接访问 Tenant API。
- 请求体中的 `tenant_id` 不作为身份依据。
- 每个 Operation 声明所需 scope 或 Capability。
- 404 与 403 的使用必须避免泄露不可见资源。

当前控制面命名策略与最小 Capability：

| 策略 | 要求 | 主要范围 |
|---|---|---|
| `TenantWriter` | 已认证 + `tenant.write`；Owner/CoOwner 保留特权 | 身份/所有权、组织招聘、模型运行时预算、Agent evolution、治理审批、合规生命周期、事件、工作流发布审查、绩效任务治理、审计、账单支付导出写操作 |
| `ChatRead` | 已认证 + 权威 viewer resolver；`OwnerObserver` 或具有 `chat.read` 的有效 `EmployeeMember` | 人类会话列表与消息读取；员工继续按会话成员过滤，观察者仅读取白名单共享会话 |
| `CollaborationRead` | 已认证 + 权威 viewer resolver；`OwnerObserver` 或具有 `collaboration.read` 的有效 `EmployeeMember` | 人类协作图、trace、请求列表与详情；观察者使用过滤后的共享图 |

Capability handler 从当前 `MembershipRecord` 解析租户/用户对应的角色与 capability，不信任 Cookie 中可能过期的 role/capability claims；缺少有效 `tenant_id`、`user_id` 或 membership 时 fail closed。聊天/协作 viewer resolver 还要求可选 `employee_id` 对应租户内未终止且具有有效任职周期的员工；只有当前数据库 `Owner`/`CoOwner` 且没有 employee identity 时才解析为 `OwnerObserver`。Password 与 Development 认证方式本身都不授予权限。授权中间件必须先于幂等中间件执行，普通已认证读取不因为 `TenantWriter` 被额外阻断。

`OwnerObserver` 的会话可见性要求租户相等，并且 `Kind` 与 `ScopeType` 同时属于 `Company`/`Project`/`Topic`；任一字段为 `Direct`、`Position`、`System`、未知、空或损坏值时拒绝。观察者读取不修改 `MemberEmployeeIds`，协作图/trace 必须过滤会话、消息、摘要、边、权重、活动、聊天审计和计数，聊天审计缺少可用 `conversation_id` 时拒绝。完整 `message.created` 只在会话组发送，租户失效载荷不得包含 `conversation_id` 或 `message_id`。

## 5. 通用请求头

| Header | 用途 |
|---|---|
| `Authorization` | 服务调用 Bearer Token |
| `Cookie` | 浏览器会话 |
| `X-Request-Id` | 请求关联；缺失时服务端生成 |
| `Idempotency-Key` | 创建和外部写操作幂等；Ops 状态变更请求必填，纯验证端点除外 |
| `If-Match` | 更新操作的 row_version/ETag |
| `Accept-Language` | UI 和错误文案 locale |
| `Content-Type` | JSON 请求类型 |
| `Origin` | 浏览器来源；ControlPlane 非安全方法只接受 `Frontend:Origins` 中的精确值；Operations 受保护端点只接受 `Operations:AllowedOrigins` 中的精确值，空 allowlist 的同源代理模式只接受 `Operations:PublicOrigin` 的精确值 |
| `Sec-Fetch-Site` | Fetch Metadata；ControlPlane 与 Operations 在非安全方法上拒绝 `cross-site` |
| `X-CSRF-Token` | 兼容保留头；ControlPlane 与 Operations 当前不执行 antiforgery token 校验，不构成 CSRF 防护 |
| `X-Regent-Metering-Token` | Gateway 用量投影服务凭据；生产 ControlPlane 必填 |
| `X-Regent-Telemetry-Key` | Operations 浏览器遥测摄入凭据；配置 `Telemetry:IngestToken` 时必填，与 Operator Cookie 独立 |

- 响应始终返回 `X-Request-Id`。
- 幂等键在同一租户或 Operator、同一操作和同一资源范围内唯一。
- 幂等终态记录默认保留 24 小时，长任务按任务保留策略延长；后续幂等写入会清理已过期的 Completed/Failed 记录。
- 相同幂等键不同请求哈希返回 `409 IDEMPOTENCY_CONFLICT`；同键同哈希仍在进行或结果未知时返回 `409 IDEMPOTENCY_IN_PROGRESS`，未知结果固定为 `retryable: false`。恢复审批是唯一可核对例外：服务端已持久化 `ApprovalAttempted` 时，同键同哈希重试进入核对流程，按唯一 attempt key 复用已上传报告并完成状态提交。
- 已完成请求重放原状态码、Content-Type 和响应体，并返回 `Idempotency-Replayed: true`；仅确定无副作用的 4xx 响应允许同键同哈希重试，5xx 响应和所有从下游逃逸的异常（包括取消）均保留为 Unknown，不能按异常类型推断无副作用。

## 6. 响应模型

### 6.1 单资源

- 直接返回资源 JSON，不额外包裹通用 `data` 层。
- 创建成功返回 `201` 和 `Location`。
- 无返回值的写操作返回 `204`。
- 需要异步处理的操作返回 `202` 和 Operation/Job 引用。

### 6.2 列表

```json
{
  "items": [],
  "next_cursor": "opaque-cursor",
  "snapshot_at": "2026-01-01T00:00:00Z"
}
```

- 使用 `limit + cursor`，禁止无限 offset。
- `next_cursor` 为不透明字符串。
- 游标绑定租户或 Operator、规范化筛选、排序、方向、数据快照、最后排序键和稳定 ID tie-breaker。
- 筛选、排序或方向变化后旧游标失效；快照成员关系避免并发插入/删除造成页漂移。
- 列表可返回 `matched_total` 和 `summary`；`matched_total` 服从筛选，`summary` 为同一快照内的全局汇总。

### 6.3 错误

```json
{
  "request_id": "uuid",
  "error": {
    "code": "BUDGET_HARD_LIMIT",
    "message": "human readable message",
    "retryable": false,
    "details": {"required": "8000", "available": "5600"}
  }
}
```

| HTTP | code 示例 | 含义 |
|---|---|---|
| 400 | `INVALID_ARGUMENT` | 参数格式错误 |
| 401 | `UNAUTHENTICATED` | 凭据缺失或无效 |
| 403 | `TENANT_MISMATCH` / `FORBIDDEN` | 租户或权限不匹配 |
| 404 | `NOT_FOUND` | 资源不存在或不可见 |
| 409 | `IDEMPOTENCY_CONFLICT` / `INVALID_STATE` / `INVALID_TRANSITION` / `SELF_APPROVAL_FORBIDDEN` / `GRANT_EXPIRED` / `UNSUPPORTED_SCOPE` / `TENANT_SCOPE_UNSUPPORTED` / `RESTORE_EVIDENCE_REQUIRED` / `RESTORE_NOT_CONFIGURED` / `RESTORE_EVIDENCE_STALE` / `RESTORE_COMPONENT_MISMATCH` / `UNSUPPORTED_VERIFICATION_MODE` / `CHECKSUM_MISMATCH` | 幂等、范围、证据或状态冲突 |
| 412 | `VERSION_CONFLICT` | row_version 过期 |
| 422 | `POLICY_DENIED` / `ENABLED_WITHOUT_COMPONENTS` / `PITR_WITHOUT_FULL` / `OFFSITE_WITHOUT_LOCAL_COMPONENT` / `OFFSITE_WITHOUT_TARGET` / `DRILLS_WITHOUT_COMPONENTS` / `INVALID_SCHEDULE` / `INVALID_RETENTION` / `COMPONENT_FLAG_MISMATCH` / `INVALID_PROFILE_ID` / `INVALID_DEPLOYMENT_ID` | 策略、备份 Profile 校验或恢复前 Profile 校验拒绝 |
| 429 | `RATE_LIMITED` / `BUDGET_HARD_LIMIT` | 限流或预算限制 |
| 503 | `DEPENDENCY_UNAVAILABLE` | 下游不可用 |

- 备份保存和恢复前 Profile 校验使用上述 `422` 稳定码；`POST /ops/backup-profile/validate` 对业务校验失败仍返回 `200` 和 `valid=false`。恢复范围、证据、校验和与状态冲突使用 `409` 稳定码，不改为 `422`。
- `details` 只包含授权且脱敏的诊断字段。
- 错误消息可本地化，`code` 保持稳定。
- 不返回堆栈、SQL、密钥或内部文件路径。

## 7. 版本与兼容

- `/v1` 是内部主版本边界。
- 新增可选字段向后兼容。
- `DashboardCard` 的可选 `titleKey`、`summaryKey`、`summaryValues`、`metricPresentation` 与 `ActionCenterItem.nextActionKey` 用于稳定本地化；旧文案字段保持必填并继续填充，消费者必须支持缺失或未知 key 的旧文案回退。
- `GET /v1/dashboard/insights` 要求 `dashboard.read`，返回项目阶段计数、决策来源计数、最近 14 天审计活动，以及员工/项目/决策指挥图节点和关系。所有查询按当前租户过滤；审计活动最多读取最近 1000 条审计记录后在内存中按 UTC 日期聚合，不返回原始审计载荷。节点坐标是确定性布局投影，不代表组织架构权威数据。
- 删除字段、改语义、收窄类型或改变状态机属于破坏性变更。
- 破坏性变更升级主版本或提供明确迁移期。
- 内部 API 不承诺公共 SemVer 和长期弃用周期。
- 事件使用独立 `schema_version`，消费者忽略未知字段并拒绝不支持的主版本。

## 8. 幂等、并发与长任务

- 所有创建类接口必须支持 `Idempotency-Key`。
- JSON 写请求在路由、模型绑定和幂等分流前拒绝畸形 JSON 和重复属性；属性名按 `OrdinalIgnoreCase` 比较，嵌套对象同样校验，返回 `400 INVALID_ARGUMENT`，避免幂等/授权解析与模型绑定使用不同值。备份端点的畸形请求体和畸形原始类型查询绑定（例如 `limit=abc`）同样返回带 `request_id` 的 `400 OpsErrorResponse`，不返回 `500`。
- 所有更新类接口必须支持 `If-Match` 或等价版本条件。
- 任务认领、预算预留、编制占用和审批执行使用原子条件更新。
- 长任务返回 `202` 和任务/作业 ID，客户端通过状态端点轮询或 SignalR 接收完成事件。
- 重试只适用于幂等安全操作。
- 非幂等外部动作在结果未知时进入核对，不盲目重放。

### 8.1 当前强制边界

- `/v1` 与 `/agent/v1` 的所有 POST/PUT/PATCH/DELETE 请求必须携带 `Idempotency-Key`；中间件在调用端点前写入 InProgress 记录，成功后保存状态码、Content-Type 和响应体。
- `/ops` 除 `GET/HEAD/OPTIONS`、`/ops/auth/me` 与纯验证端点 `POST /ops/backup-profile/validate` 外，所有状态变更请求必须携带 1～200 字符的 `Idempotency-Key`。授权先于幂等预留和重放；记录按 Operator、方法、路径、查询和键隔离，哈希覆盖 actor、方法、路径、查询、请求体、`If-Match`、`X-Resolution` 与相关语义头。路径在哈希前去除尾斜杠，并仅依据端点路由模板将大小写不敏感的字面段规范为模板大小写；租户 ID 等路由参数值按 Ordinal 保留原始大小写。请求体 `Content-Length` 超过 1 MiB 时提前拒绝；未知长度流最多读取 1 MiB + 1 字节以检测越界，不先完整复制。小响应安全缓冲并持久化，超大响应不缓存正文且不允许盲目重放。
- Ops OpenAPI 为所有状态变更操作声明必需 `Idempotency-Key`，为 `PUT /ops/tenants/{id}/status` 与 `PUT /ops/backup-profile` 声明必需强 `If-Match`；`POST /ops/observability/slos` 声明条件性强 `If-Match`（新建名称省略，更新已有名称必填），并返回 `412 VERSION_CONFLICT`。纯验证端点不声明幂等头。契约测试遍历运行时文档校验参数名、位置与适用条件。
- 授权先于幂等记录和重放。`POST /v1/approvals/{id}/decision` 由 `ApprovalService` 按当前稳定用户 ID 先执行自我批准检查，再按规范决策哈希处理服务层幂等重放；`POST /v1/agent-evolution/tools/disclose` 每次按当前 claims/role 计算，不使用跨 actor 的通用响应重放。两项豁免按规范化、大小写不敏感且允许尾斜杠的路径段识别。
- 相同租户、操作和幂等键只能重放字节一致的请求；请求哈希不同返回 `409 IDEMPOTENCY_CONFLICT`，原请求仍在进行或结果未知时返回 `409 IDEMPOTENCY_IN_PROGRESS`。InProgress 超过 15 分钟未更新时转为 Unknown，不自动回收或重放；Unknown 保留并由运维核对，同键重试稳定返回未知结果。恢复审批在已持久化 `ApprovalAttempted` 时按前述核对例外处理。
- PUT/PATCH/DELETE 必须携带 `If-Match`；请求体含 `version`/`rowVersion` 时必须精确匹配，无版本字段的动作型更新只能使用 `If-Match: *`，不匹配返回 `412 VERSION_CONFLICT`。
- 所有响应携带 `X-Request-Id`；错误体统一使用 `request_id` 与稳定 `error.code`。`/ops` 的 `401`/`403` 响应使用 JSON `OpsErrorResponse`（分别为 `UNAUTHENTICATED`/`FORBIDDEN`），包括匿名备份 Profile 请求；认证与授权语义不变，公开 `/public-status` 保持匿名。
- `POST /telemetry/browser` 对 Operator Cookie 保持匿名；配置 `Telemetry:IngestToken` 时另行要求有效的 `X-Regent-Telemetry-Key`，Operator Cookie 不能替代该代理传输凭据。该凭据是代理与 Operations 之间的共享秘密，不是公开调用方身份，也不得使浏览器样本获得权威性。中间件在 Content-Type、JSON 契约校验、模型绑定和请求体大小处理之前验证凭据，缺失或无效返回空体 `401`，未配置摄入 Token 时该头可选且被忽略。凭据有效时先执行 1 MiB 大小检查，再拒绝非 `application/json` 或 `application/*+json` 的 Content-Type 并返回空体 `415`；因此 `text/plain` 的畸形 JSON 返回 `415` 而不是 `400`。畸形 JSON、重复属性、非白名单指标或无效批量返回 `400`，超过 1 MiB 返回 `413`，超过 nginx 或后端限流返回 `429` 和 `Retry-After`，成功返回空体 `202`。
- 浏览器遥测的 1～50 个样本在规范化、指标白名单校验和服务端 `Untrusted=true` 标记后，先只读校验 SLO、Alert 与 Silence 存储，再持久化 `Pending` 批次意图（幂等键、载荷哈希、确定性样本 ID、原始 `ObservedAt`、样本载荷），并通过存储层单次原子替换提交；完整批次落盘并标记 `Committed` 后只记录终态完成时间，不执行 SLO 评估或告警同步。下游存储损坏或不可用时返回脱敏 `503 STORAGE_UNAVAILABLE`，不返回 `202`。可选 `Idempotency-Key` 为 1～200 字符，相同键与载荷使用确定性样本 ID；已完成键在 24 小时内重放且不重复写入或触发权威评估，不同或更短载荷返回 `409 IDEMPOTENCY_CONFLICT` 且不修改样本。重试或启动恢复按意图校验现有样本 ID、载荷哈希和原始 `ObservedAt`，不重复或覆盖已提交样本；恢复旧意图时也会把其样本升级为不可信，避免遗留 pending 数据进入 SLO。不可调和意图隔离后删除其拥有的预期样本，清理失败时由隔离记录持续排除，隔离持久化失败则保留 pending 意图并持续排除其唯一样本 ID。未完成批次在 `Committed` 或终态标记写入失败后同样不进入评估；每次成功摄入会触发有界恢复，无需重启或同键重试。提交结果未知时调用方仍应使用相同键与载荷重试。存储 I/O、文件权限或基础设施失败返回不含内部详情的 `503 STORAGE_UNAVAILABLE`，真实授权失败仍为 `403 FORBIDDEN`。已认证 `POST /ops/observability/samples` 继续通过 `RecordSampleAsync` 写入可信样本并触发原有 SLO 评估语义。
- 游标使用 HMAC 签名的不透明字符串，绑定 Operator、规范化筛选、排序、方向、快照、最后排序键和稳定 ID tie-breaker；跨 Operator、跨筛选、篡改或过期游标均拒绝。Incident、SLO、Alert、Silence、评估与审计列表均返回 `next_cursor`、`matched_total` 与 `truncated`，快照成员关系避免并发插入/删除造成页漂移；评估和审计快照同时固化每个成员的排序键，后续页面不按实时或重算值重新排序。
- Tenant Dashboard API Client 自动生成幂等键、请求 ID 和版本条件；Runner 完成任务使用稳定幂等键，支持安全重试。
- `/internal/metering/usage` 使用独立服务凭据，按 `usage_event_id` 业务幂等；成功返回 204，重复事件不重复写成本或项目支出。
- 紧急访问响应包含 `sessionKind=Emergency`；前端展示轮换凭据后仍通过 `/auth/me` 建立服务端认证状态。
- `GET /auth/me` 返回 Tenant 安全会话摘要，其中 `restricted` 与 `allowed_actions` 是服务端权威的会话限制范围：`restricted` 必须精确匹配 `TenantSessionAccessPolicy.IsRestricted(active)`，Standard 会话的非空 allowlist 同样受限；`allowed_actions` 为 Ordinal 解析并去重后的动作数组，非受限会话为空。前端缺失或畸形字段必须 fail closed，并仅以 `restricted` 作为限制状态权威，同时对非 Standard `session_kind` 继续拒绝普通能力。`effective_access.can_read_chat`、`effective_access.can_read_collaboration` 和 `effective_access.collaboration_scope`（`none|participant|observer`）由当前数据库 authority 计算，不返回 employee/user/session ID；`GET /ops/auth/me` 返回不含租户上下文的 Operator 安全摘要，包含 `email`、`display_name`、`role`、`auth_method`、`session_kind`、服务端派生 `capabilities`、`operator_id`、`roles`、`can_write`、`can_read_audit` 和可空 `emergency`。`operator_id` 来自已认证 `NameIdentifier`；角色、会话类型、认证方式和显示字段缺失/畸形或角色未知时返回 403。两者缺失会话时返回 401 而非重定向。每个 `/ops` 端点只要求一个显式领域能力策略，能力集合为 `ops.session.read`、`tenants.read/write`、`support.read/write`、`platform.read/write`、`observability.read/write`、`backups.read/write`、`restores.request`、`restores.approve`、`audit.read`；读权限不隐含写权限。
- Ops Console 必须校验完整 `/ops/auth/me` 载荷并独立重算角色/紧急上下文到能力的映射；畸形 200、未知或重复能力、能力与角色不一致以及布尔标记不一致映射为本地化 PermissionDenied。普通请求的 403 保持请求级错误，仅引导 403 映射为全局 PermissionDenied，不派发全局权限失败事件。导航、直接路由和页面动作只使用对应领域能力，`can_write` 仅作为兼容聚合标记。七个 canonical role 必须按 `Ordinal` 精确匹配，`sre`、`Sre`、`operationsadmin` 等变体返回 403/PermissionDenied，重复检测同样使用精确字符串语义；多角色能力为并集，未知、非 canonical、重复或畸形角色使整个会话 fail closed。`emergency` 是 `/ops/auth/me` 的必填可空契约成员，前端类型和运行时校验都要求该成员存在。BreakGlass 只有在服务端验证有效紧急 grant 后才临时获得全部已实现能力。
- ControlPlane 只配置 Tenant Dashboard origin，Operations 只配置 Ops Console origin；两者启动时都校验精确 HTTP(S) origin，拒绝通配符、路径、尾斜杠、userinfo、query、fragment、重复项和另一应用入口，Production 要求 HTTPS。两个 Cookie 在 Production 均使用 `Secure=Always`。
- ControlPlane 当前不执行 antiforgery token 校验。所有非安全方法在认证、会话活动更新、幂等记录、导出和其他端点副作用前校验浏览器来源：存在 `Origin` 时必须精确匹配 `Frontend:Origins`，`Sec-Fetch-Site: cross-site` 始终拒绝，返回 `403 ORIGIN_NOT_ALLOWED`。校验与方法绑定而不依赖路径匹配，因此覆盖 logout、export 的尾斜杠和编码变体；无 Origin 的非浏览器调用和允许的 `same-origin` 请求保持兼容，CORS 不替代该校验。
- Operations 当前不执行 antiforgery token 校验。受保护 Ops、logout 和 demo login 请求在端点、幂等、状态和审计副作用前拒绝未知 `Origin` 与 `Sec-Fetch-Site: cross-site`，返回 `403 ORIGIN_NOT_ALLOWED`；无 Origin 的非浏览器调用和 `same-origin` 请求保持兼容。OpenAPI 为这些端点声明 `Origin`、`Sec-Fetch-Site` 和 403 响应；匿名 `/public-status` 不返回凭据 CORS 头。
- Ops 写请求每次默认生成新的 `Idempotency-Key`，不按方法、路径或请求体跨动作复用；调用方可使用 `createWriteIntent` 为同一逻辑意图显式复用密钥重试。版本化写请求发送已加载版本为强 ETag `If-Match: "<positive integer>"`；Ops 租户状态更新不接受 `If-Match: *`。
- Ops 租户状态更新请求体为 `{ status, reason, version }`，`reason` 必填且最多 500 字符；`If-Match` 必须严格为带引号的正整数，缺失、weak、未加引号、前导零、零、负数或畸形值返回 `400 INVALID_ARGUMENT`。`If-Match` 与请求体版本都必须等于当前版本，原子递增后返回新账户；陈旧版本返回 `412 VERSION_CONFLICT`。支持授权使用 `SELF_APPROVAL_FORBIDDEN`、`GRANT_EXPIRED`、`INVALID_TRANSITION` 稳定错误码；批准时以审批引用为键原子写入 `SupportGrantDecision`，再幂等物化 grant 与审批投影。租户和支持授权列表返回 `{ items, next_cursor, snapshot_at, matched_total, summary }`，游标绑定 Operator、规范化筛选、排序、方向、快照、最后排序键和稳定 ID tie-breaker；`summary` 为忽略筛选和分页的全局计数。
- `GET /ops/audit` 的查询参数为 `operator`、`action`、`target`、`requestId`、`tenantId`、`from`、`to`、`sort`、`direction`、`limit`、`cursor`。`operator`/`action` 忽略大小写精确匹配，`target` 忽略大小写子串匹配，`requestId`/`tenantId` 精确匹配；`from` 包含、`to` 不包含且必须为 UTC。排序白名单为 `createdAt|operatorId|action|target|id`，默认 `createdAt desc`，`limit` 默认 50 且限制为 1～100。响应为 `{ items, next_cursor, snapshot_at, matched_total, truncated }`，摘要字段为 `id`、`operator_id`、`action`、`target`、`tenant_id?`、`created_at`、`request_id?`、`before_status?`、`after_status?`、`reason_recorded`。`GET /ops/audit/{id}` 返回 `schema_version=1`、`reason_recorded`、`reason_sha256?` 和 `tenant|grant|backup|incident|observability|mutation|unknown` 封闭类型证据；未知 ID 返回 404。原始 reason、Details、BeforeState、AfterState 不序列化，安全引用拒绝 userinfo/query/fragment/穿越/控制字符，备份目标只暴露哈希。当前本地 JSON 存储不提供 WORM、哈希链、访问审计或完整导出，Operations OpenAPI/client 制品暂不生成。
- Ops BackupProfile 更新请求为 `{ profile, expectedVersion, reason }`，`If-Match` 与 `expectedVersion` 必须精确匹配当前强版本，原子递增并审计前后配置；`PUT /ops/backups` 模糊开关已移除。启用 Profile 的 `retentionDays` 为 1～3650，开发环境播种的禁用 Profile 为 0；35 天只是推荐策略，不是运行时上限。`POST /ops/backup-profile/validate` 是无幂等副作用的纯验证端点，与保存共用验证器并在查询存储前校验 `id`、`deploymentId` 身份字段；OpenAPI 显式声明 `200 BackupProfileValidationResult` 以及 `400`/`401`/`403 OpsErrorResponse`，业务校验失败仍为 `200 valid=false`。`GET /ops/backups` 按 Profile `id` 的 Ordinal 顺序返回；备份/恢复作业列表使用 `profile_id + limit + cursor`，返回 `{ items, next_cursor, snapshot_at, matched_total, truncated }`，游标绑定 Operator 与 Profile。
- BackupJob 契约包含可空 `snapshotAt`、`evidenceScope` 与 `targetRef`。每个备份集只使用一个共享非空 `snapshotAt`，本地作业显式为 `evidenceScope=local`；启用 offsite 时追加 `evidenceScope=offsite` 的 Blocked 作业。覆盖响应包含 `evidenceScope`、`offsiteStatus`、`lastOffsiteVerifiedAt`；未知 Profile 返回 `not_configured` 且不创建数据。RPO 只使用完整本地备份集的共享恢复点，缺失或错配恢复点 fail closed。
- Ops 恢复请求区分 `Full` 与 `Tenant`；Full 不得携带租户，Tenant 必须携带已知租户且所有备份证据匹配租户范围。请求绑定 Profile 版本、Profile 组件和备份组件快照；审批在上传报告前重新校验版本、组件、范围、租户、本地证据范围、共享非空恢复点、备份集和 manifest 哈希，并拒绝 offsite-scoped 证据。审批必须包含 `resolution`、`evidenceRef` 与 `verificationMode=isolated-manifest`，先持久化 `ApprovalAttempted` 和唯一 attempt，再发布报告并提交 `Verified`；崩溃重试按 attempt key 核对已有对象，不重复副作用。`isolated-manifest` 的 `measurementStatus=not_measured`，`rpoActualMinutes`/`rtoActualMinutes` 为 `null`，不得计入服务 RTO；只有未来 `isolated-restore` 的实测证据才可产生 RTO。范围、证据、校验和与状态转换使用稳定错误码。
- Ops 状态契约区分 `snapshot_at`、`last_refreshed_at`、`generated_at`，`checked_at` 仅兼容别名；组件 `latencyMs` 与 `checkedAt` 在 OpenAPI 中为可空类型；`checkedAt` 为 `null` 或默认时间戳的检查不参与新鲜度统计或严重度聚合，任何缺少真实检查的组件都会阻止 `Operational`，并在没有更严重条件时使整体状态为 `Unknown`。认证 `GET /ops/status` 与 `POST /ops/status/refresh` 的 `PlatformStatusDto` 包含 `deployment_profile`，其字段为 `deployment_id`、`environment`、`build_version`、`operations_storage`、`read_at`；`operations_storage` 运行时固定为 `json_files`。匿名 `/public-status` 的 `PublicPlatformStatusDto` 不包含该对象、URL、版本或 manifest 数据；组件使用专用 `PublicPlatformComponentDto`，组件名和状态分别按固定白名单映射，未知或损坏值为 `Unknown`。公开读取在反序列化前限制文件字节、记录数、字段长度和 JSON token 数，组件数、事件数和序列化响应字节均有上限，超限返回固定 `Degraded` 空快照。当前 Ops 端点保持 44 个，其中 GET 21 个，不增加 `GET /ops/deployment-profile`。状态刷新在组件持久化或事件读取失败时，已知开放 SEV1 优先返回 `MajorOutage`，否则至少返回 `Degraded`，并提供安全组件诊断；不将未知事件状态视为无事件；公开标题与影响文案执行 fail-closed 脱敏。事件解决请求为 `{ resolution, evidence_ref, postmortem_ref? }`，告警解决请求为 `{ resolution }`，均记录已认证操作者、同一 `X-Request-Id`、时间、历史与审计。
- SLO 评估无样本或未满足 `MinimumSampleCount` 时返回 `Unknown`，数值字段可为 `null`，且不创建告警。SLO 维度限定为 `Global` 或固定 `TenantService`，指纹由权威维度确定性生成；活动告警存在时禁止修改指标或维度。评估 GET 只读派生当前告警投影并提供 `alertSynchronized`；GET 与显式 POST 共用同步谓词，校验预期级别、状态、Silence 有效性、`SloVersion` 与最新 `TraceId`，只有 POST 执行告警同步。告警同步按指纹加锁并保留手动终态；Silence 创建/撤销同步更新匹配告警；SLO 删除在活动告警存在时返回 `409`。
- Incident、Alert、Silence 与 SLO 状态变更通过持久化 mutation journal 先记录状态与审计意图，再应用状态并写审计，启动时重放未完成记录；状态应用结果区分 applied、skipped 与 conflicting。幂等重放可补齐审计；skipped 状态仅写 `ops.state_skipped`，不写成功转换审计；conflicting 状态在删除 journal 前返回 `409 MUTATION_CONFLICT` 并保留记录。审计失败不返回成功。所有相关列表返回 `{ items, next_cursor, snapshot_at, matched_total, truncated }`，`limit` 默认 50 且限制为 1～100；所有新增 Ops 写操作继续声明必需 `Idempotency-Key`。
- `GET /ops/observability/profile` 是配置衍生的只读端点，不提供 `PUT`；返回当前进程已加载的 Profile、服务名、指标导出间隔和派生的 Elasticsearch 状态。配置修改后必须重启 Operations，旧 `observability-profile.json` 不再读取。
- ControlPlane 与 Operations 的 `POST /auth/dev-login` 都是默认关闭的本地演示入口：分别只在 `Development` 且 `Identity:AllowDemoLogin=true`、`Operations:AllowDemoLogin=true` 时可用，否则返回 404。CI e2e 仅对临时 Development 进程显式 opt-in，本地 Compose override 只启用 Operations；生产配置不启用，生产 Operator SSO/MFA/step-up 仍是独立工作。
- Tenant Dashboard API Client 使用 `createUuidV4()` 生成请求 ID 和幂等键；非安全 HTTP 上下文缺少 `crypto.randomUUID` 时回退到 `crypto.getRandomValues`，没有 CSPRNG 时失败关闭。可选 `X-Request-Id` 生成失败可省略并由服务端补齐。
- `contracts/openapi/controlplane.json` 与 `apps/tenant-dashboard/src/lib/api-client/schema.d.ts` 从运行应用生成；`OpenApiContractTests` 比较运行时 schema 和状态码，字段或响应漂移会使测试失败。审批契约包含员工/候选人/岗位目标、决定身份和消费状态；performance Terminate 文档为 202，offboard 为 204，`GET /v1/performance-actions/{id}` 提供 202 Location 对应资源。`GET/PUT /v1/compliance/profile` 的 200 响应均显式声明 `ComplianceProfile`，新租户读取会原子创建确定性 baseline；更新在原子 mutation 内校验请求 `Version` 与存储版本，过期时返回 `412 VERSION_CONFLICT`。`GET /v1/projects/{projectId}/delivery/tasks/{taskId}/artifacts` 返回 Ready 工件的权威 ID、object key 与 SHA-256，供独立评审和 DoneEvidence 引用。
- 内部 Outbox 不提供租户发布或处理端点；`POST /v1/outbox` 返回 405，`POST /v1/outbox/process` 返回 404，处理仅由后台 Worker 执行。

## 9. 限流与背压

- 租户、员工、Endpoint 和资源池分别设置限流。
- `Retry-After` 只由实际发送该头的生产者承诺：ControlPlane 登录/恢复/紧急访问限流返回距离 15 分钟窗口重置的秒数；Operations 浏览器遥测限流返回配置的窗口秒数；nginx `/telemetry/` 边缘限流 `429` 和请求体超限 `413` 返回 `Retry-After`（保留上游值，缺失时使用 1 秒）。Gateway 预算硬上限等非限流 `429` 不承诺该头。ControlPlane 的凭据 CORS 响应通过 `Access-Control-Expose-Headers: Retry-After` 暴露该头，未知 origin 不返回凭据 CORS 头。
- 队列满时返回明确错误，不静默丢弃。
- L3/SEV1 和紧急安全动作有保留容量。
- Provider 限流与 Regent API 限流分别统计。

## 10. API 域

| 文档域 | 主要路径 | 所有者 |
|---|---|---|
| 认证租户 | `/auth`、`/tenants`、`/memberships` | ControlPlane Identity |
| 组织 | `/positions`、`/employees`、`/assignments` | ControlPlane Organization |
| 项目 | `/projects`、`/requirements`、`/tasks`、`/defects` | Projects |
| 通信聊天 | `/conversations`、`/messages`、`/routes`、`/agent/v1/collaboration` | Communication/Chat |
| Tool | `/tools/discover`、`/tools/{name}/invoke` | Tool Registry/PEP |
| 预算账本 | `/budgets`、`/usage`、`/ledger`、`/internal/metering/usage` | ControlPlane Ledger |
| 评测 | `/benchmark-suites`、`/evaluations` | Evaluation |
| 治理 | `/escalations`、`/compliance`、`/notifications` | Governance |
| 模型目录与接入 | `/models/pool`、`/models/snapshots/refresh`、`/models/providers/connect` | ControlPlane Models |
| 模型管理 | `/admin/tenants/{tenant}/models`、`/admin/tenant-keys/{tenant}/{provider}` | Gateway Admin |
| 运行接入 | `/runners`、`/tasks/{id}/lease` | ControlPlane Runtime |
| 运营 | `/ops/tenants`、`/ops/support-grants`、`/ops/backups`、`/ops/backup-jobs`、`/ops/restores`、`/ops/audit`、`/ops/audit/{id}` | Operations |

Gateway 数据面：

- OpenAI：`/v1/chat/completions`。
- Anthropic：`/v1/messages`。
- 保留各自原生 Schema、流式事件和错误结构。

## 11. 事件契约

- 业务事件通过 Outbox 投递，不直接作为 HTTP 响应事实。
- 事件信封包含 `event_id`、`tenant_id`、`event_type`、`schema_version`、`occurred_at`、`causation_id`、`correlation_id` 和 payload。
- 消费者按 `(consumer_id, event_id)` 去重。
- SignalR 只推送事件摘要或增量，完整事实仍从 API 获取。
- 事件 payload 不得包含密钥、完整 Prompt、未脱敏 PII 或密封评测集。

## 12. 代码生成

- 后端构建生成 OpenAPI。
- 前端生成 TypeScript Client 和类型。
- 生成产物不手改。
- API 路径、参数和 Schema 变化必须更新契约测试。
- SignalR Hub 使用单独 TypeScript 生成或手写薄封装，并验证方法名和 payload。

## 13. CI 门禁

- OpenAPI Schema 校验通过。
- 不存在重复 OperationId。
- 所有 Operation 声明认证和错误响应。
- 所有写操作声明幂等或说明为何不需要。
- 所有列表声明游标分页。
- 示例和描述中无秘密或真实 PII。
- 生成 TypeScript Client 无类型错误。
- Provider 原生契约测试不依赖跨协议转换。

## 14. 验收场景

1. Tenant API 与 Ops API 的认证方案明确分离。
2. OpenAI 与 Anthropic 数据面不合并 Schema。
3. 所有创建和更新操作具备幂等/并发契约。
4. 列表使用游标分页。
5. 错误模型稳定且脱敏。
6. 前端类型从 OpenAPI 生成。
7. SignalR 不替代 HTTP 事实来源。
8. OpenAPI 变更进入 CI 契约门禁。
