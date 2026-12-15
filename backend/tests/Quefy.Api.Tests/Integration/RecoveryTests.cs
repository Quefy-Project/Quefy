using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Quefy.Application.Vibes;
using Quefy.Domain.Queue;
using Quefy.Infrastructure.Persistence;
using static Quefy.Api.Tests.Integration.FakeCatalog;

namespace Quefy.Api.Tests.Integration;

/// <summary>What survives an API restart: work that only lived in memory must be picked up again.</summary>
[Collection(ApiCollection.Name)]
public class RecoveryTests(QuefyApiFactory api)
{
    [DbFact]
    public async Task Vibe_checks_lost_in_a_restart_are_queued_again_on_start()
    {
        var host = await api.UserAsync("Host");
        var (roomId, _) = await host.CreateRoomAsync();
        var item = await host.AddAsync(roomId, Motylek);
        await WaitForVerdictAsync(roomId, item, v => v != "checking");

        // As if the API had stopped right after the add: the item is still "checking" and its job is gone.
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QuefyDbContext>();
            await db.QueueItems.Where(i => i.Id == item)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.VibeVerdict, VibeVerdict.Checking));
        }

        await WaitForVerdictAsync(roomId, item, v => v == "checking");
        var worker = api.Services.GetServices<IHostedService>().OfType<TrackProcessingWorker>().Single();
        await worker.RequeueUnfinishedAsync(CancellationToken.None);

        await WaitForVerdictAsync(roomId, item, v => v != "checking");
    }

    private async Task WaitForVerdictAsync(Guid roomId, Guid itemId, Func<string, bool> done)
    {
        string? verdict = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            using (var scope = api.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<QuefyDbContext>();
                verdict = JsonNamingPolicy.CamelCase.ConvertName(
                    (await db.QueueItems.AsNoTracking().Where(i => i.Id == itemId).Select(i => i.VibeVerdict).SingleAsync()).ToString());
            }

            if (done(verdict))
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Verdict stayed '{verdict}' in room {roomId}");
    }
}
