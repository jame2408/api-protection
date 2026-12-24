using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace ApiKeyManagement.Infrastructure.Persistence;

internal static class JsonbFunctions
{
    /// <summary>
    /// Whether the value is one of the strings of a jsonb array. Unlike <c>jsonb ? value</c> it can use an
    /// index on the value's column.
    /// </summary>
    public static bool IsOneOf(string value, IReadOnlyList<string> jsonb)
        => throw new InvalidOperationException("Only usable inside a query.");

    public static void Register(ModelBuilder modelBuilder)
    {
        var function = modelBuilder.HasDbFunction(typeof(JsonbFunctions).GetMethod(nameof(IsOneOf))!);
        function.HasParameter("jsonb").HasStoreType("jsonb");
        // value = ANY(ARRAY(SELECT jsonb_array_elements_text(jsonb)))
        function.HasTranslation(arguments =>
        {
            var value = arguments[0];
            SqlFunctionExpression Call(string name, SqlExpression argument) => new(
                name, [argument], nullable: false, [false], typeof(string), value.TypeMapping);

            return new SqlBinaryExpression(
                ExpressionType.Equal,
                value,
                Call("ANY", Call("ARRAY", Call("SELECT jsonb_array_elements_text", arguments[1]))),
                typeof(bool),
                typeMapping: null);
        });
    }
}
