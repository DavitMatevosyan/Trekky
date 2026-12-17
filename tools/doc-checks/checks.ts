// The checks a docs pull request must pass (TREK-77, ADR-0038), as pure functions over file lists and texts so they
// can be tested without git. check.ts feeds them from git and prints the results.

import MarkdownIt from 'markdown-it'

/** One problem, tied to a file and, when known, a line (1-based). */
export interface Finding {
  file: string
  line?: number
  message: string
}

/** One entry of `git diff --raw -M`: A, M, D, T, R (old → new) or C (copy). */
export interface Change {
  status: string
  path: string
  /** The old path of a rename or copy. */
  from?: string
  /** The file's git mode after the change (`100644`, `120000` for a symlink, `160000` for a submodule, …). */
  mode?: string
}

/** Parses `git diff --raw -M -z` output: `:<old mode> <new mode> <old sha> <new sha> <status>` NUL `<path(s)>`. */
export function parseRawDiff(output: string): Change[] {
  const parts = output.split('\0').filter((p) => p !== '')
  const changes: Change[] = []
  for (let i = 0; i < parts.length; ) {
    const fields = parts[i++].replace(/^:/, '').split(' ')
    const mode = fields[1]
    const status = (fields[4] ?? '').charAt(0)
    if (status === 'R' || status === 'C') {
      const from = parts[i++]
      changes.push({ status, path: parts[i++], from, mode })
    } else {
      changes.push({ status, path: parts[i++], mode })
    }
  }
  return changes
}

/** Modes of ordinary files. A symlink could point a reader (the AI review's Read tool) outside the docs. */
const regularModes = new Set(['100644', '100755'])

/** Git configuration a pull request's checkout obeys: `.gitattributes` can hide a diff (`-diff`), `.gitmodules` adds code. */
const gitConfigNames = new Set(['.gitattributes', '.gitmodules'])

/** The docs folder as a prefix: `docs` → `docs/`. */
export function folderPrefix(docsFolder: string): string {
  return docsFolder.replace(/\\/g, '/').replace(/^\.?\/+/, '').replace(/\/+$/, '') + '/'
}

/**
 * Names Claude Code and other agents load as instructions or configuration wherever they are, so a docs pull request
 * must not add or change them, even inside the docs folder: the AI review and every later session would obey them.
 */
const agentConfigNames = new Set(['claude.md', 'claude.local.md', 'agents.md', '.claude', '.mcp.json', '.claude.json'])

/** True when a path or one of its folders has a name agents load as configuration. */
export function isAgentConfigPath(path: string): boolean {
  return path.split('/').some((segment) => agentConfigNames.has(segment.toLowerCase()))
}

/** True when a path or one of its folders is `.gitattributes` or `.gitmodules`. */
export function isGitConfigPath(path: string): boolean {
  return path.split('/').some((segment) => gitConfigNames.has(segment.toLowerCase()))
}

/**
 * Every path a pull request touches (both sides of a rename) must be inside the docs folder and must not be agent or
 * git configuration; every file it adds or changes must be an ordinary file, not a symlink or a submodule.
 */
export function checkPaths(changes: Change[], docsFolder: string): Finding[] {
  const prefix = folderPrefix(docsFolder)
  const waits = "This pull request waits for Davit's approval."
  const findings: Finding[] = []
  for (const change of changes) {
    for (const path of [change.from, change.path]) {
      if (path === undefined) continue
      if (!path.startsWith(prefix)) {
        findings.push({ file: path, message: `Only files under ${prefix} may change in a docs pull request.` })
      } else if (isAgentConfigPath(path)) {
        findings.push({
          file: path,
          message: `${path} is agent configuration (CLAUDE.md, AGENTS.md, .claude, .mcp.json): Claude would load it as instructions. ${waits}`,
        })
      } else if (isGitConfigPath(path)) {
        findings.push({
          file: path,
          message: `${path} is git configuration (.gitattributes, .gitmodules): it changes how the checkout and its diff look to the review. ${waits}`,
        })
      }
    }
    if (change.status !== 'D' && change.mode !== undefined && !regularModes.has(change.mode)) {
      const kind = change.mode === '120000' ? 'a symlink' : change.mode === '160000' ? 'a submodule' : `mode ${change.mode}`
      findings.push({ file: change.path, message: `${change.path} is ${kind}: docs pull requests may only add or change ordinary files. ${waits}` })
    }
  }
  return findings
}

