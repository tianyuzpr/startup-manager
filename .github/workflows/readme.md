# GitHub Actions 工作流说明

本目录下的 `.yml` 文件会被 GitHub Actions 自动识别并运行。

## 关于 `.disabled` 后缀

带有 `.disabled` 后缀的 workflow（例如 `nightly.yml.disabled`）**当前是临时禁用的状态**：

- GitHub Actions 只会加载 `.yml` / `.yaml` 文件，`.yml.disabled` 不会被识别，也**不会被触发或构建**。
- 因此该构建**暂时不可用**，属于**临时禁用**，不是删除。

## 启用方法

需要重新启用时，把文件名里的 `.disabled` 去掉即可：

```text
nightly.yml.disabled  →  nightly.yml
```

改回 `.yml` 后，该 workflow 会恢复按原配置运行。
