import { execSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { mkdirSync, readFileSync, writeFileSync, readdirSync } from 'node:fs'
import assert from 'node:assert/strict'

const manifest = JSON.parse(readFileSync('package.json', 'utf8'))
assert.equal(manifest.name, 'com.unityfab.bridge')
assert.equal(manifest.displayName, 'UnityFabBridge')
assert.equal(manifest.license, 'MIT')
assert.match(readFileSync('LICENSE', 'utf8'), /^MIT License\r?\n\r?\nCopyright \(c\) 2026 FabBridge contributors\r?\n/)
if (process.env.GITHUB_REF_TYPE === 'tag') {
  assert.equal(process.env.GITHUB_REF_NAME, 'v' + manifest.version)
}
const allowed = new Set(['package.json'])
function include(dir) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const file = dir + '/' + entry.name
    if (entry.isDirectory()) include(file)
    else {
      assert.match(file, /^(?:(?:Editor|Tests)\/[a-zA-Z0-9._/-]+\.(?:meta|cs|asmdef|uss)|Documentation~\/(?:[\w-]+\.md|Images\/[\w-]+\.png))$/)
      allowed.add(file)
    }
  }
}
for (const dir of ['Editor','Tests','Documentation~']) include(dir)
for (const file of ['Editor.meta','Tests.meta','package.json.meta','LICENSE','CHANGELOG.md','README.md','README.ko.md']) {
  allowed.add(file)
  if (!file.endsWith('.meta')) allowed.add(file + '.meta')
}
const guids = new Set()
for (const file of allowed) {
  if (file.endsWith('.meta')) {
    const guid = /^guid: ([a-f0-9]{32})$/m.exec(readFileSync(file,'utf8'))?.[1]
    assert.ok(guid && !guids.has(guid), file)
    guids.add(guid)
  } else if (!file.startsWith('Documentation~')) {
    assert.ok(allowed.has(file + '.meta'), 'Missing metadata for ' + file)
  }
}
mkdirSync('dist', {recursive:true})
const [pkg] = JSON.parse(execSync('npm pack --ignore-scripts --json --pack-destination dist', {encoding:'utf8'}))
assert.deepEqual(new Set(pkg.files.map(file => file.path)), allowed)
const file = 'dist/' + pkg.filename
const hash = createHash('sha256').update(readFileSync(file)).digest('hex')
writeFileSync(file + '.sha256', hash + '  ' + pkg.filename + '\n')
console.log(file, allowed.size, hash)
