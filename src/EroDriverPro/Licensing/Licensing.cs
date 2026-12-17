using EroDriverPro.Core;

namespace EroDriverPro.Licensing;

// ---------------------------------------------------------------------------
// GİZLİ LİSANS ALTYAPISI — Şu an arayüzde hiçbir lisans öğesi YOKTUR.
// Varsayılan: LICENSE_MODE=UNLIMITED, LICENSE_UI_VISIBLE=false, LICENSE_VALIDATION_REQUIRED=false.
// Uzak doğrulama sunucusu henüz YAZILMAMIŞTIR; IRemoteLicenseApi yalnızca bir sözleşmedir.
// ---------------------------------------------------------------------------

public enum LicenseMode { Unlimited, Local, Remote }

public sealed record LicensePolicy(LicenseMode Mode, bool UiVisible, bool ValidationRequired)
{
    public static LicensePolicy Default { get; } = new(LicenseMode.Unlimited, false, false);

    public static LicensePolicy Load(Func<string, string?>? env = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        var mode = (env("LICENSE_MODE") ?? "UNLIMITED").Trim().ToUpperInvariant() switch
        {
            "LOCAL" => LicenseMode.Local,
            "REMOTE" => LicenseMode.Remote,
            _ => LicenseMode.Unlimited
        };
        return new LicensePolicy(mode, ParseBool(env("LICENSE_UI_VISIBLE")), ParseBool(env("LICENSE_VALIDATION_REQUIRED")));
    }

    private static bool ParseBool(string? v) => string.Equals(v?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
}

public sealed record LicenseState(LicenseMode Mode, bool IsActive, DateTimeOffset? ExpiresAt, IReadOnlySet<string> Features)
{
    public static LicenseState Unlimited { get; } = new(LicenseMode.Unlimited, true, null, new HashSet<string> { "*" });
}

public static class Features
{
    public const string DriverCenter = "drivers";
    public const string DllCenter = "dll";
    public const string Maintenance = "maintenance";
    public const string Gaming = "gaming";
    public const string Recording = "recording";
    public const string Software = "software";
    public const string Downloads = "downloads";
    public const string EroAi = "eroai";
}

public interface ILicenseValidator
{
    Task<LicenseState> ValidateAsync(CancellationToken ct);
}

/// <summary>Gelecekteki yönetim paneli için sözleşme. Henüz bir uygulaması yoktur.</summary>
public interface IRemoteLicenseApi
{
    Task<LicenseState> ValidateAsync(string licenseKey, string machineId, CancellationToken ct);
}

public interface IEntitlementService
{
    LicensePolicy Policy { get; }
    LicenseState Current { get; }
    bool IsEnabled(string feature);
}

public sealed class EntitlementService : IEntitlementService
{
    public LicensePolicy Policy { get; }
    public LicenseState Current { get; private set; } = LicenseState.Unlimited;

    public EntitlementService(LicensePolicy? policy = null)
    {
        Policy = policy ?? LicensePolicy.Load();
        if (Policy.Mode != LicenseMode.Unlimited)
            Log.Warn($"LICENSE_MODE={Policy.Mode} istendi ancak doğrulayıcı henüz uygulanmadı; sınırsız modda devam ediliyor.");
    }

    public bool IsEnabled(string feature)
        => Current.IsActive && (Current.Features.Contains("*") || Current.Features.Contains(feature))
           && (Current.ExpiresAt is null || Current.ExpiresAt > DateTimeOffset.UtcNow);
}
