# 07 运营平台（Operations Platform）

- 版本：v0.1（待评审）
- 范围：提供方管理端、租户与控制面边界、运营数据、支持访问和运维工作流
- 对应缺口：G-24

## 1. 定位

Regent-Agent 分为四个逻辑部分：

1. **ControlPlane（控制面）**：租户公司运行与租户仪表盘。
2. **AI Gateway（AI 网关）**：模型密钥、原生协议代理、路由和计量。
3. **Runner**：无状态员工与主控计算宿主、沙箱执行。
4. **Operations Platform（运营平台）**：提供方管理端，用于租户生命周期、资源池、计费、监控、审计和恢复。

运营平台不是租户控制面的另一个页面，也不直接读写租户业务库。它是提供方的独立管理面，具有独立身份、权限、界面和审计。

## 2. 使用对象与界面

| 对象 | 使用者 | 界面 | 可见范围 |
|---|---|---|---|
| 租户控制面 | 股东、租户用户 | Tenant Dashboard | 当前租户公司、模型元数据、预算、升级事项 |
| 运营平台 | 提供方运营、运维、安全、财务 | Ops Console | 系统级租户账户、套餐、资源池、健康、事件和审计 |
| 公开状态页 | 租户与公众 | Status Page | 脱敏后的服务可用性和事件 |
| 本地管理面 | 自托管管理员 | Local Admin | 本机四部分配置、备份和升级 |

租户界面与运营界面使用不同路由、认证 audience 和授权策略。托管模式下建议使用不同 origin，例如 `app.example.com` 与 `ops.example.com`。

运营页面不得进入 Tenant Dashboard 导航；租户首屏与行动中心只聚合租户授权范围内的公司风险，详见 [35 租户仪表盘信息架构](./35-tenant-dashboard-information-architecture.md)。

## 3. 职责边界

### 3.1 运营平台负责

- 租户注册账户、状态、套餐、配额、订阅和停用。
- Runner 池、Gateway、部署版本、镜像、供应链制品和容量管理。
- 全局健康、SLO、错误预算、Kibana/Elastic 可观测性、DLP、事件、值班和状态页。
- 备份策略编排、恢复审批、审计完整性和演练记录。
- Provider 价目目录、全局匿名 benchmark 和供应限制。
- 支持访问申请、临时授权和双人紧急访问。
- 运营审计、安全调查、内容安全和滥用处置。
- 租户终止；Owner 自助数据导出已提供，跨环境迁移协助与托管退出仍后置。

### 3.2 运营平台不负责

- 不代替主控管理公司岗位、任务和项目。
- 不直接修改租户消息、账本或审计。
- 不默认读取租户对话、源码、报告和记忆。
- 不读取或展示模型密钥明文。
- 不通过共享数据库绕过控制面 API。
- 不把运营方权限授予租户用户。

## 4. 数据权威源

| 数据 | 权威源 | 运营平台获取方式 |
|---|---|---|
| 租户账户、套餐、配额、订阅 | Operations DB | 本系统权威数据 |
| 公司、章程、组织、任务、项目 | ControlPlane | 内部 Ops API，默认聚合或脱敏 |
| 租户模型元数据 | ControlPlane | 内部 Ops API |
| 模型密钥与密钥版本 | Gateway / Postgres `keyvault` schema | 只获取 key_ref、状态和版本，不获取密文或主密钥 |
| 模型与工具用量 | Gateway / Runner | 聚合事件和账本投影 |
| Runner 容量与健康 | Runner + ControlPlane | 指标和注册信息 |
| 部署版本、镜像、配置策略 | Operations DB | 本系统权威数据 |
| 事件、支持授权、运营审计 | Operations DB | 本系统权威数据 |

任何组件都不直接写另一个组件的权威表。跨组件同步通过 API 和事件完成。

## 5. 同步契约

### 5.1 Operations → ControlPlane

- `tenant.account.status_changed`
- `tenant.quota.updated`
- `tenant.plan.changed`
- `tenant.feature_flags.updated`
- `deployment.policy.updated`

控制面消费后更新租户可用性、编制上限、Runner 优先级和功能开关。同步事件必须幂等，并记录 source event ID。

### 5.2 ControlPlane → Operations

- `tenant.created`
- `company.status_changed`
- `usage.summary.updated`
- `capacity.requested`
- `export.requested`（租户 Owner 创建导出包时产生）
- `incident.detected`

运营平台只接收完成聚合所需的数据，不默认接收完整任务载荷、消息正文或模型提示词。

### 5.3 Operations ↔ Gateway

- Operations → Gateway：Provider 价目、租户状态、速率策略、允许的模型目录。
- Gateway → Operations：健康、容量、聚合用量、密钥引用状态、Provider 错误率。
- 密钥内容不进入运营平台。

### 5.4 Operations ↔ Runner

- Operations → Runner：镜像白名单、标签、drain 指令、资源池策略。
- Runner → Operations：心跳、容量、资源使用和版本。
- Runner 仍通过 ControlPlane 领活，运营平台不直接给 Runner 派租户任务。

## 6. 运营身份与权限

### 6.1 身份

