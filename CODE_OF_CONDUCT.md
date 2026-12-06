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

[English](CODE_OF_CONDUCT.en.md) | 简体中文

# 贡献者公约 · Contributor Covenant

## 我们的承诺

作为成员、贡献者与维护者，我们承诺让参与本项目的体验对所有人无骚扰，不论年龄、体型、可见或不可见残疾、族裔、性别认同与表达、经验水平、教育背景、社会经济地位、国籍、外貌、种族、宗教或性身份与取向。

我们承诺以有助于营造开放、友好、多元、包容与健康社区的方式行动与互动。

## 我们的标准

有助于营造积极环境的行为包括：

- 对他人表现出共情与善意。
- 尊重不同的观点、立场与经验。
- 给予并坦然接受建设性反馈。
- 承担责任，向受我们错误影响的人致歉，并从经历中学习。
- 关注的不只是个人，更是整个社区的最大利益。

不可接受的行为包括：

- 使用性化语言或图像，以及任何形式的性关注或示好。
- 钓鱼、侮辱或贬损性评论，以及人身或政治攻击。
- 公开或私下的骚扰。
- 未经明确许可，公开他人的私人信息，如住址或电子邮箱。
- 其他在专业场合可被合理认定为不当的行为。

## 执行职责

维护者有责任阐明并执行本公约所认可的行为标准，并对任何其认为不当、具有威胁性、冒犯性或有害的行为采取适当且公正的纠正措施。

维护者有权且有责任删除、编辑或拒绝不符合本公约的评论、提交、代码、Wiki 编辑、Issues 及其他贡献，并在适当时说明理由。

## 适用范围

本公约适用于所有社区空间，也适用于个人在公共空间正式代表社区的情况。代表社区的示例包括：使用官方电子邮箱、通过官方社交媒体账号发布内容，或在线上或线下活动中担任指定代表。

## 执行

如遇辱骂、骚扰或其他不可接受的行为，可通过本项目的 **GitHub Security Advisories** 渠道私下联系维护者，并在标题中注明“行为准则”。所有投诉都会被及时、公正地审阅与调查。

维护者必须尊重任何事件报告者的隐私与安全。

## 执行准则

维护者在判断违反本公约行为的后果时，会遵循以下社区影响准则：

### 1. 纠正

**社区影响**：使用了不当语言，或其他被认为不专业或不受社区欢迎的行为。

**后果**：由维护者发出私下的书面警告，说明违规性质并解释该行为为何不当。可能会要求公开致歉。

### 2. 警告

**社区影响**：通过单次事件或一系列行为构成的违规。

**后果**：发出带有后续行为要求的警告。在指定期限内，不得与相关人员互动，包括主动与执行本公约的人员互动。这包括避免在社区空间以及社交媒体等外部渠道中的互动。违反这些条款可能导致临时或永久封禁。

### 3. 临时封禁

**社区影响**：严重违反社区标准，包括持续的不当行为。

**后果**：在指定期限内，禁止与社区进行任何形式的互动或公开交流。在此期间，不允许与相关人员公开或私下互动，包括主动与执行本公约的人员互动。违反这些条款可能导致永久封禁。

### 4. 永久封禁

**社区影响**：表现出违反社区标准的模式，包括持续的不当行为、骚扰个人，或对群体进行攻击或贬低。

**后果**：永久禁止在社区内进行任何形式的公开互动。

## 署名

本行为准则改编自 [Contributor Covenant][homepage] 2.1 版，可在 <https://www.contributor-covenant.org/version/2/1/code_of_conduct.html> 获取。

社区影响准则的灵感来自 [Mozilla 的执行阶梯][mozilla]。

[homepage]: https://www.contributor-covenant.org
[mozilla]: https://github.com/mozilla/inclusion

---

## 针对本项目的补充说明

本项目处理的是 **跨平台的启动项与系统服务**（Windows 服务/注册表/计划任务，Linux 的 systemd/SysV/OpenRC/runit/XDG/cron/rc.local，macOS 的 launchd/登录项/Homebrew，BSD 的 rc.d/rcctl），涉及管理员或 root 权限和可能不可逆的删除操作。因此以下额外约定同样有效：

| 情形 | 要求 |
| --- | --- |
| 提交问题前 | 请先搜索已有关闭的 Issue，避免重复；附上操作系统与发行版版本、init 系统（systemd / SysV / OpenRC / runit）以及确切构建标签 |
| 安全漏洞 | **不要**开 Issue 或 PR 讨论细节，走 [SECURITY.md](SECURITY.md) 中的私有通告渠道 |
| 讨论危险操作 | 涉及删除服务、结束进程、提权的复现步骤，请先说明风险与影响范围 |
| 反对意见 | 可以直接质疑设计与代码，但请针对改动本身，不要针对个人 |
| 语言 | 中文与英文均可，回复时请尽量使用提问者使用的语言 |

*版本: 2026-11 · 维护人: Xiayue · 改编自 Contributor Covenant 2.1，以 CC BY 4.0 授权*