/** Markdown files the pull request adds or changes (after renames), for markdownlint and Mermaid. */
export function changedMarkdown(changes: Change[], docsFolder: string): string[] {
  const prefix = folderPrefix(docsFolder)
  return changes
    .filter((c) => c.status !== 'D' && c.path.startsWith(prefix) && c.path.toLowerCase().endsWith('.md'))
    .map((c) => c.path)
}

const statusLine = /^- \*\*Status:\*\*\s*(.*)$/

/** The ADR's status text, from its `- **Status:** …` line, or undefined. */
export function adrStatus(text: string): { line: number; status: string } | undefined {
  const lines = splitLines(text)
  for (let i = 0; i < lines.length; i++) {
    const match = statusLine.exec(lines[i])
    if (match) return { line: i + 1, status: match[1].trim() }
  }
  return undefined
}

/**
 * Only Proposed ADRs are open. Agreed, superseded, deferred, rejected and any other status are locked: ADRs are never
 * edited after Agreed (CLAUDE.md), and anything that is not plainly a proposal is Davit's to change. Plainly means
 * "Proposed", at most with a date: "Proposed. Agreed by Davit" reads as agreed, so it is locked too.
 */
export function isLockedStatus(status: string): boolean {
  return !/^proposed\.?(?:\s*\(\d{4}-\d{2}-\d{2}\))?\.?$/i.test(status.trim())
}

/** An ADR's status, or a locked stand-in when it has no Status line. */
function statusOf(text: string): { line: number; status: string } {
  return adrStatus(text) ?? { line: 1, status: 'no Status line' }
}

const adrFile = /^(\d{4})-.+\.md$/i

/** True for `<docs>/adr/NNNN-*.md`, the template (0000) aside. */
export function isAdrPath(path: string, docsFolder: string): boolean {
  const prefix = folderPrefix(docsFolder) + 'adr/'
  if (!path.startsWith(prefix)) return false
  const match = adrFile.exec(path.slice(prefix.length))
  return match !== null && match[1] !== '0000'
}

/** Reads a file's text at the base or head commit; undefined when it is not there. */
export type ReadFile = (path: string) => string | undefined

/** A reader that answers from the first reader that has the file: the base branch's tip, then the merge base. */
export function firstOf(...readers: ReadFile[]): ReadFile {
  return (path) => {
    for (const read of readers) {
      const text = read(path)
      if (text !== undefined) return text
    }
    return undefined
  }
}

/**
 * Locked ADRs wait for Davit: a change to an ADR that is not Proposed, or one that leaves an ADR with any status but
 * Proposed, fails this check, so the pull request needs his approval (ADR-0038). Editing Proposed ADRs is free.
 */
export function checkLockedAdrs(changes: Change[], docsFolder: string, readBase: ReadFile, readHead: ReadFile): Finding[] {
  const findings: Finding[] = []
  const waits = "This pull request waits for Davit's approval."
  for (const change of changes) {
    // The path the ADR had in the base commit; none for an added or copied file.
    const basePath = change.status === 'A' || change.status === 'C' ? undefined : change.status === 'R' ? change.from! : change.path
    const baseText = basePath === undefined || !isAdrPath(basePath, docsFolder) ? undefined : readBase(basePath)
    const before = baseText === undefined ? undefined : statusOf(baseText)
    if (basePath !== undefined && before !== undefined && isLockedStatus(before.status)) {
      const locked = `${basePath} is locked (Status: ${shortStatus(before.status)}; only Proposed ADRs are open).`
      if (change.status === 'D') {
        findings.push({ file: basePath, message: `${locked} Agreed ADRs are never deleted: supersede it with a new ADR instead. ${waits}` })
      } else if (change.status === 'R') {
        findings.push({ file: change.path, message: `${locked} Agreed ADRs are never renamed or moved. ${waits}` })
      } else {
        const changed = changedLines(baseText!, readHead(change.path) ?? '')
        findings.push({
          file: change.path,
          line: changed[0],
          message: `${locked} Agreed ADRs are never edited: write a new ADR that supersedes it. Even marking it superseded is Davit's call. ${waits}`,
        })
      }
      continue
    }
    if (change.status === 'D' || !isAdrPath(change.path, docsFolder)) continue
    const after = statusOf(readHead(change.path) ?? '')
    if (isLockedStatus(after.status)) {
      findings.push({
        file: change.path,
        line: after.line,
        message: `${change.path} would have the Status "${shortStatus(after.status)}": only Proposed ADRs change without Davit, and agreeing or superseding a decision is his call. ${waits}`,
      })
    }
  }
  return findings
}

