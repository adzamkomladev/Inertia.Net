// Generates the small navigation manifest and the lazy search index from MDX frontmatter.
// Runs before `vite` and `vite build`; no MDX module is imported just to render the sidebar.
import fs from 'node:fs/promises'
import path from 'node:path'
import GithubSlugger from 'github-slugger'
import YAML from 'yaml'

const root = path.resolve(import.meta.dirname, '..')
const docsRoot = path.join(root, 'content', 'docs')
const output = path.join(root, 'ClientApp', 'lib')

const sectionOrder = [
  'Get started',
  'Essentials',
  'Security',
  'Loading data',
  'Type safety',
  'Server-side rendering (SSR)',
  'Production',
  'Reference',
  'Tutorial',
]

const stripMarkdown = (value) =>
  value
    .replace(/\[([^\]]+)\]\([^)]*\)/g, '$1')
    .replace(/!\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/[`*_~]/g, '')
    .replace(/<[^>]+>/g, '')
    .replace(/\s+/g, ' ')
    .trim()

const cleanBody = (source) =>
  source
    .replace(/^---\r?\n[\s\S]*?\r?\n---\r?\n/, '')
    .replace(/```[\s\S]*?```/g, ' ')
    .replace(/<[^>]+>/g, ' ')
    .replace(/[#>*_`|]/g, ' ')
    .replace(/\[([^\]]+)\]\([^)]*\)/g, '$1')
    .replace(/\s+/g, ' ')
    .trim()

