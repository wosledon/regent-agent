using System.Security.Cryptography;
using System.Text;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

public static class BackupProfileValidationCodes
{
    public const string EnabledWithoutComponents = "ENABLED_WITHOUT_COMPONENTS";
    public const string PitrWithoutFull = "PITR_WITHOUT_FULL";
    public const string OffsiteWithoutLocalComponent = "OFFSITE_WITHOUT_LOCAL_COMPONENT";
    public const string OffsiteWithoutTarget = "OFFSITE_WITHOUT_TARGET";
    public const string DrillsWithoutComponents = "DRILLS_WITHOUT_COMPONENTS";
    public const string InvalidSchedule = "INVALID_SCHEDULE";
    public const string InvalidRetention = "INVALID_RETENTION";
    public const string ComponentFlagMismatch = "COMPONENT_FLAG_MISMATCH";
    public const string InvalidProfileId = "INVALID_PROFILE_ID";
    public const string InvalidDeploymentId = "INVALID_DEPLOYMENT_ID";
}

public static class BackupProfileRules
{
    public const string PostgresFullComponent = "postgres";
    public const string PostgresPitrComponent = "postgres_pitr";
    public const string RustFsComponent = "rustfs";
    public const string KeyVaultComponent = "keyvault";
    public const string OffsiteComponent = "offsite";
    public const string RestoreDrillsComponent = "restore_drills";
    public const string LocalEvidenceScope = "local";
    public const string OffsiteEvidenceScope = "offsite";
    public const string LocalAndOffsiteEvidenceScope = "local+offsite";
    public const string OffsiteNotConfigured = "not_configured";
    public const string OffsiteUnverified = "unverified";
    public const string OffsiteVerified = "verified";
    public const int MaximumIdentityLength = 200;
    public const int MaximumComponents = 6;

    private static readonly HashSet<string> AllowedComponents = new(StringComparer.OrdinalIgnoreCase)
    {
        PostgresFullComponent, PostgresPitrComponent, RustFsComponent, KeyVaultComponent,
        OffsiteComponent, RestoreDrillsComponent
    };

    private static readonly HashSet<string> AllowedSchedules = new(StringComparer.OrdinalIgnoreCase)
    {
        "daily", "weekly", "monthly", "quarterly"
    };

    private static readonly IReadOnlyDictionary<string, (int RpoMinutes, int RtoMinutes)> Targets =
        new Dictionary<string, (int RpoMinutes, int RtoMinutes)>(StringComparer.OrdinalIgnoreCase)
        {
            [PostgresFullComponent] = (24 * 60, 8 * 60),
            [PostgresPitrComponent] = (15, 4 * 60),
            [RustFsComponent] = (24 * 60, 8 * 60),
            [KeyVaultComponent] = (15, 2 * 60)
        };

    public static string[] EnabledComponents(BackupProfileRecord profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var components = new List<string>(4);
        if (profile.PostgresFull) components.Add(PostgresFullComponent);
        if (profile.PostgresPitr) components.Add(PostgresPitrComponent);
        if (profile.RustFs) components.Add(RustFsComponent);
        if (profile.KeyVault) components.Add(KeyVaultComponent);
        return components.ToArray();
    }

    public static bool TryGetTarget(string component, out int rpoMinutes, out int rtoMinutes)
    {
        if (Targets.TryGetValue(component, out var target))
        {
            rpoMinutes = target.RpoMinutes;
            rtoMinutes = target.RtoMinutes;
            return true;
        }

        rpoMinutes = 0;
        rtoMinutes = 0;
        return false;
    }

