# 17 可观测性与测试基线

- 版本：v0.9（浏览器遥测代理密钥注入、有界 pending 意图、启动失败后恢复、未决意图评估隔离、存储语义校验、SDK 重试、存储超时、legacy 信任迁移与全局后端限流边界已验收）
- 范围：OpenTelemetry、可插拔 Profile、Elastic Stack、Kibana APM、SLO、错误预算、告警、测试与容量/混沌门禁
- 对应需求：FR-059、BR-056、BR-057、BR-058
- 对应缺口：G-21、G-22

## 1. 目标与边界

- 四个服务和两个前端统一接入 OpenTelemetry SDK，Exporter 按 Profile 启用。
- 自托管默认 `local`，不强制部署额外遥测组件。
- Elastic Stack 是可选完整后端，不是业务或审计权威源。
- Postgres 审计和账本始终是事实来源。
- 可观测性数据不得泄漏 Prompt、源码、密钥、敏感工具参数或密封评测集。
- 遥测后端故障不得阻塞核心业务。

## 2. Profile 与部署

| Profile | 组件 | 默认场景 |
|---|---|---|
| `off` | 不启用 Exporter | 极简或资源受限 |
| `local` | stdout/journald、Docker 或轮转文件日志 | 自托管默认 |
| `otlp` | 用户已有 OTLP 后端 | 已有监控平台 |
| `elastic` | Elasticsearch 9.2+ 原生 OTLP、Kibana；Collector/APM Server 可选 | 完整可观测性 |

```yaml
observability:
  profile: local
  signals:
    metrics: false
    logs: true
    traces: false
  metricIntervalSeconds: 15
  sampling: 0.1
  redaction: strict
```

- 指标、日志和追踪可独立开关。
- Profile、服务名和 `MetricIntervalSeconds` 在启动时从外部配置读取，修改后重启生效，不做热切换。`MetricIntervalSeconds` 接受 5～300 的整数并实际配置 MetricReader 导出间隔。
- Operations 的 `GET /ops/observability/profile` 是配置衍生的只读视图，不提供运行时保存端点；Ops Console 明确提示修改外部配置并重启。旧 `observability-profile.json` 不再读取。
- Elastic 组件放入可选 Compose Profile，默认不启动：

```bash
docker compose up -d
docker compose --profile observability-elastic up -d
```

生产自托管显式使用 `docker compose --env-file .env -f compose.yaml -f compose.production.yaml ...`，避免自动加载仅限本机的 `compose.override.yaml`。生产 overlay 将 ControlPlane、Gateway、Runner 和 Operations 全部设为 `Production`，并把 `Observability__Signals__Metrics/Logs/Traces`、`Observability__Sampling`、`Observability__Redaction`、`Observability__Profile`、`Observability__MetricIntervalSeconds`、`Observability__OtlpEndpoint`、Elasticsearch endpoint/凭据和 `Observability__ServiceVersion` 转发到四个服务；`otlp` 与 `elastic` Profile 的端点/凭据由应用启动校验。生产构建单独使用 `docker compose --env-file /dev/null -f compose.yaml build`，不需要运行期 origin/token。overlay 还要求非空 `Telemetry__IngestToken`、精确 HTTPS `CONTROLPLANE_FRONTEND_ORIGIN` 与 `OPERATIONS_PUBLIC_ORIGIN`，并移除全部后端服务的宿主端口发布。

Elastic Profile 支持两种拓扑：

```text
直连模式（Elasticsearch 9.2+）：
Regent-Agent services
  → OpenTelemetry SDK（HTTP/protobuf）
  → Elasticsearch /_otlp/v1/{logs,metrics,traces}
  → Kibana

 Collector 模式（需要额外转换或缓冲时）：
Regent-Agent services
  → OpenTelemetry SDK
  → OTel Collector / Elastic Agent
      ├─ Metrics → Elasticsearch
      ├─ Logs    → Elasticsearch
      └─ Traces  → APM Server → Elasticsearch
  → Kibana
```

