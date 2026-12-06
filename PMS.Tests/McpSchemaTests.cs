using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;

namespace PMS.Tests;

/// <summary>
/// MCP tables exist on the real ApplicationDbContext model: foreign keys, indexes and column types.
/// Only a token hash is stored (no plaintext column). The context is never connected.
/// </summary>
public class McpSchemaTests
{
    [Fact]
    public void Mcp_tables_have_foreign_keys_indexes_hash_only_and_utc_column_types()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=never_connected;Trusted_Connection=True;")
            .Options);

        var token = Entity(db, typeof(PersonalAccessToken));
        var audit = Entity(db, typeof(McpAuditLog));
        var usage = Entity(db, typeof(McpUsageDaily));

        Assert.Equal("personal_access_tokens", token.GetTableName());
        Assert.Equal("mcp_audit_logs", audit.GetTableName());
        Assert.Equal("mcp_usage_daily", usage.GetTableName());
        Assert.Equal(AppConstants.PmsSchema, token.GetSchema());
        Assert.Equal(AppConstants.PmsSchema, audit.GetSchema());
        Assert.Equal(AppConstants.PmsSchema, usage.GetSchema());

        Assert.Equal(new[] { "UserId->users" }, ForeignKeys(token));
        Assert.Equal(new[] { "TokenId->personal_access_tokens", "UserId->users" }, ForeignKeys(audit));
        Assert.Equal(new[] { "TokenId->personal_access_tokens" }, ForeignKeys(usage));

        Assert.Equal(new[] { "TokenHash", "UserId", "UserId,RevokedAt" }, IndexShapes(token));
        Assert.Equal(new[] { "TokenId", "TokenId,CreatedAt", "UserId" }, IndexShapes(audit));
        Assert.Equal(new[] { "TokenId", "TokenId,UsageDate" }, IndexShapes(usage));

        Assert.True(token.GetIndexes().Single(i => i.Properties.Count == 1 && i.Properties.First().Name == "TokenHash").IsUnique);
        Assert.True(usage.GetIndexes()
            .Single(i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "TokenId", "UsageDate" }))
            .IsUnique);

        Assert.Equal("datetime2", ColumnType(token, nameof(PersonalAccessToken.CreatedAt)));
        Assert.Equal("datetime2", ColumnType(token, nameof(PersonalAccessToken.ExpiresAt)));
        Assert.Equal("datetime2", ColumnType(token, nameof(PersonalAccessToken.LastUsedAt)));
        Assert.Equal("datetime2", ColumnType(token, nameof(PersonalAccessToken.RevokedAt)));
        Assert.Equal("datetime2", ColumnType(audit, nameof(McpAuditLog.CreatedAt)));
        Assert.Equal("date", ColumnType(usage, nameof(McpUsageDaily.UsageDate)));
        Assert.Equal("nvarchar(max)", ColumnType(audit, nameof(McpAuditLog.ArgumentsRedacted)));

        var tokenColumns = token.GetProperties().Select(p => p.Name).OrderBy(n => n).ToArray();
        Assert.DoesNotContain("Token", tokenColumns);
        Assert.DoesNotContain("Plaintext", tokenColumns);
        Assert.DoesNotContain("Secret", tokenColumns);
        Assert.Contains(nameof(PersonalAccessToken.TokenHash), tokenColumns);
        Assert.Contains(nameof(PersonalAccessToken.Prefix), tokenColumns);
        Assert.Equal(AppConstants.McpTokenHashLength, token.FindProperty(nameof(PersonalAccessToken.TokenHash))!.GetMaxLength());
    }

    [Fact]
    public void Mcp_migration_only_adds_the_three_tables_and_rollback_only_drops_them()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "PMS.Infrastructure", "PMS.Infrastructure.csproj")))
            root = root.Parent;
        Assert.NotNull(root);

        var files = Directory.GetFiles(Path.Combine(root!.FullName, "PMS.Infrastructure", "Migrations"), "*_AddMcpTables.cs");
        var migration = Assert.Single(files);
        var text = File.ReadAllText(migration);
        var up = Slice(text, "protected override void Up", "protected override void Down");
        var down = Slice(text, "protected override void Down", null);

        Assert.Equal(3, Count(up, "CreateTable("));
        Assert.Equal(0, Count(up, "Alter") + Count(up, "Drop") + Count(up, "Rename") + Count(up, "AddColumn") + Count(up, "DropColumn"));
        Assert.Contains("name: \"personal_access_tokens\"", up);
        Assert.Contains("name: \"mcp_audit_logs\"", up);
        Assert.Contains("name: \"mcp_usage_daily\"", up);

        Assert.Equal(3, Count(down, "DropTable("));
        Assert.Contains("name: \"personal_access_tokens\"", down);
        Assert.Contains("name: \"mcp_audit_logs\"", down);
        Assert.Contains("name: \"mcp_usage_daily\"", down);
        Assert.Equal(0, Count(down, "Create") + Count(down, "Alter") + Count(down, "Rename"));
    }

    private static string Slice(string text, string start, string? end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start);
        if (end == null) return text[from..];
        var to = text.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, end);
        return text[from..to];
    }

    private static int Count(string text, string token)
    {
        var count = 0;
        var from = 0;
        while ((from = text.IndexOf(token, from, StringComparison.Ordinal)) >= 0)
        {
            count++;
            from += token.Length;
        }
        return count;
    }

    private static IEntityType Entity(ApplicationDbContext db, Type clr) =>
        db.Model.FindEntityType(clr) ?? throw new InvalidOperationException($"No entity mapped for {clr.Name}.");

    private static string[] ForeignKeys(IEntityType entity) =>
        entity.GetForeignKeys()
            .Select(fk => $"{fk.Properties.Single().Name}->{fk.PrincipalEntityType.GetTableName()}")
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

    private static string[] IndexShapes(IEntityType entity) =>
        entity.GetIndexes()
            .Select(i => string.Join(",", i.Properties.Select(p => p.Name)))
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

    private static string ColumnType(IEntityType entity, string property) =>
        entity.FindProperty(property)?.GetColumnType()
        ?? throw new InvalidOperationException($"No column {property} on {entity.ClrType.Name}.");
}
