using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

// Windows only: the worker's age check reads the creation time, which cannot be set on Linux.
public sealed class WorkerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Deletes_old_files_and_keeps_new_ones()
    {
        var old = CreateFile("old.txt", TimeSpan.FromHours(1));
        var recent = CreateFile("recent.txt", TimeSpan.Zero);

        await RunUntilAsync(() => !File.Exists(old));

        Assert.True(File.Exists(recent));
    }

    [Fact]
    public async Task Creates_the_watch_folder_when_it_is_missing()
    {
        await RunUntilAsync(() => Directory.Exists(_folder));

        Assert.True(Directory.Exists(_folder));
    }

    [Fact]
    public async Task Keeps_running_when_a_file_is_in_use()
    {
        var locked = CreateFile("a-locked.txt", TimeSpan.FromHours(1));
        var other = CreateFile("b-old.txt", TimeSpan.FromHours(1));
        using var handle = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        await RunUntilAsync(() => !File.Exists(other));

        Assert.True(File.Exists(locked));
    }

    [Theory]
    [InlineData("Service:WatchDirectory")]
    [InlineData("Service:DelayInMillisecond")]
    [InlineData("Service:DeleteFileCreatedBeforeWhatMin")]
    public async Task Fails_when_a_setting_is_missing(string missing)
    {
        var settings = Settings();
        settings.Remove(missing);
        using var worker = CreateWorker(settings);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await worker.StartAsync(TestContext.Current.CancellationToken);
            await worker.ExecuteTask!;
        });
    }

    private Dictionary<string, string?> Settings() => new()
    {
        ["Service:WatchDirectory"] = _folder,
        ["Service:DelayInMillisecond"] = "20",
        ["Service:DeleteFileCreatedBeforeWhatMin"] = "1",
    };

    private static Worker CreateWorker(Dictionary<string, string?> settings) => new(
        NullLogger<Worker>.Instance,
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    private string CreateFile(string name, TimeSpan age)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "x");
        File.SetCreationTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    private async Task RunUntilAsync(Func<bool> condition)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var worker = CreateWorker(Settings());
        await worker.StartAsync(cancellationToken);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20, cancellationToken);

        // Let the current round finish, then confirm the loop did not fault.
        await Task.Delay(100, cancellationToken);
        Assert.False(worker.ExecuteTask!.IsFaulted);
        await worker.StopAsync(cancellationToken);
        Assert.True(condition());
    }
}
