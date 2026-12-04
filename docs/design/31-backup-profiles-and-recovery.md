# 31 可选备份与恢复

- 版本：v0.6（共享恢复点、本地证据范围、offsite 阻断与 manifest-only 测量语义已修正）
- 范围：BackupProfile、组件开关、有效 RPO/RTO、异地副本、恢复审批和可选演练
- 对应需求：FR-073、BR-100、BR-101、BR-102、BR-166
- 对应缺口：G-44

## 1. 优先级与原则

- 备份默认关闭，实施后置，不作为 MVP 优先项。
- ComplianceProfile 可将指定备份组件设为发布或运行必需控制；未启用时相关动作 fail closed，不得伪造备份成功。
- 每个组件独立开关，不搞全有或全无。
- 未启用组件不承诺 RPO/RTO，不计入备份成功指标。
- 启用后按实际备份覆盖和最近成功证据计算有效 RPO/RTO。
- 归档、审计、RustFS 持久化和软删除不是备份，不受开关影响。

## 2. BackupProfile

```text
id
deployment_id
enabled
postgres_full
postgres_pitr
rustfs
keyvault
offsite
restore_drills
schedule
retention_days
target_ref?
version
```

- `enabled=false` 时所有备份作业和演练停止。
- 开发环境播种的禁用 `DefaultProfile` 使用 `retention_days=0`；启用 Profile 必须显式设置 1～3650 天的保留期。
- 配置版本化，变更写入审计。
- 普通租户不能修改部署级备份配置。
- 自托管由部署管理员控制，托管由授权 SRE 控制。
- `id` 与 `deployment_id` 必须为 1～200 字符的非空白标识；验证端点和保存端点都在查询存储前执行结构校验。纯验证端点的标识问题使用稳定错误码 `INVALID_PROFILE_ID`、`INVALID_DEPLOYMENT_ID`；保存端点对超过 200 字符的 `profile_id` 先返回 `400 INVALID_ARGUMENT`，随后按同一验证器返回 `422` 及对应校验错误码。
- Profile 更新请求为 `{ profile, expectedVersion, reason }`，`profile` 必须包含完整配置，`reason` 为 1～500 字符。
- `If-Match` 必须为强 ETag 且与已加载 Profile 版本精确匹配；服务端在原子 mutation 中复核版本并递增。缺失或畸形 ETag 返回 `400 INVALID_ARGUMENT`，陈旧或不匹配返回 `412 VERSION_CONFLICT`。
- 更新审计保留 `reason_recorded` 元数据与 `reason_sha256`，以及最小化的变更前后 Profile 状态（`enabled/components/retentionDays/schedule` 与 `TargetRefSha256`）；不保存原始 reason 或 target reference 原文。

## 3. 开关依赖

| 开关 | 依赖 | 说明 |
|---|---|---|
| postgres_full | enabled | 每日一致性快照 |
| postgres_pitr | enabled + postgres_full | WAL/PITR |
| rustfs | enabled | 对象版本、清单和快照 |
| keyvault | enabled | Postgres `keyvault` schema 的密文和包装数据密钥备份 |
| offsite | 至少一个本地备份开关 | 异地复制 |
| restore_drills | 至少一个可恢复组件 | 恢复演练 |

- 开启子开关时自动要求 master enabled。
- 关闭 master 时保留配置但停止执行。
- 依赖不满足时拒绝激活并返回缺失项。
- 不自动开启用户未选择的组件。

## 4. 便捷 Profile

开关是权威配置，预设只用于批量填充：

| 预设 | 内容 |
|---|---|
| off | 全部关闭，默认 |
| local | Postgres 全量 + RustFS + 密钥库 |
| standard | local + PITR + 月度演练 |
| offsite | standard + 异地 + 季度全量演练 |

- 预设不锁定配置，用户仍可逐项调整。
- 部署报告显示实际开关，不只显示预设名称。

## 5. 目标与有效值

