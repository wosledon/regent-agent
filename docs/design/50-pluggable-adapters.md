# 50 可插拔外部适配与本地默认

- 版本：v0.1
- 状态：Accepted
- 范围：Provider、模型目录、关系/对象存储、密钥库、外部身份、可观测性、审计锚定、备份与部署组件
- 关联：ADR-0013、03、15、16、17、22、26、27、31、39、43

## 1. 目标与边界

1. 所有依赖远程服务或额外组件的能力必须在组合根通过配置选择，业务模块只依赖稳定端口。
2. 本地默认实现必须可独立运行和测试；选择远程适配但配置不完整时快速失败，不静默回退。
3. 远程适配只实现协议、配置、超时、取消、重试和错误映射；本地已连接真实 Postgres/RustFS 完成部署冒烟，真实 Provider、生产升级和其他外部组件仍未调试。
4. 适配器不得扩大租户、权限、预算、审计或保留边界，也不得把外部内容写入敏感日志。
5. 生产目标仍是 Postgres + 强制 RLS、RustFS/S3、OpenAI/Anthropic 原生端点；本地实现不表述为生产替代。

## 2. 当前适配盘点

| 能力 | 当前实现 | 现有边界 | 需要补齐 |
|---|---|---|---|
| 模型调用 | `IProviderClient` + `LocalProviderClient` + `IProviderRouter` | 默认 auto：有 BYOK 密钥时按 OpenAI/Anthropic 协议和 Provider BaseUrl 走远程，无密钥时走本地；HTTP 适配支持原生 JSON、SSE 流式透传、有界读取和用量提取 | 真实外部契约冒烟待用户密钥验证 |
| 模型目录 | `IModelCatalogSource` + 本地/models.dev 源 | `ModelOperationsService` 通过端口选择，快照保存 raw JSON/checksum；models.dev 解析全部 OpenAI-compatible/Anthropic-compatible 供应商，支持按供应商接入与导入 | 自动分档与第三方调用路由后置 |
| 关系存储 | EF Core SQLite/Postgres 分支 | Provider 显式校验；所有环境 PostgreSQL 启动只读校验 SchemaVersion 9、精确列契约、vector/ltree 对象、全部租户表强制 RLS/策略和运行角色边界，禁止建表/版本引导/种子；仅 SQLite/InMemory Development 初始化 | 生产事务、并发和升级集成测试未执行 |
| 记忆向量 | `IMemoryVectorStore` + JSON/Postgres 适配 | 有效 Provider 为 Postgres 时使用 Npgsql/pgvector；SQLite/InMemory 或 `Storage:UseInMemory=true` 使用 JSON；Postgres 失败不回退 | claim、Finding、图谱、纠错、影响和上下文绑定仍为 JSON 本地模块 |
| 对象存储 | `IObjectStore` + 本地/S3 适配 | `Storage:ObjectProvider` 在组合根选择 Local 或 S3，S3 保存 checksum 元数据；自定义 endpoint 使用 `AuthenticationRegion`，PUT 禁用 aws-chunked 以兼容 RustFS | 本地真实 RustFS 上传、读取和导出校验已验证；生产备份/恢复未执行 |
| Gateway 密钥 | `IKeyVault` + 本地文件/Postgres 密钥库 | `Gateway:KeyVault:Provider` 选择 local 或 postgres；Postgres 使用信封加密、强制 RLS 和租户事务作用域 | 真实 Postgres/外部 KMS 按约束不调试 |
| 外部身份 | `IExternalIdentityProvider` + 本地/GitHub/OIDC 适配 | `Identity:Mode` 选择 local 或 remote；授权事务绑定 state/PKCE/nonce，OIDC 支持 code 交换与 JWKS 校验，GitHub 读取已验证邮箱；远程登录要求邀请并持久化 subject 绑定 | 真实 IdP、required SSO/紧急恢复和组策略按约束不调试 |
| 可观测性 | `RegentAgent.Observability` + OpenTelemetry SDK | 四个服务通过 Profile 选择 off/local/otlp/elastic；启用 ASP.NET Core/HTTP 仪表、严格日志/Trace 脱敏和 5 秒导出超时；elastic 支持 ES 9.2+ 原生 OTLP 直连 | 本地真实 ES logs/metrics/traces 已验证；生产 TLS、权限、ILM 与 24 小时 soak 未执行 |
| 审计锚定 | `IAuditAnchorStore` + 本地/对象存储适配 | `Audit:AnchorProvider` 选择 Local 或 ObjectStore，检查点写入后可按租户和序号验证 | 真实外部锚定服务按约束不调试 |
| 备份 | Python manifest + 可选 S3 上传/恢复 | 默认本地，`--target s3 --target-uri` 或 `s3://` 恢复；未安装 boto3 时 fail fast | 真实 S3/NAS 连通性按约束不调试 |
| 部署 | Compose 可选 Profile | 默认 SQLite/本地；`postgres`、`rustfs`、`observability` 显式启用；远程 Gateway 和生产 Runner 缺少共享凭据时 fail closed；本地六个应用容器已复用既有 Postgres/RustFS/Elasticsearch 运行 | 不可变 Tag、systemd、生产升级和回滚未演练 |

