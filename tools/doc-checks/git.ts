// Reading the base and head of a pull request from git (TREK-77).

import { spawnSync } from 'node:child_process'
import { parseRawDiff, type Change } from './checks.ts'

function git(args: string[], cwd: string): string {
  const result = spawnSync('git', args, { cwd, encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 })
  if (result.error) throw result.error
  if (result.status !== 0) throw new Error(`git ${args.join(' ')} failed: ${result.stderr.trim()}`)
  return result.stdout
}

/** A commit's full SHA. */
export function resolveRev(rev: string, cwd: string): string {
  return git(['rev-parse', '--verify', `${rev}^{commit}`], cwd).trim()
}

/** Where the pull request's branch left its base: the diff is from here, like GitHub's three-dot compare. */
export function mergeBase(base: string, head: string, cwd: string): string {
  return git(['merge-base', base, head], cwd).trim()
}

export function changes(base: string, head: string, cwd: string): Change[] {
  return parseRawDiff(git(['diff', '--raw', '-M', '-z', '--no-color', '--no-abbrev', base, head], cwd))
}

/** Every file path of a commit's tree. */
export function treeFiles(rev: string, cwd: string): Set<string> {
  return new Set(git(['ls-tree', '-r', '-z', '--name-only', rev], cwd).split('\0').filter((p) => p !== ''))
}

/** A reader of file texts at one commit; undefined for a path the commit does not have. Results are cached. */
export function reader(rev: string, files: ReadonlySet<string>, cwd: string): (path: string) => string | undefined {
  const cache = new Map<string, string>()
  return (path) => {
    if (!files.has(path)) return undefined
    let text = cache.get(path)
    if (text === undefined) {
      text = git(['show', `${rev}:${path}`], cwd)
      cache.set(path, text)
    }
    return text
  }
}
