namespace iSignStudio.Desktop;

public sealed record DeviceRow(PhoneDetails Phone, DeviceFacts? Facts, string? Error)
{
    public string Name => string.IsNullOrWhiteSpace(Facts?.Name) ? "iPhone（名称未读取）" : Facts.Name;
    public string Ios => string.IsNullOrWhiteSpace(Facts?.Ios) ? "未知" : Facts.Ios;
    public string Connection => Phone.Link.Kind switch { "usb" => "USB", "muxed" or "wifi" => "Wi-Fi", _ => "未知" };
    public string Pairing => Facts?.PairedWithThisComputer switch
    {
        true => "已信任",
        false => "未配对或未信任",
        null => "未知，请解锁后刷新"
    };
}

public sealed record PhoneDetails(string Udid, DeviceLink Link);
public sealed record DeviceLink(string Kind);
public sealed record DeviceFacts(string Name, string Ios, bool PairedWithThisComputer);

public sealed record RenewalRecord(string Udid, string PhoneName, string Version, string Build, long ProfileExpiresAt)
{
    public string Expiry => DateTimeOffset.FromUnixTimeSeconds(ProfileExpiresAt).ToLocalTime().ToString("g");
    public string BuildLabel => $"{Version} ({Build})";
}
