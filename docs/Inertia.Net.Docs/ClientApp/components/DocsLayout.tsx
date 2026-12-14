import { usePage } from '@inertiajs/react'
import { useState, type ReactNode } from 'react'
import { getPage } from '../lib/content'
import { DocsSidebar } from './DocsSidebar'
import { MobileNav } from './MobileNav'
import { SiteHeader } from './SiteHeader'
import { TableOfContents } from './TableOfContents'

export function DocsLayout({ children }: { children: ReactNode }) {
  const [navOpen, setNavOpen] = useState(false)
  const page = getPage(usePage<{ slug: string }>().props.slug)
  if (!page) return children

  return (
    <div className="min-h-screen">
      <SiteHeader onOpenNav={() => setNavOpen(true)} progress />
      <div className="mx-auto flex max-w-[1440px] gap-6 px-4 sm:px-6 lg:gap-12 lg:px-8">
        <DocsSidebar />
        <main className="min-w-0 flex-1 pb-16 pt-8 lg:pt-12">
          <article className="mx-auto max-w-[45rem] [view-transition-name:doc-article]" data-page={page.slug}>
            {children}
          </article>
        </main>
        <TableOfContents headings={page.headings} slug={page.slug} />
      </div>
      <MobileNav open={navOpen} onOpenChange={setNavOpen} />
    </div>
  )
}
