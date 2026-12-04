# 21 PII 与秘密脱敏

- 版本：v0.1（待评审）
- 范围：数据分类、秘密隔离、PII 令牌化、DLP、存储、审计、删除与指标
- 对应需求：FR-063、BR-068、BR-069、BR-070
- 对应缺口：G-34

## 1. 目标与边界

- 秘密只存在于密钥系统，业务系统只保存 `secret_ref`。
- PII 默认最小化、遮蔽、令牌化、假名化或匿名化。
- 所有输入、出站和持久化边界执行 DLP。
- 审计只保存处置元数据，不保存敏感原文。
- 删除传播到所有副本和映射，法律保留与备份保留期显式处理。
- 用户输入和既有知识产权仍归原权利人，租户产出归属见 Q-034。
- 误报不得阻断安全任务，员工不能自行关闭 DLP。

## 2. 数据分类

| 级别 | 示例 | 默认策略 |
|---|---|---|
| Public | 公开文档 | 可直接使用 |
| Internal | 一般业务内容 | 租户内使用 |
| Confidential | 源码、合同、面试记录、候选人评分 | 加密、限权、审计 |
| Restricted | 密钥、Token、证件、支付、健康数据 | 禁止普通存储和模型出站 |

PII 包括直接标识、联系方式、证件、金融、位置、健康和生物特征等。

## 3. SensitiveDataPolicy

```text
policy_id
tenant_id
version
data_classes[]
pii_rules[]
secret_rules[]
model_egress_policy
allowed_exceptions[]
effective_from
```

- 策略版本化并审计。
- 租户可提高 PII 保护，不能关闭秘密保护。
- TaskRun 和 Artifact 记录使用的策略版本。
- 策略变化只影响新任务，在途任务按原策略安全结束或暂停。

## 4. DLP 边界

```text
API 输入
聊天和消息
Tool 参数和结果
模型调用出站
记忆捕获
Artifact 上传
日志和 Trace
导出和通知
```

检测方式：

- Provider 和密钥格式规则。
- 私钥、连接串、密码、恢复码和 OAuth Token。
- 邮箱、电话、证件、地址和支付数据。
- 高熵字符串。
- 编码、拆分、拼接和跨字段泄漏。
- PDF、图片和截图 OCR。

