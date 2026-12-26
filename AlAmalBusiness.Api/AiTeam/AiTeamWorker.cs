using AlAmalBusiness.Application.Services.Interface.AiTeam;
using AlAmalBusiness.Domain.Constants;
using System.Threading.Channels;

namespace AlAmalBusiness.Api.AiTeam
{
    // The queue the console's "run now" buttons and the morning schedule put
    // AiRun ids on. In memory: a run queued just before a restart is lost, and
    // the worker marks it Failed on the next start.
    public sealed class AiRunQueue : IAiRunQueue
    {
        private readonly Channel<int> _channel = Channel.CreateBounded<int>(new BoundedChannelOptions(50)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });

        public ChannelReader<int> Reader => _channel.Reader;

        public void Enqueue(int runId) => _channel.Writer.TryWrite(runId);
    }

    // Runs the AI team's background jobs one at a time, each in its own DI
    // scope (its own DbContext), and every 15 minutes asks whether today's
    // morning cycle is due, and every minute posts the scheduled posts whose
    // time has come (each claimed with a conditional UPDATE, so both
    // instances may look and only one posts). The day's claim is the AiRuns unique index, not
    // this timer, so a restart or the second instance during a blue/green
    // deploy can't run it twice. AiTeam:SchedulerEnabled = false stops the
    // morning cycle on this instance; runs from the console still work.
    public sealed class AiTeamWorker : BackgroundService
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan PublishEvery = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);

        private readonly AiRunQueue _queue;
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<AiTeamWorker> _logger;
        private readonly bool _schedulerEnabled;

        public AiTeamWorker(IAiRunQueue queue, IServiceScopeFactory scopes, IConfiguration config, ILogger<AiTeamWorker> logger)
        {
            _queue = (AiRunQueue)queue;
            _scopes = scopes;
            _logger = logger;
            _schedulerEnabled = config.GetValue("AiTeam:SchedulerEnabled", true);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                // Runs from the console start at once; only the timed work
                // (cleanup, the morning cycle) waits for the app to settle.
                await Task.WhenAll(ConsumeAsync(stoppingToken), TimedAsync(stoppingToken), PublishLoopAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // App shutting down.
            }
        }

        private async Task ConsumeAsync(CancellationToken ct)
        {
            await foreach (var runId in _queue.Reader.ReadAllAsync(ct))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var team = scope.ServiceProvider.GetRequiredService<IAiTeamService>();
                    await team.ExecuteRunAsync(runId);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "AI team run {RunId} failed.", runId);
                }
            }
        }

        // Every 15 minutes: fail runs a stopped process left behind (a run
        // queued on the old instance during a deploy would otherwise stay
        // Queued, and block new runs of its kind, until the next restart),
        // then ask whether today's morning cycle is due.
        private async Task TimedAsync(CancellationToken ct)
        {
            await Task.Delay(StartupDelay, ct);
            if (!_schedulerEnabled)
                _logger.LogInformation("The AI team's morning cycle is off on this instance (AiTeam:SchedulerEnabled).");
            while (!ct.IsCancellationRequested)
            {
                await FailLeftoversAsync();
                if (!_schedulerEnabled)
                {
                    await Task.Delay(CheckEvery, ct);
                    continue;
                }
                try
                {
                    using var scope = _scopes.CreateScope();
                    var team = scope.ServiceProvider.GetRequiredService<IAiTeamService>();
                    var runId = await team.ClaimScheduledDailyRunAsync();
                    if (runId != null)
                    {
                        _logger.LogInformation("AI team morning cycle {RunId} queued for {Day:yyyy-MM-dd}.", runId, AppClock.Now);
                        _queue.Enqueue(runId.Value);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "AI team morning check failed.");
                }
                await Task.Delay(CheckEvery, ct);
            }
        }

        // Scheduled posts. Runs on every instance whatever SchedulerEnabled says:
        // a post someone scheduled must go out, and the claim prevents doubles.
        private async Task PublishLoopAsync(CancellationToken ct)
        {
            await Task.Delay(StartupDelay, ct);
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var team = scope.ServiceProvider.GetRequiredService<IAiTeamService>();
                    var n = await team.PublishDueAsync();
                    if (n > 0) _logger.LogInformation("AI team published {Count} scheduled posts.", n);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "AI team scheduled publishing failed.");
                }
                await Task.Delay(PublishEvery, ct);
            }
        }

        // Runs left Queued/Running by a process that stopped (a deploy, a
        // crash). A live run, here or on the other instance, is younger than
        // the cutoff: a morning cycle takes a few minutes.
        private async Task FailLeftoversAsync()
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var repo = scope.ServiceProvider.GetRequiredService<AlAmalBusiness.Domain.IRepositories.AiTeam.IAiTeamRepo>();
                var n = await repo.FailStaleRunsAsync(AppClock.Now.AddMinutes(-20));
                if (n > 0) _logger.LogWarning("Marked {Count} unfinished AI team runs as failed.", n);
                // A publish takes well under 5 minutes; older means the process died mid-way.
                var p = await repo.ResetStalePublishingAsync(AppClock.Now.AddMinutes(-10));
                if (p > 0) _logger.LogWarning("Put {Count} interrupted AI team posts back to Ready.", p);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Couldn't clean up unfinished AI team runs.");
            }
        }
    }
}
