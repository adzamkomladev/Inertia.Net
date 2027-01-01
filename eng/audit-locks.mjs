// Audit every tracked npm lock, including the benchmark fixtures, without installing packages.
import { execFileSync, spawnSync } from 'node:child_process'
import { dirname } from 'node:path'

const files = execFileSync('git', ['ls-files', '-z', '**/package-lock.json'], { encoding: 'utf8' }).split('\0').filter(Boolean)
console.log(new Date().toISOString(), process.version, 'npm', execFileSync('npm', ['--version'], { encoding: 'utf8' }).trim())
let status = 0
for (const file of files) {
  const result = spawnSync('npm', ['audit', '--package-lock-only', '--ignore-scripts', '--audit-level=high', '--json'],
    { cwd: dirname(file), encoding: 'utf8' })
  let report
  try { report = JSON.parse(result.stdout) } catch { /* An incomplete audit is reported separately. */ }
  const counts = report?.metadata?.vulnerabilities
  if (!counts || result.error || result.signal || (result.status && !counts.high && !counts.critical)) {
    console.error(file, 'audit unavailable, check registry and lockfile')
    status = 2
    continue
  }
  console.log(file, counts)
  for (const [name, finding] of Object.entries(report.vulnerabilities)) {
    if (finding.severity === 'high' || finding.severity === 'critical') console.error(file, finding.severity, name)
  }
  if (counts.high || counts.critical) status = Math.max(status, 1)
}
process.exitCode = files.length ? status : 2