| 组件 | 配置目标 RPO | 配置目标 RTO |
|---|---:|---:|
| Postgres 全量 | 24 小时 | 8 小时 |
| 账本与审计 PITR | 15 分钟 | 4 小时 |
| RustFS | 24 小时 | 8 小时 |
| 密钥库 | 15 分钟 | 2 小时 |
| 配置与 ReleaseManifest | 0 | 1 小时 |

- 配置目标不等于已实现能力。
- 每个 `BackupSetId` 在运行时只捕获一个共享恢复点 `SnapshotAt`，并复制到该备份集的每个本地组件作业和 manifest；组件的 `StartedAt`/`CompletedAt` 只描述作业执行时间，不用于计算 RPO。
- 有效 RPO 只取当前 Profile 版本、覆盖全部启用本地组件、且所有选中作业共享一个非空 `SnapshotAt` 的最近完整备份集；`LastSuccessfulAt`、`LastSuccessfulSnapshotAt` 与有效 RPO 都使用该共享恢复点。缺少恢复点的旧作业、空恢复点或同一备份集内恢复点不一致均显示 `unverified`，不得混用不同备份集、旧 Profile 版本或组件完成时间极值。
- 当前恢复审批仅支持 `isolated-manifest`，它只证明 manifest 与哈希完整性，不证明服务已经恢复；对应 `MeasurementStatus=not_measured`，`RpoActualMinutes`/`RtoActualMinutes` 为 `null`，`VerifiedAt` 仅是 manifest 验证时间。
- 有效 RTO 只允许未来的 `isolated-restore` 且 `MeasurementStatus=measured` 的 Full 恢复证据。当前 API 没有该模式，因此 RTO 保持 `unverified`，`LastVerifiedFullRestoreAt` 与组件 RTO 均为 `null`。
- 无成功备份或可测量演练时显示 `unverified`；有效 RPO 超过目标或未来可测量 Full RTO 超过目标时显示 `missed`；否则为 `measured`。
- master 关闭或没有启用组件时显示 `not_configured`，不显示 0 或虚假达标；未知 Profile ID 也返回 `not_configured`，不得创建或伪造默认 Profile。
- 总体目标取启用本地组件中最保守（最大）的 RPO 和 RTO；覆盖响应同时返回目标值、最近成功共享恢复点、未来可测量 Full 恢复时间、offsite 状态和响应快照时间。

## 6. 备份内容

启用后按开关包含：

- Postgres 业务库和运营库。
- WAL/PITR 日志。
- RustFS 对象清单、版本和快照。
- Postgres `keyvault` schema 的加密密钥库。
- ReleaseManifest、基础镜像 digest、本地镜像 ID、Schema 和配置版本。
- 审计检查点、签名和锚定状态。

Runner 本地工作区不备份，从 RustFS 快照恢复。

## 7. 频率与保留

- Postgres 全量默认每日一次。
- WAL 连续归档。
- RustFS 每日清单和版本快照。
- `keyvault` schema 每次变更后备份，每日再快照；主密钥单独保管。
- 配置和 ReleaseManifest 每次发布生成。
- 滚动备份保留期由 Profile 的 `retention_days` 控制，启用 Profile 为 1～3650 天；35 天仅可作为推荐策略，不是运行时强制上限。
- 长期保留由 Q-031 归档承担。
- WAL 保留覆盖所选恢复窗口。

## 8. 异地副本

- 托管可启用异地加密副本；自托管必须显式选择外置磁盘、NAS 或对象存储，同盘副本不能标记为 offsite。
- 当前没有真实 offsite connector。启用 `offsite` 时，本地组件作业之后追加一个 `Blocked` 的 offsite 作业，显式记录 `evidence_scope=offsite` 和配置的 `target_ref`，不得报告所有组件成功。
- 覆盖状态单独返回 `EvidenceScope`、`OffsiteStatus` 与 `LastOffsiteVerifiedAt`。启用 offsite 但没有匹配的已完成证据时，总体状态强制保持 `unverified`，证据范围退回 `local`。
- 匹配的 offsite 证据必须与本地完整备份集共享 Profile、Profile 版本、`BackupSetId`、`SnapshotAt` 和 `TargetRef`，并且具有非空 manifest 与哈希；否则不得计入 offsite 成功。
- 异地状态单独监控，不冒充本地备份成功；关闭 offsite 不影响本地备份。