- 运营人员使用独立 Operator 账号，不与租户账号复用。
- Operator access token：`iss=regent-ops`、`aud=regent-ops`、`sub=operator_id`、`scope=system`。
- 访问指定租户时额外携带 `support_grant_id` 和 `tenant_id`。
- 高风险操作要求 MFA 或 step-up authentication。
- 服务间调用使用 `aud=regent-control` 或 `aud=regent-gateway` 的独立 service token。
- Ops Console 通过 `GET /ops/auth/me` 引导独立 Operator Cookie；缺失或无效 Cookie 返回 401，非 Operator 角色返回 403，不返回登录重定向。
- Operator 引导返回 `email`、`display_name`、`role`、`auth_method`、`session_kind`、服务端派生的 `capabilities`、`operator_id`、`roles`、`can_write`、`can_read_audit` 和必填但可为空的 `emergency`；active-tenant selection 实现前不返回 `tenant_id`。`operator_id` 只从已认证 `NameIdentifier` claim 派生；角色、`auth_method`、`session_kind`、显示字段或标识缺失/畸形，以及出现未知或非 canonical 角色时返回 403。角色 claim 必须按 `Ordinal` 精确匹配下表的 canonical 字符串，不 Trim、不忽略大小写；`sre`、`Sre`、`operationsadmin` 等变体均返回 403。`capabilities` 不接受客户端 capability claim，`can_write` 与 `can_read_audit` 只从派生能力计算。
- ControlPlane 与 Operations 的 `POST /auth/dev-login` 均只在 `Development` 且对应开关显式为 `true` 时可用：租户入口使用 `Identity:AllowDemoLogin`，Operator 入口使用 `Operations:AllowDemoLogin`；两个选项默认 `false`，其他情况返回 `404`。CI e2e 仅对临时 Development 进程显式设置两个开关，本地 Git 忽略的 `compose.override.yaml` 只设置 Operations 开关；跟踪的生产配置不得启用任一选项。
- demo 登录分别签发独立的 `regent.session` 租户 Cookie 和 `regent.ops` Operator Cookie，audience 不混用；两个服务在 Production 均使用 `Secure=Always`，其他环境使用 `SameAsRequest`。生产 Operator SSO、MFA/step-up 和服务端 Operator 会话撤销存储仍是独立后续工作。
- 每个 `/ops` 端点只应用一个显式领域策略，不再使用全局 Reader/Writer 推导。`/ops/auth/me` 要求 `ops.session.read`；租户、支持授权、平台/事件、可观测性、备份/恢复和审计分别要求对应 `*.read` 或写能力。读权限永不隐含写权限。
- Ops Console 在认证前校验完整 Operator 会话载荷，并独立重算角色到能力的映射；缺失、畸形、未知或非 canonical 角色、重复角色、未知能力、重复能力、能力集合不一致或布尔标记不一致均按 PermissionDenied 处理。角色与重复检测均使用 `Ordinal` 精确字符串语义；导航、直接路由和页面写入口使用同一能力矩阵。
- 普通 Ops 请求的 403 保持请求级 `ApiError`，由受影响面板显示安全错误，不清除全局缓存或派发登出事件；只有 `/ops/auth/me` 引导期间的 403 映射为全局 PermissionDenied。
- ControlPlane CORS 只信任 `Frontend:Origins` 中的 Tenant Dashboard 精确 origin；默认与 Production 配置为空数组，Development 默认 `http://localhost:5173`。启动时拒绝通配符、路径、尾斜杠、userinfo、query、fragment、重复项、Ops Console 入口 `http://localhost:4173`，Production 还要求 HTTPS。Compose 只配置 Tenant Dashboard origin；Production override 通过 `CONTROLPLANE_FRONTEND_ORIGIN` 显式配置 HTTPS origin。凭据 CORS 响应通过 `Access-Control-Expose-Headers` 暴露 `Retry-After`，未知或 lookalike origin 不返回任何凭据 CORS 头。
- ControlPlane 当前不执行 antiforgery token 校验；浏览器 CSRF 控制在认证前按方法生效：所有非安全请求存在 `Origin` 时必须精确匹配 `Frontend:Origins`，`Sec-Fetch-Site: cross-site` 必须拒绝，返回 `403 ORIGIN_NOT_ALLOWED`。该校验不依赖路由字符串，覆盖尾斜杠和编码变体，并在会话活动、幂等记录、导出或端点执行前生效；无 Origin 的非浏览器调用保持兼容。
- Operations CORS 只信任 `Operations:AllowedOrigins` 中的 Ops Console 精确 origin；Development 默认 `http://localhost:4173`，Production 默认空数组并要求同源代理。启动时拒绝通配符、路径、尾斜杠、userinfo、query、fragment、重复项和租户入口 `http://localhost:5173`，Production 还要求 HTTPS。Production 在 `AllowedOrigins` 为空时必须显式配置 `Operations:PublicOrigin` 为精确 HTTPS origin；Origin 校验只信任该配置值，不从任意 `Host` 或未验证的 `X-Forwarded-*` 推导。只允许当前 API 所需 methods/headers，凭据仅随 Ops 策略返回；匿名 `/public-status` 保持匿名且不使用凭据 CORS。
- Operations 当前不执行 antiforgery token 校验；浏览器 CSRF 的显式控制是精确 Origin allowlist（空 allowlist 的同源代理模式使用 `Operations:PublicOrigin`）与 `Sec-Fetch-Site: cross-site` 拒绝，CORS 不替代授权。带 `Origin` 的 `/ops`、`/auth/logout` 和 `/auth/dev-login` 请求在任何端点、幂等、状态或审计副作用前校验；路径按 URL 解码、重复斜杠归一化和段边界匹配，覆盖尾斜杠及编码变体。`null`、未知 origin 和跨站 Fetch Metadata 返回 `403 ORIGIN_NOT_ALLOWED`。无 Origin 的非浏览器服务端调用保持兼容；`Sec-Fetch-Site: same-origin` 本身不会绕过 Origin 校验。

### 6.2 角色

下表角色值为身份提供方必须使用的精确 canonical claim，按 `Ordinal` 比较；显示名称、大小写变体和空格/连字符变体不是授权角色。

