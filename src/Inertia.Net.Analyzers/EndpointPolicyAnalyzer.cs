using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Inertia.Net.Analyzers;

/// <summary>Reports conflicting Inertia output policies attached to the same endpoint in a fluent chain.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EndpointPolicyAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor IgnoredCache = new(
        "INERTIA009",
        "Inertia output caching is disabled on this endpoint",
        "{0} prevents {1} from caching this endpoint",
        "Inertia",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [IgnoredCache];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var conventions = start.Compilation.GetTypeByMetadataName("Inertia.Net.InertiaEndpointConventionExtensions");
            var caching = start.Compilation.GetTypeByMetadataName("Inertia.Net.InertiaOutputCacheExtensions");
            if (conventions is null || caching is null) return;

            start.RegisterOperationAction(operation =>
            {
                var call = (IInvocationOperation)operation.Operation;
                var method = call.TargetMethod;
                if (!Disables(method) && !Caches(method)) return;
                // Only follow the adapter's own methods that return the same builder.
                var receiver = call.Arguments[0].Value;
                while (receiver is IInvocationOperation earlier)
                {
                    var previous = earlier.TargetMethod;
                    if (Disables(method) && Caches(previous) || Caches(method) && Disables(previous))
                    {
                        var (policy, cache) = Disables(method) ? (method, previous) : (previous, method);
                        operation.ReportDiagnostic(Diagnostic.Create(IgnoredCache, call.Syntax.GetLocation(), policy.Name, cache.Name));
                        return;
                    }

                    if (!SymbolEqualityComparer.Default.Equals(previous.ContainingType, conventions)) return;
                    receiver = earlier.Arguments[0].Value;
                }
            }, OperationKind.Invocation);

            bool Disables(IMethodSymbol method) =>
                method.Name is "WithInertiaSensitive" or "WithInertiaNoStore"
                && SymbolEqualityComparer.Default.Equals(method.ContainingType, conventions);

            bool Caches(IMethodSymbol method) =>
                method.Name is "CacheInertiaOutput" or "CacheInertiaOutputPerPurpose" or "CacheCompressedInertiaOutput"
                && SymbolEqualityComparer.Default.Equals(method.ContainingType, caching);
        });
    }
}
