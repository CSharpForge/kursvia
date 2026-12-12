using System.Security.Cryptography;
using Kursvia.Core.Abstractions;
using Kursvia.Core.Dispatches;
using Kursvia.Core.Embeds;
using Kursvia.Core.Launch;
using Kursvia.Core.Pipeline;
using Kursvia.Core.Pipeline.Steps;
using Kursvia.Core.Processing;
using Kursvia.Core.Quotas;
using Kursvia.Core.Uploads;
using Kursvia.Infrastructure.Data;
using Kursvia.Infrastructure.Dispatches;
using Kursvia.Infrastructure.Packages;
using Kursvia.Infrastructure.Scanning;
using Kursvia.Infrastructure.Scorm;
using Kursvia.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class SystemSecureRandom : ISecureRandom
{
    public void Fill(Span<byte> buffer) => RandomNumberGenerator.Fill(buffer);
}

/// <summary>A required setting is missing; the app names it and refuses to start (OPS-007).</summary>
public sealed class MissingSettingException(string setting) : InvalidOperationException($"The setting '{setting}' is required but missing.")
{
    public string Setting { get; } = setting;
}

public static class DependencyInjection
{
    /// <summary>Everything the web app and the worker share: database, storage, scanning, the pipeline and the services.</summary>
    public static IServiceCollection AddKursviaCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connection = Required(configuration, "ConnectionStrings:Kursvia");
        Required(configuration, "Storage:QuarantineRoot");
        Required(configuration, "Storage:WorkRoot");
        Required(configuration, "Content:Root");

        services.AddDbContext<KursviaDbContext>(o => o.UseSqlServer(connection));
        services.AddScoped<EfPackageStore>();
        services.AddScoped<IPackageRepository>(sp => sp.GetRequiredService<EfPackageStore>());
        services.AddScoped<IUsageReader>(sp => sp.GetRequiredService<EfPackageStore>());
        services.AddScoped<IVersionWorklist>(sp => sp.GetRequiredService<EfPackageStore>());
        services.AddScoped<ILabelDirectory>(sp => sp.GetRequiredService<EfPackageStore>());
        services.AddScoped<EfEmbedStore>();
        services.AddScoped<IEmbedRepository>(sp => sp.GetRequiredService<EfEmbedStore>());
        services.AddScoped<IAttemptRepository>(sp => sp.GetRequiredService<EfEmbedStore>());
        services.AddScoped<IDispatchRepository, EfDispatchStore>();
        services.AddScoped<IEmbeddersReader, EfFramingReader>();
        services.AddSingleton<IDispatchAssets, EmbeddedDispatchAssets>();

        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.Section));
        services.Configure<ContentStoreOptions>(configuration.GetSection(ContentStoreOptions.Section));
        services.Configure<ClamAvOptions>(configuration.GetSection(ClamAvOptions.Section));
        services.AddSingleton<IQuarantine, DiskQuarantine>();
        services.AddSingleton<IWorkArea, DiskWorkArea>();
        services.AddSingleton<IContentStore, DiskContentStore>();
        services.AddSingleton<IVirusScanner, ClamAvScanner>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<ISecureRandom, SystemSecureRandom>();

        services.AddSingleton(new UploadOptions(configuration.GetValue("Uploads:ChunkSize", UploadOptions.MaxChunkSize)));
        services.AddSingleton(Quotas(configuration));
        services.AddSingleton<IQuotaPolicy>(sp => new QuotaPolicy(sp.GetRequiredService<QuotaLimits>()));
        services.AddScoped<UploadService>();

        services.AddSingleton(sp => PipelineLimits.Default with
        {
            MaxTotalBytes = sp.GetRequiredService<QuotaLimits>().PackageBytes,
            MaxFileBytes = configuration.GetValue("ClamAv:MaxStreamBytes", PipelineLimits.Default.MaxFileBytes),
        });
        services.AddSingleton<IScormVersionHandler, Scorm12Handler>();
        services.AddSingleton<IScormVersionHandler, Scorm2004Handler>();
        services.AddSingleton<IManifestReader, ManifestReader>();
        services.AddSingleton<IPackageExtractor, SafeZipExtractor>();
        services.AddSingleton<IFileTypePolicy, FileTypePolicy>();

        // The order is the spec's order (package-pipeline.md, Behaviour); add a check by adding a step here.
        services.AddSingleton<IPackagePipelineStep, ArchiveScanStep>();
        services.AddSingleton<IPackagePipelineStep, ExtractionStep>();
        services.AddSingleton<IPackagePipelineStep, FileScanStep>();
        services.AddSingleton<IPackagePipelineStep, FileTypeStep>();
        services.AddSingleton<IPackagePipelineStep, ManifestStep>();
        services.AddSingleton(sp => new PackagePipeline(sp.GetServices<IPackagePipelineStep>()));

        services.AddScoped<PackageProcessor>();
        services.AddScoped<UploadJanitor>();
        services.AddScoped<Rescanner>();
        return services;
    }

    /// <summary>What only the web app needs: launch tokens and the content-auth rules (content-serving.md, player.md).</summary>
    public static IServiceCollection AddKursviaContentAccess(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var contentDomain = Required(configuration, "Content:Domain");
        var appOrigin = Required(configuration, "App:Origin");
        byte[] key;
        try
        {
            key = Convert.FromBase64String(Required(configuration, "Launch:SigningKey"));
        }
        catch (FormatException)
        {
            throw new MissingSettingException("Launch:SigningKey");
        }

        if (key.Length < LaunchSigningKey.MinimumBytes)
        {
            throw new MissingSettingException("Launch:SigningKey");
        }

        services.AddSingleton<ILaunchTokens>(new LaunchTokens(new LaunchSigningKey(key)));
        services.AddSingleton(new ContentAccessOptions(contentDomain, appOrigin));
        services.AddScoped<ContentAccess>();

        services.AddSingleton(new EmbedOptions(
            appOrigin,
            contentDomain,
            configuration["Content:Scheme"] is { Length: > 0 } scheme ? scheme : "https",
            TimeSpan.FromMinutes(configuration.GetValue("Launch:TokenLifetimeMinutes", 120)),
            TimeSpan.FromHours(configuration.GetValue("Tracking:TokenGraceHours", 12))));
        services.AddScoped<EmbedService>();
        services.AddScoped<EmbedLauncher>();
        services.AddScoped<Tracker>();
        services.AddScoped<EmbedResults>();
        services.AddScoped<DispatchService>();
        services.AddScoped<DispatchLauncher>();
        return services;
    }

    private static QuotaLimits Quotas(IConfiguration configuration)
    {
        var d = QuotaLimits.Default;
        var section = configuration.GetSection("Quotas");
        return new QuotaLimits(
            section.GetValue("StorageBytes", d.StorageBytes),
            section.GetValue("PackageBytes", d.PackageBytes),
            section.GetValue("MaxPackages", d.MaxPackages),
            section.GetValue("UploadsPerDay", d.UploadsPerDay),
            section.GetValue("LaunchesPerMonth", d.LaunchesPerMonth));
    }

    private static string Required(IConfiguration configuration, string key) =>
        configuration[key] is { Length: > 0 } value ? value : throw new MissingSettingException(key);
}
