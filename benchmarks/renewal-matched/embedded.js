// Classic script for the packaged V8 engine. The only variable input is a numeric route id.
globalThis.renderInertiaPage = json => {
  const { url, props: { prices } } = JSON.parse(json)
  if (!/^\/(target|visit)\/\d+$/.test(url) || prices.length !== 256) throw Error(url)
  const rows = prices.map((price, i) =>
    `<tr><td>Item ${i}</td><td>${(price / 100).toFixed(2)}</td></tr>`).join('')
  return { head: ['<title>Catalog</title>'],
    body: `<main data-catalog="${url}"><table>${rows}</table></main>` }
}