公开状态页的事件标题和影响文案在输出前执行 fail-closed 脱敏。只有 Bearer 脱敏阶段生成且构成完整敏感赋值值的 `[redacted]` 才可保留；输入中的同形标记不视为安全标记。Bearer 后直接出现赋值分隔符，或下一个有界候选本身构成敏感赋值（包括跨空白键）时，Bearer 不消费该候选，而由敏感赋值规则遮蔽，避免 `bearer : SECRET`、`Use Bearer token: SECRET` 和 `Use Bearer password = SECRET` 泄漏尾随秘密。Bearer 候选以 `{`、`[`、`(`、`<` 或注释开头时，必须在共享工作预算内完整解析平衡分隔符、嵌套结构和注释，再消费后续凭据；无法完整解析、缺少明确边界或只消费可见 token 会留下尾随秘密时，从 Bearer 起脱敏到输入结尾，不再回退到通用空白 token 消费。Bearer 与敏感赋值的引号值闭合后必须遇到明确结构分隔符或输入末尾，否则遮蔽至输入末尾，避免引号后的多词秘密尾词泄漏；反斜杠转义引号始终遮蔽到输入末尾，因为逗号、分号或右括号后仍可能跟随秘密片段。敏感键候选出现 `#`、`/*` 或 `//` 后，扫描跨空白与嵌入分隔符的完整候选，并按注释前缀和后缀重建；未闭合注释或可重建敏感键遮蔽至输入末尾。普通跨空白键名仅对分隔符前最多三个键片段、64 个非空白键字符做规范化敏感性匹配，识别 `api key`、`access key id`、`api key id`、`consumer key id`、`signing key id`、`encryption key id`、`client key id` 和 `private key id` 等名称而不无限扫描散文；最后一个键片段后可跳过 `/*...*/`、`//...` 和 `#...` 注释再接受赋值分隔符，未闭合注释失败关闭。已识别有界跨空白敏感键后，被跳过的块/行/哈希注释载荷只要包含赋值分隔符，即使注释后没有第二个分隔符也遮蔽至输入末尾；格式正常引号敏感键，以及含原始 TAB/LF/CR 而被按畸形引号解析的敏感键候选，在其后的闭合块注释采用相同的载荷分隔符失败关闭规则。百分号编码在敏感键和赋值匹配前进行最多四轮有界规范化；每轮按连续 `%HH` 字节使用严格 UTF-8 解码，非法、过短、代理点、控制字符或超出预算的残留编码均失败关闭。每轮解码后先对控制、格式和默认不可见字符失败关闭，再运行与输出脱敏相同的完整检测集（Bearer/敏感赋值/紧凑 JWS、常见 Token、URI、邮箱、GUID、内部标记、PEM 和云访问密钥）；任一项命中即返回固定安全回退。`%uXXXX`、`%UXXXXXXXX`、`%xXX` 等非标准转义显式拒绝；键形候选中的畸形百分号语法在有界去除杂项后仍可还原为敏感键时失败关闭。对长度有界的键形和 Bearer 候选仅做检测性 NFKC 与常见形近字符规范化，不重写安全散文；全角敏感键、混合脚本键、无法证明非敏感的本地脚本键或 Bearer 失败关闭，安全 Unicode 散文和可证明非敏感的全角键保持原样。Bearer 后的全角括号、箭头括号、注释标记和引号使用同一检测性规范化；孤立闭括号、逗号、分号或无法完整解析的结构不回退到通用空白 token 消费，而是脱敏到输入结尾。含 `＠`、`﹫` 等邮箱分隔符，或跨 `=`、`,`、`;` 的完整 userinfo 候选，只有整个 token 匹配允许的 ASCII 邮箱形状才可继续，否则失败关闭。URI 脱敏在 scheme/authority 启发式前识别完整裸 IP 令牌，包括 IPv4、带 scope ID 的 IPv4（如 `%eth0`/`%1`）、`::1`、括号 IPv6 及可选数字端口、路径和 scope ID；URL 起点使用词法边界而非前导字符白名单，Unicode 标点、`|`、`?`、`#`、`&` 及其编码变体不得遮蔽协议相对、反斜杠 authority 或裸 IP。十进制或十六进制 `System.Uri` 兼容 IPv4 主机形式仅在 URL 端口/路径或明确 authority 上下文中识别，短十进制/八进制形式（如 `//127`、`//0177`、`127:8080/private`）同样覆盖，无上下文数字与时间保持为散文；其他未括号 IPv6 形态不明确时失败关闭。结构化 `System.Uri` 验证先于数字冒号散文例外，覆盖任意 `scheme://`、单斜杠 scheme、JDBC/mailto/data、opaque file URL、`javascript`/`tel`/`urn`、未知 scheme 的有界 opaque absolute URI、非空单标签和三斜杠网络路径、IDN、userinfo 与协议相对 URL；裸 authority 通过合成绝对 URI 校验；裸或带 scope 的 IPv4 后接 query、fragment、反斜杠或 userinfo，以及 `user@service`、`user@localhost`、`user@127.0.0.1` 和 `user%40127.0.0.1` 等无 scheme userinfo authority 均失败关闭，只有同一邮箱检测器完整匹配整个 userinfo token 时才豁免；Unicode 本地部分/域名、撇号、数字 TLD、punycode 和其他非完整匹配地址均按歧义 userinfo 失败关闭，普通 ASCII 邮箱仍按邮箱规则遮蔽。反斜杠或 authority 形态不明确时失败关闭，编码、混合编码和双重编码 URI 无法安全重写时失败关闭。URL 前缀扫描消耗共享工作预算，避免重复候选扫描造成二次复杂度。敏感键采用集中的有界单复数/词干匹配，覆盖 `credential(s)`、`access/signing/encryption/client/consumer/private key`、`session/master/device/shared/wrapping/hmac/crypto key`、`passwd`、`pwd`、`bearer`、`jwt`、`oauth`、`auth/authentication/authorization`、可选 `id`/`value` 后缀、数字复数后缀以及 `tokens`、`secrets`、`passwords`、`apiTokens`、`idTokens` 等，百分号规范化各轮使用同一规则。每个字段的扫描、注释重建和百分号规范化共享有界工作预算；块注释结束扫描每次覆盖的字符以及赋值分隔符扫描均计入该预算，避免未闭合嵌套注释造成二次复杂度。预算耗尽时失败关闭，结合公开状态 500 条记录、2 MiB 文件和 100,000 token 上限约束单次请求的总工作量。未加引号敏感键后的闭合块注释只要包含赋值分隔符即失败关闭。标题和影响文案分别在 200/2000 字符边界检查，并在所有脱敏替换后再次执行，替换扩展导致超限时返回固定安全回退。
- 公开状态脱敏的 Unicode 检测在 NFKC 前保留完整有界候选，覆盖分解重音、全角转义语法和嵌入键名的 Unicode 连接号/短横线；只有候选处于敏感赋值或 Bearer 凭据上下文时才失败关闭，安全 Unicode 散文保持原样。

## 5. DlpFinding

```text
finding_id
tenant_id
source_type
source_ref
policy_version
rule_id
data_class
risk_level
action
evidence_hash
status
created_at
```

- Finding 不保存敏感原文。
- 证据只保存 hash、位置和脱敏片段。
- 高置信秘密立即阻止。
- PII 默认遮蔽并允许继续安全任务。
- 复核和例外绑定范围与到期时间。

## 6. 秘密处置

- 秘密只进入网关或密钥系统。
- 业务系统只保存 `secret_ref`。
- 高置信秘密阻止发送和持久化。
- 已泄漏秘密生成安全事件并评估轮换。
- 不把秘密写入聊天、记忆、Prompt、日志、Trace、Artifact 或审计正文。
- Tool 需要第三方凭据时使用短期、最小权限凭据。