    public static BackupProfileValidationResult Validate(BackupProfileRecord profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var issues = new List<BackupProfileValidationIssue>();
        ValidateIdentity(profile.Id, BackupProfileValidationCodes.InvalidProfileId, "id", issues);
        ValidateIdentity(profile.DeploymentId, BackupProfileValidationCodes.InvalidDeploymentId, "deploymentId", issues);
        var components = EnabledComponents(profile);

        if (profile.Enabled && components.Length == 0)
            issues.Add(Issue(BackupProfileValidationCodes.EnabledWithoutComponents,
                "An enabled backup profile requires at least one backup component.", "components"));
        if (profile.PostgresPitr && !profile.PostgresFull)
            issues.Add(Issue(BackupProfileValidationCodes.PitrWithoutFull,
                "PITR requires Postgres full backup to be enabled.", "postgresPitr"));
        if (profile.Offsite && !(profile.PostgresFull || profile.RustFs || profile.KeyVault))
            issues.Add(Issue(BackupProfileValidationCodes.OffsiteWithoutLocalComponent,
                "Offsite backup requires at least one local backup component.", "offsite"));
        if (profile.Offsite && string.IsNullOrWhiteSpace(profile.TargetRef))
            issues.Add(Issue(BackupProfileValidationCodes.OffsiteWithoutTarget,
                "Offsite backup requires an explicit target reference.", "targetRef"));
        if (profile.RestoreDrills && components.Length == 0)
            issues.Add(Issue(BackupProfileValidationCodes.DrillsWithoutComponents,
                "Restore drills require at least one recoverable backup component.", "restoreDrills"));
        if (!AllowedSchedules.Contains(profile.Schedule?.Trim() ?? string.Empty))
            issues.Add(Issue(BackupProfileValidationCodes.InvalidSchedule,
                "Schedule must be daily, weekly, monthly, or quarterly.", "schedule"));
        if (profile.RetentionDays is < 0 or > 3650 || (profile.Enabled && profile.RetentionDays == 0))
            issues.Add(Issue(BackupProfileValidationCodes.InvalidRetention,
                "Retention must be between 0 and 3650 days; enabled profiles require at least 1 day.", "retentionDays"));

        var actual = ParseComponents(profile.Components);
        var expected = FlagComponents(profile);
        if (actual.Length != actual.Distinct(StringComparer.OrdinalIgnoreCase).Count()
            || !actual.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(expected))
            issues.Add(Issue(BackupProfileValidationCodes.ComponentFlagMismatch,
                "The components string must exactly match the enabled component flags.", "components"));

        return new BackupProfileValidationResult(issues.Count == 0, issues);
    }

    public static BackupProfileAuditState AuditState(BackupProfileRecord profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new BackupProfileAuditState(profile.Enabled, CanonicalComponents(profile.Components) ?? string.Empty,
            profile.RetentionDays, profile.Schedule)
        {
            TargetRefSha256 = string.IsNullOrWhiteSpace(profile.TargetRef)
                ? null
                : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile.TargetRef))).ToLowerInvariant()
        };
    }

    public static string? CanonicalComponents(string? value)
    {
        var components = ParseComponents(value);
        if (components.Length is 0 or > MaximumComponents
            || components.Any(component => !AllowedComponents.Contains(component))
            || components.Distinct(StringComparer.OrdinalIgnoreCase).Count() != components.Length)
            return null;
        return string.Join(',', components.Select(component => component.ToLowerInvariant()));
    }

    private static string[] FlagComponents(BackupProfileRecord profile)
    {
        var components = new List<string>(6);
        if (profile.PostgresFull) components.Add(PostgresFullComponent);
        if (profile.PostgresPitr) components.Add(PostgresPitrComponent);
        if (profile.RustFs) components.Add(RustFsComponent);
        if (profile.KeyVault) components.Add(KeyVaultComponent);
        if (profile.Offsite) components.Add(OffsiteComponent);
        if (profile.RestoreDrills) components.Add(RestoreDrillsComponent);
        return components.ToArray();
    }

    private static string[] ParseComponents(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Equals("none", StringComparison.OrdinalIgnoreCase)) return [];
        return trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static void ValidateIdentity(string? value, string code, string field,
        ICollection<BackupProfileValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumIdentityLength)
            issues.Add(Issue(code, $"{field} must be between 1 and {MaximumIdentityLength} characters.", field));
    }

    private static BackupProfileValidationIssue Issue(string code, string message, string field) =>
        new(code, message, field);
}