## 9. 一致性与加密

- 使用备份 ID 关联 Postgres、RustFS 和密钥库；同一 `BackupSetId` 只允许一个共享恢复点 `SnapshotAt`。
- 记录快照时间、LSN、对象清单和密钥版本；每个本地 manifest 显式写入共享 `snapshot_at` 与 `evidence_scope=local`。
- 备份使用独立备份密钥加密。
- 主密钥与备份密文分离保管。
- 托管主密钥恢复需要双人审批。
- 校验 SHA-256、记录数和 manifest。
- 密钥库备份不包含明文主密钥。

## 10. 恢复

```text
Check configured coverage
  → Approve
  → Isolate environment
  → Restore enabled components
  → Replay tombstone
  → Verify references and hashes
  → Rebuild indexes
  → Smoke test
  → Resume
  → Report manifest verification; measured RPO/RTO only for isolated-restore
```

- 未配置备份或未知 Profile ID 时返回 `not_configured`，不得创建默认 Profile 或伪造覆盖数据。
- 组件缺失时拒绝标记为完整恢复；选中作业必须共享一个非空 `SnapshotAt`，旧版缺失恢复点或同一备份集恢复点不一致时 fail closed。
- 当前恢复验证只接受 `evidence_scope=local` 的作业；offsite-scoped 证据不能用于当前本地恢复验证。
- 不在生产库上直接覆盖。
- 支持单租户和全量恢复。`Tenant` 范围必须携带已知 `tenantId`，且每个选中备份都必须为 `Scope=Tenant` 并匹配该租户；`Full` 范围不得携带 `tenantId`，且只接受 `Scope=Deployment`、`TenantId=null` 的证据。
- 部署级备份不能证明单租户恢复；范围不匹配返回 `UNSUPPORTED_SCOPE`，租户证据不匹配返回 `TENANT_SCOPE_UNSUPPORTED`。
- 恢复后重放 Outbox/Inbox 和 tombstone。
- 校验账本、审计链、对象 digest 和密钥版本。
- 只有未来的 `isolated-restore` 实际恢复服务并完成测量后，才按实测时间计算 RTO；当前 `isolated-manifest` 审批不填写 RPO/RTO 实际值。
- 审批请求必须包含非空 `resolution`、`evidenceRef` 和 `verificationMode=isolated-manifest`；服务端持久化双人身份、批准/验证时间、证据引用 SHA-256、验证模式、`MeasurementStatus=not_measured`、空 RPO/RTO 实际值、报告引用和审计载荷，并继续拒绝自审批。`VerifiedAt` 仅表示 manifest 验证时间，不表示服务已恢复。
- 恢复请求绑定 `profile_version`、当时启用组件快照和选中备份组件快照。审批时在同一备份状态边界内重新校验 Profile 版本、组件快照、Full/Tenant 范围、租户存在性与归属、本地证据范围、共享非空恢复点、备份集完整性及每个 manifest 的 SHA-256；任何陈旧或不匹配证据都在上传报告前拒绝。
- 报告发布采用两阶段状态：先持久化 `ApprovalAttempted`、审批请求哈希和唯一 `approval_attempt_id`，再写入 `restores/{restore_id}/attempts/{approval_attempt_id}/report.json`。上传成功但状态提交失败时，重试按 attempt key 和报告哈希核对已存在对象，存在且哈希一致则直接提交 `Verified`，不重复上传、不覆盖确定性对象键，也不需要人工清理。相同审批证据和批准人的重试幂等返回原结果；不同证据或批准人返回冲突。

## 11. 升级集成

- 升级 Backup 步骤读取 BackupProfile。
- master 关闭时可跳过，但必须记录 `backup_step=skipped`。
- 跳过需要明确风险接受人、理由和时间。
- 不得伪造备份成功或沿用旧作业状态。
- Contract 前报告当前备份和恢复状态。
- 备份启用时，Contract 前必须验证最近备份可读。

