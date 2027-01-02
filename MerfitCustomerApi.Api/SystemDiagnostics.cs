using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MerfitCustomerApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;

namespace MerfitCustomerApi.Api;

/// <summary>
/// Canli ortamda sunucu loglarina girmeden hata ayiklamak icin iki bilgi toplar:
/// 1) Sema karsilastirmasi: EF modelindeki her tablo/kolon veritabaninda var mi (acilista bir kez).
/// 2) Son islenmemis hatalar: yol, hata tipi, Postgres kodu ve kisa mesaj (en fazla 30, yalnizca bellekte).
/// Kisisel veri tutulmaz: sorgu dizesi, govde, kullanici kimligi ve Postgres "Detail" alani kaydedilmez.
/// </summary>
public static partial class SystemDiagnostics
{
    private const int MaxErrors = 30;
    private static readonly ConcurrentQueue<RecentError> Errors = new();

    public static SchemaReport Schema { get; private set; } = new(null, [], [], null);

    public static IReadOnlyList<RecentError> RecentErrors => Errors.Reverse().ToList();

    public static void CheckSchema(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var existing = db.Database
                .SqlQueryRaw<ColumnRow>("SELECT table_schema AS \"Schema\", table_name AS \"Table\", column_name AS \"Column\" FROM information_schema.columns")
                .AsEnumerable()
                .Select(c => $"{c.Schema}.{c.Table}.{c.Column}")
                .ToHashSet(StringComparer.Ordinal);
            var existingTables = existing.Select(c => c[..c.LastIndexOf('.')]).ToHashSet(StringComparer.Ordinal);

            var missingTables = new SortedSet<string>(StringComparer.Ordinal);
            var missingColumns = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entity in db.Model.GetEntityTypes())
            {
                var table = entity.GetTableName();
                if (table is null || entity.GetViewName() is not null)
                {
                    continue;
                }

                var schema = entity.GetSchema() ?? "public";
                var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
                if (!existingTables.Contains($"{schema}.{table}"))
                {
                    missingTables.Add($"{schema}.{table}");
                    continue;
                }

                foreach (var property in entity.GetProperties())
                {
                    var column = property.GetColumnName(store);
                    if (column is not null && column != "xmin" && !existing.Contains($"{schema}.{table}.{column}"))
                    {
                        missingColumns.Add($"{schema}.{table}.{column}");
                    }
                }
            }

            Schema = new SchemaReport(DateTime.UtcNow, missingTables.ToList(), missingColumns.ToList(), null);
            if (missingTables.Count > 0 || missingColumns.Count > 0)
            {
                app.Logger.LogError("Veritabaninda eksik tablo/kolon var: {Tables} | {Columns}",
                    string.Join(", ", missingTables), string.Join(", ", missingColumns));
            }
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Sema kontrolu yapilamadi.");
            Schema = new SchemaReport(DateTime.UtcNow, [], [], Describe(ex));
        }
    }

    /// <summary>Islenmemis hatalari kaydeder ve yeniden firlatir (yanit davranisi degismez).</summary>
    public static async Task CaptureErrors(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            Errors.Enqueue(new RecentError(
                DateTime.UtcNow,
                context.Request.Method,
                IdSegment().Replace(context.Request.Path.Value ?? string.Empty, "/{id}"),
                Describe(ex)));
            while (Errors.Count > MaxErrors && Errors.TryDequeue(out _))
            {
            }
            throw;
        }
    }

    public static string Describe(Exception error)
    {
        var current = error;
        while (current is not null and not PostgresException && current.InnerException is not null)
        {
            current = current.InnerException;
        }

        var text = current is PostgresException pg
            ? $"{pg.SqlState}: {pg.MessageText}"
            : $"{error.GetType().Name}: {error.Message}";
        return text.Length > 300 ? text[..300] : text;
    }

    [GeneratedRegex(@"/\d+")]
    private static partial Regex IdSegment();

    private sealed record ColumnRow(string Schema, string Table, string Column);
}

public sealed record SchemaReport(DateTime? CheckedAt, IReadOnlyList<string> MissingTables, IReadOnlyList<string> MissingColumns, string? Error);

public sealed record RecentError(DateTime At, string Method, string Path, string Error);
