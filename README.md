# Regent-Agent

Regent-Agent 是一个自主 AI 公司的开源实现。仓库已完成 Q-001～Q-052 决策，并实现可本地运行的主要模块。

## 当前实现范围

- .NET 10 后端 Solution，17 个业务与基础设施项目（含 AgentIdentity）。
- ControlPlane：人类治理控制面与 `/agent/v1` 员工 Agent 数据面；提供租户、项目、任务、组织、记忆、工作流、聊天、评测和受控 Tool 调用 API。
- Gateway：本地/远程可插拔 Provider 路由、OpenAI/Anthropic 原生 JSON/SSE 透传适配、流式用量记录、租户级预算和 AES-GCM 信封加密密钥库；模型调用必须使用员工 Assignment Token，KeyVault 可选本地文件或 Postgres `keyvault`（信封加密 + RLS）。
- Runner：注册、心跳、任务领取、租约、检查点、完成上报、本地 Agent 执行和本地目录沙箱。
- 四个服务统一接入可插拔 OpenTelemetry Profile（off/local/otlp/elastic），默认本地 Console 导出；Operations 的 Profile API/UI 为配置衍生只读视图，修改外部配置后重启生效。
- Operations：默认关闭的本地 Operator demo 登录、公开状态、平台状态、可观测性、租户账户、SupportGrant、备份配置和运营审计；所有 `/ops` 端点按显式领域能力授权（`ops.session.read`、`tenants.read/write`、`support.read/write`、`platform.read/write`、`observability.read/write`、`backups.read/write`、`restores.request`、`restores.approve`、`audit.read`），读权限不隐含写权限，`Ops Viewer` 只读。
- React 19 + TypeScript + MUI 前端 workspace。
- Tenant Dashboard：登录、首屏、项目、员工时间线、审批、行动中心、通知、消息、模型、预算、知识、工作流、绩效、评测、合规和设置页面；组织协作工作台支持办公室、组织图、协作网络、过程时间线切换，以及员工/群聊/项目追溯；知识页包含混合召回、投毒隔离、独立纠错和影响图。
- Ops Console：登录、运营总览、租户、SupportGrant、备份和审计页面。
- `/dev/components` 组件展示页和共享组件注册表。

当前本地模式：

- 使用 SQLite、JSON 文档和本地文件存储。
- 使用确定性本地 Provider，不连接外部模型服务。
- 不连接 Postgres、RustFS 或其他远程服务。
- 不创建或测试容器。

设计文档见 [`docs/README.md`](./docs/README.md)，工程规范见 [`AGENTS.md`](./AGENTS.md)。

## 本地开发

### 后端

首选 .NET 10 SDK 10.0.404；`global.json` 允许前滚到本机已安装的更高主版本。若本机只有 .NET 11 运行时，运行 net10.0 程序前需设置 `DOTNET_ROLL_FORWARD=LatestMajor`。

```bash
dotnet restore RegentAgent.slnx
dotnet build RegentAgent.slnx
```

分别启动：

```bash
dotnet run --project src/RegentAgent.ControlPlane
dotnet run --project src/RegentAgent.Gateway
dotnet run --project src/RegentAgent.Runner
dotnet run --project src/RegentAgent.Operations
```

开发登录账号：

- Tenant Dashboard：`owner@example.test`（仅在 `Development` 且 `Identity:AllowDemoLogin=true` 时可用）
- Ops Console：`operator@example.test`（仅在 `Development` 且 `Operations:AllowDemoLogin=true` 时可用）

两个应用的 demo 登录开关都默认 `false`，未同时满足 `Development` 和显式 opt-in 时 `POST /auth/dev-login` 返回 `404`。本地 Compose 的 Git 忽略 `compose.override.yaml` 仅为 Operations 设置 `Operations__AllowDemoLogin=true`；CI e2e 在临时 Development 进程中显式设置 `Identity__AllowDemoLogin=true` 和 `Operations__AllowDemoLogin=true`。生产自托管显式使用 `docker compose -f compose.yaml -f compose.production.yaml ...`，不加载该本地 override，关闭两个 demo 选项，并要求非空的生产 token、Postgres/S3/Postgres keyvault 配置、`Telemetry__IngestToken`、精确 HTTPS `CONTROLPLANE_FRONTEND_ORIGIN` 与 `OPERATIONS_PUBLIC_ORIGIN`。跟踪的生产配置不得启用任一 demo 选项。demo 不提供生产 Operator SSO、MFA/step-up 或服务端 Operator 会话撤销存储。

### 前端

需要 Node.js 24 和 Corepack。

```bash
corepack enable
corepack pnpm install
corepack pnpm --filter @regent/tenant-dashboard dev
corepack pnpm --filter @regent/ops-console dev
```

打开：

- Tenant Dashboard：http://localhost:5173
- Ops Console：http://localhost:4173
- ControlPlane API：http://localhost:5080
- Gateway API：http://localhost:5081
- Operations API：http://localhost:5082
- OpenAPI：http://localhost:5080/openapi/v1.json

### 局域网访问

默认所有端口只绑定 `127.0.0.1`。需要同一局域网内的其他设备访问时，在 `.env` 中设置：

```bash
REGENT_BIND_HOST=0.0.0.0
CONTROLPLANE_ENVIRONMENT=Development
CONTROLPLANE_FRONTEND_ORIGIN=http://<LAN-IP>:5173
OPERATIONS_FRONTEND_ORIGIN=http://<LAN-IP>:4173
```

然后重建受影响的容器：

```bash
docker compose -f compose.yaml -f compose.override.yaml -f compose.dev.yaml up -d --no-deps controlplane operations tenant-dashboard ops-console
```

