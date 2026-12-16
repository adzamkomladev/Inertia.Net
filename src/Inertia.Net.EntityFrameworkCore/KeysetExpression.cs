using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Inertia.Net;

internal readonly record struct KeysetKey(LambdaExpression Selector, object? Value, bool Descending);

internal static class KeysetExpression
{
    // Found once: Expression.Call by name searches every overload on each cursor page.
    private static readonly MethodInfo EfParameter = typeof(EF).GetMethod(nameof(EF.Parameter))!;
    private static readonly MethodInfo OrderBy = QueryableMethod(nameof(Queryable.OrderBy));
    private static readonly MethodInfo OrderByDescending = QueryableMethod(nameof(Queryable.OrderByDescending));
    private static readonly MethodInfo ThenBy = QueryableMethod(nameof(Queryable.ThenBy));
    private static readonly MethodInfo ThenByDescending = QueryableMethod(nameof(Queryable.ThenByDescending));
    private static readonly MethodInfo StringCompareTo = typeof(string).GetMethod(nameof(IComparable.CompareTo), [typeof(string)])!;
    private static readonly MethodInfo GuidCompareTo = typeof(Guid).GetMethod(nameof(IComparable.CompareTo), [typeof(Guid)])!;
    private static readonly MethodInfo DateTimeCompareTo = typeof(DateTime).GetMethod(nameof(IComparable.CompareTo), [typeof(DateTime)])!;
    private static readonly MethodInfo DateTimeOffsetCompareTo = typeof(DateTimeOffset).GetMethod(nameof(IComparable.CompareTo), [typeof(DateTimeOffset)])!;

    // The (source, keySelector) overload, without the IComparer one.
    private static MethodInfo QueryableMethod(string name) =>
        typeof(Queryable).GetMethods().Single(m => m.Name == name && m.GetParameters().Length == 2);

    // MakeGenericMethod costs more than the rest of the expression on each page: instantiate once per definition and types (the app's
    // row and key types, so the cache stays small).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(MethodInfo Definition, Type First, Type? Second), MethodInfo> Instances = new();

    private static MethodInfo Instance(MethodInfo definition, Type first, Type? second = null) =>
        Instances.GetOrAdd((definition, first, second), static key =>
            key.Second is null ? key.Definition.MakeGenericMethod(key.First) : key.Definition.MakeGenericMethod(key.First, key.Second));

    internal static IQueryable<T> Apply<T>(IQueryable<T> query, IReadOnlyList<KeysetKey> keys, bool hasCursor, bool before,
        LambdaExpression? compositeComparison = null) =>
        query.Provider.CreateQuery<T>(Build<T>(query.Expression, keys, hasCursor, before, compositeComparison));

    internal static Expression Build<T>(Expression query, IReadOnlyList<KeysetKey> keys, bool hasCursor, bool before,
        LambdaExpression? compositeComparison = null)
    {
        if (hasCursor && compositeComparison is not null)
        {
            var row = Expression.Parameter(typeof(T), "row");
            var first = new ReplaceParameter(keys[0].Selector.Parameters[0], row).Visit(keys[0].Selector.Body)!;
            var second = new ReplaceParameter(keys[1].Selector.Parameters[0], row).Visit(keys[1].Selector.Body)!;
            var firstBoundary = ParameterValue(first.Type, keys[0].Value);
            var secondBoundary = ParameterValue(second.Type, keys[1].Value);
            Expression[] arguments = keys[0].Descending == before
                ? [first, second, firstBoundary, secondBoundary]
                : [firstBoundary, secondBoundary, first, second];
            var body = compositeComparison.Body;
            for (var i = 0; i < arguments.Length; i++)
                body = new ReplaceParameter(compositeComparison.Parameters[i], arguments[i]).Visit(body)!;
            query = Where<T>(query, body, row);
        }
        else if (hasCursor)
        {
            var parameter = Expression.Parameter(typeof(T), "row");
            Expression? predicate = null;
            Expression? prefix = null;
            BinaryExpression? leadingBound = null;
            foreach (var key in keys)
            {
                var left = new ReplaceParameter(key.Selector.Parameters[0], parameter).Visit(key.Selector.Body)!;
                var right = key.Value is ParameterExpression boundary ? (Expression)boundary : ParameterValue(left.Type, key.Value);
                var greater = key.Descending == before;
                var comparison = Compare(left, right, greater);
                if (prefix is null && keys.Count >= 2 && left is MemberExpression { Expression: ParameterExpression }
                    && SupportsIndexBound(left.Type))
                {
                    // This follows from the lexicographic predicate, but lets the database seek to the leading value.
                    leadingBound = greater ? Expression.GreaterThanOrEqual(left, right) : Expression.LessThanOrEqual(left, right);
                }

                var term = prefix is null ? comparison : Expression.AndAlso(prefix, comparison);
                predicate = predicate is null ? term : Expression.OrElse(predicate, term);
                var equal = Expression.Equal(left, right);
                prefix = prefix is null ? equal : Expression.AndAlso(prefix, equal);
            }

            query = Where<T>(query, leadingBound is null ? predicate! : Expression.AndAlso(leadingBound, predicate!), parameter);
        }

        for (var index = 0; index < keys.Count; index++)
        {
            var key = keys[index];
            var descending = key.Descending != before;
            var method = index == 0
                ? descending ? OrderByDescending : OrderBy
                : descending ? ThenByDescending : ThenBy;
            query = Expression.Call(Instance(method, typeof(T), key.Selector.ReturnType), query, Expression.Quote(key.Selector));
        }

        return query;
    }

    private static readonly MethodInfo Filter = new Func<IQueryable<object>, Expression<Func<object, bool>>, IQueryable<object>>(Queryable.Where).Method.GetGenericMethodDefinition();

    private static MethodCallExpression Where<T>(Expression query, Expression predicate, ParameterExpression row) =>
        Expression.Call(Instance(Filter, typeof(T)),
            query, Expression.Quote(Expression.Lambda<Func<T, bool>>(predicate, row)));

    private static MethodCallExpression ParameterValue(Type type, object? value) =>
        Expression.Call(Instance(EfParameter, type), Expression.Constant(value, type));

    private static bool SupportsIndexBound(Type type) =>
        type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
        || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong)
        || type == typeof(DateTime);

    private static BinaryExpression Compare(Expression left, Expression right, bool greater)
    {
        if (left.Type == typeof(bool))
        {
            left = Expression.Condition(left, Expression.Constant(1), Expression.Constant(0));
            right = Expression.Condition(right, Expression.Constant(1), Expression.Constant(0));
        }
        else if (CompareTo(left.Type) is { } compareTo)
        {
            left = Expression.Call(left, compareTo, right);
            right = Expression.Constant(0);
        }

        return greater ? Expression.GreaterThan(left, right) : Expression.LessThan(left, right);
    }

    private static MethodInfo? CompareTo(Type type) =>
        type == typeof(string) ? StringCompareTo
        : type == typeof(Guid) ? GuidCompareTo
        : type == typeof(DateTime) ? DateTimeCompareTo
        : type == typeof(DateTimeOffset) ? DateTimeOffsetCompareTo
        : null;

    private sealed class ReplaceParameter(ParameterExpression source, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == source ? replacement : node;
    }
}