- 仅 Kibana 可按需暴露，Elasticsearch 和 APM 不直接暴露公网。
- 启用认证、TLS、最小权限和 ILM 保留策略。
- 基础镜像尽量按 digest 固定，本地构建镜像 ID 纳入 LocalBuild 和 ReleaseManifest。

## 3. 信号清单

| 域 | 指标 |
|---|---|
| API | QPS、错误率、P95/P99、限流 |
| 调度 | 排队、认领成功率、租约过期、重试 |
| 消息 | Outbox 积压、投递延迟、Inbox 重复、死信 |
| 模型 | 调用量、Token、成本、Provider 错误、熔断 |
| 预算 | 预留、结算延迟、超限拒绝、对账差异 |
| RustFS | 上传成功率、P95、PendingUpload 年龄、孤儿对象 |
| 沙箱 | 启动时间、资源超限、OOM、逃逸拦截 |
| 业务 | 阶段停留、验收通过、返工、内部升级 |
| 备份 | 成功率、大小、RPO/RTO 偏差 |

高基数字段如 `task_id`、`employee_id`、`request_id` 只进入日志和 Trace，不作为全局指标标签。租户级 SLO 通过独立聚合计算。

## 4. 日志

- 使用结构化 JSON。
- 必填：时间、级别、服务、版本、环境、trace_id、span_id、tenant_id、事件名、原因码。
- 任务相关日志可带 task_id 和 employee_id。
- 错误必须可关联到请求、任务或事件。
- 禁止记录 Authorization、API Key、密码、完整 Prompt、模型响应、源码和敏感参数。
- PII 默认遮蔽或令牌化，遥测删除请求必须传播到 Elasticsearch 和本地日志。
- local Profile 写入 stdout/journald 或轮转文件；otlp/elastic Profile 写入对应后端。

## 5. 链路追踪

- 使用 W3C Trace Context。
- ControlPlane、Gateway、Runner、Postgres 调用、Outbox、RustFS 和外部 HTTP 建立 Span。
- Provider Span 只记录模型版本、Token、耗时和状态，不记录内容。
- 正常追踪默认采样 10%。
- 错误、L2/L3、预算、越权和关键发布路径 100% 保留。
- elastic Profile 使用 Kibana APM 展示服务地图、延迟、错误和 Trace 瀑布。
- otlp Profile 是否支持 APM 取决于所选后端。
- off/local Profile 不要求 APM，但日志仍保留可用的 trace_id。

## 6. 默认 SLO

| 服务 | 默认目标 |
|---|---:|
| 控制面 API 月度可用性 | ≥99.5% |
| 普通读 API P95 | ≤300ms |
| 普通写 API P95 | ≤500ms |
| 任务领取响应 P95 | ≤2 秒 |
| 消息消费 P95 延迟 | ≤10 秒 |
| 用量入账 P95 延迟 | ≤60 秒 |
| 审批状态传播 | ≤5 秒 |
| 仪表盘实时状态延迟 | ≤5 秒 |
| Outbox 投递成功率 | ≥99.5% |
| RustFS 上传成功率 | ≥99.5% |
| RustFS 上传 P95 | ≤10 秒，50MB 以内 |
| 任务认领成功率 | ≥99% |

Provider 可用性单独统计，不混入 Regent-Agent 自身 API 可用性。SLO 和错误预算在 elastic Profile 或具备指标能力的 otlp 后端中强制执行；off/local Profile 不要求运行时 SLO。

## 7. 错误预算

- 99.5% 月度可用性对应 30 天约 3.6 小时不可用。
- 1 小时消耗 2% 预算触发 L2。
- 6 小时消耗 5% 预算触发 L2。
- 预算耗尽触发 L3 并暂停非必要发布。
- 连续 30 分钟错误率超过 5% 或任务领取完全不可用触发 L3。
- 预算恢复后仍保留事故和变更记录。
- off/local Profile 不计算运行时错误预算，不影响 Postgres 审计和业务预算控制。

### 7.1 当前本地实现