## 3. 统一选择规则

- 配置节使用 `Mode`、`Provider` 或 `Profile` 明确选择，默认值必须是本地模式。
- 组合根是唯一读取外部 endpoint、凭据引用和组件开关的位置；领域服务不读取 `IConfiguration`。
- 每个适配器暴露 `CanHandle` 或由工厂按配置分派；同一租户内不允许模糊匹配。
- 远程适配必须校验 HTTPS、endpoint allowlist、超时、取消和最大响应大小；禁止访问私网或元数据端点，除非显式允许。
- 秘密只通过环境、secret 文件或密钥系统注入；配置中只保存 `secret_ref`。
- 外部调用失败保留最近有效本地状态并标记 `Stale`，不得用空数据覆盖权威状态。

## 4. Provider 与模型目录端口

```csharp
public interface IProviderClient
{
    string Provider { get; }
    bool CanHandle(string provider, string protocol);
    Task<ProviderResponse> CompleteAsync(ProviderRequest request, CancellationToken cancellationToken);
}

public interface IModelCatalogSource
{
    string SourceId { get; }
    Task<CatalogSnapshot> FetchAsync(DateOnly snapshotDate, CancellationToken cancellationToken);
}
```

- Gateway 已实现 `IProviderRouter`，按 `Gateway:ProviderMode=local|remote` 和端点协议选择 OpenAI、Anthropic 或 Local 客户端。
- 远程客户端接收并透传 provider 原生 JSON，只注入实际 model 和密钥；成功响应和原生错误响应保持 provider 形状，并使用有界超时、重试和 `Retry-After`。
- models.dev 适配保存原始响应、checksum、获取时间和解析结果；失败时保留最近有效快照，本地源与远程源使用同一快照契约。
- 本地源与远程源使用同一快照契约，价格字段保持 `models.dev`/`manual` 来源和 `Unpriced` 语义。

## 5. 存储与密钥端口

- `IObjectStore` 保持为对象字节端口；生产适配直接使用 S3 SDK/RustFS endpoint，不新增业务存储抽象。
- 组合根根据 `Storage:ObjectProvider=Local|S3` 选择实现；S3 配置包含 endpoint、bucket、region、forcePathStyle 和凭据引用。
- EF Core 根据有效 `Storage:Provider=Sqlite|Postgres|InMemory` 选择关系提供程序；`Storage:UseInMemory=true` 强制本地开发路径。Postgres 在 Development/Production 都只读验证 SchemaVersion 9、精确列契约、vector/ltree 对象、全部租户表 RLS/策略和运行角色边界；本地 bootstrap 仅限 SQLite/InMemory Development。
- `IMemoryVectorStore` 是记忆向量的租户边界；只有有效 PostgreSQL 路径注册 `PostgresMemoryVectorStore`，其他路径保留 `JsonMemoryVectorStore`。Postgres 适配每次操作设置事务级 `app.tenant_id`，并以显式 claim 候选集合执行 pgvector 余弦搜索。
- `IKeyVault` 保持为 Gateway 密钥端口；本地文件实现用于开发，Postgres 实现使用独立角色、`keyvault` schema 和 RLS。
- 主密钥永不进入数据库或备份对象；Postgres 密钥库只存密文、包装数据密钥和版本元数据。