| Canonical role | 当前实现能力 |
|---|---|
| `Ops Viewer` | `ops.session.read`、`tenants.read`、`support.read`、`platform.read`、`observability.read`、`backups.read`；无写能力、无审计读取 |
| `TenantAdmin` | `ops.session.read`、`tenants.read`、`tenants.write`；不含支持授权、平台、可观测性、备份或审计 |
| `SRE` | 当前全部 14 项已实现 Ops 能力，含审计和备份恢复 |
| `OperationsAdmin` | 当前全部 14 项已实现 Ops 能力，含审计和备份恢复 |
| `SecurityAuditor` | `ops.session.read`、`support.read`、`platform.read`、`observability.read`、`audit.read`；只读调查，不含租户账户和备份 |
| `BillingAdmin` | 仅 `ops.session.read`；计费端点尚未实现，不获得任何当前 Ops 数据访问 |
| `BreakGlassOperator` | 无有效紧急授权时仅 `ops.session.read`；有效紧急会话临时获得当前全部能力 |

已实现能力集合为：`ops.session.read`、`tenants.read`、`tenants.write`、`support.read`、`support.write`、`platform.read`、`platform.write`、`observability.read`、`observability.write`、`backups.read`、`backups.write`、`restores.request`、`restores.approve`、`audit.read`。七个 canonical role 均至少包含 `ops.session.read`；多角色按 `Ordinal` 精确匹配的 canonical role 求能力并集，角色顺序不改变结果。未知、非 canonical、重复、空白或畸形角色使整个 Operator 会话 fail closed，不因同时存在有效角色而保留部分权限；无效紧急会话同样不扩大能力。

Break-glass 授权除角色 claim 外还必须引用持久化的 active emergency grant：operator 精确匹配、`GrantedAt` 不晚于当前时间、未过期且最长 30 分钟、两名不同且非本人的批准者、已验证 step-up，并读取当前撤销状态。授权失败时 `emergency=null` 且不获得 BreakGlass 能力；紧急授权的签发/审批接口和生产 IdP 集成仍后置。支持授权和恢复审批的既有自批准拒绝与证据校验保持不变。

### 6.3 默认拒绝

- 未显式授予的租户数据访问一律拒绝。
- 租户内容默认脱敏，支持访问按字段和工具范围授权。
- 运营角色不能自行扩大 support grant。
- 授权、访问和拒绝必须可审计；当前本地 Operations 仅持久化已实现的运营写操作，不提供完整访问审计，也不宣称不可变存储。

### 6.4 租户 OIDC 运营边界

- 租户 OIDC 配置由租户管理员在控制面管理。
- 运营人员只能查看脱敏配置状态、版本和登录审计。
- 运营人员不能替换 issuer、client secret 或组映射。
- required 模式启用前必须验证紧急恢复路径。
- IdP 故障不回退本地密码，紧急访问必须限时并审计。
- OIDC 属于第一梯队；BFF 和设备管理后置。

## 7. 支持访问

### 7.1 正常支持流程

1. 运营人员提交申请：租户、范围、时长与租户签发的审批引用；当前仅允许 read-only/diagnostics，默认 read-only，最长 30 分钟。
2. 服务端校验租户审批的租户、范围、有效期和未使用状态；申请者不得自行批准，激活时记录不同的实际审批操作者。
3. 系统生成短时 `SupportGrant`；批准时以租户审批引用为键原子写入 `SupportGrantDecision`，同一审批只能激活一个 grant。
4. `SupportGrantDecision` 是激活/撤销的权威记录；`SupportGrant` 与审批 `Used/ConsumedByGrantId` 是可幂等重建的投影，崩溃或并发后由读取和重试路径补齐。
5. 运营人员通过控制面 Ops API 访问，所有请求带 grant ID。
6. 到期自动撤销，访问记录可被租户查看。

`SupportGrant` 保留 `createdAt`、`approvedAt`、`revokedAt`、`revokedBy` 生命周期字段，旧记录缺少字段时按空值读取。Pending/Active 记录在 `expiresAt` 后按 Expired 展示和处理；过期记录不能批准。Active 或 Effective Expired 可撤销，重复撤销保持幂等；其他终态转换返回 `409 INVALID_TRANSITION`。申请者自批准返回 `409 SELF_APPROVAL_FORBIDDEN`，过期批准返回 `409 GRANT_EXPIRED`。自批准和到期检查始终作用于当前 grant 与审批，不能被幂等重放绕过。

本地 Development 启动时为 demo 租户种入只读审批引用 `demo-tenant-approval`（30 分钟有效，过期后重启刷新），仅用于本地演示和 E2E；生产租户审批仍由线下支持流程签发。

### 7.2 紧急访问

- 仅在服务中断、安全事件或数据恢复场景使用。
- 需要两名授权人员批准。
- 默认 30 分钟，可提前撤销。
- 自动通知租户和审计团队。
- 紧急访问不能读取模型密钥，也不能绕过红线策略。

### 7.3 审计字段

```text
operator_id, tenant_id, support_grant_id
action, resource, request_id
before_hash, after_hash
reason, approved_by, expires_at
```

## 8. 核心运营工作流

### 8.1 租户生命周期

```text
Pending -> Active -> Suspended -> Active
                    \-> SoftDeleted -> Purged
```

- 创建租户和默认配额；账户可以拥有多个租户。
- 激活后允许注册控制面公司。
- 每个租户保留唯一 Primary Owner，运营人员不能代替租户转让所有权。
- 暂停时拒绝新任务和模型调用，保留数据。
- 租户状态更新请求包含 `status`、必填且有长度上限的 `reason` 和 `version`；`If-Match` 必须严格为 `"<positive integer>"`，不接受缺失、未加引号、weak tag、前导零、零、负数或畸形值，格式错误返回 `400 INVALID_ARGUMENT`。`If-Match`、请求体版本和当前版本必须一致，服务端原子递增版本；陈旧版本返回 `412 VERSION_CONFLICT`，审计同时记录原因与变更前后状态。
- `GET /ops/tenants/{id}` 返回脱敏账户元数据；仅当紧急感知能力快照包含 `support.read` 时返回支持授权历史并执行支持授权决策对账，仅当调用方同时具有 `tenants.read` 和 `audit.read`（含有效 BreakGlass）时返回最近运营审计。缺少 `tenants.read` 时返回 403，未知 ID 返回不泄露存在性的 404。
- 删除请求立即软删除，账户恢复窗口 30 天、租户 7 天。
- 窗口结束后物理清除并生成 DeletionProof，失败保持可重试。
- 备份启用后的滚动保留期由 BackupProfile 配置为 1～3650 天；禁用 Profile 的开发环境种子为 0 天，35 天仅为推荐示例，不是强制上限；恢复时重放 tombstone，法律保留不恢复访问。
- 订阅和计费按租户独立，Primary Owner 是管理责任人。

