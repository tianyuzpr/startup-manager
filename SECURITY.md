<!--
  Copyright 2026 Xiayue

  Licensed under the Apache License, Version 2.0 (the "License");
  you may not use this file except in compliance with the License.
  You may obtain a copy of the License at

      http://www.apache.org/licenses/LICENSE-2.0

  Unless required by applicable law or agreed to in writing, software
  distributed under the License is distributed on an "AS IS" BASIS,
  WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
  See the License for the specific language governing permissions and
  limitations under the License.
-->

[English](SECURITY.en.md) | 简体中文

# 安全策略 · Security Policy

启航（Qihang）· StartupManager 是一个**完全本地运行**的 Windows 桌面工具：不上传数据、不对外开端口、不在后台联网。因此安全模型的核心不是“防远程攻击者”，而是**防止本程序被滥用为提权或供应链跳板**。

## 目录

- [支持的版本](#支持的版本)
- [安全边界](#安全边界)
- [威胁模型](#威胁模型)
- [报告漏洞](#报告漏洞)
- [响应时限与服务等级](#响应时限与服务等级)
- [漏洞修复与发布](#漏洞修复与发布)
- [已知的边界情形](#已知的边界情形)
- [能力越界与异常执行](#能力越界与异常执行)
- [假冒分发](#假冒分发)

---

## 支持的版本

只对**从 GitHub Releases 下载**的构建提供安全更新。

| 版本线 | 示例 | 安全更新 |
| --- | --- | --- |
| `v2.0.x` | `v2.0.0-BUILD2649-STABLE` | ✅ 是，全部安全修复 |
| `v1.5.x` | `v1.5.0-BUILD2647-STABLE` | ✅ 仅 Critical / High，截止 `v2.0.0` 正式发布后 30 天 |
| `< v1.5.0`、预发布版 | `v2.0.0-rc1-BUILD2649` | ❌ 否，请升级到稳定版 |
| 开发版 / 夜间构建 | `26w49d1`、`26w49d1.NIGHTLY` | ❌ 否，本身即测试产物，不作为安全基线 |

版本号规则见 [README](README.md#版本命名规则)：稳定版发布标签为 `vX.Y.Z-BUILDYYWW-STABLE`（发布说明与文件名中省略 `-STABLE`，写作 `vX.Y.Z-BUILDYYWW`），预发布为 `vX.Y.0-rcZ-BUILDYYWW`，开发版与夜间构建不带 build 编号。未列入上表的构建默认视为“不支持”。

历史安全公告统一见于仓库 **Security → Advisories** 列表；发布说明中的安全修复也会在该列表留档。

---

## 安全边界

**它不是：**

- Web 服务：没有自家后端、API 或账号体系；可选的 AI 建议只会调用用户在设置中配置的外部模型服务。
- 云同步工具：除本机启动配置与本地配置目录外，不修改任何文件。

**它是：**

- 一个声明了 `requireAdministrator` 的进程（`app.manifest`），因为它需要改写服务启动类型、注册表 Run 键与计划任务。
- 一个会执行用户配置命令的进程：“新增启动项”支持 PowerShell、CMD 与 EXE。
- 一个由 GitHub Actions 构建并分发的二进制。
- 一个可直接调用系统管理工具的跨平台 CLI（`qihang`）：会以 `root` / `sudo` 身份执行 `systemctl`、`service`、`rc-update`、`launchctl`、`rcctl`、`brew`、`crontab`、`sh -c` 等命令。

**CLI 的额外攻击面：**

- 所有外部命令通过参数数组调用，不经 shell 拼接；但 cron / rc.local 的「立即执行」会以 `/bin/sh -c` 运行用户自己写入的命令，这是有意行为。
- cron 与 rc.local 的启用/禁用会改写用户的 crontab 或 `/etc/rc.local`，写入内容来自用户的原始行，需保证不破坏其他行。

**可选的 AI 建议：**

- 默认不启用；未配置或未点击分析时不会发出任何网络请求。
- 使用时会向用户配置的模型服务发送当前启动项的名称、来源、作用范围、命令行与描述；这属于用户主动选择的外部数据传输。
- API Key 保存在本机 `ai.json` 中（Unix 上权限设为仅当前用户可读写），不会写入日志。
- 最近一次全部分析结果保存在本机 `ai-suggestions.json`，包含启动项名称、命令与建议，不会上传；用户可自行删除。

---

## 威胁模型

| 类别 | 具体风险 | 说明 |
| --- | --- | --- |
| **提权滥用 / 命令注入** | 启动项名称、路径或脚本内容被拼接进 `Process.Start`、SCM 或 Task Scheduler 调用后实现任意命令执行 | 程序以管理员权限运行，此类问题评级至少为 High |
| **持久化滥用** | 利用本工具以 SYSTEM 身份写入开机任务的能力，伪装成应用自身行为的持久化后门 | 社工 + 工具配合场景，需要上报 |
| **快照与配置被篡改** | 删除前写入的 JSON 快照与启动项配置位于可被低权限进程写入的路径，可被构造以引导管理员误操作 | 路径与 ACL 问题 |
| **构建供应链** | `nightly.yml` 中第三方 Action 未锁定 commit SHA，或 Release 产物与 CI 记录不可对账 | 包括校验和缺失、附件与 `create-release` 不一致 |
| **假冒分发** | 以“高速下载 / 安全下载 / P2P 下载器”等形式捆绑或二次打包本程序，或篡改后重新签名 | 处置方式见下文“假冒分发” |
| **运行时注入** | 攻击者向本程序注入运行时或代码，使其在管理员上下文执行非预期命令 | 程序以管理员权限运行，此类问题评级至少为 High |
| **跨平台提权利用** | 通过平台 provider 的路径/名称处理，诱导 `qihang` 以 root 修改非预期文件或服务（路径穿越、符号链接、伪造 unit 名） | 涉及 root 执行，评级至少为 High |
| **配置/plan 篡改** | 攻击者能写入 `~/.config/autostart`、用户 systemd unit 或 crontab 时，利用 CLI 的展示误导用户 | 与快照篡改同类，按影响评级 |

**不在策略范围内（请走普通 Issue）：**

- 需要先获取本机管理员权限、且与本程序无关的本地提权手法（那是 Windows 自身补丁的事）。
- 对本程序快照或配置数据格式的建议（请用 Feature request）。
- 功能行为争议、UI 与无障碍问题、翻译错误。
- 开发版、夜间构建中的上述问题（请用普通 Issue）。
- 需要本机已有 `root` 权限、且与 `qihang` 无关的 Linux / macOS 本地提权手法。

---

## 报告漏洞

### 首选：GitHub 私有安全公告

请到仓库 **Security → Advisories → Report a vulnerability** 提交：

`https://github.com/tianyuzpr/startup-manager/security/advisories/new`

这是 **Private Vulnerability Reporting** 通道，只有维护者可见，不会公开到 Issues。如需致谢或署名，请在公告正文中写明。

> ⚠️ **请勿公开提交 Issue、Pull Request 或社交平台帖子描述尚未修复的漏洞细节。**
> 已在公开渠道曝出的问题仍可联系，但修复节奏会按现有影响面重新评估。

### 报告内容建议

请尽量包含以下信息（缺项不阻断受理）：

1. **受影响版本**：发布页上的确切标签、文件名或版本号（例：`v2.0.0-BUILD2649-STABLE`、`StartupManager-2.0.0-BUILD2649-x86_64-portable.exe`）。
2. **产物校验值**：发布页的 `SHA256SUMS.txt`，或对附件执行 `Get-FileHash -Algorithm SHA256` 的结果，用于确认手中的构建不是二改包。
3. **Windows 版本与权限上下文**：Windows 具体版本号、是否以管理员身份启动、UAC 设置。
4. **复现步骤**：最小可复现步骤，包括系统相关启动项的原始状态、执行的操作、预期与实际结果。
5. **影响评估**：如已知，请说明可实现“普通用户 → 管理员”，还是仅需用户交互的越权。
6. **其他分发形态**（可选）：是否在 `normal`、`runtimeless` 或 `portable_runtimeless` 中同样可复现。

若报告涉及**只能从 CI 产物验证**的问题（如附件缺失、校验和不匹配），请说明已核对过发布页的哪些字段。

---

## 响应时限与服务等级

处理时效按个人开源项目的真实节奏设定，不设虚假 SLA：

| 严重程度 | 定义 | 首次响应 | 修复目标时间 |
| --- | --- | --- | --- |
| **Critical** | 无需或仅需极少的用户交互即可从普通用户提权至管理员；或冒充官方发布的远程投毒 | 48 小时内 | 7 天内发补丁版 |
| **High** | 同类提权需依赖特定条件（如用户输入了恶意名称、配置目录可写），或可利用本程序执行非预期命令 | 3 天内 | 下个稳定版前，或 30 日内以预发布版提供修复 |
| **Medium** | 需本地管理员上下文，或信息泄露不涉及提权，或需用户放弃自身安全防护（如关闭 UAC、使用弱口令）才成立 | 7 天内 | 随常规版本 |
| **Low** | 影响受限于本地管理员上下文、需用户主动配置，或仅造成非安全类功能异常 | 7 天内 | 视情况随常规版本修复，或明确说明不修复 |
| **未受影响 / 不成立** | 不在适用范围内，或与产品安全性不成因果 | 7 天内 | 不做修复，但会说明原因 |

**判断标准说明：**

- 所有与 `requireAdministrator` 相关的提权可行性问题，默认自 **High** 起评。
- 报告中附可复现 PoC 的，评估与修复通常能明显提前。
- 评估期间我可能请你确认某一版本是否仍可复现，这属于正常流程。

**延迟或降级判定**：如果报告依赖尚未上线的功能，或所涉属性正被下一版本的架构性重构覆盖，我会在回复中明确说明并给出处理路径——但这不构成“不予受理”。

---

## 漏洞修复与发布

1. **修复随稳定版本发布**。除非涉及高危且周期较长，一般不打独立安全补丁。
2. **版本号遵循 README 的命名规则**，与常规发布一样带 `BUILDYYWW`：
   - 缺陷修复对应的稳定版仍以当周编号命名，不额外发明 security-only 版本号。
   - 高危缺口可单独向预发布通道（`rc`）投递，不影响 nightly 流水线结构。
3. **修复验证**：每次安全修复的 Release Note 必须写明受影响版本区间、修复版本号与可校验的 SHA-256，便于用户判断手中构建是否受影响。
4. **公开披露节奏**：在报告者同意的前提下，会将姓名或 GitHub 账号写入 Release Note 致谢；如要求匿名则不署名。

---

## 已知的边界情形

以下现象已确认为**有意设计**，不算漏洞：

| 情形 | 判断 |
| --- | --- |
| 工具需要管理员权限，出现 UAC 提示 | 有意为之。缺少管理员权限时无法正确清点部分服务与任务的启动类型。 |
| 单文件版本把内容解压到临时目录 | 有意为之，是单文件 + ReadyToRun 的必然结果。解压目录不构成信任边界，请勿以其作为完整性校验依据。 |
| `sudo qihang disable <id>` 能改系统服务 | 有意为之。CLI 的设计目标就是替代手动执行 `systemctl disable`，只对受保护名单之外的项生效。 |
| `qihang` 扫描时读取 `/etc` 下的 unit 与 crontab | 有意为之，只读；未提权时写入操作会明确失败并提示需要 root。 |
| 识别不到发行版的非标准 init 目录 | 覆盖范围是 best-effort，不在策略范围内（请走普通 Issue）。 |

---

## 能力越界与异常执行

如果你发现本程序具备**不应存在的能力**，或它在**未经请求的情况下执行**某项能力（例如联网、写入预期外路径、提权到非预期对象）：

1. 请按最高级别处理，以 **Advisory** 提交，不要公开在 Issues。
2. 若已有用户可能受影响，请在公告正文中说明建议的处置方向（是否需要提醒用户卸载或回滚），并优先给出风险评估。

---

## 假冒分发

针对伪造渠道的报告同样欢迎：

| 渠道 | 处置方式 |
| --- | --- |
| 假冒官方网站 / 诱导下载站 | 先申请 DMCA 与平台投诉，不排除后续法律途径 |
| 篡改后重签名或调换哈希重打包 | 同上，并在 Release Note 与 README 中同步发布公告 |

---

## 最后

若某一威胁因判断或知识不足被遗漏，欢迎补充。联系渠道与主仓库一致：**GitHub Security Advisories**。

*版本: 2026-11 · 维护人: Xiayue · Apache License 2.0*