## 6. 外部身份端口

```csharp
public interface IExternalIdentityProvider
{
    string Provider { get; }
    Task<ExternalIdentityResult> AuthenticateAsync(ExternalIdentityRequest request, CancellationToken cancellationToken);
}
```

- 本地适配器使用显式测试 issuer/subject；GitHub 适配实现 Authorization Code + PKCE、state 和已验证邮箱。
- OIDC 适配实现 discovery/JWKS、issuer+sub、audience、nonce、state、acr/amr 和邀请匹配。
- 远程身份不可用时 fail closed；已有本地会话按自身有效期继续，不静默回退本地密码。
- 外部 subject 不可变，邮箱只用于首次邀请或已验证唯一合并。

## 7. 可观测性、锚定与备份

- 使用 OpenTelemetry SDK 和统一启动扩展实现 `off/local/otlp/elastic` Profile；Elastic 通过 OTLP/Collector 接入，不写业务数据库。
- `local` 使用控制台/文件导出，`otlp` 使用配置 endpoint，`elastic` 使用可选 Collector/APM 拓扑；遥测故障不得阻塞业务。
- `IAuditAnchorStore` 负责检查点锚定和验证；本地 JSONL 为开发实现，HTTP/对象存储为可选远程实现。
- `IBackupTarget` 负责备份对象写入、读取、校验和删除；本地目录为默认，S3/NAS/外置盘通过配置选择。
- 备份默认关闭；未配置目标时恢复返回 `not_configured`，不得伪造 RPO/RTO 或成功状态。

## 7.1 Agent 身份配置

- ControlPlane 与 Gateway 使用同一 `AgentIdentity:KeyPath` 或秘密系统注入的同一 `SigningKey`。
- 本地默认在仓库根目录 `data/secrets/agent-token.key` 生成 32 字节密钥，文件权限仅所有者可读写。
- Compose 通过 `agent-identity-data` 卷共享密钥，生产必须使用外部秘密挂载或轮换策略。
- Token 默认 15 分钟，audience 分为 `regent-agent` 与 `regent-gateway`，ClockSkew 默认 60 秒。

## 8. 配置草案

```yaml
gateway:
  providerMode: local
  providers:
    openai:
      baseUrl: https://api.openai.com/v1
      timeoutSeconds: 120
    anthropic:
      baseUrl: https://api.anthropic.com/v1
      timeoutSeconds: 120
modelCatalog:
  mode: local
  modelsDevUrl: https://models.dev/api.json
storage:
  provider: Sqlite
  objectProvider: Local
  s3:
    endpoint: http://rustfs:9000
    bucket: regent-artifacts
    forcePathStyle: true
observability:
  profile: local
  otlpEndpoint: http://collector:4317
audit:
  anchorProvider: local
backup:
  target: local
  enabled: false
```

## 9. 验证要求

- 单元测试使用 fake HTTP handler、内存/临时文件和测试替身，不依赖真实组件。
- 配置测试覆盖默认本地模式、远程模式缺少 endpoint/secret、非法协议和未知 Provider。
- 契约测试覆盖 OpenAI/Anthropic 原生请求字段、响应、429、5xx、超时和取消。
- 存储测试覆盖对象键越界、checksum、幂等上传、下载权限和删除传播。
- 身份测试覆盖 state/nonce 不匹配、issuer/audience/subject 校验、邀请缺失和 fail closed。
- 可观测性测试覆盖 Profile 选择、redaction、Exporter 故障降级；备份测试覆盖默认关闭和目标校验。

## 10. 实施顺序

1. Provider 路由、原生 HTTP 客户端和 models.dev 目录源。
2. S3/RustFS、Postgres keyvault、GitHub/OIDC、OpenTelemetry、审计锚定和备份目标。
3. 更新 Compose Profile、配置样例和运维文档。
4. 按 01～49 设计逐模块审计，修复协议、状态机、权限、数据边界和失败语义偏差。
