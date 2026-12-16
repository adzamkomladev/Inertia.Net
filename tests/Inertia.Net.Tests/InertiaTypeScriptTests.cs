using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inertia.Net.Tests;

public class InertiaTypeScriptTests
{
    private static string ReloadDeclarations(bool enabled)
    {
        var options = new InertiaOptions();
        options.TypeScript.Page<ReloadPage>("Todos/Index");
        options.TypeScript.ReloadPaths = enabled;
        options.Share("auth.user", new PostDto(1, "test"));
        return new TypeScriptGenerator(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = PaginationJsonContext.Default }, options).Generate();
    }

    [Fact]
    public void Reload_types_are_opt_in_and_reserve_names_only_when_enabled()
    {
        var ordinary = ReloadDeclarations(false);
        Assert.DoesNotContain("export type ReloadPath", ordinary);
        Assert.Contains("export interface ReloadPath {", ordinary);
        var reload = ReloadDeclarations(true);
        Assert.Contains("export interface ReloadPath2 {", reload);
        Assert.Contains("export type ReloadPath<Page extends keyof InertiaPages>", reload);
        Assert.Contains("ReloadKeys<InertiaPages[Page]> | ReloadKeys<SharedProps> | DynamicReloadPath", reload);
    }

    [Theory]
    [InlineData("MinimalApi.React", "react")]
    [InlineData("Mvc.Vue", "vue3")]
    [InlineData("FastEndpoints.Svelte", "svelte")]
    public async Task Reload_paths_compile_against_the_sample_router(string sample, string adapter)
    {
        var modules = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../samples", sample, "node_modules"));
        var compiler = Path.Combine(modules, "typescript/bin/tsc");
        Assert.SkipUnless(File.Exists(compiler), $"Install the {sample} sample dependencies first.");
        var directory = Directory.CreateDirectory(Path.Combine(modules, $"reload-{Guid.NewGuid():N}"));
        try
        {
            var ct = TestContext.Current.CancellationToken;
            // Check the generated declarations as source while skipping dependencies' .d.ts files like the samples.
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "inertia.ts"), ReloadDeclarations(true), ct);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "tsconfig.json"), """
                {
                  "compilerOptions": {
                    "strict": true, "noEmit": true, "skipLibCheck": true,
                    "target": "ES2022", "module": "ESNext", "moduleResolution": "bundler"
                  },
                  "files": ["reload.ts"]
                }
                """, ct);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "reload.ts"), $$"""
                import { router } from '@inertiajs/{{adapter}}'
                import type { ReloadPath, DynamicReloadPath } from './inertia'
                type Path = ReloadPath<'Todos/Index'>
                declare const key: string
                const only = ['todos', 'stats', 'stats.child.total', 'auth.user.title'] satisfies Path[]
                const except = ['auth', 'head', 'stats.total'] satisfies Path[]
                const reset = ['todos', key as DynamicReloadPath] satisfies Path[]
                router.reload({ only, except, reset })
                // @ts-expect-error unknown component
                type Wrong = ReloadPath<'Todo/Index'>
                // @ts-expect-error misspelled page prop
                const typo: Path = 'stat'
                // @ts-expect-error use the serialized name
                const original: Path = 'items'
                // @ts-expect-error shared prop typo
                const shared: Path = 'auth.user.titel'
                // @ts-expect-error arrays are atomic
                const index: Path = 'todos.0.title'
                // @ts-expect-error recursive paths stop at three segments
                const deep: Path = 'stats.child.child.total'
                // @ts-expect-error runtime strings need an explicit escape
                const dynamic: Path = key
                """, ct);
            using var process = Process.Start(new ProcessStartInfo("node")
            {
                WorkingDirectory = directory.FullName,
                ArgumentList = { compiler, "-p", "." },
                RedirectStandardOutput = true,
            })!;
            var output = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            Assert.True(process.ExitCode == 0, output);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Numbered_pages_emit_items_numbers_and_nullable_totals()
    {
        var options = new InertiaOptions();
        options.TypeScript.Page<NumberedPosts>("Posts/Index");
        var output = new TypeScriptGenerator(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = PaginationJsonContext.Default }, options).Generate();
        Assert.Contains("export interface PagePostDto {", output);
        Assert.Contains("data: PostDto[]", output);
        Assert.Contains("currentPage: number", output);
        Assert.Contains("perPage: number", output);
        Assert.Contains("total: number | null", output);
        Assert.Contains("lastPage: number | null", output);
        Assert.Contains("totalIsLowerBound?: boolean", output);
        Assert.Contains("from: number | null", output);
        Assert.Contains("to: number | null", output);
        Assert.Contains("hasMore: boolean", output);
        Assert.Contains("pageName: string", output);
    }

    [Fact]
    public void Cursor_pages_emit_nullable_cursors_and_omit_the_current_cursor()
    {
        var options = new InertiaOptions();
        options.TypeScript.Page<CursorPosts>("Posts/Cursor");
        var output = new TypeScriptGenerator(new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = PaginationJsonContext.Default }, options).Generate();
        Assert.Contains("export interface CursorPagePostDto {", output);
        Assert.Contains("data: PostDto[]", output);
        Assert.Contains("nextCursor: string | null", output);
        Assert.Contains("previousCursor: string | null", output);
        Assert.Contains("cursorName: string", output);
        Assert.DoesNotContain("currentCursor", output);
    }
}

internal sealed record PostDto(int Id, string Title);
internal sealed record NumberedPosts(Page<PostDto> Posts);
internal sealed record CursorPosts(CursorPage<PostDto> Posts);
internal sealed record ReloadPage([property: JsonPropertyName("todos")] PostDto[] Items, ReloadPath? Stats);
internal sealed record ReloadPath(int Total, ReloadPath? Child);

[JsonSerializable(typeof(ReloadPage))]
[JsonSerializable(typeof(NumberedPosts))]
[JsonSerializable(typeof(CursorPosts))]
internal sealed partial class PaginationJsonContext : JsonSerializerContext;