## 7. PII 处置

| 方式 | 用途 | 可逆性 |
|---|---|---|
| Masking | 界面显示 | 不可逆展示 |
| Tokenization | 任务内关联 | 映射可逆，严格限权 |
| Pseudonymization | 开发测试、分析 | 受限可逆 |
| Anonymization | 统计和公共数据 | 不可逆 |

- 令牌在同一租户和范围内稳定。
- 跨任务、跨员工默认不复用。
- 映射表独立加密保存。
- 删除 PII 时同步删除映射。
- 模型只接收完成任务必需的字段。

## 8. TokenMapping

```text
token_id
tenant_id
scope
data_type
encrypted_value_ref
policy_version
created_at
expires_at
```

- 原文与令牌分离存储。
- 只有显式角色可以解析。
- 解析操作记录审计。
- 法律保留期间禁止删除。
- 映射不得进入向量、全文或普通日志。

## 9. 模型出站

- 秘密永不发送给第三方 Provider。
- PII 默认不出租户，确需发送必须显式授权。
- 出站前执行 DLP 和字段最小化。
- Provider 请求、响应和缓存遵守同一政策。
- 错误信息和重试日志不得泄漏原文。

## 10. 存储

- Postgres Restricted 字段使用信封加密和最小权限。
- RustFS 对象静态加密，对象键不包含 PII。
- 向量、全文、图索引只存脱敏内容。
- 备份加密，密钥分离保管。
- 原始 PII 与普通业务投影分离。
- 供应链制品扫描阻止秘密进入镜像和包。

## 11. 审计

只记录：

```text
rule_id
field_type
object_id
action
timestamp
actor
hash_or_token
```

不记录：

- 秘密原文。
- 完整 PII。
- 未脱敏请求体。
- 可逆映射。

历史审计发现敏感数据时隔离记录并启动事件流程，不静默改写。

## 12. 删除传播

```text
停止使用并立即软删除
  → 移除向量/全文/图、缓存和派生摘要
  → 隔离 RustFS 和 Postgres 原文
  → 撤销密钥和令牌映射访问
  → 恢复窗口结束后物理清除
  → 更新备份保留计划
  → 输出删除证明
```

- 使用 Q-020 的引用影响图定位派生内容。
- 软删除立即停止召回，权威数据在恢复窗口内加密隔离。
- 所有步骤幂等、可重试、可审计。
- 法律保留期间禁止物理清除，但不恢复访问。
- 备份副本按保留期到期处理并重放 tombstone。
- 删除证明包含范围、时间、结果和未清除的合法保留项。

## 13. 例外与申诉

- 高置信秘密默认阻止。
- PII 误报默认遮蔽并允许继续安全任务。
- 例外绑定字段、范围、原因、负责人和到期时间。
- 员工不能自行关闭 DLP。
- 员工主动报告泄漏不处罚。
- 误报复核生成规则校准记录。

## 14. 指标

| 指标 | 目标 |
|---|---|
| 秘密泄漏次数 | 0 |
| 未脱敏 PII 进入模型 | 0 |
| DLP 覆盖率 | 100% |
| 误报率 | 持续下降 |
| 秘密轮换时长 | 持续下降 |
| 删除传播延迟 | 持续下降 |
| 历史敏感对象发现数 | 持续下降 |
| 员工主动报告率 | 持续提升 |

## 15. API 与 Tool

- `GET /sensitive-data/policies`：查看政策。
- `POST /sensitive-data/findings`：提交发现。
- `POST /sensitive-data/findings/{id}/review`：复核。
- `POST /sensitive-data/exceptions`：申请限期例外。
- `POST /sensitive-data/deletions`：发起删除传播。
- `GET /sensitive-data/deletions/{id}`：查看删除证明。
- 普通员工不能查看令牌映射或关闭 DLP。

## 16. 测试场景

1. API Key、私钥、连接串和密码被阻止。
2. 编码、拆分和跨字段秘密被识别。
3. 邮箱、电话、证件、支付和健康数据被脱敏。
4. PDF、图片和截图 OCR 被扫描。
5. 日志、Trace、错误和审计不保存原文。
6. 记忆、向量、Artifact 和导出只存脱敏内容。
7. 模型出站前拦截秘密和未授权 PII。
8. 删除传播到索引、缓存、遥测和映射。
9. 法律保留项不被提前删除。
10. 误报豁免到期后自动失效。
11. 已泄漏秘密触发轮换和通知。
12. 员工不能自行关闭 DLP。

## 17. 验收场景

1. 秘密只存在于密钥系统。
2. 业务记录只包含 secret_ref。
3. PII 在模型上下文中已令牌化或遮蔽。
4. 审计不包含秘密或完整 PII。
5. DLP 覆盖所有指定边界。
6. 误报不阻断安全任务。
7. 例外具有范围、负责人和到期时间。
8. 删除证明覆盖所有副本和映射。
9. 法律保留和备份保留期被明确记录。
10. 员工报告泄漏不影响 KPI。
