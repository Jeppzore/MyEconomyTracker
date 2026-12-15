using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using MyEconomyTracker.Core;

namespace MyEconomyTracker.Storage;

public sealed class TrackerStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, IgnoreReadOnlyProperties = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public string DataDirectory { get; }
    public string ImagesDirectory => Path.Combine(DataDirectory, "Images");
    private string DatabasePath => Path.Combine(DataDirectory, "tracker.db");
    public TrackerState State { get; private set; }

    public TrackerStore(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
        Directory.CreateDirectory(ImagesDirectory);
        using (var connection = Open(DatabasePath))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE IF NOT EXISTS tracker (id INTEGER PRIMARY KEY CHECK(id=1), version INTEGER NOT NULL, payload TEXT NOT NULL);";
            command.ExecuteNonQuery();
        }
        var loaded = Read(DatabasePath);
        State = loaded ?? new TrackerState();
        BudgetLogic.Validate(State);
        if (loaded == null) Commit(_ => { });
    }

    public void Commit(Action<TrackerState> change)
    {
        // Change a copy: failed validation or disk writes never mutate the visible state.
        var candidate = JsonSerializer.Deserialize<TrackerState>(JsonSerializer.Serialize(State, Json), Json)!;
        change(candidate);
        BudgetLogic.Validate(candidate);
        BudgetLogic.Reconcile(candidate, DateTimeOffset.UtcNow);
        using var connection = Open(DatabasePath);
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO tracker(id,version,payload) VALUES(1,$version,$data) ON CONFLICT(id) DO UPDATE SET version=$version,payload=$data;";
        command.Parameters.AddWithValue("$version", candidate.Version);
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(candidate, Json));
        command.ExecuteNonQuery();
        transaction.Commit();
        State = candidate;
    }

    public string ImportImage(string source)
    {
        var info = new FileInfo(source);
        var ext = info.Extension.ToLowerInvariant();
        if (info.Length > 10 * 1024 * 1024 || !new[] { ".png", ".jpg", ".jpeg", ".bmp" }.Contains(ext))
            throw new InvalidDataException("Choose a PNG, JPEG, or BMP image smaller than 10 MB.");
        var name = Guid.NewGuid().ToString("N") + ext;
        File.Copy(source, Path.Combine(ImagesDirectory, name));
        return name;
    }

    public void Backup(string destination)
    {
        if (Path.GetFullPath(destination).StartsWith(DataDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Save backups outside the Data folder.");
        var temp = Path.Combine(Path.GetTempPath(), "MyEconomyTracker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var output = Path.GetFullPath(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var source = Open(DatabasePath))
            using (var snapshot = Open(Path.Combine(temp, "tracker.db"))) source.BackupDatabase(snapshot);
            File.WriteAllText(Path.Combine(temp, "manifest.json"), "{\"format\":3}");
            Directory.CreateDirectory(Path.Combine(temp, "Images"));
            foreach (var file in State.Goals.Select(g => g.ImageFile).OfType<string>().Distinct())
                File.Copy(Path.Combine(ImagesDirectory, file), Path.Combine(temp, "Images", file));
            ZipFile.CreateFromDirectory(temp, output);
            File.Move(output, destination, true);
        }
        finally
        {
            Directory.Delete(temp, true);
            if (File.Exists(output)) File.Delete(output);
        }
    }

    public string Restore(string archive)
    {
        var stage = Path.Combine(Path.GetDirectoryName(DataDirectory)!, ".restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string? safety = null;
        try
        {
            using (var zip = ZipFile.OpenRead(archive))
            {
                if (zip.Entries.Count > 10_000 || zip.Entries.Sum(e => e.Length) > 250 * 1024 * 1024L) throw new InvalidDataException("This backup is too large.");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (!names.Add(name) || name.StartsWith('/') || name.Split('/').Any(s => s is ".." or "." || s.Contains(':')) ||
                        !(name is "tracker.db" or "manifest.json" or "Images/" || (name.StartsWith("Images/") && name.Split('/').Length == 2)))
                        throw new InvalidDataException("The backup contains unexpected files.");
                    if (entry.Length > 25 * 1024 * 1024L) throw new InvalidDataException("A backup file exceeds the size limit.");
                    if (name.EndsWith('/')) { Directory.CreateDirectory(Path.Combine(stage, "Images")); continue; }
                    var path = Path.Combine(stage, name.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                }
            }
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(stage, "manifest.json")));
            if (manifest.RootElement.GetProperty("format").GetInt32() is not (1 or 2 or 3)) throw new InvalidDataException("This backup version is not supported.");
            var restored = Read(Path.Combine(stage, "tracker.db")) ?? throw new InvalidDataException("No tracker data was found in the backup.");
            BudgetLogic.Validate(restored);
            foreach (var image in restored.Goals.Select(g => g.ImageFile).OfType<string>())
                if (!File.Exists(Path.Combine(stage, "Images", image))) throw new InvalidDataException("A goal image is missing from this backup.");
            Directory.CreateDirectory(Path.Combine(stage, "Images"));
            safety = DataDirectory + ".before-restore-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
            Directory.Move(DataDirectory, safety);
            try { Directory.Move(stage, DataDirectory); }
            catch { Directory.Move(safety, DataDirectory); throw; }
            State = restored;
            return safety;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    private static TrackerState? Read(string path)
    {
        using var connection = Open(path, readOnly: true);
        using var integrity = connection.CreateCommand();
        integrity.CommandText = "PRAGMA quick_check;";
        if ((string?)integrity.ExecuteScalar() != "ok") throw new InvalidDataException("The database integrity check failed.");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version,payload FROM tracker WHERE id=1;";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var version = reader.GetInt32(0);
        if (version is not (1 or 2 or 3)) throw new InvalidDataException("This database version is not supported by this app.");
        var payload = JsonNode.Parse(reader.GetString(1))?.AsObject() ?? throw new InvalidDataException("The tracker data is empty.");
        if (payload["Version"]?.GetValue<int>() != version) throw new InvalidDataException("The database and tracker data versions do not match.");
        if (version < 3) UpgradeActivities(payload);
        return payload.Deserialize<TrackerState>(Json) ?? throw new InvalidDataException("The tracker data is empty.");
    }

    private static void UpgradeActivities(JsonObject payload)
    {
        // v1 has no daily tracking. v2 stores a single activity directly on each person.
        foreach (var month in payload["Months"]?.AsArray() ?? new JsonArray())
        foreach (var personNode in month?["TrackerPeople"]?.AsArray() ?? new JsonArray())
        {
            var person = personNode!.AsObject();
            // Reuse the person ID in the activity namespace so repeated reads of old data are stable.
            var activityId = person["Id"]?.GetValue<Guid>() ?? Guid.Empty;
            var title = person.TryGetPropertyValue("ActivityTitle", out var oldTitle) ? oldTitle?.DeepClone() : JsonValue.Create("");
            var days = person.TryGetPropertyValue("CheckedDays", out var oldDays) ? oldDays?.DeepClone() : new JsonArray();
            person.Remove("ActivityTitle"); person.Remove("CheckedDays");
            person["Activities"] = new JsonArray(new JsonObject { ["Id"] = activityId.ToString(), ["Title"] = title, ["CheckedDays"] = days });
            foreach (var goal in payload["Goals"]?.AsArray() ?? new JsonArray())
                if (goal?["Kind"]?.GetValue<int>() == (int)GoalKind.MonthlyTracker && goal["TrackerPersonId"]?.GetValue<Guid>() == activityId &&
                    goal["Year"]?.GetValue<int>() == month!["Year"]?.GetValue<int>() && goal["Month"]?.GetValue<int>() == month["Month"]?.GetValue<int>())
                    goal["TrackerActivityId"] = activityId.ToString();
        }
        payload["Version"] = 3;
    }

    private static SqliteConnection Open(string path, bool readOnly = false)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = 3 }.ToString());
        connection.Open();
        return connection;
    }
}
