using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;

namespace PMS.Tests;

/// <summary>
/// The assistant tables exist on the real ApplicationDbContext model: foreign keys, indexes and column types.
/// The context is never connected; relational metadata comes from the SQL Server provider.
/// </summary>
public class AssistantSchemaTests
{
    [Fact]
    public void Assistant_tables_have_foreign_keys_indexes_and_utc_column_types()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=never_connected;Trusted_Connection=True;")
            .Options);

        var session = Entity(db, typeof(AssistantSession));
        var message = Entity(db, typeof(AssistantMessage));
        var operation = Entity(db, typeof(AssistantPendingOperation));

        Assert.Equal("assistant_sessions", session.GetTableName());
        Assert.Equal("assistant_messages", message.GetTableName());
        Assert.Equal("assistant_pending_operations", operation.GetTableName());
        Assert.Equal(AppConstants.PmsSchema, session.GetSchema());
        Assert.Equal(AppConstants.PmsSchema, message.GetSchema());
        Assert.Equal(AppConstants.PmsSchema, operation.GetSchema());

        Assert.Equal(new[] { "UserId->users" }, ForeignKeys(session));
        Assert.Equal(new[] { "SessionId->assistant_sessions" }, ForeignKeys(message));
        Assert.Equal(new[] { "SessionId->assistant_sessions", "UserId->users" }, ForeignKeys(operation));

        Assert.Equal(new[] { "UserId", "UserId,LastActivityAt" }, IndexShapes(session));
        Assert.Equal(new[] { "SessionId", "SessionId,CreatedAt" }, IndexShapes(message));
        Assert.Equal(new[] { "SessionId", "UserId" }, IndexShapes(operation));

        Assert.Equal("datetime2", ColumnType(session, nameof(AssistantSession.CreatedAt)));
        Assert.Equal("datetime2", ColumnType(session, nameof(AssistantSession.LastActivityAt)));
        Assert.Equal("datetime2", ColumnType(message, nameof(AssistantMessage.CreatedAt)));
        Assert.Equal("datetime2", ColumnType(operation, nameof(AssistantPendingOperation.ExpiresAt)));
        Assert.Equal("datetime2", ColumnType(operation, nameof(AssistantPendingOperation.ConsumedAt)));
        Assert.Equal("datetime2", ColumnType(operation, nameof(AssistantPendingOperation.CreatedAt)));
        Assert.Equal("nvarchar(max)", ColumnType(message, nameof(AssistantMessage.DataJson)));
        Assert.Equal("nvarchar(max)", ColumnType(message, nameof(AssistantMessage.Content)));
        Assert.Equal("nvarchar(max)", ColumnType(operation, nameof(AssistantPendingOperation.PayloadJson)));

        Assert.Equal(AppConstants.AssistantRoleUser, "user");
        Assert.Equal(AppConstants.AssistantRoleAssistant, "assistant");
        Assert.Equal(
            new[] { AppConstants.AssistantResponseChat, AppConstants.AssistantResponseForm, AppConstants.AssistantResponseConfirmation },
            new[] { "chat", "form", "confirmation" });
    }

    [Fact]
    public void Assistant_migration_only_adds_the_three_tables_and_rollback_only_drops_them()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "PMS.Infrastructure", "PMS.Infrastructure.csproj")))
            root = root.Parent;
        Assert.NotNull(root);

        var files = Directory.GetFiles(Path.Combine(root!.FullName, "PMS.Infrastructure", "Migrations"), "*_AddAssistantTables.cs");
        var migration = Assert.Single(files);
        var text = File.ReadAllText(migration);
        var up = Slice(text, "protected override void Up", "protected override void Down");
        var down = Slice(text, "protected override void Down", null);

        Assert.Equal(3, Count(up, "CreateTable("));
        Assert.Equal(0, Count(up, "Alter") + Count(up, "Drop") + Count(up, "Rename") + Count(up, "AddColumn") + Count(up, "DropColumn"));
        Assert.Contains("name: \"assistant_sessions\"", up);
        Assert.Contains("name: \"assistant_messages\"", up);
        Assert.Contains("name: \"assistant_pending_operations\"", up);

        Assert.Equal(3, Count(down, "DropTable("));
        Assert.Contains("name: \"assistant_sessions\"", down);
        Assert.Contains("name: \"assistant_messages\"", down);
        Assert.Contains("name: \"assistant_pending_operations\"", down);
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
        ?? throw new InvalidOperationException($"No property {property} on {entity.ClrType.Name}.");
}
