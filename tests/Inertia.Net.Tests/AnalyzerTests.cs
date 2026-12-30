using System.Collections.Immutable;
using Inertia.Net.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Inertia.Net.Tests;

/// <summary>The source generator (<c>AddGeneratedPages</c>) and the component-name analyzer, run on in-memory compilations.</summary>
public sealed class AnalyzerTests
{
    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => !Path.GetFileName(p).StartsWith("Inertia.Net", StringComparison.Ordinal))
            .Select(p => MetadataReference.CreateFromFile(p)),
        MetadataReference.CreateFromFile(typeof(IInertiaPage).Assembly.Location),
    ];

    private const string Usings = "using Inertia.Net;\nusing static Inertia.Net.Inertia;\n";

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "App",
        [CSharpSyntaxTree.ParseText(Usings + source, CSharpParseOptions.Default)],
        References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static (string Source, ImmutableArray<Diagnostic> Diagnostics) Generate(string source)
    {
        var driver = CSharpGeneratorDriver.Create(new InertiaPagesGenerator()).RunGeneratorsAndUpdateCompilation(Compile(source), out var output, out _, TestContext.Current.CancellationToken);
        var generated = driver.GetRunResult().GeneratedTrees.SingleOrDefault()?.ToString() ?? "";
        return (generated, output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray());
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, string? pagesDirectory = null, params string[] pageFiles)
    {
        var options = new AnalyzerOptions(
            [.. pageFiles.Select(f => (AdditionalText)new Page(f))],
            new ConfigOptions(pagesDirectory is null ? [] : new() { ["build_property.InertiaPagesDirectory"] = pagesDirectory }));
        var compilation = Compile(source);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return await compilation.WithAnalyzers([new ComponentNameAnalyzer()], options).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void The_generator_registers_every_reachable_page_type_in_order()
    {
        var (generated, errors) = Generate("""
            namespace App;
            public sealed record B(int X) : IInertiaPage { public static string Component => "B"; }
            internal sealed record A(int X) : IInertiaPage { static string IInertiaPage.Component => "A"; }
            public abstract record Base : IInertiaPage { public static string Component => "Base"; }
            public sealed record Derived : Base;
            public static class Outer
            {
                public sealed record Nested : IInertiaPage { public static string Component => "Nested"; }
                private sealed record Hidden : IInertiaPage { public static string Component => "Hidden"; }
            }
            public sealed record Generic<T> : IInertiaPage { public static string Component => "G"; }
            public sealed record Lookalike : Fake.IInertiaPage, Inertia.Net.IInertiaPage;
            public static class Fake { public interface IInertiaPage { } }
            public static class Inertia { public static class Net { public interface IInertiaPage { } } }
            public static class Use
            {
                public static InertiaTypeScriptOptions Run(InertiaTypeScriptOptions o) => o.AddGeneratedPages();
            }
            """);
        Assert.Empty(errors);
        Assert.Contains("""
                        options.Page<global::App.A>();
                        options.Page<global::App.B>();
                        options.Page<global::App.Derived>();
                        options.Page<global::App.Outer.Nested>();
                        return options;
            """.ReplaceLineEndings("\n"), generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Generic", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Base>", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Lookalike", generated, StringComparison.Ordinal); // same name, another namespace
    }

    [Fact]
    public void The_generator_emits_nothing_without_a_reference_to_Inertia_Net()
    {
        var driver = CSharpGeneratorDriver.Create(new InertiaPagesGenerator()).RunGenerators(CSharpCompilation.Create(
            "Plain", [CSharpSyntaxTree.ParseText("public record A(int X);", cancellationToken: TestContext.Current.CancellationToken)], References.Take(References.Length - 1)),
            TestContext.Current.CancellationToken);
        Assert.Empty(driver.GetRunResult().GeneratedTrees);
    }

    [Fact]
    public async Task Two_page_types_claiming_one_component_are_reported()
    {
        var diagnostics = await AnalyzeAsync("""
            public sealed record A(int X) : IInertiaPage { public static string Component => "Users/Index"; }
            public sealed record B(int X) : IInertiaPage { static string IInertiaPage.Component { get { return "Users/Index"; } } }
            public sealed record C(int X) : IInertiaPage { public static string Component { get; } = "Other"; }
            """);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("INERTIA001", diagnostic.Id);
        Assert.Contains("'Users/Index' is named by both 'A' and 'B'", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Component_names_without_a_page_file_are_reported_only_when_the_pages_directory_is_set()
    {
        const string source = """
            public sealed record A(int X) : IInertiaPage { public static string Component => "Users/Missing"; }
            public static class Endpoints
            {
                public static void Map(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app)
                {
                    app.MapInertia("/", "Home");
                    app.MapInertia("/about", "About");
                }

                public static InertiaResult Show() => Render("Users/Index", null);
                public static InertiaResult Typo() => Render("Users/Indx");
                public static InertiaResult Dynamic(string name) => Render(name);
                public static InertiaResult Typed() => Render(new A(1));
            }
            """;
        Assert.Empty(await AnalyzeAsync(source));

        var diagnostics = await AnalyzeAsync(source, "ClientApp/pages", "/app/ClientApp/pages/Home.vue", "/app/ClientApp/pages/Users/Index.tsx", "/app/ClientApp/pages/About.md");
        Assert.All(diagnostics, d => Assert.Equal("INERTIA002", d.Id));
        Assert.Equal(
            ["'About'", "'Users/Indx'", "'Users/Missing'"],
            diagnostics.Select(d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Split(' ')[1]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Loader_analyzer_reports_request_state_captured_by_parallel_and_stale_loaders()
    {
        var source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            namespace Microsoft.EntityFrameworkCore { public class DbContext { public Task<int> CountAsync() => Task.FromResult(1); } }
            namespace App
            {
                public sealed class AppDb : Microsoft.EntityFrameworkCore.DbContext;
                public sealed class Factory { public AppDb Create() => new(); }
                public static class Endpoints
                {
                    public static InertiaProps Props(HttpContext http, AppDb db, Factory factory) => new()
                    {
                        ["parallelDb"] = Prop(ct => db.CountAsync()).Parallel(),
                        ["parallelHttp"] = Prop(async ct => { await Task.Yield(); return http.Request.Path.Value; }).Defer().Parallel(),
                        ["stale"] = Prop(() => db.CountAsync()).Cache("k", TimeSpan.FromMinutes(1), staleFor: TimeSpan.FromHours(1)),
                        // Fine: the request's services in an ordinary loader, a scope of its own, the service parameter, no staleFor.
                        ["sequential"] = Prop(ct => db.CountAsync()),
                        ["own"] = Prop(async ct => await factory.Create().CountAsync()).Parallel(),
                        ["service"] = Prop<AppDb, int>((own, ct) => own.CountAsync()).Parallel(),
                        ["cached"] = Prop(() => db.CountAsync()).Cache("c", TimeSpan.FromMinutes(1)),
                        ["nullStale"] = Prop(() => db.CountAsync()).Cache("n", TimeSpan.FromMinutes(1), staleFor: null),
                    };
                }
            }
            """;
        var diagnostics = (await AnalyzeLoadersAsync(source)).Where(d => d.Id == "INERTIA003").ToArray();
        Assert.Equal(3, diagnostics.Length);
        var messages = diagnostics.Select(d => d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(2, messages.Count(m => m.Contains("Parallel()", StringComparison.Ordinal)));
        Assert.Single(messages, m => m.Contains("staleFor", StringComparison.Ordinal) && m.Contains("'db'", StringComparison.Ordinal));
        Assert.Single(messages, m => m.Contains("'http'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Loader_analyzer_reports_a_cached_loader_that_returns_a_prop()
    {
        var source = """
            using System;
            using System.Threading.Tasks;
            namespace App;
            public static class Endpoints
            {
                public static InertiaProps Props() => new()
                {
                    ["bad"] = Prop(() => Defer(() => 1)).Cache("bad", TimeSpan.FromMinutes(1)),
                    ["badAsync"] = Prop(() => Task.FromResult(Optional(() => 1))).Cache("bad2", TimeSpan.FromMinutes(1)),
                    ["good"] = Defer(() => 1).Cache("good", TimeSpan.FromMinutes(1)),
                };
            }
            """;
        var diagnostics = await AnalyzeLoadersAsync(source);
        Assert.Equal(2, diagnostics.Count(d => d.Id == "INERTIA004"));
    }

    [Fact]
    public async Task Paging_analyzer_reports_runtime_paging_mistakes()
    {
        var source = """
            using System;
            using System.Linq;
            using System.Linq.Expressions;
            using System.Threading.Tasks;
            using Microsoft.EntityFrameworkCore;
            using MongoDB.Driver;
            using MongoDB.Bson;

            namespace Microsoft.EntityFrameworkCore
            {
                public abstract class DbSet<T> : IQueryable<T>
                {
                    public abstract Type ElementType { get; }
                    public abstract Expression Expression { get; }
                    public abstract IQueryProvider Provider { get; }
                    public abstract System.Collections.Generic.IEnumerator<T> GetEnumerator();
                    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                }
                public static class EntityFrameworkQueryableExtensions { public static IQueryable<T> AsNoTracking<T>(this IQueryable<T> q) => q; }
            }
            namespace MongoDB.Bson { public struct ObjectId { } }
            namespace MongoDB.Driver
            {
                public interface IFindFluent<TDocument, TProjection> { IFindFluent<TDocument, TProjection> Limit(int? limit); }
                public interface IMongoCollection<T> { }
                public static class Extensions
                {
                    public static IFindFluent<T, T> Find<T>(this IMongoCollection<T> c, Expression<Func<T, bool>> filter) => null!;
                    public static IFindFluent<T, T> SortBy<T>(this IFindFluent<T, T> f, Expression<Func<T, object>> key) => f;
                }
            }
            namespace Inertia.Net
            {
                public static class InertiaQueryableExtensions
                {
                    public static Task<Page<T>> ToPageAsync<T>(this IQueryable<T> q, PageRequest r) => null!;
                    public static Task<CursorPage<T>> ToCursorPageAsync<T, TKey>(this IQueryable<T> q, Expression<Func<T, TKey>> key, CursorRequest r) where TKey : notnull => null!;
                    public static Task<CursorPage<T>> ToCursorPageAsync<T>(this IQueryable<T> q, CursorOrder<T> order, CursorRequest r) => null!;
                }
                public static class InertiaFindFluentExtensions
                {
                    public static Task<Page<T>> ToPageAsync<T>(this IFindFluent<T, T> f, PageRequest r) => null!;
                    public static Task<CursorPage<T>> ToCursorPageAsync<T, TKey>(this IFindFluent<T, T> f, Expression<Func<T, TKey>> key, CursorRequest r) where TKey : notnull => null!;
                }
            }
            namespace App
            {
                using Inertia.Net;
                public sealed class Post { public int Id { get; set; } public DateTime? DeletedAt { get; set; } public short Rank { get; set; } public ObjectId Oid { get; set; } }
                public static class AppQueries
                {
                    public static IQueryable<Post> Where(this IQueryable<Post> q, bool newest) => q.OrderBy(p => p.Id);
                    public static IFindFluent<Post, Post> Find(this IMongoCollection<Post> c, bool newest) => c.Find(p => true).SortBy(p => p.Id);
                }
                public static class Endpoints
                {
                    public static void Run(DbSet<Post> posts, IQueryable<Post> passed, IMongoCollection<Post> mongo, PageRequest page, CursorRequest cursor)
                    {
                        _ = posts.Where(p => p.Id > 0).ToPageAsync(page);                       // INERTIA005
                        _ = posts.OrderBy(p => p.Id).AsNoTracking().ToPageAsync(page);          // fine
                        _ = passed.ToPageAsync(page);                                          // a variable: not followed
                        _ = posts.OrderBy(p => p.Id).ToCursorPageAsync(p => p.Id, cursor);     // INERTIA006
                        _ = posts.ToCursorPageAsync(p => p.DeletedAt, cursor);                 // INERTIA007 nullable
                        _ = posts.ToCursorPageAsync(p => p.Rank, cursor);                      // INERTIA007 type
                        _ = posts.ToCursorPageAsync(new CursorOrder<Post>().Descending(p => p.Rank).Ascending(p => p.Id), cursor); // INERTIA007 type
                        _ = mongo.Find(p => true).ToPageAsync(page);                           // INERTIA005
                        _ = mongo.Find(p => true).SortBy(p => p.Id).ToPageAsync(page);         // fine
                        _ = mongo.Find(p => true).SortBy(p => p.Id).ToCursorPageAsync(p => p.Id, cursor); // INERTIA006
                        _ = mongo.Find(p => true).ToCursorPageAsync(p => p.Oid, cursor);       // fine: ObjectId
                        _ = posts.Where(true).ToPageAsync(page);                               // fine: the app's own Where may order
                        _ = mongo.Find(true).ToPageAsync(page);                                // fine: the app's own Find may sort
                    }
                }
            }
            """;
        var compilation = CSharpCompilation.Create("App", [CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default, cancellationToken: TestContext.Current.CancellationToken)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));
        var diagnostics = await compilation.WithAnalyzers([new PagingAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        // Each reported line carries its rule id in a comment; every other line must stay quiet.
        var lines = source.Split('\n');
        var expected = lines.Select((line, n) => (line, n)).Where(x => x.line.Contains("// INERTIA00", StringComparison.Ordinal))
            .Select(x => $"{x.line[(x.line.IndexOf("// INERTIA00", StringComparison.Ordinal) + 3)..][..10]}@{x.n}");
        var actual = diagnostics.Select(d => $"{d.Id}@{d.Location.GetLineSpan().StartLinePosition.Line}");
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
    }

    private const string EagerReads = """
        using System.Linq;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.EntityFrameworkCore;
        using Pages = Inertia.Net.Inertia;
        using Queries = Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions;

        namespace Microsoft.EntityFrameworkCore
        {
            public static class EntityFrameworkQueryableExtensions
            {
                public static Task<int[]> ToArrayAsync(this IQueryable<int> query, CancellationToken ct = default) => null!;
                public static Task<System.Collections.Generic.List<int>> ToListAsync(this IQueryable<int> query, CancellationToken ct = default) => null!;
            }
        }

        record Index(int[] Rows, InertiaProp Stats) : IInertiaPage
        {
            public static string Component => "Index";
        }

        class Handler
        {
            static Task<int[]> ToArrayAsync() => null!;
            static object Other(string name, object props) => props;
            static async Task Run(IQueryable<int> query, CancellationToken token)
            {
                Pages.Render("Index", new { Rows = await Queries.ToListAsync(query, token), Stats = Pages.Defer(() => 1) });
                Render(new Index(await query.ToArrayAsync(), Prop(() => 2).Defer()));
                Render("Index", new InertiaProps { ["rows"] = await query.ToListAsync(), ["stats"] = Optional(() => 3) });
        #pragma warning disable INERTIA008
                Render("Index", new { Rows = await query.ToListAsync(), Stats = Defer(() => 1) });
        #pragma warning restore INERTIA008
                Render("Index", new { Rows = await query.ToListAsync(), Stats = Always(1) });
                Render("Index", new { Rows = await ToArrayAsync(), Stats = Defer(() => 1) });
                Render("Index", new { Rows = Prop(ct => query.ToListAsync(ct)), Stats = Defer(() => 1) });
                var rows = await query.ToListAsync();
                Render("Index", new { rows, Stats = Defer(() => 1) });
                Other("Index", new { Rows = await query.ToListAsync(), Stats = Defer(() => 1) });
            }
        }
        """;

    [Fact]
    public async Task Only_direct_eager_EF_reads_beside_reloadable_props_suggest_a_loader()
    {
        var diagnostics = await AnalyzeLoadersAsync(EagerReads);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal("INERTIA008", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity);
            Assert.Contains("Prop(ct => query.", diagnostic.GetMessage());
        });
        Assert.Equal(["await Queries.ToListAsync(query, token)", "await query.ToArrayAsync()", "await query.ToListAsync()"],
            diagnostics.OrderBy(d => d.Location.SourceSpan.Start).Select(d => (Usings + EagerReads).Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)));
    }

    [Fact]
    public async Task Generated_handlers_do_not_suggest_loaders()
    {
        Assert.Empty(await AnalyzeLoadersAsync(EagerReads, "Handlers.g.cs"));
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeLoadersAsync(string source, string path = "")
    {
        var compilation = Compile(source);
        var tree = compilation.SyntaxTrees.Single();
        compilation = compilation.ReplaceSyntaxTree(tree, tree.WithFilePath(path));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return await compilation.WithAnalyzers([new LoaderAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Only_a_known_no_store_policy_and_output_cache_on_the_same_builder_conflict()
    {
        var compilation = Compile("""
            using Microsoft.AspNetCore.Builder;
            public static class Routes
            {
                static IEndpointConventionBuilder Other(IEndpointConventionBuilder builder) => builder;
                public static void Map(IEndpointConventionBuilder endpoints)
                {
                    endpoints.WithInertiaSensitive().WithInertiaHistoryEncryption().CacheCompressedInertiaOutput();
                    endpoints.CacheInertiaOutputPerPurpose().WithInertiaNoStore();
                    Other(endpoints.WithInertiaSensitive()).CacheInertiaOutput();
                    endpoints.WithInertiaHistoryEncryption().CacheInertiaOutput();
                }
            }
            """);
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));
        var diagnostics = await compilation.WithAnalyzers([new EndpointPolicyAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal("INERTIA009", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity);
        });
    }

    private sealed class Page(string path) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From("");
    }

    private sealed class ConfigOptions(Dictionary<string, string> values) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(values);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options([]);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Options([]);

        private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }
    }
}
