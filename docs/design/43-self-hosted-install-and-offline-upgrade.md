# 43 自托管安装与离线升级

- 版本：v0.4（升级计划、Expand/Contract、回滚演练、脏树源码清单与浏览器遥测全局限流边界已实现）
- 范围：Tag 源码安装、Compose/systemd、脚本、许可证、离线缓存和升级恢复
- 对应需求：FR-087、BR-148、BR-149、BR-150、BR-151
- 对应缺口：G-58

## 1. 范围

- 自托管只使用 GitHub 版本 Tag 源码。
- 使用 Docker Compose + systemd。
- 仓库提供简单安装、升级、校验和回滚脚本。
- 直接使用 Apache-2.0。

不提供：

- 二进制安装器或 GUI 安装器。
- 一键安装包。
- License Key、激活服务器或电话回拨。
- 自动更新检查、下载或安装。
- 完整离线安装包。
- 完全断网模型推理。

## 2. 前置条件

- 支持的 Linux 发行版。
- Docker Engine 和 Docker Compose。
- systemd。
- Git。
- 足够的 CPU、内存、磁盘和数据卷空间。
- 安装与依赖构建阶段可出站 HTTPS 访问 GitHub、依赖源和模型 Provider；应用运行期的界面字体已自托管，不需要访问 Google Fonts。

安装脚本必须检查：

- 操作系统和 Docker/Compose 版本。
- 端口冲突。
- 数据目录权限。
- 磁盘空间。
- 必需环境变量。
- 秘密文件权限。
- 版本 Tag 和 commit。

## 3. 在线安装

```text
git clone repository
git checkout vX.Y.Z
cp .env.example .env
填写非秘密配置和 secret_ref
./scripts/install.sh
  → 校验前置条件
  → 生成本地 secret 文件
  → docker compose --env-file /dev/null -f compose.yaml build
  → 初始化数据卷
  → 执行初始化迁移
  → docker compose --env-file .env -f compose.yaml -f compose.production.yaml run --rm -T --no-deps production-config-guard
  → docker compose --env-file .env -f compose.yaml -f compose.production.yaml config --quiet
  → docker compose --env-file .env -f compose.yaml -f compose.production.yaml up -d
  → health / ready / smoke
```

