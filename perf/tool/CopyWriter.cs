using System.Reflection;
using System.Text.Json;
using ApiKeyManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;
using NpgsqlTypes;

namespace PerfTool;

/// <summary>
/// 依 EF model 把 domain 物件以 binary COPY 寫入。欄位名稱與值轉換都取自 model，schema 變動時不必改這裡；
/// 不經 SaveChanges，所以不會產生 outbox 事件。
/// </summary>
internal static class CopyWriter
{
    private sealed record Column(string Name, bool Json, ValueConverter? Converter, Func<object, object?> Get);

    public static async Task WriteAsync<T>(AppDbContext db, NpgsqlConnection connection, IEnumerable<T> rows)
        where T : class
    {
        var entity = db.Model.FindEntityType(typeof(T))
            ?? throw new InvalidOperationException($"{typeof(T).Name} is not mapped");
        var columns = Columns(entity).ToList();
        var names = string.Join(", ", columns.Select(c => $"\"{c.Name}\""));

        await using var writer = await connection.BeginBinaryImportAsync(
            $"COPY \"{entity.GetTableName()}\" ({names}) FROM STDIN (FORMAT BINARY)");
        foreach (var row in rows)
        {
            await writer.StartRowAsync();
            foreach (var column in columns)
                await WriteValueAsync(writer, column, column.Get(row));
        }

        await writer.CompleteAsync();
    }

    private static IEnumerable<Column> Columns(IEntityType entity)
    {
        // shadow 屬性（xmin 並行權杖、事件信封用欄位）由資料庫給值或保持 null。
        foreach (var property in entity.GetProperties().Where(p => !p.IsShadowProperty()))
            yield return Map(property, Getter(property));

        foreach (var complex in entity.GetComplexProperties())
        {
            var outer = (PropertyInfo)complex.PropertyInfo!;
            foreach (var property in complex.ComplexType.GetProperties())
            {
                var get = Getter(property);
                yield return Map(property, row => outer.GetValue(row) is { } value ? get(value) : null);
            }
        }
    }

    private static Column Map(IProperty property, Func<object, object?> get) => new(
        property.GetColumnName(),
        property.GetColumnType() == "jsonb",
        property.GetTypeMapping().Converter,
        get);

    private static Func<object, object?> Getter(IProperty property)
    {
        if (property.PropertyInfo is { } info)
            return info.GetValue;
        var field = property.FieldInfo ?? throw new InvalidOperationException($"No accessor for {property.Name}");
        return field.GetValue;
    }

    private static async Task WriteValueAsync(NpgsqlBinaryImporter writer, Column column, object? value)
    {
        if (value is not null && column.Converter is { } converter)
            value = converter.ConvertToProvider(value);

        if (value is null)
        {
            await writer.WriteNullAsync();
            return;
        }

        if (column.Json)
        {
            await writer.WriteAsync(value as string ?? JsonSerializer.Serialize(value), NpgsqlDbType.Jsonb);
            return;
        }

        switch (value)
        {
            case string text: await writer.WriteAsync(text, NpgsqlDbType.Varchar); break;
            case Guid id: await writer.WriteAsync(id, NpgsqlDbType.Uuid); break;
            case int number: await writer.WriteAsync(number, NpgsqlDbType.Integer); break;
            case long number: await writer.WriteAsync(number, NpgsqlDbType.Bigint); break;
            case bool flag: await writer.WriteAsync(flag, NpgsqlDbType.Boolean); break;
            case byte[] bytes: await writer.WriteAsync(bytes, NpgsqlDbType.Bytea); break;
            case DateTimeOffset time: await writer.WriteAsync(time.ToUniversalTime(), NpgsqlDbType.TimestampTz); break;
            case TimeSpan span: await writer.WriteAsync(span, NpgsqlDbType.Interval); break;
            default: throw new InvalidOperationException($"Unsupported column type {value.GetType()} for {column.Name}");
        }
    }
}
