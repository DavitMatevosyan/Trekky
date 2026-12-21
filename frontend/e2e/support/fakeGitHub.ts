import { createHash } from 'node:crypto'
import { createServer, type IncomingMessage, type Server, type ServerResponse } from 'node:http'

/**
 * A stand-in for github.com and api.github.com in end-to-end tests (TREK-75), on the port the API is configured with
 * (playwright.config.ts). It answers only what Trekky asks: the app install page and code exchange, the installation
 * and repository checks of TREK-74, the commits, trees, blobs and contents the docs viewer reads, and the branches,
 * commits and pull requests the editor writes (TREK-76). Every installation
 * reaches one repository, `acme/handbook`, with the files below on branch `dev`.
 */

/** A setting playwright.config.ts put in the environment for the API it starts and for these tests. */
function setting(name: string): string {
  const value = process.env[name]
  if (!value) throw new Error(`${name} is not set: run the tests through playwright.config.ts.`)
  return value
}

export const FAKE_GITHUB_PORT = Number(setting('E2E_FAKE_GITHUB_PORT'))
export const FAKE_GITHUB_CLIENT_ID = setting('E2E_FAKE_GITHUB_CLIENT_ID')
export const FAKE_GITHUB_CLIENT_SECRET = setting('E2E_FAKE_GITHUB_CLIENT_SECRET')
export const FAKE_GITHUB_SLUG = setting('E2E_FAKE_GITHUB_SLUG')
export const REPOSITORY = 'acme/handbook'

/** A 1×1 PNG. */
const PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==',
  'base64',
)

export const FILES: Record<string, Buffer> = {
  'README.md': Buffer.from('# Repository readme\n\nOutside the docs folder.\n'),
  'docs/README.md': Buffer.from(
    [
      '# Handbook',
      '',
      'Start with [setting up](guide/setup.md#install).',
      '',
      '| Service | Port |',
      '| --- | --- |',
      '| API | 5080 |',
      '',
      '- [x] Read the handbook',
      '',
      '```mermaid',
      'graph LR; Reader-->Docs',
      '```',
      '',
      '![Flow chart](images/flow.png)',
      '',
    ].join('\n'),
  ),
  'docs/guide/setup.md': Buffer.from('# Setting up\n\n## Install\n\nRun Docker Compose to start Postgres and Mailpit.\n'),
  'docs/images/flow.png': PNG,
}

const COMMIT_SHA = 'c0ffee0000000000000000000000000000000001'
const sha1 = (text: string | Buffer) => createHash('sha1').update(text).digest('hex')
const blobSha = (bytes: Buffer) => sha1(Buffer.concat([Buffer.from(`blob ${bytes.length}\0`), bytes]))

/** The tree SHA of a folder ('' for the root), and the folder each SHA stands for. */
function treeSha(folder: string): string {
  return sha1(`tree ${folder}\n${Object.keys(FILES).filter((p) => p.startsWith(folder ? `${folder}/` : '')).join('\n')}`)
}
const FOLDERS = new Set(['', ...Object.keys(FILES).flatMap((path) => path.split('/').slice(0, -1).map((_, i, s) => s.slice(0, i + 1).join('/')))])
const TREES = new Map([...FOLDERS].map((folder) => [treeSha(folder), folder]))
const BLOBS = new Map(Object.values(FILES).map((bytes) => [blobSha(bytes), bytes]))

const repository = {
  id: 4242,
  full_name: REPOSITORY,
  default_branch: 'dev',
  private: true,
  html_url: `https://github.com/${REPOSITORY}`,
}

const commit = {
  sha: COMMIT_SHA,
  commit: { message: 'Write the handbook', author: { name: 'Ada Lovelace', date: '2026-11-20T10:00:00Z' }, tree: { sha: treeSha('') } },
}

function json(response: ServerResponse, body: unknown, status = 200) {
  response.writeHead(status, { 'Content-Type': 'application/json' })
  response.end(JSON.stringify(body))
}

function notFound(response: ServerResponse) {
  json(response, { message: 'Not Found' }, 404)
}