## 12. 恢复演练

- 默认关闭。
- 可配置每周抽样、每月单租户、每季度全量。
- 密钥恢复演练需双人参与。
- 演练在隔离环境执行。
- 验证数据完整性，不只检查进程启动。
- 只有实际恢复服务并完成测量的 `isolated-restore` 才输出实际 RPO/RTO；当前 `isolated-manifest` 报告必须标记 `not_measured` 并返回空实际值。

## 13. 告警与指标

仅对启用组件告警：

- 超过 26 小时无成功全量备份。
- WAL 滞后超过 10 分钟预警，15 分钟告警。
- 异地副本超过一个周期。
- 哈希或清单验证失败。
- 恢复演练失败。

关闭组件不产生“备份失败”告警，也不计入成功率分母。

## 14. BackupJob 与 RestoreJob

```text
BackupJob
  id、backup_set_id、snapshot_at?、evidence_scope、target_ref、profile_version、
  component、scope、tenant_id?、status、started_at、completed_at、
  snapshot_ref、manifest_ref、hash、retention_until

RestoreJob
  id、backup_ids、profile_version、profile_components、backup_components、
  scope、tenant_id?、approval_ref、requester、approver、resolution、
  approved_at、verified_at、evidence_ref、evidence_sha256、verification_mode、
  measurement_status、approval_attempt_id、approval_request_hash、report_sha256、
  status、restore_point、rpo_actual、rto_actual、report_ref
```

- 作业幂等，可重试；恢复审批状态至少包含 `PendingApproval`、`ApprovalAttempted`、`Verified`。
- 失败状态保留错误和部分结果；`ApprovalAttempted` 表示报告发布结果需要核对，不得计入已验证 RTO。
- 恢复报告绑定审批 attempt、Profile/备份组件快照、备份代次和验证证据。

## 15. API

- `GET /ops/backups`：按 `id` 的确定性 Ordinal 顺序读取 Profile 列表。
- `GET /ops/backup-coverage/{profileId}`：返回目标、共享恢复点、RPO/RTO 状态、`EvidenceScope`、`OffsiteStatus` 与 `LastOffsiteVerifiedAt`；未知 Profile 返回 `not_configured`，不创建数据；`profileId` 超过 200 字符返回 `400 INVALID_ARGUMENT`。
- `PUT /ops/backup-profile`：请求体为 `{ profile, expectedVersion, reason }`，必须携带强 `If-Match`。
- `POST /ops/backup-profile/validate`：纯验证端点，请求体为完整 Profile，返回 `{ valid, issues: [{ code, message, field }] }`；保存使用同一验证器。该端点不要求 `Idempotency-Key`，也不写入幂等记录。业务校验失败仍返回 `200` 和 `valid=false`；请求格式或绑定错误返回 `400`，认证或授权失败返回 `401`/`403`，均使用 `OpsErrorResponse`。`422` 用于保存端点和恢复前 Profile 校验，不用于改变纯验证端点的 `200` 语义。
- `POST /ops/backups/run`。
- `GET /ops/backup-jobs?profile_id=&limit=&cursor=`：返回 `{ items, next_cursor, snapshot_at, matched_total, truncated }`。
- `POST /ops/restores`：`Full` 不发送 `tenantId`；`Tenant` 必须发送已知 `tenantId`。
- `GET /ops/restores?profile_id=&limit=&cursor=`：返回有界分页信封。
- `POST /ops/restores/{id}/approve`：请求体为 `{ resolution, evidenceRef, verificationMode }`。
- `POST /ops/restore-drills/run`。

除纯验证端点外，Ops 状态变更请求必须声明并携带 `Idempotency-Key`；`PUT /ops/backup-profile` 与 `PUT /ops/tenants/{id}/status` 还必须声明并携带强 `If-Match`。OpenAPI 契约测试校验这些必需请求头。

Profile 校验器稳定错误码（保存端点对超长 `profile_id` 的前置返回为 `400 INVALID_ARGUMENT`）：