### 8.2 配额与公平调度

- 运营平台定义套餐上限和资源池策略。
- 控制面执行租户级编制、任务和预算限制。
- Runner 池按租户公平调度，SRE 可设置 drain 和权重。
- 配额变更通过事件同步，不直接修改控制面数据库。

### 8.3 事件与状态页

- 安全事件按 SEV1～SEV4 分级，由 Incident Commander 分配技术、取证、沟通和记录角色。
- 预授权自动遏制可撤销凭据、冻结 Runner/Tool/制品、隔离容器和暂停任务。
- 删除数据、关闭租户、对外声明和联系监管必须审批。
- 证据加密、哈希、WORM 和保管/访问记录是生产目标；当前 Operations 本地 JSON 审计不实现这些能力。
- 状态页只展示脱敏影响范围，不展示租户名称、提示词或业务数据。
- 公开事件标题和影响文案在返回前统一脱敏：Bearer 凭据（Bearer 后直接出现赋值分隔符，或下一个有界候选本身构成敏感赋值时，不把该候选当作 Bearer 值消费，而交由敏感赋值规则遮蔽；候选以 `{`、`[`、`(`、`<` 或注释开头时，在共享工作预算内完整解析平衡结构、嵌套内容和注释后再消费后续凭据，无法完整解析或缺少明确边界时脱敏到输入结尾，不回退到通用空白 token 消费；含反斜杠转义引号时统一保守脱敏到结尾）、紧凑 JWS（接受 header、payload、signature 的可选 base64url 填充，逐段校验填充并解码校验 protected header 为包含字符串 `alg` 的 JSON 对象；header 有效但其他段畸形时失败关闭）、常见 Token、敏感键值赋值（先规范化 camelCase/PascalCase 边界，再识别 `access_token`、`refresh_token`、`client_secret`、`x-api-key` 及 `tokenValue`、`passwordHash`、`authorizationHeader`、`prefixTokenValue` 等键组件或前缀，键和值可带引号且大小写不敏感；键或值存在畸形转义但形似敏感赋值时失败关闭；未加引号键候选在下一个赋值分隔符前包含反斜杠（包括前导反斜杠）、或引号键解码后仍含反斜杠/残留转义形状时按畸形赋值处理；分隔符定位跳过闭合块注释，行注释、哈希注释或其他杂项出现在分隔符前时也按畸形赋值处理。敏感键候选跨越下一个分隔符时，先移除块注释、行注释、哈希注释和反斜杠杂项并重建键；重建后命中 `token`、`apiKey`、`password`、`refreshToken` 或其他敏感词干时失败关闭。全角冒号/等号作为分隔符，并一直脱敏到字符串结尾（包括多词非引号值））及内部标记均不得进入公开响应；无法确认已完整脱敏或仍残留转义引号片段时返回固定影响说明。
- 公开事件脱敏对注释切分键采用失败关闭：一旦观察到注释语法，有界重建会跨越后续中间赋值分隔符，直到重建出敏感后缀或到达输入结尾；超过重建预算时脱敏到结尾。哈希注释载荷允许任意字符；注释内出现赋值分隔符且可重建敏感键，或已识别有界跨空白敏感键/引号敏感键后，被跳过的注释载荷含赋值分隔符（引号键限闭合块注释），或敏感键候选中的块/行注释未闭合时，按畸形赋值脱敏到结尾；`U+0085`、`U+2028`、`U+2029` 与 `CR`/`LF` 一样终止行注释。普通敏感键的非引号值（包括引号键搭配非引号值）统一脱敏到输入结尾，避免多词秘密尾词泄漏。Bearer 与敏感赋值的引号值闭合后，仅把逗号、分号、右括号/方括号/圆括号或输入末尾视为明确边界；若只跟空白并继续正文，则失败关闭并脱敏到输入末尾。反斜杠转义引号不信任这些边界，始终脱敏到输入末尾，避免分隔符后的秘密尾词泄漏。敏感键名在分隔符前允许最多三个键片段、64 个非空白键字符的跨空白重建，使 `api key`、`refresh token` 等规范化名称进入敏感性匹配，但不无限扫描散文。单元与匿名 `/public-status` 理论数据覆盖 `token`、`apiKey`、`password`、`refreshToken`、四种分隔符、块/行注释后的中间分隔符、所有行终止符、引号首段后带多词尾词的 Bearer/敏感赋值、跨空白敏感键、注释载荷内单分隔符且无后续分隔符、引号键闭合块注释、嵌套/杂项注释，以及普通/引号键的多词非引号值和所有秘密片段。
- 状态刷新显式区分组件持久化失败与事件读取失败；已知存在开放 SEV1 事件时 `overall_status` 优先返回 `MajorOutage`，否则任一失败都会使 `overall_status` 至少为 `Degraded`，并在 `OperationsStorage` 或 `Operations` 组件消息中返回不含路径或原始异常的安全诊断。空但有效的事件存储表示无事件，不构成失败；事件状态未知时不得返回 `Operational`。
- L3 事件自动生成状态页草稿和租户通知。
- 恢复需 IC 批准，关闭后生成复盘、指标和改进行动。
- 平台状态读取不推进组件检查时间：`snapshot_at` 取最旧真实组件检查，`last_refreshed_at` 取最新真实组件检查，`generated_at` 取本次读取时间；无检查时前两者为 `null`，`checked_at` 仅作为 `snapshot_at` 的兼容别名。组件的 `latencyMs` 与 `checkedAt` 可为 `null`；`checkedAt` 为 `null` 或默认时间戳（包括未配置服务）的检查不参与新鲜度统计或严重度聚合，但任何缺少真实检查的组件都会阻止 `Operational`，并在没有更严重条件时使 `overall_status` 为 `Unknown`。
- `GET /ops/status` 与 `POST /ops/status/refresh` 向 Operator 返回 `deployment_profile`，字段为 `deployment_id`、`environment`、`build_version`、`operations_storage=json_files`、`read_at`；身份来自 `Operations:DeploymentId`，版本来自 Operations 程序集 informational version，时间来自 `TimeProvider`。状态读取不执行探针，刷新时才检查可选配置的 ControlPlane/Gateway `/health/ready` 与 Operations JSON 文件系统；未配置服务持久化为 `Unknown` 并覆盖旧检查，旧 `LocalStorage` 记录删除并更名为 `OperationsStorage`。
- `/public-status` 保持匿名，只返回开放中的脱敏事件，不包含 `deployment_profile`、URL、版本或 manifest 数据；`GET /ops/incidents` 与 `GET /ops/incidents/{id}` 向 Operator 返回完整事件历史。
- `/public-status` 是纯读取：不调用 `OpsMutationJournal` reconciliation。匿名读取在反序列化前限制单个状态文件最多 2 MiB、事件最多 500 条、组件最多 16 个、单个 JSON 标量 token（含属性名、字符串和数字）最多 16 KiB 和 100,000 个 token；JSON 对象属性在每个深度按大小写不敏感去重，重复的事件或组件字段使整个快照失败关闭。状态文件通过实际打开读取判断是否存在，只有状态文件本身不存在才映射为空 `{}`；父目录缺失、目录、未授权和其他 I/O 失败返回整体状态为 `Degraded`、组件和事件均为空的固定快照。事件采用有界 Top-50 投影，只保留最新的开放事件，不对完整历史排序；最多返回 50 个开放事件，公开标题与影响文案合计最多 20,000 字符，序列化响应最多 64 KiB。标题和影响文案分别在 200/2000 字符边界检查，并在脱敏替换后再次执行，超限旧记录返回固定安全说明；`overall_status` 仍基于全部开放事件的有界摘要计算，`/ops/status` 的完整事件读取和 reconciliation 行为不变。
- 公开组件使用专用 `PublicPlatformComponentDto`，组件名只允许 `ControlPlane`、`Gateway`、`Operations`、`OperationsStorage`，状态只允许 `Operational`、`Degraded`、`Down`、`Unknown`；未知或损坏值固定映射为 `Unknown`，持久化诊断消息不进入公开响应。公开事件脱敏对控制、格式和默认不可见字符失败关闭，URI 使用结构化解析和词法边界覆盖单标签网络路径、三斜杠网络路径、反斜杠 authority、单斜杠 scheme、opaque file URL、IPv6 zone ID、IDN、userinfo 和编码变体；URL 起点不依赖前导字符白名单，Unicode 标点、`|`、`?`、`#`、`&` 等后续字符不得遮蔽裸 IP 或 authority。明确 authority、端口/路径上下文中的短十进制/八进制 IPv4（如 `//127`、`//0177`、`127:8080/private`）按 URL 处理，无上下文数字与时间保持散文；裸或带 scope 的 IPv4 后接 query、fragment、反斜杠或 userinfo，以及 `user@service`、`user@localhost`、`user@127.0.0.1` 等无 scheme userinfo authority 时失败关闭，userinfo 候选完整扫描到 `@`，不因 `=`、逗号或分号提前截断；只有整个 token 匹配同一允许的 ASCII 邮箱形状才豁免。`＠`、`﹫` 等全角或常见形近邮箱分隔符、Unicode 本地部分/域名、撇号、数字 TLD、punycode 和其他非完整匹配地址均按歧义 userinfo 失败关闭，普通 ASCII 邮箱仍按邮箱规则脱敏。长度有界的键形和 Bearer 候选仅做检测性 NFKC/常见形近字符规范化；全角敏感键、混合脚本键、无法证明非敏感的本地脚本键或 Bearer 失败关闭，安全 Unicode 散文和可证明非敏感的全角键保持原样。Bearer 后的全角结构分隔符、注释标记和引号按同一检测性规范化处理；孤立闭括号、逗号、分号或无法完整解析的结构脱敏到输入结尾，不回退到通用空白 token 消费。反斜杠或 userinfo 形态不明确时失败关闭。未加引号的敏感键后出现闭合块注释且注释内含赋值分隔符时，同样脱敏到输入结尾。
- 事件创建、确认和解决记录 Operator、请求 ID、时间线和审计；解决必须包含恢复说明与证据引用，SEV1/SEV2 还必须包含复盘跟进引用，非法状态转换返回 `409 INVALID_TRANSITION`。

