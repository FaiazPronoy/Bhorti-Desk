namespace SchoolAdmission.Api.Configuration;

public class AdmissionSettings
{
    public const int DefaultHoldDurationSeconds = 600;

    public required string ConnectionString { get; init; }
    public required int HoldDurationSeconds { get; init; }
    public required string[] CorsAllowedOrigins { get; init; }

    // Off by default, so the eight original endpoints answer exactly as the contract says:
    // no login, identity from X-Student-Id. Turn it on for a real deployment.
    public bool SignInRequired { get; init; }

    // Anti-abuse limits. All off by default for the same reason.
    public int MaxActiveHoldsPerGuardian { get; init; } = 3;
    public int HoldCooldownSeconds { get; init; }
    public bool RateLimitsEnabled { get; init; }

    // First admin account, created at start when there is no staff yet.
    public string? AdminEmail { get; init; }
    public string? AdminPassword { get; init; }

    // Without an SMS provider the one-time code is written to the log. Only for local use.
    public bool LogOtpCodes { get; init; }

    // A public demo: the sign-in code is shown on screen, and all data is wiped once a day.
    public bool DemoMode { get; init; }

    // How often the background worker offers freed seats and writes timed notices. 0 is off.
    public int SeasonWorkerSeconds { get; init; } = 5;

    // Shared secret for signing sandbox payment callbacks and slip codes.
    public string PaymentSandboxSecret { get; init; } = DefaultLocalSecret;
    public string SlipSecret { get; init; } = DefaultLocalSecret;
    // Both are printed in this public repository, so they protect nothing.
    public const string DefaultLocalSecret = "local-only-secret-change-me";
    public const string DefaultLocalPassword = "change-this-local-password";

    // The address of the web app, for the link in the slip's QR. Null: the address the
    // request came from.
    public string? PublicAppUrl { get; init; }

    // Off only for plain http on localhost. Behind HTTPS it must be on.
    public bool SecureCookies { get; init; } = true;

    // Problems found while reading the settings. Logged once the app has a logger.
    public List<string> Warnings { get; } = new();

    public bool AllowsAnyOrigin => CorsAllowedOrigins.Length == 0 || CorsAllowedOrigins.Contains("*");

    public static AdmissionSettings Load(IConfiguration configuration)
    {
        var connectionString = configuration["DATABASE_CONNECTION_STRING"];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = configuration["ConnectionStrings:Default"];
        }
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "No database connection string. Set DATABASE_CONNECTION_STRING or ConnectionStrings__Default.");
        }

        var warnings = new List<string>();
        var holdText = configuration["HOLD_DURATION_SECONDS"];
        var holdSeconds = DefaultHoldDurationSeconds;
        if (!string.IsNullOrWhiteSpace(holdText))
        {
            if (int.TryParse(holdText, out var parsed) && parsed > 0)
            {
                holdSeconds = parsed;
            }
            else
            {
                warnings.Add($"HOLD_DURATION_SECONDS is \"{holdText}\", which is not a positive whole number. Using {DefaultHoldDurationSeconds}.");
            }
        }

        var origins = (configuration["CORS_ALLOWED_ORIGINS"] ?? "*")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var settings = new AdmissionSettings
        {
            ConnectionString = connectionString,
            HoldDurationSeconds = holdSeconds,
            CorsAllowedOrigins = origins,
            SignInRequired = IsTrue(configuration["SIGN_IN_REQUIRED"]),
            MaxActiveHoldsPerGuardian = PositiveOr(configuration["MAX_ACTIVE_HOLDS_PER_GUARDIAN"], 3, allowZero: false),
            HoldCooldownSeconds = PositiveOr(configuration["HOLD_COOLDOWN_SECONDS"], 0, allowZero: true),
            RateLimitsEnabled = IsTrue(configuration["RATE_LIMITS_ENABLED"]),
            AdminEmail = configuration["ADMIN_EMAIL"]?.Trim(),
            AdminPassword = configuration["ADMIN_PASSWORD"],
            LogOtpCodes = IsTrue(configuration["OTP_LOG_CODES"]),
            SecureCookies = !IsFalse(configuration["COOKIE_SECURE"]),
            DemoMode = IsTrue(configuration["DEMO_MODE"]),
            SeasonWorkerSeconds = PositiveOr(configuration["SEASON_WORKER_SECONDS"], 5, allowZero: true),
            PaymentSandboxSecret = NonEmptyOr(configuration["PAYMENT_SANDBOX_SECRET"], DefaultLocalSecret),
            SlipSecret = NonEmptyOr(configuration["SLIP_SECRET"], DefaultLocalSecret),
            PublicAppUrl = PublicUrl(configuration["PUBLIC_APP_URL"], warnings),
        };
        // Sign-in on and secure cookies on means a real deployment. Starting it with the
        // public default secrets would let anyone forge a payment or a slip, so it stops.
        if (settings.SignInRequired && settings.SecureCookies)
        {
            if (settings.PaymentSandboxSecret == DefaultLocalSecret || settings.SlipSecret == DefaultLocalSecret)
            {
                throw new InvalidOperationException("Set PAYMENT_SANDBOX_SECRET and SLIP_SECRET to your own values before turning sign-in on behind HTTPS.");
            }
            if (settings.AdminPassword == DefaultLocalPassword)
            {
                throw new InvalidOperationException("Set ADMIN_PASSWORD to your own value before turning sign-in on behind HTTPS.");
            }
        }
        if (settings.PaymentSandboxSecret == DefaultLocalSecret || settings.SlipSecret == DefaultLocalSecret)
        {
            settings.Warnings.Add("PAYMENT_SANDBOX_SECRET or SLIP_SECRET is the local default. Set both before anyone else can reach the app.");
        }
        settings.Warnings.AddRange(warnings);
        if (settings.LogOtpCodes)
        {
            settings.Warnings.Add("OTP_LOG_CODES is on: sign-in codes are written to the log. Never use this in production.");
        }
        return settings;
    }

    private static int PositiveOr(string? value, int fallback, bool allowZero) =>
        int.TryParse(value, out var parsed) && (parsed > 0 || (allowZero && parsed == 0)) ? parsed : fallback;

    private static string? PublicUrl(string? value, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Uri.TryCreate(value.Trim(), UriKind.Absolute, out var url) && url.Scheme is "http" or "https") return value.Trim().TrimEnd('/');
        warnings.Add($"PUBLIC_APP_URL is \"{value}\", which is not an http or https address. It is ignored.");
        return null;
    }

    private static string NonEmptyOr(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static bool IsTrue(string? value) => value?.Trim().ToLowerInvariant() is "true" or "1" or "yes";
    private static bool IsFalse(string? value) => value?.Trim().ToLowerInvariant() is "false" or "0" or "no";
}
