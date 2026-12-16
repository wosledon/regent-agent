# 39 GitHub CI/CD 与本地部署

- 版本：v0.3（SDK/镜像 digest 与脏树来源清单门禁已实现）
- 范围：GitHub 版本 Tag、GitHub Actions 检查、本地 Docker Compose 构建与回滚
- 对应需求：FR-082、BR-134、BR-135、BR-136
- 对应缺口：G-54

## 1. 范围

- 源码、Issue、PR 和版本只使用 GitHub。
- GitHub 只打 `v*` 版本 Tag。
- GitHub Actions 只负责编译、测试、扫描和迁移检查。
- 本地从版本 Tag 检出源码，用 Docker Compose + systemd 构建和运行。
- 默认使用 GitHub 托管 Runner。

不引入：

- GHCR 或其他镜像仓库。
- 镜像发布、远程制品晋升或签名分发。
- Gitea、Forgejo 或 GitForge 适配层。
- Kubernetes 或其他编排器。
- 独立 Staging/Production 环境。
- 多云、多区域部署和 GitOps。

## 2. 分支与 PR

- 主分支保护。
- 员工使用 `agent/{employee_id}/{task_id}` 分支和独立 worktree。
- 提交包含 Conventional Commit、`task_id` 和 DCO `Signed-off-by`。
- 作者不能单独批准自己的变更。
- CI 未通过禁止合并。
- squash merge 后生成不可变主分支 commit。

## 3. GitHub Actions

### 3.1 pull_request

执行：

- 还原依赖和编译。
- 单元、组件和集成测试。
- 真实 Postgres/RustFS 集成测试。
- Provider 契约测试。
- E2E 和 Playwright。
- 安全、秘密、依赖和容器扫描。
- 许可证、NOTICE 和 SBOM 检查。
- 数据库迁移 dry-run。
- 可复现源码清单校验。
- Compose 配置校验。

规则：

- 不构建发布镜像。
- 不推送任何镜像或包。
- 不访问生产秘密。
- Fork 和外部 PR 不获得 Secrets。
- 不使用 `pull_request_target` 执行不可信代码。
- e2e job 只对临时 Development 测试进程设置 `Identity__AllowDemoLogin=true` 和 `Operations__AllowDemoLogin=true`，ControlPlane 继续使用内存存储；这是测试专用 opt-in，不写入生产应用设置、Compose 或部署配置。

### 3.2 main 与版本 Tag

- main 推送运行完整检查。
- `v*` Tag 再次运行发布检查。
- Tag 是唯一发布身份。
- Actions 不发布镜像、安装包或二进制制品。
- GitHub Release 页面最多记录版本说明和检查结果，不承担制品分发。

## 4. 本地构建

前置条件：

- Docker Engine 和 Docker Compose。
- systemd。
- Git 和对应 Tag 的源码。
- 本地依赖缓存或网络访问。
- 本地 secret 文件或密钥系统引用。

流程：

```text
git fetch --tags
git checkout vX.Y.Z
校验 commit 和 Tag
docker compose --env-file /dev/null -f compose.yaml build
生成本地 SBOM 和构建记录
执行既有 Drain / Backup / Expand / Deploy / Smoke / Resume / Contract
docker compose --env-file .env -f compose.yaml -f compose.production.yaml run --rm -T --no-deps production-config-guard
docker compose --env-file .env -f compose.yaml -f compose.production.yaml config --quiet
docker compose --env-file .env -f compose.yaml -f compose.production.yaml up -d
```

