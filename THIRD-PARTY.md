# 第三方依赖
- Poki Setup 核心与 bridge：AGPL-3.0-only，固定提交见 UPSTREAM.md；本项目修改版。对应源码随项目提供。
- apple-codesign 0.29：MPL-2.0，Rust Mach-O 签名；最终依赖版本见 Cargo.lock。
- idevice 0.1.68：MIT，设备协议；其依赖 aws-lc 等须保留相应声明。
- .NET / WPF、Microsoft.Data.Sqlite：MIT；SQLite 为 public domain；SQLitePCLRaw：Apache-2.0。
- keyring：MIT/Apache-2.0；serde、tokio 等传递依赖见 Cargo.lock 和各 crate 随包 LICENSE。
- xUnit：Apache-2.0；Microsoft.NET.Test.Sdk：MIT，仅用于测试。
- Inno Setup：其专用许可，仅用于生成安装器，不作为签名引擎。

上游完整第三方声明见 docs/UPSTREAM-THIRD-PARTY-NOTICES.md。尚未完成所有传递依赖的逐项许可证审计；在公开正式分发前须完成。未捆绑 Apple 驱动或 Apple 专有认证库。