- Operations 持久化 SLO 定义与遥测样本。SLO 必须显式选择 `Global` 或 `TenantService` 维度；后者要求固定 `tenant_id` 与 `service_name`，指纹由权威维度与 SLO 名称确定性生成，不从样本枚举顺序推断归属。
- 浏览器遥测先完成整个批量的规范化、指标白名单校验和不可信标记，并在任何批次或样本写入前只读校验 SLO、Alert 与 Silence 存储；下游存储损坏或不可用时返回脱敏 `503 STORAGE_UNAVAILABLE`，不能返回 `202`。随后持久化包含幂等键、载荷哈希、确定性样本 ID、原始 `ObservedAt`、样本载荷和 `Pending` 提交状态的批次意图；意图落盘后才通过存储层单次原子替换提交全部样本，并将批次标记为 `Committed`。临时文件与目标文件位于同一目录，写入、取消或替换失败不会留下该批量的部分样本。完整批次落盘后只写入批次终态完成时间，不执行 SLO 评估或告警同步；公开浏览器样本不能创建、升级、降级或解决权威告警。每次成功摄入后会在有未决意图时触发一次有界恢复，使启动存储故障或 SDK 重试耗尽遗留的 pending 批次无需重启或同键重试即可继续恢复。
- 浏览器遥测可携带 1～200 字符的 `Idempotency-Key`。相同键与载荷使用确定性样本 ID，已完成键在 24 小时内直接重放且不重复写入或触发权威评估；不同或更短载荷返回 `409 IDEMPOTENCY_CONFLICT`，且不修改已提交样本。已完成意图超过 24 小时被清理后，如果确定性样本仍存在，相同键重用返回 `409 IDEMPOTENCY_CONFLICT`，不会创建新的 pending 意图。重试或启动恢复会按批次意图校验现有样本 ID、载荷哈希和原始 `ObservedAt`：提交结果未知但样本已完整落盘时只补齐提交状态，不重写样本；样本尚未落盘时使用意图中的原始载荷和时间补齐。样本已提交但完成标记未完成时，启动恢复或相同键重试只补齐批次终态，不重复插入样本，也不执行 SLO 评估。提交结果未知时调用方必须使用相同键与载荷重试。
- 无样本或样本数低于 `MinimumSampleCount`（默认 5）时评估返回 `Unknown`，`actual`、`passed` 与错误预算为 `null`，不创建 L1/L2/L3 告警；样本必须落在 SLO 窗口内。
- SLO 定义支持列表、详情、upsert 与删除；名称、指标、目标、窗口、维度和最小样本数有界校验。更新已有 SLO 必须提供与当前 `Version` 一致的强 `If-Match`，陈旧写入返回 `412 VERSION_CONFLICT`；新名称创建版本 1。活动告警存在时禁止修改指标或维度，避免遗留旧指纹告警。
- `GET /ops/observability/evaluation` 是纯读取，返回带 `evaluated_at` 与 `snapshot_at` 的评估快照，不修改告警或样本；读取过程与样本写入、批次恢复和隔离共用 `sampleGate`，避免在批次读取与样本读取之间发生隔离或清理。只读投影派生当前 `alertId`、级别与 `alertSynchronized`，未同步失败不会显示为 L0。GET 与 POST 共用同一同步谓词，同时校验预期级别、状态与 Silence 有效性、`SloVersion` 和最新权威样本 `TraceId`。`POST /ops/observability/evaluate` 是显式幂等写入，用于同步告警；只有已认证服务端 `RecordSampleAsync` 写入的可信样本可触发内部同步，公开浏览器批次不触发评估或告警同步。
- 告警同步以指纹键为事务锁完成活动告警查询、转换与插入；手动 Resolve 的终态不会被后续评估复活，Acknowledged 不会被评估覆盖。恢复时自动 Resolve 并记录独立恢复说明。
- 告警支持 Firing、Acknowledged、Silenced、Resolved，保留原始影响消息、解决者和历史。Silence 创建/撤销在同一持久化 mutation 中同步更新匹配告警、历史与审计；同一指纹不能存在多个有效 Silence。
- 删除 SLO 时若仍有活动告警返回 `409`；活动告警解决后以删除版本写入 tombstone 与审计，列表和详情不再返回该定义。
- Incident、Alert、Silence 与 SLO 的状态变更先写入持久化 mutation journal，再应用状态并写审计，启动时确定性重放未完成记录；状态应用区分 applied、skipped 与 conflicting。相同状态的幂等重放仍补齐审计，skipped 的陈旧或同版本异值状态只记录 `ops.state_skipped`，不再伪报成功转换；conflicting 状态在删除 journal 前返回 `409 MUTATION_CONFLICT` 并保留记录。审计写入失败不会返回成功，故障注入测试覆盖 Alert、Silence 与 Incident。
- Incident、SLO、Alert、Silence 与评估列表使用 HMAC 签名 keyset cursor，绑定 Operator、规范化筛选、排序、方向、快照、最后排序键和稳定 ID tie-breaker，并返回 `next_cursor`、`matched_total`、`truncated`。评估快照额外保存每个成员的排序键，后续页面不因实时或重算值变化而重新排序。
- 所有人工 Incident、Alert、Silence 与 SLO 变更使用已认证 Operator 身份，并在审计和时间线/历史中保留同一 `X-Request-Id`。
- 两个前端通过共享浏览器遥测 SDK 发送页面路径、Core Web Vitals、API 结果和匿名错误信号；路径去除查询串并将 UUID/数字 ID 替换为 `:id`，不发送 Prompt、响应体、Token 或错误消息。`release` 与样本 `detail` 是显式契约字段，分别持久化到 `TelemetrySample` 并进入 OpenAPI 和幂等载荷哈希，不得静默丢弃。SDK 使用带 `keepalive` 的 `fetch` 为每个批量生成稳定 `Idempotency-Key`；每次请求有 10 秒 `AbortController` 总体超时，网络失败或 408/429/5xx 按指数退避加抖动重试并遵守有上限的 `Retry-After`，总尝试数上限 6、重试年龄上限 5 分钟。初始批量定时器与重试定时器分离；`pagehide` 只立即刷新尚未进入重试的批量，不清除或提前触发 pending 批量的退避/`Retry-After` 截止时间。重试始终复用同一载荷和键，非重试类 4xx、超时/拒绝达到上限或 SDK 释放后停止重放；释放会取消在途请求和两类定时器。CLS 按 1 秒间隔和 5 秒时长划分 session window，累计每个窗口的 layout shift 并上报最大窗口值；队列溢出会丢弃最旧样本，同时通过 `getBrowserTelemetryDiagnostics()` 暴露 `droppedSamples` 与 `overflowEvents`，不静默丢弃。
- 浏览器遥测端点有界批量接收 1～50 个样本，生产模式必须配置 `Telemetry:IngestToken`。随镜像提供的 nginx 配置是运行时模板，由 Regent 自定义入口调用官方 nginx 入口，并通过 `NGINX_ENVSUBST_FILTER` 仅将 `REGENT_TELEMETRY_INGEST_TOKEN` 渲染到 `/telemetry/` 代理的 `X-Regent-Telemetry-Key`；Compose 将同一个 `Telemetry__IngestToken` 运行期注入 Operations 与两个前端代理，秘密不进入 Vite 环境、静态资源或前端代码。CI 对两个 Dockerfile 构建产物执行 nginx 校验，验证真实自定义入口、打包模板和渲染结果，而不是只校验宿主机模板。自定义 nginx 入口和 Operations 启动时都校验 Token 必须为空或最多 256 字符，且只允许 `A-Z a-z 0-9 . _ ~ + / - =`；模板中的值始终加双引号，空默认值渲染为合法配置且不向上游传递秘密。配置后 `X-Regent-Telemetry-Key` 必填且独立于 Operator Cookie，并在 Content-Type、JSON 契约校验、模型绑定和请求体大小处理之前由中间件验证；缺失或无效返回空体 `401`，未配置时该头可选且被忽略。凭据有效时先执行 1 MiB 大小检查，再拒绝非 `application/json` 或 `application/*+json` 的 Content-Type 并返回空体 `415`，因此 `text/plain` 的畸形 JSON 不会被解析为 `400`。畸形 JSON、重复属性或无效批量返回 `400`，超过 1 MiB 返回 `413`，成功返回空体 `202`。
- 公开浏览器遥测是诊断数据，不是权威 SLO 输入。代理注入的共享秘密只区分是否经过受信任代理，不能认证公开调用方；所有浏览器样本由服务端强制标记 `TelemetrySample.Untrusted=true`，调用方不能通过 JSON 字段覆盖。浏览器指标白名单限定为 `api.request`、`browser.error`、`web.page_view`、`web.vital.lcp`、`web.vital.cls`、`web.vital.inp`。nginx 按直接对端 IP 实施每秒 2 请求、突发 5、最多 4 个并发连接，并把下游 `X-Forwarded-For` 固定覆盖为 `$remote_addr`，不拼接或信任调用方提供的值；Operations 未配置显式可信代理时故意实施默认每分钟 60 请求的全局后端固定窗口限流（`Telemetry__BrowserRateLimitPermitLimit=60`、`Telemetry__BrowserRateLimitWindowSeconds=60`），不读取或信任任意 `X-Forwarded-For`。nginx 仍按直接对端实施前置限流；宿主机反向代理后的全部客户端共享该直接对端配额，这是当前明确接受的有界全局保护，而不是未验证的逐客户端限流。边缘超限返回 `429`，超过 1 MiB 返回 `413`，两者均返回 `Retry-After`；运行时校验在真实 nginx 容器中触发两类响应并断言响应头。权威 SLO 计算过滤全部不可信样本，浏览器批次写入和启动恢复都不执行 SLO 评估或告警同步。已认证服务端 `RecordSampleAsync` 仍将样本标记为可信并保留原有评估语义。当前没有可信的逐客户端摄入机制，因此浏览器信号不得用于权威 SLO、错误预算或告警状态；升级前已存在且没有 `Untrusted` 来源标记的历史样本在存储读取时默认标记为不可信并退出权威 SLO 计算；只有显式持久化的可信标记才能参与评估。
- 遥测持久化或评估存储发生 I/O、文件权限、JSON 反序列化损坏或基础设施失败时返回不含路径、堆栈或底层详情的 `503 STORAGE_UNAVAILABLE`；真实 Operator 授权失败仍返回 `403 FORBIDDEN`。启动恢复逐条隔离不可调和或损坏的 pending 批次，记录安全原因码并隔离或跳过；隔离成功后在唯一性所有权检查通过时删除该意图拥有的全部预期样本 ID，避免部分批次或载荷不匹配样本污染后续评估。隔离写入失败按条记录日志并保留 pending 意图供下次重试；在隔离持久化前，该意图的唯一样本 ID 已从评估中排除，因此部分残留样本不会进入 SLO。`Committed` 标记写入失败时样本同样保持未决状态并被排除，直到批次完成或隔离。单条批次或 Alert 存储故障不会中止整个 Operations 宿主；启动时 mutation journal 的存储不可用会延迟恢复，运行时相关写入仍失败关闭。若失败发生在 Alert 创建状态写入之后，现有敏感状态 journal 可能保留需人工核对的 quarantine 记录；批量重试不会盲目重放该记录，也不会重复样本或重复创建当前告警。样本门禁内的存储操作受 `Telemetry:StorageTimeout` 约束；超时或取消后门禁立即释放，但未完成写入会被标记为 unresolved，后续写入 fail closed，避免重叠写入。隔离写入结果不确定时会重新读取批次记录，确认已隔离后清理该意图唯一拥有的样本；后续维护会继续扫描并清理已隔离意图的残留样本。
- pending 遥测意图有硬上限：默认 1000 个批次、50000 个样本、16 MiB 序列化载荷和 24 小时年龄；可通过 `Telemetry:PendingBatchLimit`、`Telemetry:PendingSampleLimit`、`Telemetry:PendingPayloadByteLimit`、`Telemetry:PendingAgeLimit` 调整。已提交样本另有默认 100000 条的保留总量硬上限（`Telemetry:RetainedSampleLimit`），可信服务端样本和不可信浏览器样本共同计数；新写入前先清理过期样本，仍超过上限时返回可重试的 `503 TELEMETRY_BACKPRESSURE`，不会静默丢弃或无限占用存储。新意图会先清理终态记录并隔离超龄意图，超过任一上限返回可重试的 `503 TELEMETRY_BACKPRESSURE`，不创建新 pending 记录；字节计数使用服务端分配的确定性样本 ID 和原始 `ObservedAt`，避免低估实际持久化载荷。已完成或隔离的批次默认保留 24 小时后删除（`Telemetry:TerminalRetention`）；若隔离后的样本清理失败，隔离记录继续永久排除残留意图样本，直到这些样本被删除后才允许终态清理。启动恢复遇到 `Samples=null` 且无匹配已存样本的不可恢复意图时，以 `payload_unavailable` 隔离；早于 30 天样本窗口的意图在恢复或重试时以 `retention_expired` 隔离并删除过期样本，不会重新物化。30 天以上批次完成存储故障回归测试验证 pending 批次和样本仍有界，且终态记录随后被清理。新意图在因 pending 容量拒绝前先执行有界恢复并重新检查容量；重复样本 ID 的歧义意图不建立删除所有权，但其所有不同 candidate ID 都会从权威评估中排除。
- `JsonDocumentStore` 对根字面量 `null`、根非对象、重复键、`null` 文档值和无效映射失败关闭；`TelemetrySample`、`TelemetryBatchRecord`、`OpsMutationRecord` 与 `OpsIdempotencyRecord` 的持久化 key 必须等于其稳定身份。旧版 `telemetry-samples.json` 行没有 `Id`，旧版幂等记录没有 `RecordId`，存储读取适配器仅在身份缺失或为空时从持久化字典 key 回填，绝不生成随机 ID；显式非空身份与 key 不匹配仍失败关闭。SLO、Alert 与 Silence 继续使用既有存储键约定（SLO 名称、Alert/Silence 的 GUID 字符串），由存储层执行结构校验而不新增身份契约。这些语义损坏统一包装为 `JsonStorageException`，API 返回不含路径、键名或底层详情的 `503 STORAGE_UNAVAILABLE`，恢复和保留策略不会误用或误删其他存储键。缺失文件按空存储读取；目标路径是目录、父路径不是目录或文件不可访问时失败关闭，浏览器摄入对 SLO、Alert 与 Silence 的下游存储检查统一返回脱敏 `503 STORAGE_UNAVAILABLE`。
- 租户行动中心只读投影平台或本租户的未恢复告警；Ops Console 提供确认、恢复和 Silence 操作。
- 四个 .NET 服务已通过 `elastic` Profile 直连本地 Elasticsearch 9.5 原生 OTLP 端点；logs、metrics、traces 数据流均为 GREEN，严格脱敏处理器保持启用。
- `scripts/configure-elasticsearch.py` 为单节点本地部署设置 0 副本、更新 OTLP 索引模板并校验三类原生端点；生产多节点部署应使用独立副本和保留策略。
- Operations 提供只读 Elasticsearch 集群、版本、健康和索引状态，Ops Console 可查看数据流文档数与存储大小；状态失败不会阻塞核心业务。

