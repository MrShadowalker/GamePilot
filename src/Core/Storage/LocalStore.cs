using GamePilot.Core.Activity;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;

namespace GamePilot.Core;

public sealed record LocalSnapshot(int Format, Preferences Settings, DriverBook Drivers, List<Play> Plays)
{
    public LocalSnapshot Validate()
    {
        if (Format != 1 || Plays == null || Plays.Any(p => p == null || p.Seconds is < 0 or > 90000 ||
            string.IsNullOrWhiteSpace(p.Id) || p.Name == null) ||
            Plays.DistinctBy(p => (p.Session, p.Day)).Count() != Plays.Count)
            throw new InvalidDataException("备份版本或时长记录无效。");
        Preferences.Validate(Settings);
        DriverBook.Validate(Drivers);
        return this;
    }
}

public sealed class LocalStore
{
    static LocalStore() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    internal static void InitializeProvider() { } // Trigger the shared winsqlite3 type initializer.
    readonly string connection;
    public string Backups { get; }
    public const string Filename = "pilot.sqlite";
    public LocalStore(string root, bool readOnly = false)
    {
        Backups = Path.Combine(root, "backups");
        if (!readOnly) Directory.CreateDirectory(root);
        connection = new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(root, Filename), Pooling = false,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate
        }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        long version = (long)cmd.ExecuteScalar()!;
        if (version == 1) return;
        if (readOnly || version != 0) throw new InvalidDataException("不支持此数据库版本，请保留原文件。");
        var data = new LocalSnapshot(1, Preferences.Load(Path.Combine(root, "settings.json")),
            DriverBook.Load(Path.Combine(root, "driving", "drivers.json")),
            PlayHistory.Open(Path.Combine(root, "playtime.json")).Rows.ToList()).Validate();
        Backup("migration", data);
        using var tx = db.BeginTransaction();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE documents(name TEXT PRIMARY KEY, body TEXT NOT NULL);
            CREATE TABLE plays(session TEXT NOT NULL, day TEXT NOT NULL, game TEXT NOT NULL,
                name TEXT NOT NULL, seconds INTEGER NOT NULL CHECK(seconds BETWEEN 0 AND 90000),
                PRIMARY KEY(session,day));
            CREATE INDEX plays_by_game ON plays(game, day);
            PRAGMA user_version=1;
            """;
        cmd.ExecuteNonQuery();
        Replace(tx, data);
        tx.Commit();
    }
    SqliteConnection Open()
    {
        var db = new SqliteConnection(connection);
        db.Open();
        return db;
    }
    public LocalSnapshot Read()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        T Get<T>(string key)
        {
            cmd.CommandText = "SELECT body FROM documents WHERE name=$name";
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$name", key);
            return JsonSerializer.Deserialize<T>((string?)cmd.ExecuteScalar() ?? throw new InvalidDataException())!;
        }
        var settings = Get<Preferences>("settings");
        var drivers = Get<DriverBook>("drivers");
        cmd.Parameters.Clear();
        cmd.CommandText = "SELECT game,name,day,session,seconds FROM plays ORDER BY rowid";
        using var r = cmd.ExecuteReader();
        List<Play> plays = [];
        while (r.Read()) plays.Add(new(r.GetString(0),r.GetString(1),
            DateOnly.ParseExact(r.GetString(2),"yyyy-MM-dd",CultureInfo.InvariantCulture),
            Guid.Parse(r.GetString(3)),r.GetInt64(4)));
        return new LocalSnapshot(1,settings,drivers,plays).Validate();
    }
    static void Put(SqliteTransaction tx, string key, object value)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO documents VALUES($name,$body)";
        cmd.Parameters.AddWithValue("$name", key);
        cmd.Parameters.AddWithValue("$body", JsonSerializer.Serialize(value));
        cmd.ExecuteNonQuery();
    }
    static void WriteRows(SqliteTransaction tx, IEnumerable<Play> rows)
    {
        using var cmd = tx.Connection!.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO plays VALUES($s,$d,$g,$n,$t)";
        foreach (var p in rows)
        {
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$s",p.Session.ToString());
            cmd.Parameters.AddWithValue("$d",p.Day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$g",p.Id);
            cmd.Parameters.AddWithValue("$n",p.Name);
            cmd.Parameters.AddWithValue("$t",p.Seconds);
            cmd.ExecuteNonQuery();
        }
    }
    static void Replace(SqliteTransaction tx, LocalSnapshot data)
    {
        using var clear = tx.Connection!.CreateCommand();
        clear.Transaction = tx;
        clear.CommandText = "DELETE FROM plays";
        clear.ExecuteNonQuery();
        Put(tx,"settings",data.Settings);
        Put(tx,"drivers",data.Drivers);
        WriteRows(tx,data.Plays);
    }
    void Write(Action<SqliteTransaction> work)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        work(tx);
        tx.Commit();
    }
    public void Save(Preferences p) => Write(tx => Put(tx,"settings",Preferences.Validate(p)));
    public void Save(DriverBook b) => Write(tx => Put(tx,"drivers",DriverBook.Validate(b)));
    public void Upsert(IEnumerable<Play> rows) => Write(tx => WriteRows(tx,rows));

    public string Backup(string reason = "manual") => Backup(reason,Read());
    string Backup(string reason, LocalSnapshot data)
    {
        if (reason.Any(c => !char.IsAsciiLetter(c))) throw new ArgumentException(nameof(reason));
        Directory.CreateDirectory(Backups);
        string path = Path.Combine(Backups,$"{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{reason}-{Guid.NewGuid():N}.gpbackup");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        if (bytes.Length > 268435420) throw new IOException("备份超出 256 MiB 上限。");
        using (var file = new FileStream(path + ".tmp",FileMode.CreateNew,FileAccess.Write))
        {
            file.Write("GPB1"u8);
            file.Write(SHA256.HashData(bytes));
            file.Write(bytes);
            file.Flush(true);
        }
        File.Move(path + ".tmp",path);
        return path;
    }
    public static LocalSnapshot Inspect(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is < 37 or > 268435456) throw new InvalidDataException("备份大小无效。");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        var body = bytes.AsSpan(36);
        if (!bytes.AsSpan(0,4).SequenceEqual("GPB1"u8) ||
            !bytes.AsSpan(4,32).SequenceEqual(SHA256.HashData(body))) throw new InvalidDataException("备份校验失败。");
        return JsonSerializer.Deserialize<LocalSnapshot>(body)?.Validate() ?? throw new InvalidDataException();
    }
    // Startup recovery is only used with the desktop single-instance gate held.
    public static string Recover(string root, string path)
    {
        var data = Inspect(path);
        data.Settings.Trusted.Clear();
        string temp = Path.Combine(root,"recovery-" + Guid.NewGuid().ToString("N"));
        var db = new LocalStore(temp);
        db.Write(tx => Replace(tx,data));
        db.Read();
        string live = Path.Combine(root,Filename);
        string candidate = Path.Combine(temp,Filename);
        if (new[]{"-journal","-wal","-shm"}.Any(s => File.Exists(live + s)))
            throw new IOException("存在未完成的数据库事务，已保留原文件。");
        string old = Path.Combine(temp,"original.sqlite");
        if (File.Exists(live)) File.Replace(candidate,live,old);
        else File.Move(candidate,live);
        return temp;
    }
    public string Restore(string path)
    {
        var data = Inspect(path);
        var current = Read();
        data.Settings.Trusted.IntersectWith(current.Settings.Trusted);
        var safety = Backup("restore",current);
        Write(tx => Replace(tx,data));
        return safety;
    }
}
