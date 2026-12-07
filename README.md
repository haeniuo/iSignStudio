# iSign Studio（Windows / .NET 10 + WPF + Rust）

一个 Windows 10/11 x64 上的 iOS **IPA 重签名**工具：把已有 IPA 用你自己的 Apple 开发者账号重新签名，再安装到已信任的 iPhone / iPad 上，或者仅签名后导出 IPA 保存。

> **非原创声明**
> 本项目**不是原创作品**。界面与业务层（`src/`、`tests/`、`packaging/`、`scripts/`、`.github/`）基于 **iSign Studio** 项目修改；签名引擎与协议实现（`vendor/poki/`）来自上游 **Poki Setup**（AGPL-3.0-only，固定提交 `2743a6b62bdb346a9bb1c1ee51c37ae0c5cd61d0`，见 [UPSTREAM.md](UPSTREAM.md)）。所有上游版权归原作者所有，本仓库仅做整理、裁剪与本 README 说明，详细改动见下方「相对上游的修改」。

**状态说明**：这是 0.1 阶段性开发版，包含真实的 Poki 签名核心（不是模拟签名）。尚未完成 Apple 在线认证与 iPhone 安装的完整验证，**不能视为 AltServer 的可用替代品**；本地构建成功不代表已在 Windows 真机上运行通过。

## 功能

- **设备管理**：经 Apple Devices / iTunes 驱动枚举已连接设备，显示连接方式、信任状态与 UDID，支持手动复制 UDID。
- **IPA 导入与信息查看**：拖入或选择 IPA，解析 Bundle ID、版本、build、可执行文件架构等；导入 IPA 与查看文件信息无需登录。
- **Apple 账号登录**：使用 Apple ID + 密码登录，支持双重认证验证码、多开发者团队显式选择；密码不落盘，登录会话与密钥写入 Windows 凭据管理器。
- **重签名**：使用账号证书与描述文件对未加密的 ARM64 iOS 应用重新签名，生成属于自己的应用标识（Bundle ID）。
- **安装到设备**：签名后直接安装到选中设备；安装后回查设备上的 Bundle ID、版本与 build。
- **仅签名导出**：不安装，只把签名后的 IPA 保存到本地。
- **续签中心**：记录签名历史，对选中记录手动续签；可开启自动续签（仅处理选中的这一条记录，复用原团队与已保存证书，软件运行期间每 15 分钟检查一次）。
- **日志与诊断**：默认屏蔽原始日志，只显示错误类型与中文解释；可查询 Apple 返回的 App ID 数量。

## 目录结构

```
.
├─ src/
│  ├─ iSignStudio.Core/        # .NET 业务层：引擎进程通信、IPA 解析、签名历史（SQLite）
│  └─ iSignStudio.Desktop/     # WPF 桌面界面（输出 iSignStudio.exe）
├─ tests/iSignStudio.Tests/    # xUnit 测试（含调用真实引擎的集成测试）
├─ vendor/
│  ├─ poki/                    # 上游 Poki Setup 核心（Rust）：core / cli / bridge
│  ├─ config/                  # 上游发布的公钥与更新源配置
│  └─ deploy/cf-relay/         # 上游 relay 编译产物（仅编译所需，未开放 relay 命令）
├─ packaging/iSignStudio.iss   # Inno Setup 安装器脚本
├─ scripts/                    # 构建 / 测试辅助脚本
├─ docs/                       # 中文手册、测试报告、真机测试清单、许可证清单
├─ patches/                    # 本仓库附加的补丁（见下）
├─ .github/workflows/          # Windows x64 构建与测试工作流
├─ LICENSE                     # AGPL-3.0（原样保留）
├─ UPSTREAM.md                 # 上游来源与固定提交
└─ THIRD-PARTY.md              # 第三方依赖与许可证
```

## 技术栈