- 安装脚本不能静默下载浮动版本。
- 生产必须固定版本 Tag。
- 初始化迁移与日常启动分离。
- 安装日志不得包含秘密。
- 失败时保留诊断信息并返回非零退出码。
- 生产 ControlPlane 必须配置 `Runner__Token` 与 `Metering__Token`；Gateway 必须配置 `Gateway__AdminToken`、`Gateway__ControlPlaneUrl` 和 `Gateway__MeteringToken`（Compose 复用 `Metering__Token`），否则启动失败。生产 overlay 还要求非默认 Postgres 用户和密码、RustFS/S3 凭据、独立且已迁移的非 superuser `CONTROLPLANE_POSTGRES_DSN`、独立的 `Gateway__KeyVault__ConnectionString` 和 base64 编码的 32 字节 `Gateway__MasterKey`；`production-config-guard` 拒绝空白、首尾空白、已知开发 Postgres/RustFS 凭据及 DSN 内嵌的已知开发凭据，Gateway keyvault 固定使用 Postgres、`Gateway__KeyVault__RequireTls=true` 且 DSN 必须为 `SslMode=VerifyFull`；主密钥必须通过下条的熵健全性校验。开发 Postgres 凭据只由基础 Compose 或用户 secret 注入，镜像内的 `appsettings.json` 不保存密码。捆绑 Postgres 的初始化用户只用于 bootstrap/迁移，不得作为应用 runtime DSN；两个 runtime DSN 的有效用户名都不得等于 `POSTGRES_USER`，且 ControlPlane 与 Gateway 必须使用不同用户名和不同 DSN。
- `Gateway__MasterKey` 必须由 CSPRNG 生成，例如 `openssl rand -base64 32`。guard 与 Gateway 使用同一套熵健全性规则：canonical base64（正确 padding、无空白、重新编码一致）解码后恰好 32 字节、置位位数在 64～192 之间、任一字节最多出现 16 次且至少包含 8 个不同字节；因此会拒绝全零、单字节重复、31 个零字节加 `0x01`、23 个零字节加 9 个 `0xFF`、16 个零字节加 16 个 `0xFF` 以及其他近常量或低/高汉明重量样本。Gateway 在启动、readiness 和首次 keyvault 操作前解析并校验配置密钥或密钥文件。该检查不证明随机性，也不能替代 CSPRNG。
- 两个 runtime DSN 在重复字段检测前按 Npgsql 10 关键字属性名、显示名和同义词统一大小写与首尾空白，并映射 `User Name`、`UserID`、`User ID`、`UID`、`Server`、`DB`、`PSW`、`PWD`、`Load Balance Timeout`、`Replication Mode` 等显式别名；不支持的 `User` 别名、未知关键字、任一有效字段的别名重复和 URI 形式 DSN 都会被拒绝。guard 对接受的值执行保守类型/枚举校验，保证 guard PASS 的 DSN 能被 Npgsql 10 解析。ControlPlane 与 Gateway 启动时还共用严格 validator，并再次调用 Npgsql parser，直接生产启动不能绕过重复/别名/未知关键字检查。
- Gateway 用量投影队列持久化到 `Gateway__UsageProjectionPath`，ControlPlane 不可用时保留事件并退避重试，不静默丢弃。
- Operations 的 `Services:ControlPlane` 与 `Services:Gateway` 为可选 readiness 地址；空白表示未配置，非空值必须是带长度上限且无 userinfo、query、fragment 或控制字符的绝对 HTTP(S) URL，启动时拒绝非法值且不回显。Compose 使用 `http://controlplane:8080` 与 `http://gateway:8080`；`Operations:DeploymentId` 对应 `Operations__DeploymentId`，由 `DEPLOYMENT_ID` 提供，默认空。
- Production 的 Operations 浏览器入口使用同源反向代理时，保持 `Operations:AllowedOrigins` 为空并通过 `Operations__PublicOrigin` 配置精确 HTTPS origin（例如 `https://ops.example.com`）。服务端只用该配置校验浏览器 `Origin`，不信任任意 `Host` 或未经配置验证的 forwarded headers；缺少该配置时 Production 启动失败，跨源请求仍返回 `403 ORIGIN_NOT_ALLOWED`。
- 生产构建使用 `docker compose --env-file /dev/null -f compose.yaml build`，不读取 `.env` 或生产 overlay；运行期校验先执行 `production-config-guard`，再使用 `docker compose --env-file .env -f compose.yaml -f compose.production.yaml config --quiet`，启动使用同一组文件的 `up -d`，避免自动加载仅限本机的 `compose.override.yaml`。`compose.production.yaml` 将四个后端全部设为 `Production`、关闭 demo 登录、强制 Postgres/S3/Postgres keyvault、清除 Development CORS origin，并要求非空 token/凭据、精确 HTTPS `CONTROLPLANE_FRONTEND_ORIGIN` 与 `OPERATIONS_PUBLIC_ORIGIN`。guard 拒绝空白、首尾空白、已知开发凭据、DSN 内嵌开发凭据、bootstrap/共享 runtime 身份、非 `VerifyFull` keyvault TLS、非 canonical base64 或低熵主密钥、非精确/回环 HTTPS origin，以及归一化后相同的两个公开 origin；`CONTROLPLANE_FRONTEND_ORIGIN` 同时作为 `Frontend__TenantUrl`，生产外部登录回调缺失该配置时失败关闭而不是跳转 localhost。`up` 通过依赖关系强制 guard 成功。overlay 移除 Postgres、RustFS、Collector 和全部后端服务的宿主端口发布；两个前端端口只绑定 `127.0.0.1`，同源代理继续访问容器内的 `operations:8080`。
- 四个后端的可观测性 Profile 是配置衍生的只读视图。`Observability__Signals__Metrics/Logs/Traces`、`Sampling`、`Redaction`、`Profile`、`MetricIntervalSeconds`、OTLP endpoint、Elasticsearch endpoint/凭据和 `ServiceVersion` 都由生产 Compose 转发；修改后必须重启服务。`MetricIntervalSeconds` 接受 5～300 的整数并实际控制指标导出间隔，旧 `observability-profile.json` 不再读取。

## 4. 仓库脚本

- `install.sh`：首次安装。
- `upgrade.sh`：指定目标 Tag 升级。
- `validate.sh`：配置、Compose、磁盘和端口检查。
- `rollback.sh`：恢复上一版本镜像或 Tag。
- `status.sh`：查看服务、版本和健康状态。

脚本只封装既有流程，不创建新的控制面或自动更新机制。

## 5. 许可证与遥测

- 第一方代码、脚本、文档和模板使用 Apache-2.0。
- 安装和运行不需要激活。
- 不向 Regent 发送安装遥测或电话回拨。
- 保留 `LICENSE`、`NOTICE`、SBOM 和第三方许可清单。
- 第三方依赖、模型和数据保留各自许可证。

## 6. 更新

