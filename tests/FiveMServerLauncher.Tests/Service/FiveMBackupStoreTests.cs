using System.IO;
using System.IO.Compression;
using FiveMServerLauncher.Service;
using Xunit;

namespace FiveMServerLauncher.Tests.Service;

// Real zips in a unique temp directory: a backup is only worth what comes back out of it.
public sealed class FiveMBackupStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cfx-backup-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new();

    private string Live => Path.Combine(_root, "live");

    private string Backups => Path.Combine(_root, "fivem-backups");

    private string Target => Path.Combine(_root, "restored");

    public FiveMBackupStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void CreateThenExtract_ShouldBringBackTheSameBytes()
    {
        // Given — binary, empty, nested and non-ASCII named files
        var random = new byte[200_000];
        new Random(7).NextBytes(random);
        Put(@"kvs\000001.ldb", random);
        Put(@"kvs\LOCK", []);
        Put(@"kvs\sub\José ñ.log", [1, 2, 3]);
        var store = Store();

        // When
        var backup = store.Create([Source("Kvp", "kvs")]);
        store.Extract(backup, "Kvp", Target);

        // Then
        Assert.Equal(Contents(Path.Combine(Live, "kvs")), Contents(Target));
    }

    [Fact]
    public void Extract_ShouldBringBackOnlyTheAskedItem()
    {
        // Given
        Put(@"kvs\a", [1]);
        Put(@"graphics\gta5_settings.xml", [2]);
        var store = Store();
        var backup = store.Create([Source("Kvp", "kvs"), Source("Graphics", "graphics")]);

        // When
        store.Extract(backup, "Graphics", Target);

        // Then
        Assert.Equal(["Kvp", "Graphics"], backup.Items);
        Assert.Equal(["gta5_settings.xml"], Contents(Target).Keys);
    }

    [Fact]
    public void List_ShouldAnswerTheNewestFirstWithWhatEachHolds()
    {
        // Given
        Put(@"kvs\a", [1]);
        var store = Store();
        Assert.Empty(store.List());
        store.Create([Source("Kvp", "kvs")]);
        _time.Advance(TimeSpan.FromHours(1));
        store.Create([Source("Other", "kvs")]);

        // When — read by another run of the launcher
        var backups = Store().List();

        // Then
        Assert.Equal(["Other", "Kvp"], backups.Select(backup => Assert.Single(backup.Items)));
        Assert.Equal(_time.GetUtcNow(), backups[0].CreatedAt);
    }

    [Fact]
    public void Create_WhenTwoAreMadeInTheSameSecond_ShouldKeepBoth()
    {
        // Given
        Put(@"kvs\a", [1]);
        var store = Store();

        // When
        var first = store.Create([Source("Kvp", "kvs")]);
        var second = store.Create([Source("Kvp", "kvs")]);

        // Then
        Assert.NotEqual(first.Path, second.Path);
        Assert.Equal(2, store.List().Count);
    }

    [Fact]
    public void Create_ShouldKeepTheFiveNewest()
    {
        // Given
        var store = Store();

        // When
        var made = Enumerable.Range(0, 7).Select(i => CreateOne(store, (byte)i)).ToList();

        // Then
        Assert.Equal(made.Skip(2).Reverse().Select(b => b.Path), store.List().Select(b => b.Path));
        Assert.Equal(5, Directory.GetFiles(Backups).Length);
    }

    [Fact]
    public void Create_ShouldNeverPruneTheLastBackupOfAnItem()
    {
        // Given — the only backup of one item, then many of another
        var store = Store();
        Put(@"config\fivem.cfg", [1]);
        var only = store.Create([Source("Keybinds", "config")]);

        // When
        var others = Enumerable.Range(0, 7).Select(i => CreateOne(store, (byte)i)).ToList();

        // Then
        Assert.Equal([.. others.Skip(2).Reverse().Select(b => b.Path), only.Path], store.List().Select(b => b.Path));

        // And a newer one of that item frees it
        _time.Advance(TimeSpan.FromMinutes(1));
        store.Create([Source("Keybinds", "config")]);
        Assert.False(File.Exists(only.Path));
    }

    [Fact]
    public void CreateThenExtract_ShouldKeepAReadOnlyFileReadOnly()
    {
        // Given — people lock their graphics settings this way
        Put(@"graphics\gta5_settings.xml", [2]);
        Put(@"graphics\other.xml", [3]);
        var live = Path.Combine(Live, @"graphics\gta5_settings.xml");
        File.SetAttributes(live, FileAttributes.ReadOnly);
        var store = Store();

        // When
        store.Extract(store.Create([Source("Graphics", "graphics")]), "Graphics", Target);

        // Then
        var restored = new FileInfo(Path.Combine(Target, "gta5_settings.xml"));
        Assert.True(restored.IsReadOnly);
        Assert.False(new FileInfo(Path.Combine(Target, "other.xml")).IsReadOnly);
        restored.IsReadOnly = false;
        File.SetAttributes(live, FileAttributes.Normal);
    }

    [Fact]
    public void List_ShouldRemoveWhatAnInterruptedBackupLeft()
    {
        // Given — one cut short long ago, one that may still be written, and a stranger's file
        Directory.CreateDirectory(Backups);
        var stale = Path.Combine(Backups, "2026-12-20 101112.zip.partial");
        var fresh = Path.Combine(Backups, "2026-12-20 101113.zip.partial");
        var stranger = Path.Combine(Backups, "film.zip.partial");
        foreach (var file in new[] { stale, fresh, stranger })
        {
            File.WriteAllText(file, "half");
        }

        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(stranger, DateTime.UtcNow.AddHours(-2));

        // When
        Store().List();

        // Then
        Assert.Equal([fresh, stranger], Directory.GetFiles(Backups).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Create_WhenToldToKeepAnOldOne_ShouldNotPruneIt()
    {
        // Given — five backups, the oldest about to be restored
        var store = Store();
        var made = Enumerable.Range(0, 5).Select(i => CreateOne(store, (byte)i)).ToList();
        _time.Advance(TimeSpan.FromMinutes(1));

        // When — the safety backup a restore makes first
        store.Create([Source("Kvp", "kvs")], keep: made[0]);

        // Then
        Assert.True(File.Exists(made[0].Path));
        Assert.False(File.Exists(made[1].Path));
    }

    [Fact]
    public void Create_WhenASourceCannotBeRead_ShouldFailAndLeaveNoTrace()
    {
        // Given — five good backups and a file another program holds
        var store = Store();
        var made = Enumerable.Range(0, 5).Select(i => CreateOne(store, (byte)i)).ToList();
        _time.Advance(TimeSpan.FromMinutes(1));

        // When
        using (File.Open(Path.Combine(Live, @"kvs\a"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<FiveMBackupException>(() => store.Create([Source("Kvp", "kvs")]));
        }

        // Then — no half-written zip, and no old backup given up for it
        Assert.Equal(made.Select(b => b.Path).Order(), Directory.GetFiles(Backups).Order());
    }

    [Fact]
    public void Create_WhenTheFolderCannotBeMade_ShouldFail()
    {
        // Given — a file where the backup folder should be
        Put(@"kvs\a", [1]);
        File.WriteAllText(Backups, "in the way");

        // When / Then
        Assert.Throws<FiveMBackupFolderException>(() => Store().Create([Source("Kvp", "kvs")]));
    }

    [Fact]
    public void Create_WithNothingToSave_ShouldFail()
    {
        // An empty backup would read as "your data is safe".
        Assert.Throws<FiveMBackupException>(() => Store().Create([]));
        Assert.Throws<FiveMBackupException>(() => Store().Create([new BackupSource("Kvp", Live, [])]));
    }

    [Theory]
    [InlineData(@"..\escaped.txt")]
    [InlineData(@"..\restored-sibling\escaped.txt")]
    [InlineData(@"C:\Windows\Temp\cfx-escaped.txt")]
    [InlineData("a.txt:stream")]
    public void Extract_WhenAPathWouldLeaveTheTarget_ShouldRefuseTheWholeItem(string path)
    {
        // Given — a zip edited so one file points elsewhere, beside an honest one
        var store = Store();
        var backup = CreateOne(store, 1);
        EditManifest(backup, json => json.Replace("\"a\"", System.Text.Json.JsonSerializer.Serialize(path)));

        // When / Then
        Assert.Throws<FiveMBackupException>(() => store.Extract(backup, "Kvp", Target));
        Assert.False(Directory.Exists(Target));
        Assert.Empty(Directory.GetFiles(_root, "*escaped*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Extract_WhenAFileWasChangedInTheZip_ShouldRefuseTheWholeItem()
    {
        // Given
        Put(@"kvs\b", [9]);
        var store = Store();
        var backup = CreateOne(store, 1);
        using (var zip = ZipFile.Open(backup.Path, ZipArchiveMode.Update))
        {
            zip.GetEntry("Kvp/b")!.Delete();
            using var stream = zip.CreateEntry("Kvp/b").Open();
            stream.WriteByte(8);
        }

        // When / Then — not even the files that are still fine
        Assert.Throws<FiveMBackupException>(() => store.Extract(backup, "Kvp", Target));
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void Extract_WhenTheTargetAlreadyExists_ShouldRefuse()
    {
        // Given — mixing old and restored files would give neither
        var store = Store();
        var backup = CreateOne(store, 1);
        Directory.CreateDirectory(Target);

        // When / Then
        Assert.Throws<FiveMBackupException>(() => store.Extract(backup, "Kvp", Target));
        Assert.True(Directory.Exists(Target));
    }

    [Fact]
    public void List_ShouldSkipWhatIsNotAGoodBackup()
    {
        // Given — a truncated zip, a stranger's zip and a leftover of an interrupted backup
        var store = Store();
        var good = CreateOne(store, 1);
        File.WriteAllBytes(Path.Combine(Backups, "2030-01-01 000000.zip"), [1, 2, 3]);
        using (ZipFile.Open(Path.Combine(Backups, "holiday.zip"), ZipArchiveMode.Create))
        {
        }

        File.WriteAllText(Path.Combine(Backups, "2030-01-02 000000.zip.partial"), "half");

        // When / Then
        Assert.Equal(good.Path, Assert.Single(store.List()).Path);
    }

    [Fact]
    public void Create_ShouldNeverPruneAFileItDidNotMake()
    {
        // Given — a user's own zip in the folder
        var store = Store();
        CreateOne(store, 0);
        var stranger = Path.Combine(Backups, "holiday.zip");
        File.WriteAllBytes(stranger, [1, 2, 3]);

        // When
        for (var i = 1; i < 8; i++)
        {
            CreateOne(store, (byte)i);
        }

        // Then
        Assert.True(File.Exists(stranger));
    }

    private FiveMBackupStore Store() => new(Backups, _time);

    private FiveMBackup CreateOne(FiveMBackupStore store, byte content)
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        Put(@"kvs\a", [content]);
        return store.Create([Source("Kvp", "kvs")]);
    }

    private BackupSource Source(string item, string folder)
    {
        var root = Path.Combine(Live, folder);
        return new BackupSource(
            item,
            root,
            Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).ToList());
    }

    private void Put(string relativePath, byte[] bytes)
    {
        var path = Path.Combine(Live, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static SortedDictionary<string, string> Contents(string folder) => new(
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f), f => Convert.ToHexString(File.ReadAllBytes(f))),
        StringComparer.Ordinal);

    private static void EditManifest(FiveMBackup backup, Func<string, string> edit)
    {
        using var zip = ZipFile.Open(backup.Path, ZipArchiveMode.Update);
        var entry = zip.GetEntry("manifest.json")!;
        string json;
        using (var reader = new StreamReader(entry.Open()))
        {
            json = reader.ReadToEnd();
        }

        var edited = edit(json);
        Assert.NotEqual(json, edited);
        entry.Delete();
        using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
        writer.Write(edited);
    }
}
