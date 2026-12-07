using System.Windows;
using System.Windows.Media;
using System.Net.Http;
using System.Text.Json;
using System.Diagnostics;
using System.Windows.Threading;
using Microsoft.Win32;
using iSignStudio.Core;
namespace iSignStudio.Desktop;
public partial class MainWindow:Window {
 readonly StudioViewModel vm=new();readonly EngineClient engine=new(System.IO.Path.Combine(AppContext.BaseDirectory,"isign-engine.exe"));
 readonly HistoryStore history=new(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"iSignStudio","history.db"));
 readonly DispatcherTimer renewTimer = new() { Interval = TimeSpan.FromMinutes(15) };
 static readonly JsonSerializerOptions EngineJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
 RenewalRecord? autoRenewTarget;
 bool dark, fileDialogOpen;
 string? lastStep;

 public MainWindow()
 {
    InitializeComponent();
    DataContext = vm;
    engine.Progress += (step, fraction) => Dispatcher.Invoke(() => {
        lastStep = step switch {
            "phone" => "查找手机", "pair" => "检查配对", "devmode" => "检查开发者模式",
            "account" => "检查 Apple 账号", "release" => "读取 Poki 文件", "identity" => "检查证书",
            "sign" => "签名", "profiles" => "安装描述文件", "install" => "安装到手机",
            "pairing_file" => "处理配对信息", "all" => "核对安装结果", _ => "引擎处理中"
        };
        vm.Status = "正在" + lastStep;
        if (fraction is { } value) vm.Progress = value * 100;
    });
    renewTimer.Tick += async (_, _) => await CheckAutoRenewAsync();
    Anisette.TextChanged += (_, _) => Consent.IsChecked = false;
    Consent.Unchecked += (_, _) =>
    {
        if (autoRenewTarget is not null)
            StopAutoRenew("自动续签已关闭，请重新确认服务后再开启。");
    };
    Loaded += async (_, _) => await Execute("读取本机账号状态", () => ReadAccountAsync(initial: true), quiet: true);
    Closed += async (_, _) => { renewTimer.Stop(); await engine.DisposeAsync(); };
 }

 async Task Execute(string op, Func<Task> action, bool quiet = false, Action<Exception>? onError = null)
 {
    if (vm.Busy) return;
    vm.Busy = true;
    IsEnabled = false;
    lastStep = null;
    vm.Progress = 0;
    if (!quiet) {
        vm.Status = "正在执行：" + op;
        vm.Output = "";
    }
    try {
        await action();
        if (!quiet) {
            vm.Status = op + "已完成";
            history.Record(op, true);
        }
    } catch (Exception e) {
        if (e is EngineException engineError) ShowAccountProblem(engineError);
        var appleDetail = e is EngineException { AppleCode: { } code } apple
            ? $"{apple.AppleOperation ?? lastStep ?? "Apple 请求"} · Apple 错误码 {code}\n{apple.AppleMessage}" : null;
        var detail = appleDetail ?? (e is EngineException { CapabilityName: { } name }
            ? $"{lastStep ?? "检查签名权限"} · 无法保留的权限：{name}" : null)
            ?? (e is EngineException { Kind: "certificate_limit", RawMessage: { } raw } ? raw : null);
        if (onError is not null) onError(e);
        else {
            vm.Status = Explain(op, e);
            var kind = e is EngineException error ? error.Kind : e.GetType().Name;
            vm.Output = detail ?? (lastStep is { } step ? $"出错步骤：{step}　·　{kind}" : $"错误类型：{kind}");
        }
        if (!quiet) history.Record(op, false, detail);
    } finally {
        vm.Progress = 0;
        vm.Busy = false;
        IsEnabled = true;
    }
 }

 static string Explain(string operation, Exception error) => error switch {
    EngineException engineError => engineError.Message,
    HttpRequestException => "无法下载 Poki。请检查 GitHub 连线，或在 IPA 管理里选择已下载的文件。",
    System.IO.InvalidDataException => "文件未通过检查。请选择完整的官方 Poki 文件。",
    _ => operation + "失败：" + error.GetType().Name
 };
 async Task Call(string cmd,object? args=null){var result=await engine.CallAsync(cmd,args);
 if(cmd is "install" && result.TryGetProperty("record",out var record))vm.Output="安装反馈已验证。签名到期："+DateTimeOffset.FromUnixTimeSeconds(record.GetProperty("profile_expires_at").GetInt64()).ToLocalTime().ToString("g");
 if(cmd is "install" && result.TryGetProperty("profile_expires_at",out var expiry))vm.Output="已在 iPhone 上回查到应用。签名到期："+DateTimeOffset.FromUnixTimeSeconds(expiry.GetInt64()).ToLocalTime().ToString("g");
 if(cmd=="sign_ipa")vm.Output="已保存签名后的 IPA。签名到期："+DateTimeOffset.FromUnixTimeSeconds(result.GetProperty("profile_expires_at").GetInt64()).ToLocalTime().ToString("g");
 }
 async Task CallWithCertificateApproval(string cmd, object args, string anisetteUrl)
 {
    try { await Call(cmd, args); }
    catch (EngineException error) when (error.Kind == "certificate_limit")
    {
        var pending = await engine.CallAsync("certificate_replacement_pending", new { anisette_url = anisetteUrl, anisette_consent = true });
        var serial = pending.ValueKind == JsonValueKind.String ? pending.GetString() : null;
        if (string.IsNullOrWhiteSpace(serial)) throw;
        var question = $"Apple 账号已有开发证书，序列号：{serial}。\n\n{error.RawMessage}\n\n更换证书会让它签名的现有 App 暂时无法打开，直到用新证书重新安装。确定更换这张证书并继续本次签名吗？";
        if (MessageBox.Show(this, question, "确认更换 Apple 开发证书", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            throw;
        await engine.CallAsync("approve_certificate_replacement", new { expected_serial = serial, anisette_url = anisetteUrl, anisette_consent = true });
        await Call(cmd, args);
    }
 }
 async void CheckEngine(object sender, RoutedEventArgs e) => await Execute("检查引擎", async () =>
 {
    var info = await engine.CallAsync("app_info");
    vm.Output = $"引擎版本 {info.GetProperty("version").GetString()} · {info.GetProperty("arch").GetString()}";
 });
 async Task Import(string path){var info=await IpaService.InspectAsync(path,engine);vm.Ipa=path;vm.IpaDetails=$"{info.Name} · {info.Version}\nBundle ID：{info.BundleId}\n最低 iOS：{info.MinimumOS} · 扩展：{info.Extensions}\nSHA-256：{info.Sha256}";}
 bool PickFile(FileDialog dialog)
 {
    fileDialogOpen = true;
    try { return dialog.ShowDialog(this) == true; }
    finally { fileDialogOpen = false; }
 }
 async void Choose(object s,RoutedEventArgs e){var d=new OpenFileDialog{Filter="iOS 应用|*.ipa"};if(PickFile(d))await Execute("解析 IPA",()=>Import(d.FileName));}
 async void FileDrop(object s,DragEventArgs e){if(e.Data.GetData(DataFormats.FileDrop) is string[] files&&files.Length==1)await Execute("解析 IPA",()=>Import(files[0]));}
 async void Download(object s,RoutedEventArgs e)=>await Execute("加载官方 Poki",async()=>{var path=await new ReleaseService(System.IO.Path.Combine(AppContext.BaseDirectory,"assets")).DownloadPokiAsync(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"iSignStudio","downloads"));await Import(path);});
 bool HasImportedIpa()
 {
    if (System.IO.File.Exists(vm.Ipa)) return true;
    vm.Status = "请先在 IPA 管理里选择一个 IPA 文件。";
    return false;
 }
 async void Install(object sender, RoutedEventArgs e)
 {
    if (!HasImportedIpa() || SigningConsentUrl() is not { } url || SelectedUdid() is not { } udid) return;
    await Execute("签名并安装", () => CallWithCertificateApproval("install", new { ipa=vm.Ipa, udid, seed_ddi=false, hand_off=false, anisette_consent=true, anisette_url=url }, url));
 }
 async void Sign(object sender, RoutedEventArgs e)
 {
    if (!HasImportedIpa() || SigningConsentUrl() is not { } url) return;
    var dialog = new SaveFileDialog { Filter="IPA|*.ipa", FileName=System.IO.Path.GetFileNameWithoutExtension(vm.Ipa)+"-signed.ipa" };
    if (PickFile(dialog)) await Execute("签名", () => CallWithCertificateApproval("sign_ipa", new { ipa=vm.Ipa, @out=dialog.FileName, anisette_consent=true, anisette_url=url }, url));
 }
 void Theme(object sender, RoutedEventArgs e)
 {
    dark = !dark;
    foreach (var (key, light, night) in new (string, uint, uint)[]
    {
        ("CanvasBrush", 0xF2F5FA, 0x121927), ("SurfaceBrush", 0xFFFFFF, 0x1C2739),
        ("TextBrush", 0x18243A, 0xEDF2FA), ("MutedBrush", 0x465874, 0xB0C0D9),
        ("LineBrush", 0xD4DDEA, 0x3D4C63), ("TintBrush", 0xE7EEFA, 0x263855),
        ("AccentTextBrush", 0x174DAD, 0xAFCBFF)
    })
    {
        var color = dark ? night : light;
        Resources[key] = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color));
    }
    ThemeButton.Content = dark ? "浅色模式" : "深色模式";
 }
 void Docs(object s,RoutedEventArgs e)=>Process.Start(new ProcessStartInfo("https://poki.bot/docs/install"){UseShellExecute=true});
}
