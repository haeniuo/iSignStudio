using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace iSignStudio.Core;

public sealed class EngineException(string kind, long? appleCode = null, string? appleAction = null, string? capability = null, string? rawMessage = null)
    : Exception(Explain(kind, appleCode, appleAction, capability))
{
    public string Kind { get; } = kind;
    public long? AppleCode { get; } = kind == "apple" ? appleCode : null;
    public string? RawMessage { get; } = rawMessage;
    public string? AppleMessage { get; } = kind == "apple" ? rawMessage : null;
    public string? AppleOperation { get; } = kind == "apple" ? OperationLabel(appleAction) : null;
    public string? CapabilityName { get; } = kind == "ipa_capability" ? CapabilityLabel(capability) : null;

    static string? CapabilityLabel(string? capability) => capability switch
    {
        "push_notifications" => "推送通知",
        "keychain_groups" => "钥匙串访问组",
        "app_groups" => "应用组",
        "sign_in_with_apple" => "使用 Apple 登录",
        "associated_domains" => "关联域名",
        "wifi_info" => "读取 Wi-Fi 信息",
        "nfc" => "NFC 读取",
        "icloud" => "iCloud",
        _ => null
    };

    static string? OperationLabel(string? action) => action switch
    {
        "list_teams" => "查询开发团队",
        "list_app_ids" => "查询 App ID",
        "register_app_id" => "登记 App ID",
        "download_profile" => "获取安装描述文件",
        "register_device" => "登记 iPhone",
        "list_devices" => "查询已登记设备",
        "list_certificates" => "查询开发证书",
        "create_certificate" => "申请开发证书",
        "revoke_certificate" => "撤销开发证书",
        "app_group" => "设置应用组",
        "update_app_id" => "更新应用权限",
        _ => null
    };

    static string Explain(string kind, long? appleCode, string? appleAction, string? capability) => kind switch
    {
        "consent_required" => "请先确认远程 Anisette 的隐私说明",
        "usbmuxd" => "连不上 Apple 的手机连接服务。请打开 Apple Devices 或 iTunes，确认里面能看到 iPhone，再回这里刷新。",
        "device" => "无法与设备通信。请确认 iPhone 仍连接、已解锁并信任此电脑。",
        "needs_person" => "这一步需要你确认。请查看下方的操作步骤。",
        "login_required" => "当前没有可用的 Apple 登录，请先在账号页登录。",
        "session_expired" => "Apple 已拒绝这次保存的登录，请在账号页重新登录。",
        "team_required" => "请在账号页检查登录，然后从列表选择并保存签名团队。",
        "no_teams" => "Apple 接受了登录，但未返回签名团队。请检查 Apple 开发者账号是否已启用。",
        "anisette_mismatch" => "当前同意的认证服务与保存的地址不同。请恢复原地址，或确认新地址后重新登录。",
        "verification_required" => "请先完成账号页上的双重认证。",
        "certificate_limit" => "已达到 Apple 证书额度；本工具不会自动撤销其他证书",
        "sign" => "重签失败：请检查 IPA 权限和描述文件",
        "signing_material" => "Poki 的 IPA 或签名文件未通过检查。请在 IPA 管理里加载官方 Poki 文件后再试。",
        "encrypted_ipa" => "这个 IPA 的程序文件仍受加密保护。请使用你有权安装的开发版或未加密 IPA。",
        "ipa_unsupported" => "这个 IPA 的格式或结构暂不支持。请确认它是为真实 iPhone 或 iPad 构建的完整 IPA。",
        "ipa_capability" when CapabilityLabel(capability) is { } name =>
            $"当前签名无法保留「{name}」权限，已停止。请使用开发者提供的兼容版本。",
        "ipa_capability" => "当前签名无法保留 IPA 要求的一项权限，已停止。请使用开发者提供的兼容版本。",
        "same_ipa_path" => "请给签名输出选一个不同的文件名，保留原始 IPA。",
        "developer_mode" => "请先在 iPhone 上手动开启开发者模式，再回来安装。",
        "update_preflight" => "本次续签未能核对原来的 Poki、设备或签名身份。请保留手机上的应用，检查签名记录和账号。",
        "apple" when appleCode == 35 && OperationLabel(appleAction) is not null =>
            "Apple 要求确认开发者协议。请在 Apple Developer 账号页检查是否有待确认的协议。",
        "apple" when appleCode == 7460 && appleAction == "register_device" =>
            "Apple 拒绝登记这台 iPhone；请查看下方的原始报文和设备列表。",
        "apple" when appleCode == 9416 && appleAction == "register_app_id" =>
            "Apple 拒绝了 App ID 的登记名称。名称应只包含英文字母、数字和空格。",
        "apple" when OperationLabel(appleAction) is { } operation => $"Apple 拒绝了「{operation}」请求。",
        "apple" => "Apple 拒绝了操作。请查看下方的操作步骤和错误码。",
        "http" => "无法连接认证或下载服务，请检查网络",
        "bad_request" => "操作参数不完整",
        "engine_protocol" => "签名引擎返回了无效数据，请检查引擎版本",
        "engine_exit" => "签名引擎意外退出，未收到操作结果；请重新操作",
        _ => "引擎操作失败（" + kind + "）；请检查网络、授权和设备状态"
    };
}

