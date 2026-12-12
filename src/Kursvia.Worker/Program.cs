using Microsoft.Extensions.Hosting;

namespace Kursvia.Worker;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        WorkerSetup.Configure(builder);
        await builder.Build().RunAsync().ConfigureAwait(false);
    }
}
