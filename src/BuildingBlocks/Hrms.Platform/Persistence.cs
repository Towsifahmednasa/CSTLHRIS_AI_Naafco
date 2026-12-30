using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Hrms.Platform;

public abstract class TenantEntity
{
    public Guid Id { get; private set; } = SortableId.Next();
    public string TenantId { get; internal set; } = "";

    /// <summary>For a row that nobody may trace: its id does not tell when it was made.</summary>
    protected void HideTime() => Id = Guid.NewGuid();
}

/// <summary>Each module describes its own tables. Modules never touch each other's tables.</summary>
public interface IModuleModel
{
    void Configure(ModelBuilder model);
}

/// <summary>Rows that only point at something else, such as a notification. The audit log leaves them out.</summary>
public interface INotAudited;

/// <summary>
/// A row that somebody may write without giving a name. While the author hides, the change leaves no line in the audit log,
/// because that line would hold the account and the moment.
/// </summary>
public interface IFromAnybody
{
    bool HidesAuthor { get; }
}

/// <summary>Marks a property whose value must not be copied into the audit log.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SensitiveAttribute : Attribute;

/// <summary>Marks a list that the audit log must write out. Without it the log only knows that the list changed.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditedListAttribute : Attribute;

/// <summary>Of a record so marked, whoever reads the audit log sees the values only with one of these roles as well.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ConfidentialAttribute(params string[] roles) : Attribute
{
    public IReadOnlyList<string> Roles { get; } = roles;
}

public sealed class AuditLog
{
    public long Id { get; private set; }
    public required string TenantId { get; init; }
    public required string UserId { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string Entity { get; init; }
    public required Guid EntityId { get; init; }
    public required string Action { get; init; }
    public required string Changes { get; init; }
    public string? CorrelationId { get; init; }
}

/// <param name="Where">The kind of record that points at it, such as Position.</param>
/// <param name="Records">Their ids, at most as many as are worth showing.</param>
public sealed record Use(string Where, int Count, IReadOnlyList<Guid> Records);

public sealed class HrmsDbContext(
    DbContextOptions<HrmsDbContext> options,
    IEnumerable<IModuleModel> modules,
    ICurrentUser user,
    TimeProvider clock) : DbContext(options)
{
    private string CurrentTenant => user.TenantId;

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder conventions)
    {
        conventions.Properties<string>().HaveMaxLength(200);
        conventions.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        foreach (var module in modules)
            module.Configure(model);

        foreach (var type in model.Model.GetEntityTypes().Select(t => t.ClrType)
                     .Where(t => t.IsAssignableTo(typeof(TenantEntity))).ToList())
        {
            typeof(HrmsDbContext).GetMethod(nameof(ConfigureTenantEntity),
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(type).Invoke(this, [model]);
        }

        model.Entity<AuditLog>(log =>
        {
            log.ToTable("AuditLog", "audit");
            log.Property(x => x.Changes).HasMaxLength(-1);
            log.HasIndex(x => new { x.TenantId, x.Entity, x.EntityId });
            log.HasIndex(x => new { x.TenantId, x.At });
            log.HasIndex(x => new { x.TenantId, x.UserId, x.At });
            log.HasQueryFilter(x => x.TenantId == CurrentTenant);
        });
    }

    private void ConfigureTenantEntity<T>(ModelBuilder model) where T : TenantEntity
    {
        var entity = model.Entity<T>();
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.TenantId).HasMaxLength(64);
        entity.HasQueryFilter(x => x.TenantId == CurrentTenant);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new NotSupportedException("Use SaveChangesAsync.");

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        ChangeTracker.DetectChanges();
        foreach (var entry in ChangeTracker.Entries<TenantEntity>().ToList())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
                continue;
            if (entry.State == EntityState.Added)
                entry.Entity.TenantId = CurrentTenant;
            else if (entry.Entity.TenantId != CurrentTenant)
                throw new InvalidOperationException("A record of another customer cannot be changed.");
            if (entry.Entity is not (INotAudited or IFromAnybody { HidesAuthor: true }))
                AuditLogs.Add(Describe(entry));
        }
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    /// <summary>Holds a name until the transaction ends, so that two checks of the same rule cannot pass at the same moment.</summary>
    public async Task HoldAsync(string name, CancellationToken ct)
    {
        if (Database.CurrentTransaction is null)
            throw new InvalidOperationException("HoldAsync needs an open transaction.");
        await Database.ExecuteSqlAsync($"""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = {CurrentTenant + ":" + name}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @result < 0 THROW 51205, 'Another change to the same record is taking too long.', 1;
            """, ct);
    }

