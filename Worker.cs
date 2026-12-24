public partial class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly IConfiguration _configuration;

    public Worker(ILogger<Worker> logger, IConfiguration configuration)
    {
        _logger = logger;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var folder = _configuration["Service:WatchDirectory"];
        var delay = _configuration.GetValue<int>("Service:DelayInMillisecond");
        var maxAge = TimeSpan.FromMinutes(_configuration.GetValue<double>("Service:DeleteFileCreatedBeforeWhatMin"));

        // A missing setting would otherwise mean a busy loop or deleting every file at once.
        if (string.IsNullOrWhiteSpace(folder) || delay <= 0 || maxAge <= TimeSpan.Zero)
            throw new InvalidOperationException("Set Service:WatchDirectory and positive values for Service:DelayInMillisecond and Service:DeleteFileCreatedBeforeWhatMin.");

        Directory.CreateDirectory(folder);

        while (!stoppingToken.IsCancellationRequested)
        {
            DeleteFilesOlderThan(folder, maxAge);
            await Task.Delay(delay, stoppingToken);
        }
    }

    private void DeleteFilesOlderThan(string folder, TimeSpan maxAge)
    {
        var cutoff = DateTime.UtcNow - maxAge;

        foreach (var file in new DirectoryInfo(folder).GetFiles())
        {
            if (file.CreationTimeUtc >= cutoff)
                continue;

            try
            {
                file.Delete();
                LogDeleted(file.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file in use or read-only must not stop the service; it is retried next round.
                LogDeleteFailed(ex, file.Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {FileName}")]
    private partial void LogDeleted(string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete {FileName}")]
    private partial void LogDeleteFailed(Exception exception, string fileName);
}