### 8.4 备份与恢复

- 备份默认关闭，运营平台通过 BackupProfile 分别控制全量、PITR、RustFS、密钥库、异地和演练；未启用组件不产生备份作业、RPO/RTO 承诺或成功率指标。
- 每个备份集只捕获一个共享恢复点 `SnapshotAt`，并复制到所有本地组件作业和 manifest。覆盖计算要求当前 Profile 版本的全部启用本地组件共享该非空恢复点，`LastSuccessfulAt`/`LastSuccessfulSnapshotAt`/有效 RPO 不使用组件开始或完成时间极值。
- 本地作业显式使用 `evidence_scope=local`。启用 offsite 时追加 `Blocked` 作业并记录配置目标；当前没有真实 offsite connector，缺少匹配证据时总体覆盖为 `unverified` 且证据范围保持 `local`。
- 备份作业记录组件、备份集、共享恢复点、证据范围、目标、快照、哈希和保留期；缺失 Postgres/PITR/KeyVault/RustFS 源的作业标记 Blocked，空 RustFS 存储需显式验证标记。
- 恢复需要审批，并按租户或全量执行；未配置或未知 Profile 返回 `not_configured`，不得伪造默认 Profile。恢复审批引用由服务端生成并绑定恢复记录，客户端不能伪造。
- 当前审批仅验证 `isolated-manifest` 完整性，`MeasurementStatus=not_measured`，RPO/RTO 实际值为 `null`，`VerifiedAt` 不表示服务恢复。只有未来 `isolated-restore` 的实测 Full 恢复才可计入整体 RTO；Tenant 部分恢复单独记录。
- 审批重新验证共享非空恢复点、本地证据范围、Profile 版本、组件、范围、租户、备份集和 manifest 哈希；旧版缺失恢复点、恢复点不一致或 offsite-scoped 证据均 fail closed。旧版无 `BackupSetId` 的作业不得与现代备份集混合恢复。
- 密钥库密文和包装数据密钥存 Postgres `keyvault` schema，由网关备份，主密钥分离保管。

