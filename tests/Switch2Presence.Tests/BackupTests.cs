using Switch2Presence.Core.Data;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Tests;

public class BackupTests
{
    private static readonly CatalogEntry Mk = new("1", "Mario Kart World", 2, "https://www.nintendo.com/mk.jpg", null, "Nintendo", "2025-06-05", null);

    [Fact]
    public void Ida_y_vuelta_a_otro_pc_sin_duplicar_ni_pisar_lo_editado()
    {
        using var t = new TempFolder();
        var (db, settings) = (new Database(t.File("a.db")), new SettingsStore(t.File("a.json")));
        var lib = new GameLibrary(db);
        lib.Import([Mk], "2026-01-01");
        lib.SetFavorite(lib.Find("n:1")!, true);
        lib.Edit(lib.Find("n:1")!, "Nombre de la copia", GamePlatform.Switch2, null, null);
        var own = lib.AddCustom("Mi juego", GamePlatform.Switch, null, null);
        var history = new HistoryRepository(db);
        var start = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
        history.Save(history.Begin(own, start), start.AddHours(2), TimeSpan.FromHours(2), true);
        settings.Update(s => s.ClipSeconds = 60);
        Backup.Export(db, settings.Current, t.File("copia"));

        var (db2, settings2) = (new Database(t.File("b.db")), new SettingsStore(t.File("b.json")));
        var lib2 = new GameLibrary(db2);
        lib2.Import([Mk], "2026-01-01");
        lib2.Edit(lib2.Find("n:1")!, "Nombre de aquí", GamePlatform.Switch2, null, null);
        var copy = Backup.Open(t.File("copia"));
        Assert.Equal(new BackupResult(1, 1), Backup.Import(copy, db2, settings2));
        Assert.Equal(new BackupResult(0, 0), Backup.Import(copy, db2, settings2));
        lib2.Load();
        Assert.Equal(("Nombre de aquí", true), (lib2.Find("n:1")!.Title, lib2.Find("n:1")!.IsFavorite));
        Assert.Equal("Mi juego", lib2.Find(own.Id)!.Title);
        Assert.Equal(TimeSpan.FromHours(2), new HistoryRepository(db2).Summary().Total);
        Assert.Equal(60, settings2.Current.ClipSeconds);
    }

    [Fact]
    public void Una_copia_imposible_se_rechaza_sin_tocar_nada()
    {
        using var t = new TempFolder();
        var (db, settings) = (new Database(t.File("a.db")), new SettingsStore(t.File("a.json")));
        var lib = new GameLibrary(db);
        var history = new HistoryRepository(db);
        var id = history.Begin(lib.AddCustom("Mi juego", GamePlatform.Switch, null, null), DateTimeOffset.UnixEpoch.AddDays(9000));
        history.Save(id, DateTimeOffset.UnixEpoch.AddDays(9001), TimeSpan.FromSeconds(4321), true);
        Backup.Export(db, settings.Current, t.File("buena"));
        var text = File.ReadAllText(t.File("buena"));
        Assert.Contains("4321", text);
        foreach (var bad in new[] { text.Replace("4321", "1000000000000000"), text.Replace("4321", "-1"), text.Replace("4321", "null"), text[..(text.Length / 2)], "{}", "null", "" })
        {
            File.WriteAllText(t.File("mala"), bad);
            Assert.Throws<InvalidDataException>(() => Backup.Open(t.File("mala")));
        }
        Assert.Single(Backup.Open(t.File("buena")).Sessions);
    }
}
