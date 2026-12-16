using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Proton.Drive.Sdk.Sync.Agent.Configuration;

public static class AppConfiguration
{
    private const string DefaultConfigFileName = "ProtonDrive.config.json";
    public const string CustomConfigFileName = "ProtonDrive.config.custom.json";

    /// <param name="appDataPath">The folder for the app's data. When null, it is the Proton Drive folder in the user's local application data.</param>
    public static IHostBuilder AddAppConfiguration(this IHostBuilder builder, string? appDataPath = null)
    {
        return builder
            .UseContentRoot(AppContext.BaseDirectory)
            .ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.Sources.Clear();

                configuration
                    .AddJsonFile(DefaultConfigFileName, optional: false, reloadOnChange: false)
                    .AddInMemoryCollection(new AppRuntimeConfigurationSource(appDataPath))
                    .AddJsonFile(CustomConfigFileName, optional: true, reloadOnChange: false);
            });
    }
}
