using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Trekky.Modules.GitHub.Persistence;

/// <summary>
/// A read-only <c>installation_webhook_read</c> policy on <c>github.installations</c> (TREK-79, ADR-0046): it shows the
/// one installation whose GitHub id is in <c>app.github_installation_id</c>. A webhook carries no token, only GitHub's
/// signature and the installation's id, so that is how it finds its organization before any tenant is known, the same
/// way <c>invite_token_read</c> serves invites (ADR-0027). The usual <c>tenant_isolation</c> stays; writes still need
/// <c>app.org_id</c>.
/// </summary>
internal static class InstallationRowLevelSecurity
{
    /// <summary>The Postgres setting with the webhook's installation id. Set it transaction-local only.</summary>
    public const string InstallationIdSettingName = "app.github_installation_id";

    public const string WebhookReadPolicyName = "installation_webhook_read";

    // NULLIF as in the tenant policy: an unset setting reads as '' once set in the session, and NULL matches nothing.
    internal static readonly string EnableWebhookReadSql =
        $"CREATE POLICY {WebhookReadPolicyName} ON \"{GitHubDbContext.Schema}\".\"{GitHubDbContext.InstallationsTable}\" FOR SELECT " +
        $"USING (installation_id = NULLIF(current_setting('{InstallationIdSettingName}', true), '')::bigint);";

    internal static readonly string DisableWebhookReadSql =
        $"DROP POLICY IF EXISTS {WebhookReadPolicyName} ON \"{GitHubDbContext.Schema}\".\"{GitHubDbContext.InstallationsTable}\";";

    public static MigrationBuilder EnableInstallationWebhookRead(this MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(EnableWebhookReadSql);
        return migrationBuilder;
    }

    public static MigrationBuilder DisableInstallationWebhookRead(this MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DisableWebhookReadSql);
        return migrationBuilder;
    }

    /// <summary>
    /// The organization that connected GitHub installation <paramref name="installationId"/>, and the installation's row
    /// id, or <c>null</c> when no organization did. Runs in its own transaction, so the setting ends with it.
    /// </summary>
    public static async Task<(Guid OrgId, Guid RowId)?> FindInstallationOwnerAsync(
        this GitHubDbContext db, long installationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT set_config({InstallationIdSettingName}, {installationId.ToString(System.Globalization.CultureInfo.InvariantCulture)}, true)",
            cancellationToken);
        var row = await db.Installations.AsNoTracking()
            .Where(i => i.InstallationId == installationId)
            .Select(i => new { i.OrgId, i.Id })
            .FirstOrDefaultAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return row is null ? null : (row.OrgId, row.Id);
    }
}
