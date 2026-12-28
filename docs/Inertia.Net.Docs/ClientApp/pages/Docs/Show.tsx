import { Link } from '@inertiajs/react'
import { ChevronRight } from 'lucide-react'
import { Component, Suspense, type ReactNode } from 'react'
import { DocsLayout } from '../../components/DocsLayout'
import { mdxComponents } from '../../components/Mdx'
import { PageFooter } from '../../components/PageFooter'
import { InlineContents } from '../../components/TableOfContents'
import { getPage } from '../../lib/content'
import { getDocModule } from '../../lib/page-content'
import { routes } from '../../types/routes'

class ArticleBoundary extends Component<{ children: ReactNode }> {
  state = { failed: false }

  static getDerivedStateFromError() { return { failed: true } }

  render() {
    return this.state.failed
      ? <p role="alert">This article could not load. <button type="button" onClick={() => location.reload()}>Reload page</button></p>
      : this.props.children
  }
}

export default function Show({ slug }: { slug: string }) {
  const page = getPage(slug)
  const module = getDocModule(slug)

  if (!page || !module) {
    return (
      <div className="mx-auto max-w-xl px-6 py-24 text-center">
        <p className="text-sm font-medium text-primary">404</p>
        <h1 className="mt-2 text-3xl font-semibold tracking-tight">Page not found</h1>
        <p className="mt-3 text-muted-foreground">The documentation page “{slug}” does not exist.</p>
        <Link href={routes.docs.show.url('introduction')} className="mt-6 inline-flex text-sm font-medium text-primary hover:underline">
          Back to the documentation
        </Link>
      </div>
    )
  }

  const Content = module.default

  return (
    <>
      <nav className="mb-5 flex items-center gap-1.5 text-[13px] text-muted-foreground" aria-label="Breadcrumb">
        <Link href={routes.docs.show.url('introduction')} className="transition-colors hover:text-foreground">
          Docs
        </Link>
        <ChevronRight className="size-3.5 text-muted-foreground/60" />
        <span className="font-medium text-primary">{page.section}</span>
      </nav>

      <header className="mb-10">
        <h1 className="text-balance text-[2rem] font-semibold leading-[1.15] tracking-[-0.03em] sm:text-[2.5rem]">{page.title}</h1>
        {page.description && <p className="mt-4 max-w-[60ch] text-pretty text-[17px] leading-7 text-muted-foreground">{page.description}</p>}
      </header>

      <InlineContents headings={page.headings} />

      <div className="prose prose-neutral max-w-none dark:prose-invert prose-li:my-1.5">
        <ArticleBoundary key={slug}>
          <Suspense fallback={<p role="status">Loading article…</p>}>
            <Content components={mdxComponents} />
          </Suspense>
        </ArticleBoundary>
      </div>

      <PageFooter page={page} />
    </>
  )
}

// Keep the sidebar mounted across visits while Inertia replaces the article.
Show.layout = (children: ReactNode) => <DocsLayout>{children}</DocsLayout>
