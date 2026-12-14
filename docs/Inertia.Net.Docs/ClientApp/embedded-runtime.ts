type EmbeddedRender = { head: string[]; body: string }

declare global {
  var renderInertiaPage: (json: string) => Promise<EmbeddedRender>
}

function reviveIntegers(value: unknown): unknown {
  if (Array.isArray(value)) {
    for (let i = 0; i < value.length; i++) value[i] = reviveIntegers(value[i])
    return value
  }

  if (value === null || typeof value !== 'object') return value
  const object = value as Record<string, unknown>
  // Use Inertia's marker behavior so SSR and client hydration see the same props.
  if (typeof object.$bigint === 'string') return BigInt(object.$bigint)

  for (const key of Object.keys(object)) object[key] = reviveIntegers(object[key])
  return object
}

export function registerEmbeddedRender<Page>(render: (page: Page) => EmbeddedRender | Promise<EmbeddedRender>): void {
  globalThis.renderInertiaPage = async (json) => {
    let page: Record<string, unknown>
    try {
      page = JSON.parse(json)
      if (page === null || typeof page !== 'object' || Array.isArray(page)) throw new TypeError()
      // Leave application objects on pages without this option intact. Inertia
      // reserializes revived integers when it builds the initial page script.
      if (page.preserveBigIntegers === true) {
        for (const key of Object.keys(page)) page[key] = reviveIntegers(page[key])
      }
    } catch {
      const error = new Error('The renderer expected an Inertia page JSON object.')
      error.name = 'InertiaPageError'
      throw error
    }

    // The engine reads the object itself, so the HTML is never JSON-encoded and decoded again.
    return render(page as Page)
  }
}