- 不自动检查 GitHub 新版本。
- 不自动下载或安装更新。
- 用户自行选择版本 Tag。
- 升级必须显式指定目标 Tag。
- 禁止使用 `main`、浮动分支或 `latest` 作为生产版本。
- 更新说明和兼容矩阵随 Tag 提供。

## 7. 离线安装与升级

当前不提供官方完整离线包，只支持用户自备缓存：

- 版本 Tag 源码快照。
- 基础镜像缓存。
- NuGet、npm 等依赖缓存。
- 漏洞数据库和 models.dev 快照。
- 许可证和 SBOM 数据。

离线规则：

- 设置 `OFFLINE=1` 后禁止联网回退。
- 安装前检查所有缓存和校验值。
- 缺少依赖时快速失败并列出缺失项。
- 不得把缓存缺失当作成功。
- 缓存校验失败时拒绝构建。
- 不承诺不同主机位级一致的构建结果。

由于模型运行只支持云端 Provider，完全断网时无法执行模型推理；离线只能完成控制面安装、已有数据查看和本地管理操作。

## 8. 升级流程

```text
指定目标 Tag
  → 校验兼容矩阵和前置条件
  → Drain
  → 按 BackupProfile 备份或记录跳过
  → Expand Migration
  → Deploy
  → Smoke
  → Resume
  → Contract
```

- 构建失败不切换运行版本。
- 迁移失败停止发布。
- Smoke 失败按既有规则回滚或前滚。
- Contract 后禁止应用回滚。
- 备份默认关闭，跳过时记录风险接受。

## 9. 失败恢复

- 保留当前 Tag、上一版本 Tag 和本地镜像 ID。
- 优先复用上一版本镜像。
- 旧镜像不存在时从上一 Tag 重新构建。
- 数据库按 Expand/Contract 边界决定回滚或前滚。
- 失败不删除旧数据卷、旧源码或旧构建记录。
- 恢复后执行健康检查和最小 smoke。
- 失败日志、诊断包和审计不得包含秘密。

## 10. 安全

- 安装脚本不使用 `sudo` 执行不可信下载内容。
- 下载源码时校验 Tag、commit 和校验值。
- 第三方 Action、基础镜像和依赖固定版本或 digest。
- secret 文件最小权限，不进入 Git、镜像和日志。
- 自托管默认不暴露运营平台。
- 生产 Operations 必须设置非空 `Telemetry__IngestToken`。Compose 在运行期将同一个值传给 Operations 和两个前端 nginx 容器；nginx 模板仅向 `/telemetry/` 上游注入 `X-Regent-Telemetry-Key`，不得把该值放入 `VITE_*`、静态资源、镜像层或 Git。Token 最多 256 字符，且只允许 `A-Z a-z 0-9 . _ ~ + / - =`；Development 允许为空，Production 和 `compose.production.yaml` 要求非空。nginx 自定义入口和 Operations 启动时都会拒绝非法值，模板使用带引号的值，Development 的空默认值可以生成合法 nginx 配置。CI 使用 Dockerfile 构建两个前端镜像，并针对构建产物运行 nginx 校验，覆盖真实自定义入口、打包模板、envsubst 过滤和 Token 渲染。轮换时同时更新 Operations 与代理并重启相关容器。
- 公开浏览器遥测只用于诊断：代理共享秘密不是调用方认证，样本由服务端标记为不可信，仅接受 `api.request`、`browser.error`、`web.page_view`、`web.vital.lcp`、`web.vital.cls`、`web.vital.inp`，且不参与权威 SLO 评估或告警同步。nginx 按直接对端 IP 默认限制每秒 2 请求、突发 5、最多 4 个并发连接；Operations 未配置显式可信代理时按全局固定窗口默认限制每分钟 60 请求（`Telemetry__BrowserRateLimitPermitLimit=60`、`Telemetry__BrowserRateLimitWindowSeconds=60`），不读取或信任任意 `X-Forwarded-For`；宿主机反向代理后的全部客户端共享该配额，超限返回 `429`。pending 遥测默认上限为 1000 批次、50000 样本、16 MiB 载荷、24 小时年龄，终态批次保留 24 小时；已提交样本另有默认 100000 条总量硬上限，超限返回 `503 TELEMETRY_BACKPRESSURE`。样本仍按 30 天窗口清理，超过窗口的 pending 意图恢复时隔离且不重新写入样本。浏览器摄入会先只读校验 SLO/Alert/Silence 存储，损坏时返回脱敏 `503`；成功摄入后触发有界 pending 恢复，未完成或隔离持久化失败的意图样本在解决前不参与评估。升级前没有不可信标记的历史浏览器样本无法可靠识别，运维必须在依赖历史 SLO 前人工隔离或清除这些数据。
- 安装脚本不得关闭防火墙或降低 Docker 安全配置。