- 不在 CI 中构建发布镜像。
- 本地 Compose 使用版本 Tag 对应的 Dockerfile 和 lock file。
- 基础镜像按发布记录固定；.NET SDK/ASP.NET runtime、Node、nginx 与 pgvector 已在 Dockerfile/Compose/CI 中按已验证 digest 固定。
- 构建不得读取 CI Secrets 或本地 `.env`；生产构建只使用 `compose.yaml` 中固定的 build args，运行期 origin/token 不是构建输入。
- 生产秘密只在运行阶段注入容器。
- 本地/开发 Compose 的两个前端端口绑定地址由 `REGENT_BIND_HOST` 控制，默认 `127.0.0.1`；局域网调试可设为 `0.0.0.0`，并同时用 `CONTROLPLANE_FRONTEND_ORIGIN`、`OPERATIONS_FRONTEND_ORIGIN` 配置精确 HTTP origin。HTTP 模式必须使用 `CONTROLPLANE_ENVIRONMENT=Development`，否则 Secure Cookie 和 HTTPS origin 校验会拒绝局域网登录；后端端口仍只绑定回环地址，由前端 nginx 代理。该模式仅限可信局域网，生产入口仍使用 HTTPS overlay 或宿主机反向代理。
- 生产校验与启动显式使用 `compose.yaml` 与 `compose.production.yaml`，不自动加载仅限本机的 `compose.override.yaml`。overlay 将 ControlPlane、Gateway、Runner 和 Operations 全部设为 `Production`，关闭 demo 登录，强制 Postgres、S3 和 Postgres keyvault，并要求数据库/对象存储凭据、独立的 ControlPlane/Gateway Postgres runtime DSN（均不得使用 `POSTGRES_USER`，且用户名与 DSN 必须互不相同）、Runner/Metering/Gateway admin/master key、`Telemetry__IngestToken`、精确 HTTPS `CONTROLPLANE_FRONTEND_ORIGIN` 与 `OPERATIONS_PUBLIC_ORIGIN`。`production-config-guard` 在运行期拒绝空白、首尾空白、已知开发 Postgres/RustFS 凭据以及 DSN 内嵌的已知开发凭据；Gateway keyvault 必须使用 `SslMode=VerifyFull`，`Gateway__KeyVault__RequireTls` 固定为 `true`，主密钥必须由 CSPRNG 生成（例如 `openssl rand -base64 32`），并通过 canonical base64、32 字节、64～192 置位位数、单字节最多出现 16 次和至少 8 个不同字节的熵健全性校验；该检查不证明随机性。两个 origin 必须是精确、非回环的 HTTPS origin，且在 scheme/host 大小写与默认端口归一化后必须不同，`CONTROLPLANE_FRONTEND_ORIGIN` 同时写入 ControlPlane 的 CORS allowlist 与 `Frontend__TenantUrl`，生产 OIDC/GitHub 回调不再回退到 localhost；`up` 通过依赖关系先完成 guard。overlay 还清除 Development CORS origin，并移除 Postgres、RustFS、Collector 和全部后端服务的宿主端口发布；两个前端端口只绑定回环地址，供宿主机 HTTPS 反向代理使用。
- 两个前端 nginx 模板对哈希资源启用 gzip 和一年 immutable 缓存，并发送 CSP、`X-Content-Type-Options`、`Referrer-Policy`、`X-Frame-Options` 与 `Permissions-Policy` 安全头；CSP 允许同源脚本/样式、数据字体/图片和同源 WebSocket。Funnel 与 DM Mono 字体和 OFL 许可证由两个前端分别自托管，不依赖 Google Fonts 出站请求。
- 本地全路由审计可通过 `CONTROLPLANE_FRONTEND_LOCAL_ORIGIN` 与 `OPERATIONS_FRONTEND_LOCAL_ORIGIN` 设置回环 origin；`compose.dev.yaml` 将它们作为局域网 origin 之外的第二个明确 allowlist 项，不进入生产 overlay。
- `scripts/test-production-compose.py` 在 CI 中验证开发基础配置、生产合并配置、每个服务的运行期必填变量、已知开发凭据（包括 DSN 内嵌值）的 guard/`up` 拒绝路径、首尾空白、主密钥熵、keyvault `VerifyFull`、精确 HTTPS origin、token/origin/storage/keyvault/observability 转发、端口边界及无秘密构建；两个 runtime DSN 的回归矩阵覆盖全部 Npgsql 10 关键字属性名、显示名和同义词（含用户名/密码、host/database、SSL、`Replication Mode`、负载均衡和兼容模式别名）、每个字段的别名重复对与完全重复、不支持的 `User` 别名、未知关键字、非法值、`postgres://`/`postgresql://` URI、引号和大小写变体以及合法控制样本；C# contract test 直接调用 guard 并断言 guard PASS 的 DSN 都能被 Npgsql 10 parser 接受。测试还覆盖 `POSTGRES_USER` 别名绕过、ControlPlane/Gateway 共享角色或等价 DSN、canonical origin 等价、master key guard/应用熵规则一致性和 GNU base64 可接受但 .NET 拒绝的未补齐编码。另在不含 `.env` 或 `compose.override.yaml` 的显式文件白名单临时目录中重跑生产配置与 guard，证明干净检出不依赖本机 override。

## 5. LocalBuild

```text
id
host_ref
version_tag
source_commit
compose_file_hash
lockfile_hashes[]
base_image_digests[]
built_image_ids[]
sbom_ref
started_at
completed_at
status
operator_id
```

- 记录本地实际构建结果，不假定不同主机位级一致。
- 构建失败不切换当前运行版本。
- 构建记录保留当前和上一版本镜像 ID。
- 本地镜像不得推送到任何远程仓库。

## 6. 配置与密钥

- 非秘密配置版本化并随源码提供模板。
- 生产秘密保存在本地 secret 文件或密钥系统，不进入 Git。
- 模型密钥仍只存在于 Gateway。
- CI 不需要生产模型密钥。
- GitHub Secrets 仅保存检查和测试所需最小凭据。
- 日志、缓存和构建产物必须扫描秘密。
- 密钥轮换不改变版本 Tag。

## 7. 本地部署

- 使用 Compose + systemd 启动和监管四部分、两个前端、Postgres 和 RustFS。
- 部署记录保存 Tag、commit、镜像 ID、配置版本、操作者和结果。
- 不在目标机使用 `latest` 作为发布版本。
- 应用启动时不自动执行数据库迁移。
- 升级复用既有 Drain、迁移、Smoke 和回滚流程。
- 仓库可提供 install/upgrade/validate/rollback/status 脚本，但不提供二进制安装包或自动更新，详见 [43 自托管安装与离线升级](./43-self-hosted-install-and-offline-upgrade.md)。