function bearer(request: IncomingMessage): string {
  return /^Bearer (.+)$/.exec(request.headers.authorization ?? '')?.[1] ?? ''
}

/** The installation id behind a token this fake issued (`inst-<id>`, `user-<id>`). */
function idFrom(token: string, prefix: string): number | null {
  return token.startsWith(prefix) ? Number(token.slice(prefix.length)) : null
}

function contents(request: IncomingMessage, response: ServerResponse, path: string, ref: string | null) {
  if (ref !== 'dev' && ref !== COMMIT_SHA) return notFound(response)
  const file = FILES[path]
  if (file) {
    if ((request.headers.accept ?? '').includes('raw')) {
      response.writeHead(200, { 'Content-Type': 'application/vnd.github.raw' })
      return response.end(file)
    }
    return json(response, { type: 'file', name: path.split('/').at(-1), path, sha: blobSha(file) })
  }
  if (!FOLDERS.has(path)) return notFound(response)
  const prefix = path ? `${path}/` : ''
  const children = [...new Set(Object.keys(FILES).filter((p) => p.startsWith(prefix)).map((p) => p.slice(prefix.length).split('/')[0] ?? ''))]
  json(
    response,
    children.map((name) => {
      const childPath = prefix + name
      const child = FILES[childPath]
      return child
        ? { type: 'file', name, path: childPath, sha: blobSha(child) }
        : { type: 'dir', name, path: childPath, sha: treeSha(childPath) }
    }),
  )
}

/**
 * What the API wrote (TREK-76): the branches it made (files changed on each; a file a move removed is `deleted`), and
 * the pull requests it opened.
 */
export const writes = {
  branches: new Map<string, Map<string, { content: Buffer; message: string; deleted?: boolean }>>(),
  pulls: [] as { number: number; title: string; body: string; head: string; base: string }[],
}

/** Trees and commits the API made with the Git data API (TREK-131: a move), by SHA. */
const created = {
  trees: new Map<string, { path: string; sha: string | null }[]>(),
  commits: new Map<string, { message: string; tree: { path: string; sha: string | null }[] }>(),
}

async function readJson(request: IncomingMessage): Promise<Record<string, unknown>> {
  let body = ''
  for await (const chunk of request) body += String(chunk)
  return JSON.parse(body || '{}') as Record<string, unknown>
}

