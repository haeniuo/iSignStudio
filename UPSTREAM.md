# 固定上游
来源：https://github.com/JosssphZhou/poki
提交：2743a6b62bdb346a9bb1c1ee51c37ae0c5cd61d0
vendored desktop/，AGPL-3.0-only。修改：移除 Tauri 工作区成员、独立引擎名称、安全 Vault、命令白名单、Anisette 同意门槛、禁用服务器轮换和原始持久日志。不是原版 Poki Setup。

附加修改：移除签名私钥向手机的传递调用；关闭安装失败后的隐式局域网配对分享；安装后回查设备 Bundle ID、版本及 build；要求多团队显式选择；引擎限制仅安装原始 Bundle ID 为 nz.zheha.poki 的 IPA。编译所需的 deploy/cf-relay/worker.js 与 config/release-source.json 保存在 vendor/ 下；未开放 relay 命令。