### 8.5 计费与对账

- 运营平台管理套餐、订阅、发票和付款状态。
- 模型费用仍由 BYOK 租户直接承担，平台只收订阅费。
- Provider 账单差异进入对账队列，不修改原始用量。
- 本地套餐、配额、发票和订阅账本已实现；真实支付渠道、生产价格、税务和退款按 Q-046 后置。

### 8.6 账户身份与找回支持

- 账号密码、GitHub OAuth 和恢复码自助找回由控制面身份服务提供。
- 已验证邮箱自动合并由身份服务执行，运营人员不能手工强制合并。
- 运营人员只能查看授权的登录和找回审计元数据。
- 运营人员不能直接修改密码哈希、恢复码或外部身份绑定。
- 完整人工找回流程暂缓；未来必须双人审批并保留证据。
- 异常找回批量失败或 OAuth 异常进入安全事件流程。

### 8.7 保留与归档

- 运营平台执行版本化 RetentionPolicy、月度 ArchiveJob 和冷存储生命周期。
- 归档必须冻结水位并校验数量、SHA-256 和 manifest。
- 验证失败保留 Hot，不发布半成品清单。
- 冷恢复需授权、隔离、审计并默认 7 天清除。
- 软删除、tombstone 和法律保留优先于普通归档。
- 运营人员不能直接执行任意 SQL 或绕过租户权限读取归档。

### 8.8 合规与支持边界

- 合规通过租户 ComplianceProfile 配置，必需控制不满足时 fail closed。
- 保留技术证据，但不宣称认证、法律意见或商业 SLA。
- 当前仅提供公开 GitHub Issue 和文档支持，专属支持后置。
- 完整策略和证据边界见 [45 企业合规与支持边界](./45-enterprise-compliance-and-support-boundary.md)。

### 8.9 运营审计读取

- 规范端点为 `GET /ops/audit` 与 `GET /ops/audit/{id}`，同时要求 `audit.read` 能力（授权策略 `Operator:audit.read`）；旧 `/ops/audit-events` 不是当前 API。
- 列表在服务端过滤并返回 `{ items, next_cursor, snapshot_at, matched_total, truncated }`。查询字段为 `operator`、`action`、`target`、`requestId`、`tenantId`、`from`、`to`、`sort`、`direction`、`limit`、`cursor`；`operator`/`action` 忽略大小写精确匹配，`target` 忽略大小写子串匹配，`requestId`/`tenantId` 精确匹配，`from` 包含、`to` 不包含且必须为 UTC。
- 允许排序为 `createdAt|operatorId|action|target|id`，默认 `createdAt desc`；`limit` 默认 50 且限制为 1～100。HMAC cursor 绑定 Operator、全部规范化筛选、资源、排序、方向、快照和最后键；快照最多保留 256 个、有效期 1 小时。
- 摘要只包含 `id`、`operator_id`、`action`、`target`、可选 `tenant_id`、`created_at`、可选 `request_id`、可选 `before_status`/`after_status` 和 `reason_recorded`。详情返回 `schema_version=1`、`reason_recorded`、可选 `reason_sha256`，以及 `tenant|grant|backup|incident|observability|mutation|unknown` 封闭类型证据。
- 原始 reason、Details、BeforeState、AfterState 和未知 Details 键不进入响应。证据引用必须无 userinfo、query、fragment、路径穿越和控制字符；备份目标引用只暴露 SHA-256。未知 ID 返回 404。
- 当前 Operations 使用本地 JSON 文件存储和进程内快照；不提供 WORM、哈希链、访问审计、跨进程 cursor 或完整审计导出。生产 Postgres/RLS 审计存储仍是后续工作。

## 9. 部署模式

| 模式 | 运营平台形态 | 网络与信任 |
|---|---|---|
| 托管服务 | 独立 Ops Console，仅运营网络可访问 | 提供方与租户身份、数据和审计分离 |
| 全套自托管 | 本地管理面，可禁用远程运营访问 | 只信任部署者，无外部运营方参与 |
| 开发环境 | 单机 Docker Compose + systemd + 本地 Ops Console | 使用测试身份和假密钥 |

自托管用户不需要把运营平台暴露到公网。托管模式下运营平台也不能绕过控制面直接访问租户数据。

目标流程由 ReleaseManifest 驱动，运营平台或自托管 CLI 执行 Drain、Backup、Expand、Deploy、Smoke、Resume 和 Contract，并记录 UpgradeRun。数据库迁移使用独立角色，运营平台不直接执行任意 SQL，也不共享运行角色。

当前实现边界：

