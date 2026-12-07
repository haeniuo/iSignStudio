using Microsoft.Data.Sqlite;
namespace iSignStudio.Core;
public sealed class HistoryStore {
 readonly string connection;
 public HistoryStore(string path){Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);connection=new SqliteConnectionStringBuilder{DataSource=path}.ToString();using var c=Open();using var cmd=c.CreateCommand();cmd.CommandText="CREATE TABLE IF NOT EXISTS Operations(Id INTEGER PRIMARY KEY, Time TEXT NOT NULL, Operation TEXT NOT NULL, Result TEXT NOT NULL)";cmd.ExecuteNonQuery();}
 SqliteConnection Open(){var c=new SqliteConnection(connection);c.Open();return c;}
 public void Record(string operation, bool success, string? diagnostic = null)
 {
    using var c = Open();
    using var cmd = c.CreateCommand();
    cmd.CommandText = "INSERT INTO Operations(Time,Operation,Result) VALUES($t,$o,$r)";
    cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToString("O"));
    cmd.Parameters.AddWithValue("$o", operation);
    cmd.Parameters.AddWithValue("$r", success ? "成功" : diagnostic is null ? "失败" : $"失败 · {diagnostic}");
    cmd.ExecuteNonQuery();
 }
}