## 8. 告警路由

| 级别 | 路由 | 动作 |
|---|---|---|
| L0 | 指标和日志 | 观察 |
| L1 | 日报 | 汇总轻微异常 |
| L2 | 直接 Leader / 值班负责人 | 告警、唤醒、Runbook |
| L3 | Controller + Boss | 冻结相关动作、升级、事故流程 |

- 告警去重、分组和抑制。
- Silence 必须有过期时间和审批。
- 告警包含影响范围、Runbook、最近变更和 Trace 示例。
- 必须 Ack、记录恢复时间并关联事故。
- 仪表盘通知中心始终保留内部事件，SignalR 只是实时增强。
- 通知投影或实时推送失败不能丢失内部事件，客户端可重新拉取。
- L1～L3 和业务风险进入租户行动中心，按根因去重并显示负责人、SLA、下一步和新鲜度。
- 行动中心只改变站内呈现，不替代源告警、事故或升级状态，详见 [35 租户仪表盘信息架构](./35-tenant-dashboard-information-architecture.md)。

## 9. 保留与访问

| 数据 | 初始保留 |
|---|---:|
| 指标 | 原始样本 30 天，聚合后可长期保留 |
| 日志 | 14 天 |
| 追踪 | 7 天 |
| 审计 | 租户终止后 7 年，不以 ILM 替代 |

