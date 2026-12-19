using MyG.MobileMonitor.Devices;
using Xunit;

namespace MyG.MobileMonitor.Tests;

public sealed class DeviceProfileStoreTests
{
    [Fact]
    public void Missing_file_starts_empty_and_not_migrated()
    {
        using var dir = new TempDir();
        var store = new DeviceProfileStore(dir.File("devices.json"));
        Assert.Empty(store.GetAll());
        Assert.False(store.LegacyMigrationDone);
        Assert.Null(store.LoadWarning);
        Assert.False(File.Exists(dir.File("devices.json")));   // okuma dosya oluşturmaz
    }

    [Fact]
    public void Profiles_round_trip_with_safe_defaults()
    {
        using var dir = new TempDir();
        var path = dir.File("devices.json");
        new DeviceProfileStore(path).Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "Tablet", PreferredMode = DeviceMode.Monitor });

        var p = Assert.Single(new DeviceProfileStore(path).GetAll());
        Assert.Equal("A", p.DeviceId);
        Assert.Equal(DeviceMode.Monitor, p.PreferredMode);
        Assert.False(p.AutoStartWhenDiscovered);
        Assert.False(p.AutoReconnect);
        Assert.False(p.StartWithWindows);
        Assert.Equal(DeviceTransport.Auto, p.PreferredTransport);
        Assert.Equal(DeviceProfile.CurrentVersion, p.ProfileVersion);
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Contains("\"Monitor\"", File.ReadAllText(path));   // enum'lar metin olarak saklanır
    }

    [Fact]
    public void V2_profiles_migrate_to_v3_with_safe_deck_defaults()
    {
        using var dir = new TempDir();
        var path = dir.File("devices.json");
        File.WriteAllText(path, """{ "SchemaVersion": 2, "Devices": [ { "DeviceId": "A", "DisplayName": "T", "PreferredMode": "Monitor", "AutoStartWhenDiscovered": false, "ProfileVersion": 2 } ] }""");
        var p = Assert.Single(new DeviceProfileStore(path).GetAll());
        Assert.Equal(DeviceProfile.CurrentVersion, p.ProfileVersion);
        Assert.False(p.AutoStartWhenDiscovered);   // v1→v2 kuralı v2 profillere tekrar uygulanmaz
        Assert.False(p.CanEditDeck);
        Assert.Null(p.DeckProfileId);
        Assert.Contains("\"SchemaVersion\": 3", File.ReadAllText(path));
    }

    [Fact]
    public void Returned_profiles_are_copies()
    {
        using var dir = new TempDir();
        var store = new DeviceProfileStore(dir.File("devices.json"));
        store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "Tablet" });
        store.Get("A")!.AutoStartWhenDiscovered = true;
        Assert.False(store.Get("A")!.AutoStartWhenDiscovered);
    }

    [Fact]
    public void Corrupt_file_is_backed_up_not_overwritten()
    {
        using var dir = new TempDir();
        var path = dir.File("devices.json");
        File.WriteAllText(path, "{ bozuk");
        var store = new DeviceProfileStore(path);
        Assert.Empty(store.GetAll());
        Assert.NotNull(store.LoadWarning);
        Assert.Contains(Directory.GetFiles(dir.Path), f => System.IO.Path.GetFileName(f).StartsWith("devices.json.bad-"));
        Assert.Equal("{ bozuk", File.ReadAllText(path));
    }

    [Fact]
    public void Newer_schema_is_rejected_and_backed_up()
    {
        using var dir = new TempDir();
        var path = dir.File("devices.json");
        File.WriteAllText(path, """{ "SchemaVersion": 99, "Devices": [ { "DeviceId": "A", "DisplayName": "x" } ] }""");
        var store = new DeviceProfileStore(path);
        Assert.Empty(store.GetAll());
        Assert.NotNull(store.LoadWarning);
        Assert.Single(Directory.GetFiles(dir.Path, "devices.json.bad-*"));
    }

    [Fact]
    public void Empty_device_id_is_rejected()
    {
        using var dir = new TempDir();
        var store = new DeviceProfileStore(dir.File("devices.json"));
        Assert.Throws<ArgumentException>(() => store.Upsert(new DeviceProfile { DeviceId = " ", DisplayName = "x" }));
    }

    [Fact]
    public void Legacy_migration_runs_once_and_persists()
    {
        using var dir = new TempDir();
        var path = dir.File("devices.json");
        var store = new DeviceProfileStore(path);
        store.CompleteLegacyMigration([new DeviceProfile { DeviceId = "A", DisplayName = "a", PreferredMode = DeviceMode.Monitor }]);
        store.CompleteLegacyMigration([new DeviceProfile { DeviceId = "B", DisplayName = "b", PreferredMode = DeviceMode.Monitor }]);

        var reloaded = new DeviceProfileStore(path);
        Assert.True(reloaded.LegacyMigrationDone);
        Assert.Equal(new[] { "A" }, reloaded.GetAll().Select(p => p.DeviceId));
    }

    [Fact]
    public void Remove_deletes_profile_from_disk()
    {
        using var dir = new TempDir();
        var path = dir.File("devices.json");
        var store = new DeviceProfileStore(path);
        store.Upsert(new DeviceProfile { DeviceId = "A", DisplayName = "a" });
        Assert.True(store.Remove("A"));
        Assert.False(store.Remove("A"));
        Assert.Empty(new DeviceProfileStore(path).GetAll());
    }
}
