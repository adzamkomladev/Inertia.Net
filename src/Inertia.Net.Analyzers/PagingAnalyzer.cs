using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Inertia.Net.Analyzers;

/// <summary>
/// Paging mistakes that otherwise throw at run time: <c>ToPageAsync</c> on a <c>DbSet</c> or <c>Find(...)</c> with no order in the same
/// chain (INERTIA005), <c>ToCursorPageAsync</c> on an ordered query (INERTIA006), and a cursor key that is nullable or of a type the
/// cursor cannot hold (INERTIA007). A query passed through a variable or a method of your own is not followed.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PagingAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor Unordered = new(
        "INERTIA005",
        "Numbered page of an unordered query",
        "ToPageAsync needs a stable order; add {0} with a unique key before paging",
        "Inertia",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        helpLinkUri: "https://github.com/adzamkomladev/Inertia.Net#with-ef-core");

    internal static readonly DiagnosticDescriptor Ordered = new(
        "INERTIA006",
        "Cursor page of an ordered query",
        "ToCursorPageAsync applies its own order from its keys; remove {0}",
        "Inertia",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        helpLinkUri: "https://github.com/adzamkomladev/Inertia.Net#with-ef-core");

    internal static readonly DiagnosticDescriptor BadKey = new(
        "INERTIA007",
        "Unsupported cursor key",
        "A cursor key of type '{0}' is not supported: {1}",
        "Inertia",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        helpLinkUri: "https://github.com/adzamkomladev/Inertia.Net#cursors");

    private static readonly ImmutableHashSet<string> OrderMethods = ["OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending"];
    private static readonly ImmutableHashSet<string> SortMethods = ["Sort", "SortBy", "SortByDescending", "ThenBy", "ThenByDescending"];

    // The operators the run-time order check walks through (QueryOrdering), plus EF's own query annotations.
    private static readonly ImmutableHashSet<string> PassThrough =
        ["Where", "Select", "Skip", "Take", "Reverse", "Cast", "OfType", "AsQueryable", "AsNoTracking", "AsNoTrackingWithIdentityResolution",
         "AsTracking", "Include", "ThenInclude", "IgnoreQueryFilters", "IgnoreAutoIncludes", "TagWith", "TagWithCallSite", "AsSplitQuery", "AsSingleQuery"];

    private static readonly ImmutableHashSet<SpecialType> KeyTypes =
        [SpecialType.System_Int32, SpecialType.System_Int64, SpecialType.System_String, SpecialType.System_DateTime, SpecialType.System_Decimal,
         SpecialType.System_Double, SpecialType.System_Boolean];

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Unordered, Ordered, BadKey];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            var ef = compilation.GetTypeByMetadataName("Inertia.Net.InertiaQueryableExtensions");
            var mongo = compilation.GetTypeByMetadataName("Inertia.Net.InertiaFindFluentExtensions");
            var order = compilation.GetTypeByMetadataName("Inertia.Net.CursorOrder`1");
            if (ef is null && mongo is null && order is null) return;

            var dbSet = compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.DbSet`1");
            var queryable = compilation.GetTypeByMetadataName("System.Linq.Queryable");
            var efQueryable = compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions");
            var guid = compilation.GetTypeByMetadataName("System.Guid");
            var offset = compilation.GetTypeByMetadataName("System.DateTimeOffset");
            var objectId = compilation.GetTypeByMetadataName("MongoDB.Bson.ObjectId");
            start.RegisterOperationAction(operation =>
            {
                var invocation = (IInvocationOperation)operation.Operation;
                var method = invocation.TargetMethod;
                var type = method.ContainingType?.OriginalDefinition;
                var isEf = ef is not null && SymbolEqualityComparer.Default.Equals(type, ef);
                var isMongo = mongo is not null && SymbolEqualityComparer.Default.Equals(type, mongo);
                if (order is not null && SymbolEqualityComparer.Default.Equals(type, order) && method.Name is "Ascending" or "Descending")
                {
                    CheckKey(operation, invocation, method.TypeArguments[0], allowObjectId: true);
                    return;
                }

                if (!isEf && !isMongo) return;
                var source = invocation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
                var (root, sorted) = isEf ? WalkQuery(source, queryable, efQueryable) : WalkFind(source);
                if (method.Name is "ToPageAsync" or "ToCappedPageAsync" or "ToProjectedPageAsync")
                {
                    // Reported only when the chain visibly starts at the set or the find: a variable may have been ordered elsewhere.
                    var fromSource = isEf ? root is not null && dbSet is not null && IsDbSet(root.Type, dbSet) : root is IInvocationOperation { TargetMethod.Name: "Find" };
                    if (sorted is null && fromSource)
                        operation.ReportDiagnostic(Diagnostic.Create(Unordered, invocation.Syntax.GetLocation(), isEf ? "OrderBy" : "SortBy"));
                    return;
                }

                if (method.Name is not ("ToCursorPageAsync" or "ToCursorPageWithComparisonAsync" or "ToProjectedCursorPageAsync")) return;
                if (sorted is not null)
                    operation.ReportDiagnostic(Diagnostic.Create(Ordered, sorted.Syntax.GetLocation(), sorted.TargetMethod.Name));
                foreach (var key in method.TypeArguments.Skip(method.Name == "ToProjectedCursorPageAsync" ? 2 : 1))
                {
                    CheckKey(operation, invocation, key, allowObjectId: isMongo);
                }
            }, OperationKind.Invocation);

            void CheckKey(OperationAnalysisContext operation, IInvocationOperation invocation, ITypeSymbol key, bool allowObjectId)
            {
                if (key is ITypeParameterSymbol) return;
                string? reason = null;
                if (key.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T || key.NullableAnnotation == NullableAnnotation.Annotated)
                    reason = "keyset keys must be non-null; order by a non-null column or coalesce the expression";
                else if (!KeyTypes.Contains(key.SpecialType) && !SymbolEqualityComparer.Default.Equals(key, guid)
                    && !SymbolEqualityComparer.Default.Equals(key, offset) && !(allowObjectId && SymbolEqualityComparer.Default.Equals(key, objectId)))
                    reason = "use int, long, string, Guid, DateTime, DateTimeOffset, decimal, double or bool" + (allowObjectId ? " (or ObjectId)" : "");
                if (reason is not null)
                    operation.ReportDiagnostic(Diagnostic.Create(BadKey, invocation.Syntax.GetLocation(), key.ToDisplayString(), reason));
            }
        });
    }

    // Walks the receiver chain back through pass-through operators: returns where it stopped and the first order call found.
    private static (IOperation? Root, IInvocationOperation? Sorted) WalkQuery(IOperation? source, INamedTypeSymbol? queryable, INamedTypeSymbol? efQueryable)
    {
        for (var node = Unwrap(source); node is not null;)
        {
            if (node is not IInvocationOperation call) return (node, null);
            var name = call.TargetMethod.Name;
            var type = call.TargetMethod.ContainingType;
            var linq = SymbolEqualityComparer.Default.Equals(type, queryable);
            if (OrderMethods.Contains(name) && linq) return (node, call);
            // An operator or method of the app's own (even one named Where) is not followed: it may order the query.
            if (!PassThrough.Contains(name) || !(linq || SymbolEqualityComparer.Default.Equals(type, efQueryable))) return (null, null);
            node = Unwrap(call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value ?? call.Instance);
        }

        return (null, null);
    }

    private static (IOperation? Root, IInvocationOperation? Sorted) WalkFind(IOperation? source)
    {
        for (var node = Unwrap(source); node is IInvocationOperation call;)
        {
            var name = call.TargetMethod.Name;
            if (call.TargetMethod.ContainingNamespace?.ToDisplayString() != "MongoDB.Driver") return (null, null); // the app's own method
            if (name == "Find") return (call, null);
            if (SortMethods.Contains(name)) return (call, call);
            if (name is not ("Project" or "Skip" or "Limit")) return (null, null);
            node = Unwrap(call.Instance ?? call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value);
        }

        return (null, null);
    }

    private static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation conversion) operation = conversion.Operand;
        return operation;
    }

    private static bool IsDbSet(ITypeSymbol? type, INamedTypeSymbol dbSet)
    {
        for (var t = type as INamedTypeSymbol; t is not null; t = t.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, dbSet)) return true;
        }

        return false;
    }
}
