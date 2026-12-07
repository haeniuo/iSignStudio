using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
namespace iSignStudio.Core;
public record IpaInfo(string Name,string Version,string BundleId,string MinimumOS,int Extensions,string Sha256);
public static class IpaService {
 public static async Task<IpaInfo> InspectAsync(string path, EngineClient engine) {
  using var zip=ZipFile.OpenRead(path);
  if(zip.Entries.Sum(x=>x.Length)>4L*1024*1024*1024) throw new InvalidDataException("IPA 解压体积超过限制");
  foreach(var e in zip.Entries) if(e.FullName.Replace('\\','/').Split('/').Contains("..") || e.FullName.StartsWith('/')) throw new InvalidDataException("IPA 存在危险路径");
  var result=await engine.CallAsync("inspect_ipa",new {ipa=Path.GetFullPath(path)});
  await using var f=File.OpenRead(path);var hash=Convert.ToHexString(await SHA256.HashDataAsync(f)).ToLowerInvariant();
  return new(result.GetProperty("name").GetString()!,result.GetProperty("version").GetString()!,result.GetProperty("bundle_id").GetString()!,result.GetProperty("minimum_os").GetString()!,result.GetProperty("extensions").GetInt32(),hash);
 }
}
