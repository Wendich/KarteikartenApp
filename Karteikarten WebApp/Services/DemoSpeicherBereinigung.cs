using Karteikarten_WebApp.Data;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

public sealed class DemoSpeicherBereinigung : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DemoSpeicherBereinigung> _logger;

    public DemoSpeicherBereinigung(IServiceScopeFactory scopeFactory, ILogger<DemoSpeicherBereinigung> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.DemoSpeicherungen
                    .Where(d => d.Ablauf <= DateTime.UtcNow)
                    .ExecuteDeleteAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Abgelaufene Demo-Kartendaten konnten nicht gelöscht werden.");
            }
        }
    }
}