## 8. 回滚

- 优先重新启动上一版本已构建的本地镜像 ID。
- 旧镜像不存在时，检出上一个版本 Tag 并重新构建。
- 数据库按 Expand/Deploy/Contract 边界决定回滚或前滚。
- 回滚保留原 Tag、镜像 ID、失败原因和操作记录。
- 备份按 BackupProfile 可选启用，关闭时记录风险接受。

## 9. 发布审批

- PR 合并由代码评审和 CI 门禁控制。
- 本地构建和部署由 `release.execute` 执行。
- 对外发布、超预算、生产数据删除和红线动作仍走 Q-039 分级审批。
- 高风险迁移可要求双人 quorum 或 step-up。
- 审批绑定版本 Tag、配置版本和 `action_hash`。
- Tag 或配置变化使原审批失效。

## 10. 审计

记录：

- 源码 commit、PR 和版本 Tag。
- Actions workflow 版本和检查结果。
- 本地构建的 Tag、commit、基础镜像和输出镜像 ID。
- 本地部署和回滚。
- 审批与操作者。
- 失败、跳过和风险接受。

## 11. 实体

- `CiRun`：commit、workflow、状态、测试和扫描结果。
- `LocalBuild`：Tag、commit、lock file、基础镜像、输出镜像 ID 和 SBOM。
- `LocalDeployment`：主机、Tag、镜像 ID、配置版本、操作者和结果。

本地构建和部署可使用简单脚本，不要求额外控制面服务。

### 11.1 当前自动门禁

- CI supply-chain job 固定所有第三方 Action commit，执行 LicenseInventory/SBOM 一致性、NuGet/pnpm 漏洞、生产 Compose 合并配置与无秘密构建校验、Dockerfile digest/构建参数/运行期模板静态检查、Expand/Contract dry-run、N/N-1 升级演练和 ReleaseManifest 校验。
- `global.json` 首选 .NET SDK 10.0.404 并允许前滚到本机已安装的更高主版本；CI 的 `setup-dotnet` 仍安装 10.0.404，backend job 断言实际 SDK 一致。CI 与 Compose 的 pgvector 使用同一已验证 manifest digest，后端 Dockerfile 的 .NET SDK/ASP.NET runtime 和前端 Dockerfile 的 Node/nginx 也按 digest 固定。
- `scripts/source-manifest.py` 在不读取或修改 Git 索引的情况下，对当前工作树全部 release-critical 已跟踪和未跟踪文件生成确定性 SHA-256 清单；CI 生成后立即复核，使未提交树内容可寻址，但不替代未来 commit/Tag。
- CI 不构建或推送发布镜像；backend job 构建后端 smoke 镜像，frontend job 构建 Tenant Dashboard 与 Ops Console smoke 镜像。前端产物运行 `tests/nginx/validate_telemetry_templates.py`，验证默认 `Cmd`、无显式 command 启动并持续运行、真实自定义入口、打包模板和 Token 渲染；全部 smoke 镜像运行 `tests/scripts/validate_image_secrets.py` 扫描文件系统和镜像配置中的已知开发凭据与私钥。`.dockerignore` 的递归 `**/.env`/`**/.env.*` 通过嵌套 canary 构建上下文测试验证。所有 smoke 镜像均不推送。本地已完成六个应用容器的生产镜像构建、镜像密钥扫描、镜像冒烟与 Compose 联调，但未生成不可变版本 Tag 的生产构建记录。

## 12. 指标

| 指标 | 目标 |
|---|---:|
| 部署版本 Tag 一致率 | 100% |
| 公开发布镜像数 | 0 |
| CI 秘密泄漏数 | 0 |
| 本地构建记录完整率 | 100% |
| 未审批生产部署数 | 0 |

## 13. 测试场景

1. PR 未通过检查时无法合并。
2. Fork PR 无法获得 Secrets。
3. 第三方 Action 未固定 commit 时被拒绝。
4. Actions 不包含镜像推送步骤。
5. 本地构建 Tag 与批准版本不一致时拒绝部署。
6. Compose 使用浮动分支或未固定发布版本时拒绝部署。
7. 本地构建失败时保留旧运行版本。
8. 构建记录包含 Tag、commit 和镜像 ID。
9. 本地镜像不会被推送到远程仓库。
10. 迁移 dry-run 失败时阻止发布。
11. 回滚优先复用旧镜像 ID。
12. 旧镜像缺失时从旧 Tag 重建。
13. CI 不读取生产模型密钥。
14. 配置变化不改变版本 Tag。

## 14. 验收场景

1. GitHub 是唯一源码、CI 和版本平台。
2. GitHub 只打版本 Tag，不发布镜像。
3. GitHub Actions 只检查和测试。
4. 本地从批准 Tag 用 Compose 构建并运行。
5. CI 不持有生产秘密。
6. 本地构建和部署记录完整。
7. 回滚可复用旧镜像或旧 Tag。
8. 不引入镜像仓库、多平台适配、多环境晋升或 Kubernetes。
