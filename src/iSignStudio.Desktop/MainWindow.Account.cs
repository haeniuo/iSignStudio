using System.Text.Json;
using System.Windows;
using iSignStudio.Core;

namespace iSignStudio.Desktop;

public sealed record PortalDevice(string DeviceId, string Name, string Udid);

public partial class MainWindow
{
    sealed record DeveloperTeam(string TeamId, string Name, bool IsFree)
    {
        public string Label => $"{Name} · {(IsFree ? "免费团队" : "开发者团队")} · {TeamId}";
    }

    string? savedAnisetteUrl, savedTeam;
    bool hasSavedSession, awaitingCode, sessionRejected;

    async Task ReadAccountAsync(bool initial = false)
    {
        var account = await engine.CallAsync("account");
        hasSavedSession = account.GetProperty("signed_in").GetBoolean();
        awaitingCode = account.GetProperty("pending_factor").ValueKind != JsonValueKind.Null;
        savedTeam = account.GetProperty("team_id").GetString();
        savedAnisetteUrl = account.GetProperty("anisette").TryGetProperty("url", out var url) ? url.GetString() : null;
        if (initial)
        {
            var info = await engine.CallAsync("app_info");
            Anisette.Text = savedAnisetteUrl ?? info.GetProperty("default_anisette").GetString() ?? "";
        }

        VerificationForm.Visibility = awaitingCode ? Visibility.Visible : Visibility.Collapsed;
        LoginForm.Visibility = !awaitingCode && (!hasSavedSession || sessionRejected)
            ? Visibility.Visible : Visibility.Collapsed;
        EditLoginButton.Visibility = hasSavedSession || awaitingCode ? Visibility.Visible : Visibility.Collapsed;
        EditLoginButton.Content = awaitingCode ? "重新开始登录" : "重新登录或换账号";
        CheckLoginButton.Visibility = hasSavedSession && !awaitingCode && !sessionRejected ? Visibility.Visible : Visibility.Collapsed;
        SignOutButton.Visibility = hasSavedSession ? Visibility.Visible : Visibility.Collapsed;

        vm.AccountStatus = awaitingCode ? "等待 Apple 验证码"
            : hasSavedSession ? "已有保存的登录" : "未登录";
        vm.AccountDetail = awaitingCode ? "在受信任的 Apple 设备上查看验证码，输入后点「确认验证码」。"
            : !hasSavedSession ? "导入 IPA、查看信息和找手机可以直接用。需要签名时再登录。"
            : savedTeam is null ? "可以点「检查登录」确认 Apple 仍接受这次登录，并查看可用的团队。"
            : "本机已记住签名团队。可以直接尝试签名，也可以先点「检查登录」。";
    }

    void ShowAccountProblem(EngineException error)
    {
        switch (error.Kind)
        {
            case "login_required":
            case "session_expired":
                sessionRejected = true;
                CheckLoginButton.Visibility = Visibility.Collapsed;
                vm.AccountStatus = error.Kind == "session_expired" ? "登录已失效" : "需要 Apple 登录";
                LoginForm.Visibility = Visibility.Visible;
                VerificationForm.Visibility = Visibility.Collapsed;
                TeamPanel.Visibility = Visibility.Collapsed;
                break;
            case "team_required":
            case "no_teams":
                vm.AccountStatus = error.Kind == "team_required" ? "需要选择签名团队" : "账号没有可用的签名团队";
                break;
            case "verification_required":
                vm.AccountStatus = "等待 Apple 验证码";
                break;
            case "anisette_mismatch":
                AccountTab.IsSelected = true;
                ServiceSettings.IsExpanded = true;
                vm.AccountDetail = error.Message;
                return;
            default:
                return;
        }
        AccountTab.IsSelected = true;
        vm.AccountDetail = error.Message;
    }