- 状态与部署画像只证明 Operations 进程、Operations JSON 文件系统以及已配置的 ControlPlane/Gateway readiness 结果，不证明容量、Runner、Postgres 或 ObjectStore 健康。
- 独立部署组件版本清单、`GET /ops/deployment-profile`、运行时 `ReleaseManifestReader` 和按 manifest 推导的部署画像均后置；发布脚本生成 ReleaseManifest 的能力不等于 Operations 已读取或验证它。
- RTO、异地恢复和 offsite 备份有效性不由状态或部署画像证明，继续保持后置。当前备份覆盖只证明共享恢复点与本地 manifest 证据；`isolated-manifest` 不测量服务 RTO，offsite 也没有真实 connector，不据此宣称恢复能力。

## 10. 核心实体

| 实体 | 关键字段 |
|---|---|
| Operator | id、email、status、mfa_enabled |
| OperatorRole | operator_id、role、scope |
| TenantAccount | tenant_id、account_status、plan_id、quota_policy_id |
| Plan | id、limits、features、price |
| Subscription | tenant_id、plan_id、status、billing_period |
| QuotaPolicy | tenant_id、max_employees、runner_weight、rate_limits |
| RunnerPool | id、labels、capacity、scheduling_policy |
| Deployment | id、release_version、component_versions、built_image_ids、status |
| ReleaseManifest | release_version、schema_version、api_versions、compatible_versions、backup_required |
| UpgradeRun | id、from_version、to_version、phase、backup_refs、migration_status、rollback_decision |
| Incident | id、severity、status、impact、commander、owner、revision、acknowledged_at/by、resolution、evidence_refs、postmortem_ref、timeline(request_id) |
| StatusPageEvent | incident_id、public_message、published_at |
| SupportGrant | tenant_id、operator_id、scope、expires_at、approvals |
| ComplianceProfile | tenant_id、preset、jurisdictions、allowed_regions、required_controls、version、status |
| ComplianceViolation | profile_id、control_id、subject_ref、impact、status、appeal_ref |
| BackupProfile | id、deployment_id、enabled、component_flags、schedule、retention_days、target_ref、version |
| BackupJob | id、backup_set_id、snapshot_at、evidence_scope、target_ref、profile_version、component、scope、status、manifest_ref、hash |
| RestoreJob | id、backup_ids、scope、approval_ref、status、verification_mode、measurement_status、rpo_actual、rto_actual、verified_at |
| OpsAuditEvent | id、operator_id、action、target、tenant_id?、request_id、created_at、before_status?、after_status?、reason_recorded |
| ObservabilityBackend | id、profile、endpoint_ref、version、status、signals、retention_policy |
| TenantMembership | tenant_id、account_id、status、membership_version |
| TenantOwnership | tenant_id、membership_id、kind、granted_at、revoked_at |
| OwnerDelegation | tenant_id、grantor_id、delegate_id、capabilities、expires_at |
| SloDefinition | id、name、metric、target、window、minimum_sample_count、dimension、tenant_id、service_name、version、deleted_at |
| AlertEvent | id、level、tenant_id、service_name、slo_ref、fingerprint、status、revision、ack_by、runbook_ref、resolution、resolved_by、history(request_id)、created_at |
| AlertSilence | id、fingerprint、reason、approved_by、expires_at、revoked_at、revoked_by、revision |
| SupplyChainArtifact | id、type、publisher、version、digest、signature_ref、sbom_ref、status |
| AdmissionReview | id、artifact_id、requested_capabilities、scan_refs、reviewer_id、decision |
| ArtifactRevocation | id、artifact_id、digest、reason、effective_at、propagation_status |
| SensitiveDataPolicy | id、tenant_id、version、data_classes、pii_rules、secret_rules、egress_policy |
| DlpFinding | id、tenant_id、source_ref、rule_id、data_class、risk_level、action、status |
| DeletionProof | id、subject_ref、scope、completed_steps、retained_items、created_at |
| DeletionRequest | id、subject_type、subject_id、status、deleted_at、restore_due_at、purged_at |
| DeletionTombstone | id、subject_type、subject_id、scope、deleted_at、purged_at、result_hash |
| RetentionPolicy | id、tenant_id、data_type、retention_class、online_days、archive_days、version |
| ArchiveManifest | id、tenant_id、data_type、watermark、record_count、status、verification_result |
| ArchiveRestoreJob | id、archive_id、requested_by、status、restore_prefix、expires_at |
| LegalHold | id、tenant_id、scope、reason、authority、starts_at、expires_at |
| AuditCheckpoint | id、stream_id、from_seq、to_seq、merkle_root、signing_key_id、signature、object_ref |
| AuditVerification | id、stream_id、result、checked_range、evidence_ref、created_at |
| AuditAnchor | id、checkpoint_id、anchor_type、external_ref、status、confirmed_at |
| ContentSafetyPolicy | id、tenant_id、version、jurisdiction、categories、detector_refs、status |
| ContentFinding | id、content_ref、content_hash、category、risk_level、disposition、status |
| ContentReview | id、finding_id、reviewer_id、decision、reason、evidence_refs |
| TakedownRequest | id、content_ref、reason、requester_ref、status、completed_at |
| SecurityIncident | id、tenant_id、severity、status、incident_commander_id、impact、timeline |
| ContainmentAction | id、incident_id、action_type、target_ref、approval_ref、result |
| EvidenceItem | id、incident_id、type、source_ref、content_hash、storage_ref、legal_hold |
| IncidentNotification | id、incident_id、audience、channel、status、sent_at |
| Postmortem | id、incident_id、root_cause、actions、owner_ids、status |

## 11. 管理 API

