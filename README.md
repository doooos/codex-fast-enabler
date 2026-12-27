# Codex App Fast 模式一键开启工具 (Windows)

为 Windows 电脑制作的一键工具，解决 Codex App 使用中转站 API Key（未登录 OpenAI 账号）时设置界面不显示 **Fast** 模式开关的问题。

## 功能亮点

- **零依赖单文件 `.exe`**：基于 Windows 10/11 内置 .NET Framework 4.8 构建，目标电脑无需安装 Node.js、npx 或 Python，全程离线完成。
- **自动适配微软商店版 (MSIX) 与普通版**：
  - 商店版位于受保护的只读目录 `C:\Program Files\WindowsApps\OpenAI.Codex_*`，工具会自动识别并通过**独立副本模式**复制到 `%LocalAppData%\CodexFast\app` 后完成补丁与 Fuses 修改，不破坏原版商店应用，并自动创建桌面快捷方式 `Codex (Fast模式).lnk`。
  - 普通可写目录支持**原地修改模式**，自动备份 `Codex.exe.fastbak` 和 `app.asar.fastbak`，随时可一键还原。
- **同时兼容新版 Owl 分包与旧版单包**：
  - **新版 Codex App（如 `26.1215+`，含 `resources\webview.asar` 与 `chrome.dll`）**：保留 `app.asar` 不解压，直接原地等长修补 `webview.asar`：
    - 放行 `serviceTierAccess` / `ipV4` 权限判断，启用 **Fast / Ultrafast** 开关并解除中转模式 loading 阻塞；
    - 放行思考等级过滤与全局 `enabledReasoningEfforts`，直接显示模型支持的 **`max` / `ultra`** 并解锁设置页自定义思考等级；
    - 将 i18n 默认开关 `enable_i18n` 改为 `true` 并将默认语言设为 **`zh-CN`（简体中文）**，解决中转模式下重启就恢复英文界面的问题；
    - 自动定位 `ChatGPT.exe` 作为主程序快捷方式目标，关闭 `chrome.dll` 的 4 项 Electron Fuses 保护位，几秒完成。
  - **旧版 Codex App（仅有 `resources\app.asar` 与 `Codex.exe`）**：内置纯 C# 解包 `app.asar`（含 `app.asar.unpacked`），括号配对定位 `general-settings-*.js` 中 `statsig_default_enable_features` + `fast_mode` 判断函数并改为返回 `true`，再关闭 `Codex.exe` 的 4 项 Electron Fuses。

## 构建、测试与打包

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

- 构建输出：`release\Codex-Fast模式一键开启.exe`
- 便携压缩包：`dist\Codex-Fast模式一键开启-Windows-v1.4.0.zip`