| 组件 | 版本 |
| --- | --- |
| 运行平台 | Windows 10 / 11 x64 |
| .NET SDK | 10.0.100（`global.json`，`rollForward: latestFeature`） |
| UI | WPF（`net10.0-windows`） |
| Rust | 1.100.0（`rust-toolchain.toml`，edition 2024） |
| 数据库 | SQLite（Microsoft.Data.Sqlite 10.0.15） |
| 许可证 | AGPL-3.0-only |

## 编译

前置条件：

1. **.NET 10 SDK**
2. **Rust stable**（由 `rust-toolchain.toml` 固定为 1.100.0）
3. **C/C++ 构建工具**：Windows 上安装 Visual Studio Build Tools，勾选「Desktop development with C++」
4. 可选：**Inno Setup 6**（仅打包安装器时需要）

```sh
# 1) 编译 Rust 签名引擎（产物：vendor/poki/target/release/isign-engine.exe）
cargo build --locked --release --manifest-path vendor/poki/Cargo.toml -p poki-setup-bridge

# 2) 编译 .NET 界面
dotnet build src/iSignStudio.Desktop

# 3) 发布自包含版本
dotnet publish src/iSignStudio.Desktop -c Release -r win-x64 --self-contained true -o artifacts/publish

# 4) 把引擎放到 exe 同目录
copy vendor\poki\target\release\isign-engine.exe artifacts\publish\
```

> 引擎二进制名为 `isign-engine.exe`，**必须**与 `iSignStudio.exe` 放在同一目录，否则界面无法签名。

测试（集成测试需要有引擎与测试 IPA）：

```sh
cargo test --locked --manifest-path vendor/poki/Cargo.toml -p poki-setup-core -p poki-setup-bridge
python scripts/download-test-ipa.py
# 设置环境变量后运行
#   ISIGN_ENGINE   = 引擎绝对路径
#   ISIGN_TEST_IPA = 下载到的 IPA 绝对路径
dotnet test tests/iSignStudio.Tests
```

打包安装器：

```powershell
& "${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe" packaging/iSignStudio.iss
```

GitHub Actions 已配置 Windows x64 构建与测试（`.github/workflows/windows.yml`）：仓库页 → Actions → Windows x64 build and tests → Run workflow → 下载 Artifacts。**工作流文件存在不等于已经成功运行过。**

## 运行

1. 安装 Apple 官方 **Apple Devices** 或 iTunes 的设备驱动。
2. 连接并解锁 iPhone，在 Apple Devices / iTunes 中确认能看到这台手机；回到本工具的「设备管理」刷新并点选手机。
3. 在 IPA 页选择或拖入你有权安装的 IPA（导入与查看信息无需登录）。
4. 在「Apple 账号」填写 Apple ID 与密码；遇到双重认证时输入受信任设备上的六位验证码。点「检查登录」可查看签名团队，多团队时从下拉列表选一个并保存。
5. 在手机上手动开启开发者模式并按提示重启确认。
6. 选择「签名并安装到 iPhone」，或「仅签名并保存 IPA」。
7. 首次成功安装后，在「续签中心」刷新记录、选中手机，可手动续签或开启自动续签。

更细的步骤与限制见 [docs/使用说明.md](docs/使用说明.md)、[docs/测试报告.md](docs/测试报告.md)、[docs/真机测试清单.md](docs/真机测试清单.md)。

## 相对上游的修改

### 1. 引擎与应用层（上游 iSign Studio / Poki Setup 既有改动）

`UPSTREAM.md` 记录了针对 Poki 上游的修改（移除 Tauri 工作区成员、独立引擎名称、安全 Vault、命令白名单、Anisette 同意门槛、禁用服务器轮换和原始持久日志；移除签名私钥向手机的传递调用；关闭安装失败后的隐式局域网配对分享；安装后回查设备 Bundle ID、版本及 build；要求多团队显式选择；引擎限制仅安装原始 Bundle ID 为 `nz.zheha.poki` 的 IPA）。