| 域 | 端点示例 |
|---|---|
| 租户账户 | `GET /ops/tenants`、`GET /ops/tenants/{id}`、`PUT /ops/tenants/{id}/status` |
| 套餐计费 | `/ops/plans`、`/ops/subscriptions`、`/ops/invoices` |
| 资源池 | `/ops/runner-pools`、`/ops/gateways`、`/ops/deployments` |
| 事件状态页 | `GET /ops/status`、`POST /ops/status/refresh`、`GET /ops/incidents`、`GET /ops/incidents/{id}`、`POST /ops/incidents`、`POST /ops/incidents/{id}/acknowledge`、`POST /ops/incidents/{id}/resolve` |
| 可观测性 | `GET /ops/observability/profile`、`GET/POST /ops/observability/slos`、`GET/DELETE /ops/observability/slos/{name}`、`GET /ops/observability/evaluation`、`POST /ops/observability/evaluate`、`GET /ops/observability/alerts`、`GET /ops/observability/alerts/{id}`、`GET /ops/observability/silences` |
| 支持访问 | `GET /ops/support-grants`、`POST /ops/support-grants`、`POST /ops/support-grants/{id}/approve`、`POST /ops/support-grants/{id}/revoke` |
| 备份恢复 | `/ops/backups`、`/ops/restores` |
| 审计 | `GET /ops/audit`、`GET /ops/audit/{id}` |

`GET /ops/observability/profile` 是配置衍生的只读视图，返回当前进程已加载的 `Observability:Profile`、`Observability:ServiceName`、`Observability:MetricIntervalSeconds` 和派生的 Elasticsearch 状态；不提供 `PUT`，Ops Console 不显示保存控件。Profile、服务名和指标间隔只从外部配置读取，修改后必须重启 Operations；`MetricIntervalSeconds` 接受 5～300 的整数并实际配置 MetricReader 导出间隔。旧版本 `observability-profile.json` 不再读取。

状态、事件、可观测性和审计列表返回 `{ items, next_cursor, snapshot_at, matched_total, truncated }`，使用绑定 Operator、规范化筛选、排序、方向、快照和稳定 ID tie-breaker 的 HMAC keyset cursor；列表 `limit` 默认 50且必须在 1～100 之间。审计列表只返回安全摘要，详情只返回封闭类型证据，不返回原始原因或状态快照。事件创建/确认/解决、SLO 新建/更新/删除、显式 SLO 评估、告警确认/解决和 Silence 创建/撤销均要求 `Idempotency-Key`，审计包含已认证 `operator_id`、`action`、`target`、`request_id` 以及原因或证据元数据。已有 SLO 更新必须提供强 `If-Match`，陈旧版本返回 `412 VERSION_CONFLICT`。

所有 Ops API 使用独立 audience、幂等键和运营审计。租户 API 不接受 Operator token，Ops API 也不接受普通租户 token。除 `GET/HEAD/OPTIONS`、`/ops/auth/me` 与纯验证端点 `POST /ops/backup-profile/validate` 外，所有 `/ops` 状态变更请求必须携带 1～200 字符的 `Idempotency-Key`。记录按已认证 `operator_id + method + path + query + key` 隔离，路径在哈希前去除尾斜杠，并仅依据端点路由模板将大小写不敏感的字面段规范为模板大小写；租户 ID 等路由参数值按 Ordinal 保留原始大小写。请求哈希覆盖 actor、方法、路径、查询、请求体、`If-Match`、`X-Resolution` 和会影响语义的请求头。同键同哈希的进行中请求返回 `409 IDEMPOTENCY_IN_PROGRESS`，不同哈希返回 `409 IDEMPOTENCY_CONFLICT`，已完成请求重放原状态码、Content-Type 和响应体并返回 `Idempotency-Replayed: true`。仅确定无副作用的 4xx 失败允许同键重试；5xx、未处理异常和取消保留为 Unknown，同键重试稳定返回 `retryable: false` 的未知结果。InProgress 超过 15 分钟未更新时转为 Unknown，不自动回收；Completed/Failed 终态记录在后续幂等写入时按 24 小时保留期清理。请求体 `Content-Length` 超过 1 MiB 提前拒绝，未知长度流最多读取 1 MiB + 1 字节检测越界。Ops OpenAPI 为状态变更声明必需 `Idempotency-Key`，为租户状态和 BackupProfile 更新声明必需强 `If-Match`，为 SLO upsert 声明条件性强 `If-Match`（新建省略、更新必填）。恢复审批在报告上传前复核 Profile 版本、组件、范围、租户和证据，并通过 `ApprovalAttempted` 与唯一 attempt key 支持同键崩溃核对，不重复上传或审计。

租户与支持授权列表使用服务端白名单筛选、排序和 `limit + cursor` 分页，返回 `items`、`next_cursor`、`snapshot_at`、`matched_total`、`summary`。租户 `summary` 包含全局 `active`、`suspended`、`totalEmployees`、`totalRunners`；支持授权 `summary` 包含全局 `pending`、`active`、`expired`、`revoked`、`total`。汇总忽略当前筛选和分页，但固定在同一快照。游标使用进程随机 HMAC 密钥签名，绑定 Operator、规范化筛选、排序、方向、快照以及最后排序键和稳定 ID tie-breaker；快照成员关系保证并发插入不会进入后续页，删除不会造成 offset 漂移。筛选、排序、方向或 Operator 变化后旧游标返回 `400 INVALID_CURSOR`。

## 12. 验收场景

1. 租户账号无法访问任何 Ops API。
2. 无 support grant 的运营人员无法读取租户业务内容。
3. 只读 grant 不能修改岗位、任务、预算或升级事项。
4. grant 到期后访问立即拒绝，租户可查看访问记录。
5. 运营平台不能读取模型密钥明文或 key 字节。
6. 配额变更通过事件同步到控制面，不产生双写不一致。
7. SRE 可以 drain Runner，但不能直接给 Runner 派租户任务。
8. 暂停租户后，新任务和新模型调用被拒绝，已有数据保留。
9. 状态页不展示租户名称、提示词、源码或消息正文。
10. 备份恢复需要审批，并生成完整校验报告。
11. 自托管模式可以不启动或暴露运营平台。
12. 所有高风险运营操作都有操作者、原因、审批和审计关联。