| code | 含义 |
|---|---|
| `ENABLED_WITHOUT_COMPONENTS` | master 开启但没有备份组件 |
| `PITR_WITHOUT_FULL` | PITR 未同时开启 Postgres 全量 |
| `OFFSITE_WITHOUT_LOCAL_COMPONENT` | 异地副本没有本地组件 |
| `OFFSITE_WITHOUT_TARGET` | 异地副本没有显式目标 |
| `DRILLS_WITHOUT_COMPONENTS` | 演练没有可恢复组件 |
| `INVALID_SCHEDULE` | 计划不是 `daily/weekly/monthly/quarterly` |
| `INVALID_RETENTION` | 保留天数越界或启用时为 0 |
| `COMPONENT_FLAG_MISMATCH` | `components` 字符串与开关不一致 |
| `INVALID_PROFILE_ID` | `id` 为空、全空白或超过 200 字符 |
| `INVALID_DEPLOYMENT_ID` | `deployment_id` 为空、全空白或超过 200 字符 |

恢复审批稳定错误码：`RESTORE_EVIDENCE_REQUIRED`、`RESTORE_NOT_CONFIGURED`、`RESTORE_EVIDENCE_STALE`、`RESTORE_COMPONENT_MISMATCH`、`UNSUPPORTED_VERIFICATION_MODE`、`CHECKSUM_MISMATCH`、`INVALID_TRANSITION`。范围错误使用 `UNSUPPORTED_SCOPE` 或 `TENANT_SCOPE_UNSUPPORTED`。

作业查询的 `limit` 默认 50、最大 100；游标绑定 Operator、`profile_id`、资源、排序、快照和最后排序键。`truncated=true` 表示还有下一页，调用方必须使用 `next_cursor`，不得把单页当作完整列表。

## 16. 测试场景

1. 默认 Profile 全部关闭。
2. master 关闭时不产生备份作业。
3. 子开关自动要求 master enabled。
4. PITR 需要 Postgres 全量。
5. offsite 需要至少一个本地备份。
6. 关闭组件不计入备份成功率。
7. 未配置时恢复返回 not_configured。
8. 组件缺失时不能标记完整恢复。
9. 有效 RPO 来自最近成功恢复点。
10. 无演练时 RTO 显示 unverified。
11. 备份恢复后 tombstone 生效。
12. 同盘副本不能标记 offsite。
13. 升级跳过备份具有风险接受记录。
14. 备份密文不包含明文主密钥。
15. 按 Profile `retention_days`（启用 Profile 为 1～3650 天）到期清除滚动备份。
16. 归档和软删除不受 master 开关影响。
17. Profile 在恢复请求后升级或组件变化时，审批在上传报告前拒绝陈旧证据。
18. 恢复报告上传后进程崩溃，同幂等键重试核对已有 attempt 对象并完成状态提交，不重复上传或审计。
19. 组件作业开始/完成时间错峰时，所有本地作业与 manifest 仍共享同一 `SnapshotAt`，RPO 使用该恢复点。
20. 旧版作业缺失 `SnapshotAt` 或同一备份集恢复点不一致时，覆盖为 `unverified` 且恢复审批 fail closed。
21. 启用 offsite 时生成 Blocked offsite 作业；只有 Profile、版本、备份集、恢复点、目标、manifest 与哈希全部匹配才扩展证据范围。
22. `isolated-manifest` 审批返回 `not_measured` 和空 RPO/RTO 实际值，不产生 Full RTO 证据。
23. Profile 列表按 ID 稳定排序；未知 Profile 的覆盖读取返回 `not_configured` 且不创建数据。

## 17. 验收场景

1. 所有备份能力可独立开关。
2. 默认关闭且不承诺 RPO/RTO。
3. 启用组件具有可验证目标。
4. 有效 RPO/RTO 来自实际证据。
5. 异地和演练可单独启用。
6. 升级可显式跳过并记录风险。
7. 恢复前检查配置覆盖。
8. 恢复后验证一致性和 tombstone。
9. 关闭组件不产生虚假指标。
10. 备份实施不阻塞核心 MVP。

