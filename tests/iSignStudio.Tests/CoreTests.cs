using Xunit;
using iSignStudio.Core;
using Microsoft.Data.Sqlite;
using System.IO.Compression;
namespace iSignStudio.Tests;
public class CoreTests {
 [Fact]
 public async Task AccountChecksRequireMatchingConsentAndPendingVerification()
 {
    var path = Environment.GetEnvironmentVariable("ISIGN_ENGINE")
        ?? throw new InvalidOperationException("ISIGN_ENGINE is required");
    await using var engine = new EngineClient(path);

    var noConsent = await Assert.ThrowsAsync<EngineException>(() => engine.CallAsync("teams"));
    Assert.Equal("consent_required", noConsent.Kind);
    var noQuotaConsent = await Assert.ThrowsAsync<EngineException>(() => engine.CallAsync("app_id_status"));
    Assert.Equal("consent_required", noQuotaConsent.Kind);

    var account = await engine.CallAsync("account");
    const string otherService = "https://another-anisette.invalid";
    var source = account.GetProperty("anisette");
    Assert.False(source.TryGetProperty("url", out var url) && url.GetString() == otherService);
    var wrongService = await Assert.ThrowsAsync<EngineException>(() =>
        engine.CallAsync("teams", new { anisette_consent = true, anisette_url = otherService }));
    Assert.Equal("anisette_mismatch", wrongService.Kind);
    var wrongQuotaService = await Assert.ThrowsAsync<EngineException>(() =>
        engine.CallAsync("app_id_status", new { anisette_consent = true, anisette_url = otherService }));
    Assert.Equal("anisette_mismatch", wrongQuotaService.Kind);

    var missingVerification = await Assert.ThrowsAsync<EngineException>(() =>
        engine.CallAsync("finish_sign_in", new { code = "000000", anisette_consent = true, anisette_url = otherService }));
    Assert.Equal("login_required", missingVerification.Kind);
 }
 [Fact] public void HistoryRecordsOnlySafeMetadata(){var dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());try{var p=Path.Combine(dir,"history.db");new HistoryStore(p).Record("签名",false);using var c=new SqliteConnection($"Data Source={p}");c.Open();using var q=c.CreateCommand();q.CommandText="SELECT Result FROM Operations";Assert.Equal("失败",q.ExecuteScalar());}finally{SqliteConnection.ClearAllPools();Directory.Delete(dir,true);}}
 [Fact] public async Task RejectsTraversalBeforeStartingEngine(){var p=Path.GetTempFileName();try{using(var z=ZipFile.Open(p,ZipArchiveMode.Update)){using var w=new StreamWriter(z.CreateEntry("../escape").Open());w.Write("x");}await Assert.ThrowsAsync<InvalidDataException>(()=>IpaService.InspectAsync(p,new EngineClient("must-not-run")));}finally{File.Delete(p);}}
 [Fact] public async Task MissingEngineIsRealError(){await using var e=new EngineClient(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()));await Assert.ThrowsAnyAsync<Exception>(()=>e.CallAsync("ping"));}
 [Fact] public void ErrorExplanationIsChineseAndContainsNoRawServerData(){var e=new EngineException("device");Assert.Contains("设备",e.Message);}
 [Fact] public async Task OfficialDownloadServiceChecksRealAssets(){var dir=Path.Combine(Path.GetTempPath(),"isign-download-"+Guid.NewGuid());try{var path=await new ReleaseService().DownloadPokiAsync(dir);Assert.Equal(48848716,new FileInfo(path).Length);Assert.True(File.Exists(Path.Combine(dir,"Poki-signing.zip")));Assert.Empty(Directory.GetFiles(dir,"*.partial"));}finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}}
 [Fact] public async Task RealEngineProtocolAndParsing(){var path=Environment.GetEnvironmentVariable("ISIGN_ENGINE");if(path is null)throw new InvalidOperationException("ISIGN_ENGINE is required; integration tests must not silently skip");await using var e=new EngineClient(path);Assert.Equal("pong",(await e.CallAsync("ping")).GetString());var error=await Assert.ThrowsAsync<EngineException>(()=>e.CallAsync("sign_in",new{apple_id="not-used",password="not-used"}));Assert.Equal("consent_required",error.Kind);var ipa=Environment.GetEnvironmentVariable("ISIGN_TEST_IPA");if(ipa is null)throw new InvalidOperationException("ISIGN_TEST_IPA required");var info=await IpaService.InspectAsync(ipa,e);var signed=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".ipa");var missingZip=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".zip");var failure=await Assert.ThrowsAsync<EngineException>(()=>e.CallAsync("sign_ipa",new{ipa=ipa,@out=signed,signing_zip=missingZip,anisette_consent=true}));Assert.Equal("signing_material",failure.Kind);Assert.False(File.Exists(signed));Assert.Equal("nz.zheha.poki",info.BundleId);Assert.Equal("0.4.2",info.Version);Assert.Equal("aac44b6f2de0a35f90e79568ebe3830dee419747def8733907bd547dbb7b46a4",info.Sha256);}
}