function shortStatus(status: string): string {
  return status.split(/[.(]/)[0].trim()
}

function splitLines(text: string): string[] {
  return text.replace(/^﻿/, '').split(/\r?\n/)
}

/** 1-based line numbers of `before` that differ in `after`; a different line count marks the first difference on. */
export function changedLines(before: string, after: string): number[] {
  const a = splitLines(before)
  const b = splitLines(after)
  // Ignore a trailing newline difference.
  while (a.length > 0 && a[a.length - 1] === '') a.pop()
  while (b.length > 0 && b[b.length - 1] === '') b.pop()
  const lines: number[] = []
  for (let i = 0; i < Math.max(a.length, b.length); i++) {
    if (a[i] !== b[i]) lines.push(i + 1)
  }
  return lines
}

// ---------------------------------------------------------------------------------------------------------------------
// Links

/** A link or image target found in a Markdown file. */
export interface Link {
  line: number
  target: string
}

const md = new MarkdownIt({ html: true, linkify: false })
type Token = ReturnType<typeof md.parse>[number]

/** The links, images and HTML `href`/`src` targets of a Markdown text, with code blocks and code spans left out. */
export function extractLinks(text: string): Link[] {
  const links: Link[] = []
  const tokens = md.parse(text, {})
  // Block tokens carry their first line; inside a paragraph, each soft or hard break moves to the next line.
  const visit = (list: Token[], line: number) => {
    let inline = line
    for (const token of list) {
      if (token.type === 'softbreak' || token.type === 'hardbreak') inline++
      // Table cells' inline tokens have no map: they take the line of the row before them.
      if (token.map) inline = token.map[0] + 1
      const at = inline
      if (token.type === 'link_open') {
        const href = token.attrGet('href')
        if (href !== null) links.push({ line: at, target: String(href) })
      } else if (token.type === 'image') {
        const src = token.attrGet('src')
        if (src !== null) links.push({ line: at, target: String(src) })
      } else if (token.type === 'html_inline' || token.type === 'html_block') {
        for (const match of token.content.matchAll(/\b(?:href|src)\s*=\s*(?:"([^"]*)"|'([^']*)')/gi)) {
          links.push({ line: at, target: match[1] ?? match[2] })
        }
      }
      if (token.children) visit(token.children, at)
    }
  }
  visit(tokens, 1)
  return links
}

/** GitHub's heading anchors for a Markdown text (github-slugger rules), plus explicit `id`/`name` anchors in HTML. */
export function extractAnchors(text: string): Set<string> {
  const anchors = new Set<string>()
  const counts = new Map<string, number>()
  const tokens = md.parse(text, {})
  for (let i = 0; i < tokens.length; i++) {
    const token = tokens[i]
    if (token.type === 'heading_open') {
      const inline = tokens[i + 1]
      const heading = (inline.children ?? [])
        .filter((c) => c.type === 'text' || c.type === 'code_inline')
        .map((c) => c.content)
        .join('')
      const base = slug(heading)
      const seen = counts.get(base) ?? 0
      counts.set(base, seen + 1)
      anchors.add(seen === 0 ? base : `${base}-${seen}`)
    }
    if (token.type === 'html_inline' || token.type === 'html_block' || token.type === 'inline') {
      const html = token.type === 'inline' ? (token.children ?? []).filter((c) => c.type === 'html_inline').map((c) => c.content).join(' ') : token.content
      for (const match of html.matchAll(/\b(?:id|name)\s*=\s*(?:"([^"]*)"|'([^']*)')/gi)) {
        anchors.add((match[1] ?? match[2]).toLowerCase())
      }
    }
  }
  return anchors
}

/** github-slugger: lower case, drop punctuation except `-` and `_`, spaces become `-`. */
export function slug(heading: string): string {
  return heading
    .trim()
    .toLowerCase()
    .replace(/[^\p{L}\p{M}\p{N}\p{Pc}\- ]/gu, '')
    .replace(/ /g, '-')
}

/** A link that does not lead anywhere: the file, its line and target, and why. */
export interface BrokenLink extends Finding {
  target: string
}

/** True for targets with a scheme (https:, mailto:) or protocol-relative ones: only relative links are checked. */
function isExternal(target: string): boolean {
  return /^[a-z][a-z0-9+.-]*:/i.test(target) || target.startsWith('//')
}

/** Resolves a relative link from a file to a repository path (posix, no leading slash); `/x` is from the root. */
export function resolveLink(fromFile: string, path: string): string | undefined {
  const parts = path.startsWith('/') ? [] : fromFile.split('/').slice(0, -1)
  for (const segment of path.split('/')) {
    if (segment === '' || segment === '.') continue
    if (segment === '..') {
      if (parts.length === 0) return undefined
      parts.pop()
    } else {
      parts.push(segment)
    }
  }
  return parts.join('/')
}

/**
 * The broken relative links of the given Markdown files: a target that is not a file or folder of the tree, or a
 * `#fragment` that is not a heading of the Markdown file it points at.
 */
export function findBrokenLinks(markdownFiles: string[], files: ReadonlySet<string>, read: ReadFile): BrokenLink[] {
  const folders = new Set<string>()
  for (const file of files) {
    const parts = file.split('/')
    for (let i = 1; i < parts.length; i++) folders.add(parts.slice(0, i).join('/'))
  }
  const anchorCache = new Map<string, Set<string>>()
  const anchorsOf = (path: string) => {
    let anchors = anchorCache.get(path)
    if (anchors === undefined) {
      anchors = extractAnchors(read(path) ?? '')
      anchorCache.set(path, anchors)
    }
    return anchors
  }
  const broken: BrokenLink[] = []
  for (const file of markdownFiles) {
    const text = read(file)
    if (text === undefined) continue
    for (const link of extractLinks(text)) {
      const target = link.target.trim()
      if (target === '' || isExternal(target)) continue
      const hash = target.indexOf('#')
      const pathPart = (hash === -1 ? target : target.slice(0, hash)).split('?')[0]
      const fragment = hash === -1 ? '' : target.slice(hash + 1)
      let path: string | undefined
      try {
        path = pathPart === '' ? file : resolveLink(file, decodeURIComponent(pathPart))
      } catch {
        path = undefined
      }
      const report = (message: string) => broken.push({ file, line: link.line, target, message })
      if (path === undefined) {
        report(`Link "${target}" points outside the repository.`)
      } else if (path !== '' && !files.has(path) && !folders.has(path.replace(/\/$/, ''))) {
        report(`Link "${target}" points at ${path}, which does not exist.`)
      } else if (fragment !== '' && files.has(path) && path.toLowerCase().endsWith('.md')) {
        let anchor = fragment
        try {
          anchor = decodeURIComponent(fragment)
        } catch {
          // keep it as written
        }
        if (!anchorsOf(path).has(anchor.toLowerCase())) {
          report(`Link "${target}": ${path} has no heading with the anchor #${anchor}.`)
        }
      }
    }
  }
  return broken
}

/**
 * The links broken in the head but not in the base: a pull request answers only for the links it breaks. Links are
 * matched by file and target and counted, so a second copy of an already broken link is new.
 */
export function newlyBroken(base: BrokenLink[], head: BrokenLink[]): BrokenLink[] {
  const key = (b: BrokenLink) => `${b.file}\0${b.target}`
  const before = new Map<string, number>()
  for (const b of base) before.set(key(b), (before.get(key(b)) ?? 0) + 1)
  return head.filter((b) => {
    const left = before.get(key(b)) ?? 0
    if (left === 0) return true
    before.set(key(b), left - 1)
    return false
  })
}

// ---------------------------------------------------------------------------------------------------------------------
// Mermaid

/** The ```mermaid fenced blocks of a Markdown text, with the line of their opening fence. */
export function mermaidBlocks(text: string): { line: number; definition: string }[] {
  return md
    .parse(text, {})
    .filter((t) => t.type === 'fence' && t.info.trim().split(/\s+/)[0].toLowerCase() === 'mermaid')
    .map((t) => ({ line: (t.map?.[0] ?? 0) + 1, definition: t.content }))
}

// ---------------------------------------------------------------------------------------------------------------------
// AI review

export type Verdict = 'approve' | 'request_changes'

/** What the AI review returns (its JSON schema is in .github/workflows/docs-pr.yml). */
export interface ReviewResult {
  verdict: Verdict
  summary: string
  findings: { file: string; line?: number; kind: string; problem: string }[]
}

const kinds: Record<string, string> = {
  deletion: 'Accidental deletion',
  structure: 'Broken structure',
  contradiction: 'Contradicts another doc or ADR',
  undescribed: 'Not described in the summary',
  other: 'Other',
}

/** Anthropic and GitHub token prefixes (sk-ant-, ghp_, gho_, ghs_, ghu_, ghr_, github_pat_). */
const credentialLike = /sk-ant-|\bgh[opsur]_[A-Za-z0-9]|github_pat_/i

/**
 * Parses the AI review's structured output; undefined when it is missing, not in the expected shape, or holds text that
 * looks like a credential.
 */
export function parseReview(json: string | undefined): ReviewResult | undefined {
  if (json === undefined || json.trim() === '') return undefined
  let value: unknown
  try {
    value = JSON.parse(json)
  } catch {
    return undefined
  }
  if (typeof value !== 'object' || value === null) return undefined
  const v = value as Record<string, unknown>
  if (v.verdict !== 'approve' && v.verdict !== 'request_changes') return undefined
  if (typeof v.summary !== 'string' || !Array.isArray(v.findings)) return undefined
  const findings: ReviewResult['findings'] = []
  for (const f of v.findings as unknown[]) {
    if (typeof f !== 'object' || f === null) return undefined
    const item = f as Record<string, unknown>
    if (typeof item.file !== 'string' || typeof item.problem !== 'string') return undefined
    findings.push({
      file: item.file,
      line: typeof item.line === 'number' && Number.isInteger(item.line) && item.line > 0 ? item.line : undefined,
      kind: typeof item.kind === 'string' && item.kind in kinds ? item.kind : 'other',
      problem: item.problem,
    })
  }
  // Text that looks like a credential is never posted: the pull request waits for a person instead.
  const texts = [v.summary, ...findings.flatMap((f) => [f.file, f.problem])]
  if (texts.some((t) => credentialLike.test(t))) return undefined
  // A review with findings never approves: a finding is a reason to wait for a person.
  const verdict: Verdict = findings.length > 0 ? 'request_changes' : v.verdict
  return { verdict, summary: v.summary, findings }
}

/** The body of the review the workflow posts on the pull request. */
export function reviewBody(review: ReviewResult): string {
  const lines = [
    review.verdict === 'approve'
      ? '**AI review: approved.** The docs checks passed and the change matches its summary; it merges once the required checks are green.'
      : '**AI review: changes requested.** This pull request waits for Davit: fix the points below in Trekky and submit again, or approve it on GitHub to merge it anyway.',
    '',
    oneLine(review.summary),
  ]
  if (review.findings.length > 0) {
    lines.push('')
    for (const f of review.findings) {
      const where = f.line === undefined ? f.file : `${f.file}:${f.line}`
      lines.push(`- **${kinds[f.kind]}** in \`${where.replace(/`/g, '')}\`: ${oneLine(f.problem)}`)
    }
  }
  lines.push('', '<sub>Docs AI review (TREK-77, ADR-0038). It reads the diff and the summary only; it cannot change the pull request.</sub>')
  return lines.join('\n')
}

/** Model text on one line, without HTML, live links or images, or mentions that would notify someone. */
export function oneLine(text: string): string {
  return text
    .replace(/\s+/g, ' ')
    // [text](url) and ![alt](url) keep only their text: the bot's review must not carry links or images.
    .replace(/!?\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/\[([^\]]*)\]\[[^\]]*\]/g, '$1')
    .replace(/</g, '&lt;')
    .replace(/@(\w)/g, '@​$1')
    .trim()
}