/// <summary>Owns one persistent engine session so pending two-factor authentication stays in memory.</summary>
public sealed class EngineClient(string executable, IReadOnlyList<string>? arguments = null) : IAsyncDisposable
{
    const string FramePrefix = "ISIGN/1 ";
    readonly SemaphoreSlim gate = new(1, 1);
    Process? process;
    Task? stderr;
    long requestId;
    bool disposed;
    bool framed;

    public event Action<string, double?>? Progress;

    async Task<Process> StartAsync()
    {
        if (process is { HasExited: false }) return process;
        await StopAsync();
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments ?? []) info.ArgumentList.Add(argument);
        info.Environment["POKI_SETUP_HOME"] = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iSignStudio", "engine");
        info.Environment.Remove("POKI_SETUP_FILE_SECRETS");
        info.Environment["ISIGN_ENGINE_FRAMED"] = "1";
        var started = Process.Start(info) ?? throw new IOException("无法启动签名引擎");
        process = started;
        // Capture this process, not the mutable field; never persist raw diagnostics or credentials.
        stderr = DrainAsync(started);
        return started;
    }

    static async Task DrainAsync(Process owned)
    {
        while (await owned.StandardError.ReadLineAsync() is not null) { }
    }

    static void KillOwned(Process owned)
    {
        try { if (!owned.HasExited) owned.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { } // Exit raced with cancellation.
    }

    async Task StopAsync()
    {
        var owned = process;
        var drain = stderr;
        process = null;
        stderr = null;
        framed = false;
        if (owned is null) return;
        try
        {
            KillOwned(owned);
            await owned.WaitForExitAsync();
            if (drain is not null) await drain;
        }
        finally { owned.Dispose(); }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (disposed) return;
            disposed = true;
            await StopAsync();
        }
        finally { gate.Release(); }
    }

    public async Task<JsonElement> CallAsync(string command, object? args = null, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ct.ThrowIfCancellationRequested();
            var owned = await StartAsync();
            // This registration is disposed before any cleanup can dispose the owned Process.
            using var registration = ct.Register(() => KillOwned(owned));
            var id = ++requestId;
            await owned.StandardInput.WriteLineAsync(
                JsonSerializer.Serialize(new { id, cmd = command, args = args ?? new { } }).AsMemory(), ct);
            while (await owned.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                var hasPrefix = line.StartsWith(FramePrefix, StringComparison.Ordinal);
                if (framed && !hasPrefix) continue;
                if (hasPrefix) framed = true;
                using var document = JsonDocument.Parse(hasPrefix ? line[FramePrefix.Length..] : line);
                var root = document.RootElement;
                if (root.TryGetProperty("event", out var ev) && ev.GetString() == "progress")
                {
                    var data = root.GetProperty("data");
                    var label = data.TryGetProperty("id", out var step) && step.ValueKind == JsonValueKind.String
                        ? step.GetString() ?? "任务" : "任务";
                    double? percent = data.TryGetProperty("fraction", out var fraction) && fraction.ValueKind == JsonValueKind.Number
                        && fraction.TryGetDouble(out var value) && double.IsFinite(value) ? Math.Clamp(value, 0, 1) : null;
                    Progress?.Invoke(label, percent);
                }
                if (root.TryGetProperty("id", out var responseId)
                    && responseId.ValueKind == JsonValueKind.Number && responseId.GetInt64() == id)
                {
                    if (root.TryGetProperty("err", out var error))
                    {
                        var kind = error.GetProperty("kind").GetString()!;
                        var code = error.TryGetProperty("apple_code", out var value) &&
                            value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
                            ? number : (long?)null;
                        var action = error.TryGetProperty("apple_action", out var stepName) &&
                            stepName.ValueKind == JsonValueKind.String ? stepName.GetString() : null;
                        var missingCapability = error.TryGetProperty("capability", out var capability) &&
                            capability.ValueKind == JsonValueKind.String ? capability.GetString() : null;
                        var rawMessage = error.TryGetProperty("message", out var message) &&
                            message.ValueKind == JsonValueKind.String ? message.GetString() : null;
                        throw new EngineException(kind, code, action, missingCapability, rawMessage);
                    }
                    return root.GetProperty("ok").Clone();
                }
            }
            ct.ThrowIfCancellationRequested();
            throw new EngineException("engine_exit");
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            await StopAsync();
            throw new OperationCanceledException(ct);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException
            || (error is InvalidOperationException && error is not ObjectDisposedException))
        {
            await StopAsync();
            throw new EngineException("engine_protocol");
        }
        catch (IOException)
        {
            await StopAsync();
            ct.ThrowIfCancellationRequested();
            throw new EngineException("engine_exit");
        }
        catch (EngineException error) when (error.Kind == "engine_exit")
        {
            await StopAsync();
            throw;
        }
        finally { gate.Release(); }
    }
}
