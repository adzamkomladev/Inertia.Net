using System.Linq.Expressions;

namespace Inertia.Net;

/// <summary>
/// A keyset order of any number of keys, each ascending or descending, for <c>ToCursorPageAsync(order, request)</c>:
/// <c>new CursorOrder&lt;Post&gt;().Descending(p =&gt; p.Score).Ascending(p =&gt; p.Title).Ascending(p =&gt; p.Id)</c>.
/// </summary>
/// <remarks>Every key must be non-null, and together they must be unique: end with a unique key such as the id.</remarks>
public sealed class CursorOrder<T>
{
    private readonly List<CursorOrderKey<T>> _keys = [];

    /// <summary>Adds a key in ascending order.</summary>
    public CursorOrder<T> Ascending<TKey>(Expression<Func<T, TKey>> key) where TKey : notnull => Add(key, descending: false);

    /// <summary>Adds a key in descending order.</summary>
    public CursorOrder<T> Descending<TKey>(Expression<Func<T, TKey>> key) where TKey : notnull => Add(key, descending: true);

    internal IReadOnlyList<CursorOrderKey<T>> Keys => _keys;

    private CursorOrder<T> Add<TKey>(Expression<Func<T, TKey>> key, bool descending) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        _keys.Add(new CursorOrderKey<T, TKey>(key, descending));
        return this;
    }

    internal void Validate()
    {
        if (_keys.Count == 0) throw new ArgumentException("Add at least one key to the cursor order.", "order");
    }
}

/// <summary>Lets a package handle one key with its static type (typed filters, no reflection).</summary>
internal interface ICursorKeyVisitor<T, out TResult>
{
    TResult Visit<TKey>(Expression<Func<T, TKey>> key, bool descending) where TKey : notnull;
}

internal abstract class CursorOrderKey<T>(LambdaExpression selector, Type type, bool descending)
{
    public LambdaExpression Selector { get; } = selector;

    public Type Type { get; } = type;

    public bool Descending { get; } = descending;

    public abstract object Read(T row);

    public abstract TResult Accept<TResult>(ICursorKeyVisitor<T, TResult> visitor);
}

internal sealed class CursorOrderKey<T, TKey>(Expression<Func<T, TKey>> key, bool descending)
    : CursorOrderKey<T>(key, typeof(TKey), descending) where TKey : notnull
{
    private readonly Func<T, TKey> _read = KeyReader.For(key);

    public override object Read(T row) => _read(row);

    public override TResult Accept<TResult>(ICursorKeyVisitor<T, TResult> visitor) => visitor.Visit(key, Descending);
}

/// <summary>Encodes a page's cursors from the order's keys; <paramref name="map"/> turns a key value into the codec's form.</summary>
internal readonly struct OrderEncoder<T>(IReadOnlyList<CursorOrderKey<T>> keys, Func<object, object>? map = null) : ICursorEncoder<T>
{
    public string Encode(T row, CursorDirection direction)
    {
        var values = new object[keys.Count];
        for (var i = 0; i < values.Length; i++)
        {
            var value = keys[i].Read(row);
            values[i] = map is null ? value : map(value);
        }

        return CursorCodec.Encode(direction, values);
    }
}