- 租户和运营访问分离。
- Kibana 空间和索引权限按角色配置。
- local Profile 使用日志轮转和磁盘上限，otlp Profile 遵守后端保留策略。
- Operations 本地原始遥测样本按 `ObservedAt` 30 天窗口原子清理。pending 意图不得让过期样本永久滞留：超龄意图先隔离，再清理其过期样本；已完成或隔离的批次记录按终态保留期删除，避免存储随时间无界增长。
- 遥测数据不进入普通员工记忆。
- 删除请求按数据治理策略传播。

## 10. 测试分层

| 层 | 工具/方式 | 重点 |
|---|---|---|
| 单元测试 | xUnit | 状态机、权重、预算、权限、评分 |
| 组件测试 | xUnit + 测试替身 | 单模块行为 |
| 集成测试 | 真实 Postgres + RustFS | RLS、事务、Outbox、上传 |
| 契约测试 | 原生 Provider 录制 | OpenAI/Anthropic 语义 |
| E2E | 最小完整部署 | 建岗、招聘、任务、评审、验收 |
| UI | Playwright（TypeScript/JavaScript） | 关键用户路径 |
| 安全 | 自动化扫描与专项用例 | 越权、SSRF、密钥、容器 |
| 许可 | CI 许可证扫描与发布报告 | SPDX、NOTICE、SBOM、未知许可证、copyleft 兼容 |
| 升级 | N-1/N 类生产环境 | Expand、混跑、回滚、恢复 |