### 17.1 当前本地实现

- BackupProfile 支持 Postgres 全量/PITR、RustFS、KeyVault、Offsite 和演练开关，并校验 master、PITR、Offsite、演练、计划、保留和组件字符串/开关一致性。
- Profile 更新使用完整配置、预期版本、变更原因和强 `If-Match`，原子递增版本并审计前后状态；已移除 `PUT /ops/backups` 模糊开关。
- 每个 `BackupSetId` 只捕获一个共享 `SnapshotAt`，并复制到所有本地组件作业和 manifest；本地作业显式标记 `evidence_scope=local`。启用 offsite 时追加 `Blocked` 的 offsite 作业和配置目标，当前没有真实 connector。
- 有效 RPO 只取当前 Profile 版本、覆盖全部启用本地组件且共享一个非空恢复点的完整备份集，不使用组件开始/完成时间极值。旧版缺失恢复点或恢复点不一致均 fail closed；有效 RTO 当前保持 `unverified`，只有未来可测量的 `isolated-restore` 才可计入。
- 覆盖响应返回本地或 `local+offsite` 证据范围、offsite 状态和最近 offsite 验证时间；offsite 证据必须匹配 Profile、版本、备份集、共享恢复点和目标，并具有 manifest 与哈希。
- Tenant 恢复要求每个选中备份都是匹配租户的 `Scope=Tenant` 证据；部署级备份不能用于证明租户恢复，也不能计入 Full RTO。当前本地恢复验证拒绝 offsite-scoped 证据。
- 恢复审批持久化双人身份、证据引用及哈希、`isolated-manifest` 模式、`MeasurementStatus=not_measured`、空 RPO/RTO 实际值、批准/验证时间和报告引用；manifest 哈希不匹配时返回 `CHECKSUM_MISMATCH`。审批重新核对 Profile 版本、组件快照、范围、租户、本地证据范围、共享恢复点和备份证据，报告通过唯一 attempt key 两阶段发布并支持崩溃核对。
- 备份和恢复作业查询按 `profile_id` 过滤，使用有界 `limit` 和绑定 Operator/Profile 的签名游标，返回 `snapshot_at`、`matched_total` 与 `truncated`。
- Ops Console 已按新契约提供完整 Profile 表单、共享校验、版本/原因/强 ETag 保存、Profile 作用域的有界作业分页、Full/Tenant 范围校验、审批证据录入、RPO/RTO 状态与移动端操作；后台错误保留缓存并标记 stale。恢复选择拒绝旧 Profile 版本证据；审批仅展示请求绑定的版本、组件和精确备份集证据，请求备份 ID 重复或选中 `Completed` 作业缺少非空 `manifestRef`/`sha256` 时 fail closed；Profile 草稿在新版本到达时同步或要求显式重载；失效游标先返回第一页，仅在第一页重新查询成功后提示快照过期，查询失败时显示真实错误并保留分页控件。启用确认只说明配置将启用且组件任务可手动运行；运行结果按返回作业逐组件判断，只有全部 `Completed` 才显示成功，`Blocked`/`Failed` 显示未完成组件摘要。
- S-10 场景验证版本化 Profile、所有本地作业共享非空 `SnapshotAt` 且 `evidence_scope=local`、覆盖 RPO 来自该共享恢复点、`isolated-manifest` 完整性验证、双人审批和证据持久化；审批结果必须为 `Verified`、`MeasurementStatus=not_measured` 且 RPO/RTO 实际值为 `null`，审批后覆盖 RTO 仍为 `unverified`。S-10 不证明实测服务 RTO/RPO，也不证明 offsite 复制。Python 契约测试覆盖确定性 Profile 选择及上述测量断言；本地 demo 登录只签发单一 Operator，因此真实场景在独立 Operator 前置条件处显式失败，不以同一身份伪装双人批准。后端未连接真实 Postgres/RustFS/KeyVault，也不执行生产覆盖恢复。