访问 `http://<LAN-IP>:5173` 和 `http://<LAN-IP>:4173`。后端 `5080/5081/5082` 仍只绑定回环地址，由前端 nginx 代理。该模式适合可信局域网内的 HTTP 调试；`CONTROLPLANE_ENVIRONMENT=Development` 才会允许 HTTP Origin 和非 Secure Cookie。生产或不可信网络必须保持 HTTPS overlay 或宿主机反向代理，不能用 HTTP 暴露登录。

### Docker Compose 生产配置

开发基础文件 `compose.yaml` 保持本地模式：SQLite、本地对象存储、本地 keyvault，所有发布端口只绑定 `127.0.0.1`。生产 overlay 不自动加载仅限本机的 `compose.override.yaml`。

构建与运行使用不同命令。构建只读取基础文件的固定 build args，不读取 `.env`，因此不需要生产 origin 或 token：

```bash
docker compose --env-file /dev/null -f compose.yaml build
```

复制 `.env.example` 为 `.env`，填写生产配置后，先校验再启动：

```bash
docker compose --env-file .env -f compose.yaml -f compose.production.yaml config --quiet
docker compose --env-file .env -f compose.yaml -f compose.production.yaml up -d
```

生产 overlay 将 ControlPlane、Gateway、Runner 和 Operations 全部设为 `Production`，强制 Postgres、S3 和 Postgres keyvault，并要求数据库/对象存储凭据、独立的 ControlPlane/Gateway Postgres runtime DSN、Runner/Metering/Gateway admin/master key、浏览器遥测代理 token 以及两个精确 HTTPS origin。它移除 Postgres、RustFS、Collector 和全部后端服务的宿主端口发布；两个前端端口仍只绑定 `127.0.0.1`，由宿主机反向代理提供 HTTPS 入口。缺失或空值的运行期变量会在 `config --quiet` 和 `up` 插值阶段失败；`production-config-guard` 还会拒绝首尾空白、DSN 内嵌的已知开发凭据、Npgsql 10 有效字段的别名重复、非 `VerifyFull` 的 keyvault TLS、近常量或低/高汉明重量主密钥，以及非精确或回环 HTTPS origin。主密钥应由 CSPRNG 生成（例如 `openssl rand -base64 32`）；guard 的熵检查只验证 32 字节、64～192 置位位数和单字节最多出现 23 次，不证明随机性。`CONTROLPLANE_FRONTEND_ORIGIN` 同时写入 CORS allowlist 和 `Frontend__TenantUrl`，生产 OIDC/GitHub 回调不会回退到 localhost。应用启动时继续校验 origin 的 HTTPS/精确格式及所选 observability Profile 的端点与凭据。

`Observability__Signals__Metrics/Logs/Traces`、`Observability__Sampling`、`Observability__Redaction`、`Observability__Profile`、`Observability__MetricIntervalSeconds`、`Observability__OtlpEndpoint` 与 Elasticsearch 端点/凭据会转发到四个后端服务。`otlp` Profile 需要 OTLP endpoint；`elastic` Profile 还需要 Elasticsearch endpoint、用户名和密码。配置修改后需重启服务。

### 容器复用编译产物（开发）

不要每次重建镜像。`compose.dev.yaml` 把后端 `dotnet publish` 输出和前端 `dist` 以只读 bind mount 挂进长期容器，Runner 额外保留可写的 `/app/data` 卷。

首次创建带挂载的容器（配置变化时 `up -d` 会重建一次）：

```bash
./scripts/dev-stack.sh up
```

之后每次编译并重启（复用同一批容器）：

```bash
./scripts/dev-stack.sh
```

只构建、只重启或查看日志：

```bash
./scripts/dev-stack.sh build
./scripts/dev-stack.sh restart
./scripts/dev-stack.sh logs
```

`docker compose restart` 复用容器；只有镜像或合并后的 compose 配置变化时 `up -d` 才会重建。后端产物在 `artifacts/`（已忽略），前端产物在 `apps/*/dist`。容器镜像的 .NET/Node 运行时必须与本地构建产物兼容。

### 测试

```bash
dotnet test RegentAgent.slnx
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm --filter @regent/tenant-dashboard exec playwright install chromium
corepack pnpm test:e2e
corepack pnpm --filter @regent/tenant-dashboard audit:pages
corepack pnpm --filter @regent/tenant-dashboard audit:a11y
python3 scripts/validate-docs.py
python3 scripts/test-production-compose.py -v
python3 -m unittest discover -s tests/scripts -v
python3 tests/scripts/validate_image_secrets.py --image regent-agent-backend:smoke
python3 scripts/check-migration-checksums.py
python3 scripts/source-manifest.py --output /tmp/regent-source-manifest.json
python3 scripts/source-manifest.py --check /tmp/regent-source-manifest.json
python3 scripts/scenario-trial.py
python3 scripts/check-offline-cache.py --require
python3 scripts/capacity-baseline.py --requests 50 --concurrency 8
python3 scripts/backup-local.py --source src --output data/local-backup.zip
python3 scripts/restore-local.py data/local-backup.zip --target data/restored
```

## 后续能力

- 真实 OpenAI/Anthropic Provider 与 IdP 连通性验证（remote 模式需服务凭据，生产管理端点需管理员凭据）。
- Operator MFA、完整人工找回、真实支付/税务/退款和跨环境导入。
- 生产 Postgres/RustFS 集成、RLS/事务/多 Worker 并发和迁移 Job。
- 生产备份、WORM/异地恢复、合规证据导出与真实 OTLP/Elastic。
- 容器构建、部署、升级、回滚、soak 与混沌验证。