CI 使用 GitHub Actions 执行，默认使用 GitHub 托管 Runner。CI 不依赖真实 Provider 才能通过；真实调用只作为可选冒烟测试。所有 Profile 下测试分层和安全门禁均保持有效。

## 11. 覆盖与质量门槛

- 整体行覆盖率 ≥80%。
- 安全、预算、账本、RLS、任务状态机等关键模块 ≥90%。
- 关键业务路径必须有集成测试。
- 破坏性迁移必须有升级和恢复测试。
- 不允许静默跳过失败测试。
- Flaky 测试必须登记负责人、原因和修复期限。
- 覆盖率不能替代断言质量和场景覆盖。

## 12. 容量基线

| 项目 | 目标 |
|---|---:|
| 自托管活跃租户 | 1 |
| 员工 | 20 |
| 最大并行任务 | 40 |
| 任务创建 | 100/小时 |
| 消息 | 1000/小时 |
| 模型请求 | 100/分钟 |
| 突发 | 2 倍持续 15 分钟 |
| 稳定性 | 24 小时 soak |
| 公平性测试租户 | 最多 5 个模拟租户 |

容量数字是单机部署聚合上限，不是每租户分别叠加。Provider 使用可编排模拟服务，覆盖正常、流式中断、429、5xx、高延迟和超长上下文。