### 2. 新增 `entitlements-trim` 补丁（本仓库重点改动）

补丁文件：[`patches/isign-entitlements-trim.patch`](patches/isign-entitlements-trim.patch)，作用对象 `vendor/poki/core/src/sign/generic.rs`，**已应用到本仓库代码中**（保留补丁文件仅为便于追溯与复核）。

解决的问题：免费 / 普通个人开发者账号在重签名时，描述文件通常不授予 IPA 原始申请的全部能力（Entitlements），例如 `keychain-access-groups`、`aps-environment`（推送）、`associated-domains`、`application-groups`、`com.apple.developer.applesignin`、NFC 等。原逻辑只要发现描述文件缺少某项能力就直接返回 `Error::Capability` 中止整个签名，导致这类 IPA 完全无法签名成功。

补丁行为：

- `checked_entitlements()` 遇到账号未提供的能力时，**从签名产物中裁剪该项并继续签名**，同时向 stderr 输出一行提示，而不是中止。
- `keychain-access-groups` 若为共享组（不属于当前目标 Bundle ID 自身）也降级为提示并裁剪，仅保留自身组。
- 相应地把原本断言「应当报错」的单元测试改为断言「应当被裁剪且签名成功」（`trims_a_capability_missing_from_the_new_profile`）。

取舍说明：裁剪后 App 仍能启动，只是对应能力（推送、共享钥匙串、Associated Domains 等）在该签名下不可用；这比整个签名失败更实用，但**不具备**这些能力是预期结果，不是缺陷。

### 3. 仓库整理（本次发布做的事）

- 移除 `bin/`、`obj/`、`.vs/`、`target/` 等编译产物与 `*.orig` 补丁备份文件，仓库只保留源码。
- 新增本 README 与 `patches/`，补充 `.gitignore` 规则。
- **未改动任何代码逻辑**，除上述已应用的补丁外，源码与原始工程保持一致。

## 已知限制

- 仅支持 **Windows 10/11 x64**；安装器未做发布者签名。
- 通用签名适用于**未加密的 ARM64** iOS 应用与常规扩展。遇到手表应用、App Clip、加解密过的包，或 Apple 未授予的应用权限，会停止并报错。
- 自动续签目前仅支持 Poki（`nz.zheha.poki`）。
- 图标解析、证书管理、开机启动与系统到期提醒尚未完成；缺少自定义证书替换界面。
- 尚未经 Apple 服务与真机完整测试，iOS 版本兼容性未知。

## 安全说明

- 本仓库**不包含**任何证书（`.p12` / `.p8`）、描述文件（`.mobileprovision`）、IPA、Apple ID、密码或配对文件；`.gitignore` 已默认忽略这些类型。
- 账号密码不持久化；登录会话及密钥写入 Windows 凭据管理器。默认屏蔽原始日志，避免密码、验证码、Token 进入日志。
- 请勿向 issue、聊天或 CI 提交账号、验证码、密钥与配对文件。

## 许可证与第三方

- 本项目遵循 **AGPL-3.0-only**，完整许可证见 [LICENSE](LICENSE)（上游原文，未作修改）。
- 上游来源与固定提交见 [UPSTREAM.md](UPSTREAM.md)；上游第三方声明见 [docs/UPSTREAM-THIRD-PARTY-NOTICES.md](docs/UPSTREAM-THIRD-PARTY-NOTICES.md)。
- 主要第三方依赖：apple-codesign（MPL-2.0）、idevice（MIT）、.NET/WPF 与 Microsoft.Data.Sqlite（MIT）、SQLite（public domain）、SQLitePCLRaw（Apache-2.0）、keyring（MIT/Apache-2.0）、xUnit（Apache-2.0）等，汇总见 [THIRD-PARTY.md](THIRD-PARTY.md)。
- 上游声明：**尚未完成全部传递依赖的逐项许可证审计，在公开正式分发前须完成。**