    string? ConsentUrl()
    {
        var url = Anisette.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            AccountTab.IsSelected = true;
            ServiceSettings.IsExpanded = true;
            vm.Status = "请输入有效的 HTTPS 认证服务地址。";
            return null;
        }
        if (Consent.IsChecked == true) return url;
        AccountTab.IsSelected = true;
        Consent.Focus();
        vm.Status = "请先在账号页阅读并勾选第三方认证服务说明。";
        return null;
    }

    string? SigningConsentUrl()
    {
        if (awaitingCode || !hasSavedSession || sessionRejected)
        {
            AccountTab.IsSelected = true;
            vm.Status = awaitingCode ? "请先完成 Apple 验证码确认。" : "请先完成 Apple 登录，再给 IPA 签名。";
            return null;
        }
        if (ConsentUrl() is not { } url) return null;
        if (string.Equals(url, savedAnisetteUrl, StringComparison.Ordinal)) return url;
        var error = new EngineException("anisette_mismatch");
        ShowAccountProblem(error);
        vm.Status = error.Message;
        return null;
    }

    void EditLogin(object sender, RoutedEventArgs e)
    {
        LoginForm.Visibility = Visibility.Visible;
        if (awaitingCode)
            vm.AccountDetail = "点「登录 Apple」可开始新的登录，原来的验证码将作废。";
        Email.Focus();
    }

    async void Login(object sender, RoutedEventArgs e)
    {
        var email = Email.Text.Trim();
        if (email.Length == 0 || Password.SecurePassword.Length == 0)
        {
            vm.Status = "请输入 Apple 账号和密码。";
            return;
        }
        if (ConsentUrl() is not { } url) return;

        StopAutoRenew("自动续签已关闭");
        await Execute("Apple 登录", async () =>
        {
            try
            {
                await engine.CallAsync("set_anisette", new { source = new { kind = "remote", url } });
                awaitingCode = false;
                VerificationForm.Visibility = Visibility.Collapsed;
                TeamPanel.Visibility = Visibility.Collapsed;
                await engine.CallAsync("sign_in", new
                {
                    apple_id = email, password = Password.Password, keep_password = false, anisette_consent = true
                });
                sessionRejected = false;
                Email.Clear();
                await ReadAccountAsync();
                vm.Output = vm.AccountDetail;
            }
            finally { Password.Clear(); }
        });
        if (awaitingCode) Code.Focus();
    }

    async void FinishLogin(object sender, RoutedEventArgs e)
    {
        if (!awaitingCode || ConsentUrl() is not { } url) return;
        var code = Code.Text.Trim();
        if (code.Length != 6 || !code.All(char.IsAsciiDigit))
        {
            vm.Status = "请输入 Apple 发来的 6 位数字验证码。";
            return;
        }
        await Execute("验证 Apple 登录", async () =>
        {
            try
            {
                await engine.CallAsync("finish_sign_in", new { code, anisette_url = url, anisette_consent = true });
                sessionRejected = false;
                await ReadAccountAsync();
                vm.Output = vm.AccountDetail;
            }
            finally { Code.Clear(); }
        });
    }

    async void CheckLogin(object sender, RoutedEventArgs e)
    {
        if (SigningConsentUrl() is not { } url) return;
        await Execute("检查 Apple 登录", async () =>
        {
            TeamPanel.Visibility = Visibility.Collapsed;
            var reply = await engine.CallAsync("teams", new { anisette_url = url, anisette_consent = true });
            var teams = reply.Deserialize<DeveloperTeam[]>(EngineJson) ?? [];
            if (teams.Length == 0) throw new EngineException("no_teams");
            TeamList.ItemsSource = teams;
            TeamList.SelectedItem = teams.FirstOrDefault(team => team.TeamId == savedTeam);
            if (teams.Length == 1 && TeamList.SelectedItem is null)
                TeamList.SelectedItem = teams[0];
            TeamPanel.Visibility = Visibility.Visible;
            vm.AccountStatus = "Apple 登录有效";
            vm.AccountDetail = teams.Any(team => team.TeamId == savedTeam)
                ? "已核对保存的团队，可以继续签名。"
                : teams.Length == 1 ? "只有一个可用团队，签名时会自动使用。"
                : "有多个团队，请在下方选一个并保存。";
            vm.Output = $"Apple 已回应，找到 {teams.Length} 个签名团队。";
        });
    }

    async void CheckAppIds(object sender, RoutedEventArgs e)
    {
        if (SigningConsentUrl() is not { } url) return;
        await Execute("查询签名名额", async () =>
        {
            var reply = await engine.CallAsync("app_id_status", new { anisette_url = url, anisette_consent = true });
            var count = reply.GetProperty("app_ids").GetInt32();
            var isFree = reply.GetProperty("is_free").GetBoolean();
            vm.Output = isFree
                ? $"Apple 返回 {count} 个 App ID。免费团队最多登记 10 个 App ID，请以 Apple 的实际判定为准。这个数字和手机上的应用数量分开计算。"
                : $"Apple 返回 {count} 个 App ID。手机上的应用数量单独计算。";
        });
    }

    async void RefreshPortalDevices(object sender, RoutedEventArgs e)
    {
        if (SigningConsentUrl() is not { } url) return;
        await Execute("查询 Apple 已登记设备", async () =>
        {
            var reply = await engine.CallAsync("devices", new { anisette_url = url, anisette_consent = true });
            vm.PortalDevices = reply.Deserialize<PortalDevice[]>(EngineJson) ?? [];
            vm.Output = $"Apple 返回 {vm.PortalDevices.Length} 台已登记设备。请对照当前 iPhone 的 UDID。";
        });
    }

    async void SelectTeam(object sender, RoutedEventArgs e)
    {
        if (TeamList.SelectedItem is not DeveloperTeam team)
        {
            vm.Status = "请从列表选一个签名团队。";
            return;
        }
        await Execute("保存签名团队", async () =>
        {
            await engine.CallAsync("choose_team", new { team_id = team.TeamId });
            savedTeam = team.TeamId;
            vm.AccountDetail = "已保存所选团队，之后签名会继续使用。";
        });
    }

    async void SignOut(object sender, RoutedEventArgs e) => await Execute("退出 Apple 账号", async () =>
    {
        await engine.CallAsync("sign_out");
        StopAutoRenew("自动续签已关闭");
        sessionRejected = false;
        Consent.IsChecked = false;
        TeamPanel.Visibility = Visibility.Collapsed;
        await ReadAccountAsync();
    });
}