队列上限：

| 队列 | 默认上限 | 超限行为 |
|---|---:|---|
| 单租户 Pending Task | 200 | 429，拒绝新任务 |
| 单员工待处理项 | 20 | 停止新派工 |
| 单租户消息积压 | 5000 | 限流并提示重试 |
| Outbox 待投递 | 10000 | 告警并限流非关键写入 |
| 模型在途请求 | 全局 40 / 单租户 10 / 单员工 2 | 排队或 429 |

验证：

- 无跨租户饥饿，单租户连续占用共享槽最多 3 次后让出。
- 其他租户普通 API P95 劣化 ≤20%，合格任务等待 ≤30 秒。
- 预算不超支，任务不重复认领。
- 消息和账本不丢失，队列满时不静默丢弃。
- RustFS 不积压无法恢复的上传。
- Elasticsearch 写入不拖慢业务请求。
- 资源使用在目标硬件内。
- 完整规则见 [44 容量与性能基线](./44-capacity-and-performance-baseline.md)。

## 13. 混沌与故障测试

至少覆盖：

- 随机杀 Runner。
- 杀 Gateway。
- ControlPlane 重启。
- Postgres 连接中断。
- RustFS 不可用。
- elastic/otlp 遥测后端写入失败。
- 网络分区和延迟。
- Outbox 重复、乱序和毒消息。
- 模型流式中断。
- 本地工作区丢失。
- 升级中途失败。