    /// <summary>
    /// Every record of the customer that points at something, in all tables: by a column that holds its id, or by a stored text that holds
    /// <paramref name="written"/>. It reads the model, so that a table added later counts too. Only the audit log is left out.
    /// </summary>
    public async Task<IReadOnlyList<Use>> UsesAsync(Guid id, string written, CancellationToken ct)
    {
        const int shown = 50;
        var uses = new List<Use>();
        foreach (var some in Model.GetEntityTypes().Where(t => t.ClrType.IsAssignableTo(typeof(TenantEntity)) && t.GetTableName() is not null).Chunk(40))
        {
            var parts = some.Select(type =>
            {
                var columns = type.GetProperties().Where(p => p.Name is not (nameof(TenantEntity.Id) or nameof(TenantEntity.TenantId))).ToList();
                var tests = columns.Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(Guid)).Select(p => $"[{p.GetColumnName()}] = {{0}}")
                    .Concat(columns.Where(p => p.GetColumnType().StartsWith("nvarchar", StringComparison.Ordinal)).Select(p => $"CHARINDEX({{1}}, [{p.GetColumnName()}]) > 0")).ToList();
                return tests.Count == 0 ? null
                    : $"SELECT * FROM (SELECT TOP {shown} N'{type.ClrType.Name}' AS Kind, [Id], COUNT(*) OVER () AS [All] FROM [{type.GetSchema() ?? "dbo"}].[{type.GetTableName()}] WHERE [TenantId] = {{2}} AND ({string.Join(" OR ", tests)})) t";
            }).OfType<string>().ToList();
            if (parts.Count == 0)
                continue;
            var rows = await Database.SqlQueryRaw<Pointer>(string.Join(" UNION ALL ", parts), id, written, CurrentTenant).ToListAsync(ct);
            uses.AddRange(rows.GroupBy(r => r.Kind).Select(g => new Use(g.Key, g.First().All, g.Select(r => r.Id).ToList())));
        }
        return uses;
    }

    private sealed record Pointer(string Kind, Guid Id, int All);

    private AuditLog Describe(EntityEntry<TenantEntity> entry)
    {
        var changes = new Dictionary<string, object?>();
        foreach (var property in entry.Properties)
        {
            if (property.Metadata.IsConcurrencyToken || property.Metadata.Name is "Id" or "TenantId")
                continue;
            if (entry.State == EntityState.Modified && !property.IsModified)
                continue;
            var hidden = property.Metadata.PropertyInfo?.IsDefined(typeof(SensitiveAttribute), true) == true;
            var isList = property.Metadata.PropertyInfo?.IsDefined(typeof(AuditedListAttribute), true) == true;
            string? Text(object? value) => hidden ? "***" : isList ? JsonSerializer.Serialize(value) : value?.ToString();
            changes[property.Metadata.Name] = new
            {
                old = entry.State == EntityState.Added ? null : Text(property.OriginalValue),
                @new = entry.State == EntityState.Deleted ? null : Text(property.CurrentValue),
            };
        }
        return new AuditLog
        {
            TenantId = CurrentTenant,
            UserId = user.UserId,
            At = clock.GetUtcNow(),
            Entity = entry.Metadata.ClrType.Name,
            EntityId = entry.Entity.Id,
            Action = entry.State.ToString(),
            Changes = JsonSerializer.Serialize(changes),
            CorrelationId = System.Diagnostics.Activity.Current?.TraceId.ToString(),
        };
    }
}