function headingsOf(source) {
  const body = source.replace(/^---\r?\n[\s\S]*?\r?\n---\r?\n/, '')
  const lines = body.split(/\r?\n/)
  const headings = []
  const slugger = new GithubSlugger()
  let fence

  for (const line of lines) {
    const fenceMatch = line.match(/^\s*(`{3,}|~{3,})/)
    if (fenceMatch) {
      if (!fence) fence = fenceMatch[1][0]
      else if (line.trimStart().startsWith(fence.repeat(3))) fence = undefined
      continue
    }
    if (fence) continue

    const match = line.match(/^(##|###)\s+(.+?)\s*#*\s*$/)
    if (!match) continue

    const text = stripMarkdown(match[2])
    headings.push({ id: slugger.slug(text), text, depth: match[1].length })
  }

  return headings
}

async function walk(directory) {
  const entries = await fs.readdir(directory, { withFileTypes: true })
  const files = []
  for (const entry of entries) {
    const full = path.join(directory, entry.name)
    if (entry.isDirectory()) files.push(...(await walk(full)))
    else if (entry.name.endsWith('.mdx')) files.push(full)
  }
  return files
}

// Keep search results stable across filesystems.
const files = (await walk(docsRoot)).sort()
const pages = []
const search = []
const sourceBySlug = new Map()

for (const file of files) {
  const source = await fs.readFile(file, 'utf8')
  const match = source.match(/^---\r?\n([\s\S]*?)\r?\n---\r?\n/)
  const frontmatter = match ? YAML.parse(match[1]) : {}
  const slug = path.relative(docsRoot, file).replaceAll('\\', '/').replace(/\.mdx$/, '')
  const headings = headingsOf(source)

  if (!frontmatter.title || !frontmatter.section || !Number.isFinite(frontmatter.order)) {
    throw new Error(`${path.relative(root, file)} must define title, section and a numeric order in frontmatter`)
  }

  if (!sectionOrder.includes(frontmatter.section)) throw new Error('Unknown section in ' + slug)
  if (frontmatter.section === 'Security' && pages.some(p => p.section === 'Security' && p.order === frontmatter.order)) {
    throw new Error('Duplicate Security order in ' + slug)
  }

  const page = {
    slug,
    url: `/docs/${slug}`,
    title: frontmatter.title,
    description: frontmatter.description ?? '',
    section: frontmatter.section,
    order: frontmatter.order,
    headings,
  }

  pages.push(page)
  sourceBySlug.set(slug, source.replace(/^---\r?\n[\s\S]*?\r?\n---\r?\n/, '').trim())
  search.push({
    id: slug,
    title: page.title,
    description: page.description,
    section: page.section,
    url: page.url,
    headings: headings.map((heading) => heading.text),
    body: cleanBody(source),
  })
}

// Check article links before emitting assets. Code samples can contain example URLs.
for (const [slug, body] of sourceBySlug) {
  const prose = body.replace(/```[\s\S]*?```/g, '')
  for (const [, link] of prose.matchAll(/(?:\]\(|href=")(\/docs\/[^)"\s]+|#[^)"\s]+)/g)) {
    const [path, fragment] = link.split('#')
    const page = pages.find(p => p.slug === (path ? path.slice(6) : slug))
    if (!page || (fragment && !page.headings.some(h => h.id === fragment))) {
      throw new Error('Missing link in ' + slug + ' to ' + link)
    }
  }
}

pages.sort((a, b) => {
  const section = sectionOrder.indexOf(a.section) - sectionOrder.indexOf(b.section)
  return section || a.order - b.order || a.title.localeCompare(b.title)
})

await fs.mkdir(output, { recursive: true })
await fs.writeFile(path.join(output, 'generated-nav.json'), `${JSON.stringify({ pages }, null, 2)}\n`)
await fs.writeFile(path.join(output, 'generated-search.json'), `${JSON.stringify(search, null, 2)}\n`)

// llms.txt (https://llmstxt.org) and the full plain-text docs for coding agents.
const siteUrl = 'https://inertia-dotnet.temtem.dev'
const summary = 'Inertia.Net 1.15.0 is a .NET 10 and .NET 11 server adapter for Inertia.js v3. The examples target the 3.12.0 clients. ASP.NET Core endpoints (Minimal APIs, MVC or FastEndpoints) return a page component name and props; React, Vue or Svelte renders them. There is no separate JSON API or client-side router.'
const llmsIndex = [
  '# Inertia.Net',
  '',
  `> ${summary}`,
  '',
  `Full documentation as one file: ${siteUrl}/llms-full.txt. Agent conventions: ${siteUrl}/docs/ai-agents.`,
  '',
  ...sectionOrder.flatMap((section) => {
    const inSection = pages.filter((page) => page.section === section)
    if (inSection.length === 0) return []
    return [`## ${section}`, '', ...inSection.map((page) => `- [${page.title}](${siteUrl}/docs/${page.slug}): ${page.description}`), '']
  }),
].join('\n')
// The text guide can't run the interactive comparison. Export the same medians as a compact CSV.
const benchmarks = JSON.parse(await fs.readFile(path.join(output, 'generated-ssr-benchmarks.json'), 'utf8'))
const benchmarkTable = [
  'Median measurements. `app_vcpus` includes all renderers; `driver_vcpus` is separate. Compare cache modes within the same CPU split, route, build and worker count. Blank percentiles were not recorded. `behind` enables render-behind on an empty cache; `prewarmed-behind` enables both features.',
  '',
  '```csv',
  Object.keys(benchmarks.samples[0]).join(','),
  ...benchmarks.samples.map((row) => Object.values(row).join(',')),
  '```',
].join('\n')
sourceBySlug.set('ssr-benchmarks', sourceBySlug.get('ssr-benchmarks').replace('<SsrBenchmarks />', benchmarkTable))
const poolSteps = JSON.parse(await fs.readFile(path.join(output, 'adaptive-pool.json'), 'utf8'))
const poolTable = [
  '| Engine | Workers | Responses/s | App cores | Peak RSS (MiB) |',
  '|---|---:|---:|---:|---:|',
  ...['V8', 'QuickJS'].flatMap(engine => poolSteps.map(step => {
    const { rps, cores, rss } = step[engine]
    return `| ${engine} | ${step.workers} | ${rps.toFixed(2)} | ${cores.toFixed(2)} | ${rss.toFixed(2)} |`
  })),
].join('\n')
for (const slug of ['embedded-ssr', 'ssr-benchmarks']) {
  sourceBySlug.set(slug, sourceBySlug.get(slug).replace('<AdaptivePool />', poolTable))
}
const timings = JSON.parse(await fs.readFile(path.join(output, 'preload-timings.json'), 'utf8'))
const preloadTable = [
  '| Client | Mode | Entry FCP (ms) | Page + imports FCP (ms) | Entry mount (ms) | Page + imports mount (ms) |',
  '|---|---|---:|---:|---:|---:|',
  ...timings.map(({ client, mode, entry, imports }) =>
    `| ${client} | ${mode} | ${entry.paint} | ${imports.paint} | ${entry.mount} | ${imports.mount} |`),
].join('\n')
sourceBySlug.set('vite-integration', sourceBySlug.get('vite-integration')
  .replace('<PreloadWaterfall />', 'Entry only: App → Home → Layout. With static imports: App, Home and Layout can download in parallel.')
  .replace('<PreloadTiming />', preloadTable))

const llmsFull = [
  '# Inertia.Net documentation',
  '',
  `> ${summary}`,
  '',
  ...pages.flatMap((page) => ['---', '', `# ${page.title}`, '', `URL: ${siteUrl}/docs/${page.slug}`, '', page.description ? `> ${page.description}\n` : '', sourceBySlug.get(page.slug), '']),
].join('\n')
const publicRoot = path.join(root, 'wwwroot')
await fs.mkdir(publicRoot, { recursive: true })
await fs.writeFile(path.join(publicRoot, 'llms.txt'), `${llmsIndex.trimEnd()}\n`)
await fs.writeFile(path.join(publicRoot, 'llms-full.txt'), `${llmsFull.trimEnd()}\n`)

console.log(`docs: ${pages.length} pages`)