## 11. 实体

- `InstallRun`：主机、Tag、commit、前置检查、步骤和结果。
- `OfflineCacheManifest`：源码、镜像、依赖和校验值。
- `UpgradeRun`：目标 Tag、备份策略、迁移、部署、Smoke 和恢复结果。

## 12. 指标

| 指标 | 目标 |
|---|---:|
| 空白主机安装成功率 | 100% |
| 非 Tag 生产部署次数 | 0 |
| 自动升级次数 | 0 |
| 离线依赖静默缺失次数 | 0 |
| 升级失败后旧版本可用率 | 100% |
| 安装日志秘密泄漏数 | 0 |

## 13. 测试场景

1. 空白 Linux 主机按文档安装成功。
2. Docker 或 Compose 版本不足时快速失败。
3. 端口冲突时安装不继续。
4. secret 文件权限过宽时拒绝启动。
5. 未指定版本 Tag 时拒绝生产安装。
6. 浮动分支或 latest 被拒绝。
7. 安装日志不包含秘密。
8. 安装不需要激活或电话回拨。
9. 系统不自动检查或安装更新。
10. 离线模式缺少基础镜像时快速失败。
11. 离线模式缺少 NuGet/npm 缓存时快速失败。
12. 离线模式不会联网回退。
13. 完全断网时明确提示模型推理不可用。
14. 构建失败保留旧运行版本。
15. 迁移失败停止升级。
16. Smoke 失败可回滚或前滚。
17. Contract 后禁止应用回滚。
18. 备份关闭时记录风险接受。
19. 回滚优先复用旧镜像 ID。
20. 回滚后健康和 smoke 通过。

## 14. 验收场景

1. 自托管只需 Tag 源码、Compose 和仓库脚本。
2. 无二进制安装包、激活和自动更新。
3. 离线缓存缺失必须可见且快速失败。
4. 完全断网不承诺模型推理。
5. 升级失败保留旧版本并按既有边界恢复。
6. 安装、升级和回滚均无秘密泄漏。

### 14.1 当前脚本边界

- `scripts/verify-release.py` 生成绑定 Tag、commit、schema、lockfile、LicenseInventory、SBOM 和迁移哈希的 ReleaseManifest；dry-run 不要求创建 Tag。
- `scripts/source-manifest.py` 对 release-critical 已跟踪和未跟踪文件生成确定性 SHA-256 JSON 清单，显式排除 `.env`、`compose.override.yaml`、运行时数据、依赖和构建产物；它不读取或修改 Git 索引，用于在正式 commit/Tag 前寻址已验证脏树，不替代发布身份。
- `scripts/plan-upgrade.py` 只接受不可变 `vMAJOR.MINOR.PATCH` Tag，校验 N/N-1 兼容、备份或风险接受，并生成 Drain/Backup/Expand/Deploy/Smoke/Resume/Contract 顺序。
- `deploy/sql/controlplane-003-contract.sql` 是显式 Contract 门禁：必须已完成 Expand、Smoke 并设置 `regent.allow_contract=on`，否则拒绝执行。
- `scripts/upgrade-drill.py` 覆盖成功、Deploy 失败、Smoke 失败和 Contract 失败；Contract 前允许恢复旧镜像/Tag，Contract 后只能前滚纠正迁移。
- 所有升级与迁移脚本均提供 dry-run；本地已构建并运行六个应用容器，复用既有 Postgres/RustFS 完成注册、租户隔离、RLS 和导出冒烟，但未执行真实生产升级或回滚。
- `scripts/configure-elasticsearch.py` 校验并配置本地 ES 原生 OTLP 端点、单节点 0 副本和索引模板；凭据只从环境变量读取，不写入仓库。

### 14.2 Operations 状态与部署画像边界

- 认证 `GET /ops/status` 与 `POST /ops/status/refresh` 只返回最小部署画像：可选部署 ID、宿主环境名、Operations 程序集 informational version、`json_files` 存储类型和读取时间；不读取发布 Tag 或 ReleaseManifest，也不返回路径、URL、主机名、连接串或秘密。
- 当前 readiness 仅覆盖 Operations 本地进程、Operations JSON 文件系统，以及可选配置的 ControlPlane/Gateway `/health/ready`。容量、Runner、Postgres 和 ObjectStore 探针后置。
- 独立部署组件版本清单、`GET /ops/deployment-profile` 和运行时 `ReleaseManifestReader` 后置；`scripts/verify-release.py` 生成发布 manifest 不代表 Operations 已加载或验证它。
- RTO、异地恢复与 offsite 备份有效性后置，状态或部署画像不得作为这些能力的证明。
