using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using iSignStudio.Core;

namespace iSignStudio.Desktop;

public partial class MainWindow
{
    string? SelectedUdid()
    {
        if (vm.SelectedDevice is { } device && !string.IsNullOrWhiteSpace(device.Phone.Udid))
            return device.Phone.Udid;
        vm.Status = "请先在设备管理里刷新并选中一部 iPhone。";
        return null;
    }

    async Task ReadDevicesAsync()
    {
        var selected = vm.SelectedDevice?.Phone.Udid;
        vm.Devices = [];
        vm.SelectedDevice = null;
        var reply = await engine.CallAsync("phones");
        vm.Devices = reply.Deserialize<DeviceRow[]>(EngineJson) ?? [];
        vm.SelectedDevice = vm.Devices.FirstOrDefault(row => row.Phone.Udid == selected);
        vm.Output = vm.Devices.Length == 0
            ? "Apple 连接服务已回应，当前没有发现 iPhone。请解锁手机、确认连接后再刷新。"
            : $"找到 {vm.Devices.Length} 部设备。点选一行后可以配对或复制 UDID。";
    }

    async void RefreshDevices(object sender, RoutedEventArgs e) => await Execute("刷新设备", ReadDevicesAsync);

    async void PairDevice(object sender, RoutedEventArgs e)
    {
        if (SelectedUdid() is not { } udid) return;
        await Execute("配对所选设备", async () =>
        {
            await engine.CallAsync("pair", new { udid });
            vm.Output = "配对完成。刷新列表可以查看当前信任状态。";
        });
    }

    void CopyUdid(object sender, RoutedEventArgs e)
    {
        if (SelectedUdid() is not { } udid) return;
        try { Clipboard.SetText(udid); vm.Status = "已复制所选设备的 UDID"; }
        catch (System.Runtime.InteropServices.ExternalException) { vm.Status = "剪贴板正被占用，请再试一次。"; }
    }

    void AppleDevices(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(
        "https://support.apple.com/zh-cn/118290") { UseShellExecute = true });

    void SetRenewals(RenewalRecord[] records, string? selected)
    {
        vm.Renewals = records;
        vm.SelectedRenewal = records.FirstOrDefault(record => record.Udid == selected);
    }

    async void RefreshRenewals(object sender, RoutedEventArgs e) => await Execute("刷新签名记录", async () =>
    {
        var selected = vm.SelectedRenewal?.Udid;
        var reply = await engine.CallAsync("records");
        SetRenewals(reply.Deserialize<RenewalRecord[]>(EngineJson) ?? [], selected);
        vm.Output = vm.Renewals.Length == 0
            ? "还没有续签记录。用本软件成功签名并安装 Poki 后，记录才会出现在这里。"
            : "请选择要续签的设备记录。";
    });

    RenewalRecord? SelectedRecord()
    {
        if (vm.SelectedRenewal is not { } record || string.IsNullOrWhiteSpace(record.Udid))
        {
            vm.Status = "请先刷新签名记录，再选中一条记录。";
            return null;
        }
        if (record.Version == "0.4.2" && record.Build == "1515") return record;
        vm.Status = "当前续签只支持 Poki 0.4.2 Beta 2（1515）。";
        return null;
    }

    void UpdateExpiry(string udid, long expiresAt)
    {
        var selected = vm.SelectedRenewal?.Udid;
        SetRenewals(vm.Renewals.Select(record => record.Udid == udid
            ? record with { ProfileExpiresAt = expiresAt } : record).ToArray(), selected);
    }

    async void RenewDevice(object sender, RoutedEventArgs e)
    {
        if (SelectedRecord() is not { } record || SigningConsentUrl() is not { } url) return;
        await Execute("手动续签", async () =>
        {
            var reply = await engine.CallAsync("renew", new { udid = record.Udid, anisette_url = url, anisette_consent = true });
            var expiresAt = reply.GetProperty("profile_expires_at").GetInt64();
            UpdateExpiry(record.Udid, expiresAt);
            vm.Output = $"续签和设备回查通过。新到期时间：{DateTimeOffset.FromUnixTimeSeconds(expiresAt).ToLocalTime():g}";
        });
    }

    async void EnableAutoRenew(object sender, RoutedEventArgs e)
    {
        if (SelectedRecord() is not { } record || SigningConsentUrl() is null) return;
        autoRenewTarget = record;
        vm.AutoRenewStatus = $"已为 {record.PhoneName} 开启自动续签。";
        renewTimer.Start();
        await CheckAutoRenewAsync();
    }

    void DisableAutoRenew(object sender, RoutedEventArgs e) => StopAutoRenew("自动续签已关闭");

    void StopAutoRenew(string message)
    {
        renewTimer.Stop();
        autoRenewTarget = null;
        vm.AutoRenewStatus = message;
    }

    async Task CheckAutoRenewAsync()
    {
        if (vm.Busy || fileDialogOpen || autoRenewTarget is not { } target || SigningConsentUrl() is not { } url) return;
        await Execute("自动续签", async () =>
        {
            var reply = await engine.CallAsync("renew_due", new { udid = target.Udid, anisette_url = url, anisette_consent = true });
            var expiry = reply.GetProperty("profile_expires_at").GetInt64();
            var localExpiry = DateTimeOffset.FromUnixTimeSeconds(expiry).ToLocalTime();
            UpdateExpiry(target.Udid, expiry);
            if (reply.GetProperty("renewed").GetBoolean())
            {
                history.Record("自动续签", true);
                vm.Status = "自动续签已完成";
                vm.AutoRenewStatus = $"{target.PhoneName} 已自动续签，到期时间 {localExpiry:g}。";
            }
            else
                vm.AutoRenewStatus = $"{target.PhoneName} 到期时间 {localExpiry:g}，现在还不用续签。";
        }, quiet: true, onError: error =>
        {
            var message = Explain("自动续签", error);
            if (error is EngineException { Kind: "needs_person" or "login_required" or "session_expired" or "team_required" or "no_teams" or "verification_required" or "anisette_mismatch" or "consent_required" or "signing_material" or "update_preflight" or "certificate_limit" or "apple" })
                StopAutoRenew("自动续签已暂停。" + message);
            else
                vm.AutoRenewStatus = "本次自动检查失败，15 分钟后再试。" + message;
        });
    }
}