遥测后端故障不得阻塞核心业务；遥测写入使用有界缓冲和降级策略。

## 14. 安全测试

- 跨租户读写拒绝。
- RLS 绕过失败。
- Tool 发现与执行双重鉴权。
- SSRF、路径穿越、符号链接逃逸。
- 日志和 Trace 脱敏。
- 容器权限和挂载隔离。
- 密钥扫描。
- 依赖和镜像漏洞扫描。
- elastic Profile 下 Kibana/Elasticsearch 未授权访问拒绝。
- 评测密封集不可读取。

安全红线问题一票否决，不进入发布候选。

## 15. 发布门禁

所有 Profile 下发布前必须提供：

- 单元、集成、契约、E2E 和 UI 结果。
- 安全扫描结果。
- 容量测试摘要。
- 启用备份组件时的故障恢复演练结果；关闭时不作为发布门禁。
- 已知 Flaky 和例外审批。
- 对应 ReleaseManifest。

| 门禁 | off/local | otlp | elastic |
|---|---|---|---|
| 结构化日志 | 基础 | 完整 | 完整 |
| 运行时 SLO | 不要求 | 视后端能力 | 必须 |
| 错误预算 | 不要求 | 视后端能力 | 必须 |
| APM 链路 | 不要求 | 视后端能力 | 必须 |
| Kibana 样例 | 不要求 | 不要求 | 必须 |

## 16. 验收场景

1. 默认部署使用 local Profile，不启动 Elastic 组件。
2. elastic Profile 按需启动 Elasticsearch、Kibana、APM Server 和 Collector。
3. 指标、日志和追踪可以独立开关。
4. 遥测后端故障不阻塞任务认领。
5. elastic Profile 下日志、指标和追踪可在 Kibana 关联。
6. Trace 不包含 Prompt、源码或密钥。
7. 整体覆盖率低于 80% 时发布失败。
8. 关键模块覆盖率低于 90% 时发布失败。
9. CI 不调用真实 Provider 也能完成。
10. RLS 和跨租户测试使用真实 Postgres。
11. 20 员工、40 并行任务负载通过。
12. 24 小时 soak 无任务、消息或账本丢失。
13. 混沌测试后可从检查点恢复。
14. 升级测试覆盖 N/N-1 混跑和回滚边界。
15. elastic Profile 下 Elasticsearch、Kibana 和 APM 未授权访问被拒绝。
16. off/local Profile 不要求 Kibana、APM 和运行时错误预算。
17. 关闭可观测性后端不降低测试和安全门禁。
18. Profile 修改后重启生效。
19. local Profile 日志可以轮转并受磁盘上限约束。
20. otlp Profile 不启动内置遥测容器。
21. 日志和 Trace 不包含秘密或未脱敏 PII。
22. 普通读 API P95 ≤300ms，普通写 API P95 ≤500ms。
23. 队列达到上限时返回明确背压，不静默丢弃。
24. 模型在途请求按全局、租户和员工上限排队。
25. 单租户压测时其他租户 API P95 劣化不超过 20%。
26. 其他租户合格任务等待不超过 30 秒。
27. 2 倍突发 15 分钟后队列在 5 分钟内恢复。
28. 容量报告绑定版本 Tag、硬件和配置。