/** Branch creation, file commits and pull requests, with GitHub's checks on the file's SHA; `null` for anything else. */
async function handleWrite(request: IncomingMessage, response: ServerResponse, rest: string): Promise<boolean> {
  let match: RegExpExecArray | null
  if (request.method === 'POST' && rest === '/git/refs') {
    const { ref, sha } = (await readJson(request)) as { ref?: string; sha?: string }
    const branch = ref?.replace(/^refs\/heads\//, '') ?? ''
    const made = created.commits.get(sha ?? '')
    if ((sha !== COMMIT_SHA && !made) || !ref?.startsWith('refs/heads/') || writes.branches.has(branch)) {
      json(response, { message: 'Reference already exists' }, 422)
    } else {
      const changed = new Map<string, { content: Buffer; message: string; deleted?: boolean }>()
      for (const entry of made?.tree ?? []) {
        changed.set(entry.path, entry.sha === null
          ? { content: Buffer.alloc(0), message: made?.message ?? '', deleted: true }
          : { content: BLOBS.get(entry.sha) ?? Buffer.alloc(0), message: made?.message ?? '' })
      }
      writes.branches.set(branch, changed)
      json(response, { ref, object: { sha } }, 201)
    }
    return true
  }
  if (request.method === 'POST' && rest === '/git/trees') {
    const body = (await readJson(request)) as { base_tree?: string; tree?: { path: string; sha: string | null }[] }
    if (body.base_tree !== treeSha('') || (body.tree ?? []).some((entry) => entry.sha !== null && !BLOBS.has(entry.sha))) {
      json(response, { message: 'Invalid tree info' }, 422)
      return true
    }
    const sha = sha1(`created tree ${JSON.stringify(body.tree)}`)
    created.trees.set(sha, body.tree ?? [])
    json(response, { sha }, 201)
    return true
  }
  if (request.method === 'POST' && rest === '/git/commits') {
    const body = (await readJson(request)) as { message?: string; tree?: string; parents?: string[] }
    const tree = created.trees.get(body.tree ?? '')
    if (!tree || body.parents?.length !== 1 || body.parents[0] !== COMMIT_SHA) {
      json(response, { message: 'Invalid request' }, 422)
      return true
    }
    const sha = sha1(`created commit ${body.tree} ${body.message}`)
    created.commits.set(sha, { message: body.message ?? '', tree })
    json(response, { sha }, 201)
    return true
  }
  if (request.method === 'PUT' && (match = /^\/contents\/(.+)$/.exec(rest))) {
    const path = match[1] ?? ''
    const body = (await readJson(request)) as { message?: string; content?: string; branch?: string; sha?: string }
    const changed = writes.branches.get(body.branch ?? '')
    if (!changed) {
      notFound(response)
      return true
    }
    const current = changed.get(path)?.content ?? FILES[path]
    const currentSha = current ? blobSha(current) : undefined
    if (currentSha !== body.sha) {
      json(response, { message: `${path} does not match ${body.sha ?? 'nothing'}` }, current && !body.sha ? 422 : 409)
      return true
    }
    const content = Buffer.from(body.content ?? '', 'base64')
    changed.set(path, { content, message: body.message ?? '' })
    json(response, { content: { sha: blobSha(content) }, commit: { sha: sha1(`commit ${path} ${body.message}`) } }, current ? 200 : 201)
    return true
  }
  if (request.method === 'POST' && rest === '/pulls') {
    const body = (await readJson(request)) as { title?: string; body?: string; head?: string; base?: string }
    const pull = { number: writes.pulls.length + 1, title: body.title ?? '', body: body.body ?? '', head: body.head ?? '', base: body.base ?? '' }
    writes.pulls.push(pull)
    json(response, { number: pull.number, html_url: `https://github.com/${REPOSITORY}/pull/${pull.number}` }, 201)
    return true
  }
  if (request.method === 'GET' && (match = /^\/pulls\/(\d+)$/.exec(rest))) {
    const pull = writes.pulls.find((p) => p.number === Number(match?.[1]))
    if (pull) json(response, { number: pull.number, state: 'open', merged: false, merged_at: null, head: { sha: sha1(pull.head) } })
    else notFound(response)
    return true
  }
  if (request.method === 'GET' && /^\/pulls\/\d+\/reviews$/.test(rest)) {
    json(response, [])
    return true
  }
  if (request.method === 'GET' && /^\/commits\/[0-9a-f]+\/check-runs$/.test(rest)) {
    // Every pull request's checks are still running here.
    json(response, { total_count: 1, check_runs: [{ status: 'in_progress', conclusion: null }] })
    return true
  }
  return false
}

async function handle(request: IncomingMessage, response: ServerResponse, webOrigin: string) {
  const url = new URL(request.url ?? '/', 'http://fake')
  const path = decodeURIComponent(url.pathname)
  const route = `${request.method} ${path}`
  let match: RegExpExecArray | null

  // github.com: the install page sends the browser straight back, as after installing on one repository.
  if (route === `GET /apps/${FAKE_GITHUB_SLUG}/installations/new`) {
    const installationId = 100_000 + Math.floor(Math.random() * 800_000_000)
    const back = new URL('/settings/github/callback', webOrigin)
    back.searchParams.set('code', `code-${installationId}`)
    back.searchParams.set('installation_id', String(installationId))
    back.searchParams.set('setup_action', 'install')
    const state = url.searchParams.get('state')
    if (state) back.searchParams.set('state', state)
    response.writeHead(302, { Location: back.toString() })
    return response.end()
  }
  if (route === 'POST /login/oauth/access_token') {
    let body = ''
    for await (const chunk of request) body += String(chunk)
    const form = new URLSearchParams(body)
    const id = idFrom(form.get('code') ?? '', 'code-')
    if (form.get('client_id') !== FAKE_GITHUB_CLIENT_ID || form.get('client_secret') !== FAKE_GITHUB_CLIENT_SECRET || !id) {
      return json(response, { error: 'bad_verification_code' })
    }
    return json(response, { access_token: `user-${id}`, token_type: 'bearer' })
  }
  if (request.method === 'DELETE' && path === `/applications/${FAKE_GITHUB_CLIENT_ID}/token`) {
    response.writeHead(204)
    return response.end()
  }

  // As the user who installed the app.
  const userId = idFrom(bearer(request), 'user-')
  if (route === 'GET /user/installations' && userId) {
    return json(response, { total_count: 1, installations: [{ id: userId, account: { login: 'acme', type: 'Organization' } }] })
  }
  if ((match = /^GET \/user\/installations\/(\d+)\/repositories$/.exec(route)) && userId === Number(match[1])) {
    return json(response, { total_count: 1, repositories: [{ ...repository, permissions: { admin: true } }] })
  }

  // As the app (any JWT: the API's signing is tested against the .NET fake).
  if ((match = /^GET \/app\/installations\/(\d+)$/.exec(route))) {
    return json(response, { id: Number(match[1]), account: { login: 'acme', type: 'Organization' } })
  }
  if ((match = /^POST \/app\/installations\/(\d+)\/access_tokens$/.exec(route))) {
    return json(response, { token: `inst-${match[1]}`, expires_at: new Date(Date.now() + 3600_000).toISOString() }, 201)
  }

  // As an installation.
  if (!idFrom(bearer(request), 'inst-')) return json(response, { message: 'Bad credentials' }, 401)
  if (route === 'GET /installation/repositories') return json(response, { total_count: 1, repositories: [repository] })

  const prefix = `/repos/${REPOSITORY}`
  if (!path.startsWith(prefix)) return notFound(response)
  const rest = path.slice(prefix.length)
  if (await handleWrite(request, response, rest)) return
  if (request.method !== 'GET') return notFound(response)
  if (rest === '/branches/dev') return json(response, { name: 'dev', commit })
  if (rest === '/commits') return json(response, url.searchParams.get('sha') === 'dev' ? [commit] : [])
  if (rest === '/contents') return contents(request, response, '', url.searchParams.get('ref'))
  if (rest.startsWith('/contents/')) return contents(request, response, rest.slice('/contents/'.length).replace(/\/$/, ''), url.searchParams.get('ref'))
  if ((match = /^\/git\/trees\/([0-9a-f]+)$/.exec(rest))) {
    const folder = TREES.get(match[1] ?? '')
    if (folder === undefined) return notFound(response)
    const prefixed = folder ? `${folder}/` : ''
    const entries = Object.entries(FILES)
      .filter(([p]) => p.startsWith(prefixed))
      .map(([p, bytes]) => ({ path: p.slice(prefixed.length), type: 'blob', sha: blobSha(bytes), size: bytes.length }))
    return json(response, { sha: match[1], tree: entries, truncated: false })
  }
  if ((match = /^\/git\/blobs\/([0-9a-f]+)$/.exec(rest))) {
    const bytes = BLOBS.get(match[1] ?? '')
    if (!bytes) return notFound(response)
    response.writeHead(200, { 'Content-Type': 'application/vnd.github.raw' })
    return response.end(bytes)
  }
  notFound(response)
}

/** Starts the fake on FAKE_GITHUB_PORT; the install page redirects back to `webOrigin`. */
export async function startFakeGitHub(webOrigin: string): Promise<Server> {
  const server = createServer((request, response) => {
    handle(request, response, webOrigin).catch(() => {
      response.writeHead(500)
      response.end()
    })
  })
  await new Promise<void>((resolve, reject) => {
    server.once('error', reject)
    server.listen(FAKE_GITHUB_PORT, '127.0.0.1', resolve)
  })
  return server
}
