import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { setTimeout as delay } from 'node:timers/promises'

const { GITHUB_REF: ref, GITHUB_SHA: commit, GITHUB_REPOSITORY: repo } = process.env
assert.match(ref, /^refs\/tags\/client-v\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$/)
const version = ref.split('client-v')[1]
const digest = createHash('sha512').update(readFileSync(process.argv[2])).digest()
const registry = 'https://registry.npmjs.org'
const spec = '@inertia-dotnet%2fclient'
const predicateType = 'https://slsa.dev/provenance/v1'

async function get(path) {
  for (let attempt = 0; attempt < 30; attempt++) {
    const response = await fetch(registry + path, { signal: AbortSignal.timeout(30000) })
    if (response.ok) return response.json()
    if (response.status !== 404 && response.status !== 429 && response.status < 500) throw Error(`npm: ${response.status}`)
    await delay(10000)
  }
  throw Error(`npm indexing timeout: ${path}`)
}

const { dist } = await get(`/${spec}/${version}`)
assert.equal(dist.integrity, `sha512-${digest.toString('base64')}`)
assert.equal(dist.attestations?.provenance?.predicateType, predicateType)
assert.ok(dist.signatures?.length)
const { attestations } = await get(`/-/npm/v1/attestations/${spec}@${version}`)
const signed = attestations.filter(a => a.predicateType === predicateType)
assert.equal(signed.length, 1)
const statement = JSON.parse(Buffer.from(signed[0].bundle.dsseEnvelope.payload, 'base64'))
assert.equal(statement.predicateType, predicateType)
assert.deepEqual(statement.subject, [{ name: `pkg:npm/%40inertia-dotnet/client@${version}`, digest: { sha512: digest.toString('hex') } }])
const { externalParameters, resolvedDependencies } = statement.predicate.buildDefinition
assert.deepEqual(externalParameters.workflow, { ref, repository: `https://github.com/${repo}`, path: '.github/workflows/client-release.yml' })
assert.ok(resolvedDependencies.some(d => d.uri === `git+https://github.com/${repo}@${ref}` && d.digest.gitCommit === commit))
