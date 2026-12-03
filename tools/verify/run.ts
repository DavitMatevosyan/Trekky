// Quiet verification runner (TREK-92). Every command's full output goes to a log file; the console gets one line per
// passing step and, for a failure, only the lines needed to fix it. See README.md.
//
//   node tools/verify/run.ts [steps…] [--port 5080] [--keep-going] [--lines 60] [--logs <dir>]
//   node tools/verify/run.ts ci <PR> [--wait] [--timeout 30] [--repo owner/name] [--lines 60] [--logs <dir>]

import { spawn, spawnSync } from 'node:child_process'
import { createWriteStream, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { basename, join, resolve } from 'node:path'
import { parseArgs } from 'node:util'
import { connect } from 'node:net'
import { describeChecks, jobId, parseChecks, parseFailedLog, type Check } from './ciLog.ts'
import { select, type Step } from './steps.ts'
import { classify, summarize } from './summarize.ts'

const root = resolve(import.meta.dirname, '..', '..')
const isWindows = process.platform === 'win32'

const { values, positionals } = parseArgs({
  allowPositionals: true,
  options: {
    port: { type: 'string', default: '5080' },
    'keep-going': { type: 'boolean', default: false },
    lines: { type: 'string', default: '60' },
    logs: { type: 'string' },
    wait: { type: 'boolean', default: false },
    timeout: { type: 'string', default: '30' },
    repo: { type: 'string' },
  },
})

const maxLines = Number(values.lines)
if (!Number.isInteger(maxLines) || maxLines < 5) {
  console.error(`--lines must be a whole number of at least 5, not "${values.lines}"`)
  process.exit(1)
}
const logDir = resolve(values.logs ?? join(tmpdir(), 'trekky-verify', basename(root)))
mkdirSync(logDir, { recursive: true })

// Child processes write plain text: no colours, no .NET banner.
const childEnv = { ...process.env, NO_COLOR: '1', FORCE_COLOR: '0', DOTNET_NOLOGO: '1', DOTNET_CLI_TELEMETRY_OPTOUT: '1' }

function logPath(name: string): string {
  return join(logDir, `${name.replace(/[^\w.-]+/g, '-')}.log`)
}

function seconds(start: number): string {
  return `${Math.round((Date.now() - start) / 1000)}s`
}

function printFailure(title: string, log: string, path: string, kind = classify(title)): void {
  const summary = summarize(kind, log, maxLines, root)
  console.log(`${title}  log: ${path}`)
  for (const line of summary.lines) console.log(`  ${line}`)
  if (summary.omitted > 0) console.log(`  (${summary.omitted} more log lines in the file; read it only if these are not enough)`)
}

/** Runs a shell command with all output in the log file; resolves with its exit code. */
function runLogged(command: string, cwd: string, path: string, env: Record<string, string> = {}): Promise<number> {
  return new Promise((done) => {
    const out = createWriteStream(path)
    const child = spawn(command, { cwd: resolve(root, cwd), shell: true, env: { ...childEnv, ...env } })
    child.stdout.pipe(out, { end: false })
    child.stderr.pipe(out, { end: false })
    child.on('error', (error) => out.write(`\n${error.message}\n`))
    child.on('close', (code) => out.end(() => done(code ?? 1)))
  })
}

const sleep = (ms: number) => new Promise<void>((r) => setTimeout(r, ms))

/** True when anything accepts a TCP connection on host:port. */
function listening(host: string, port: string): Promise<boolean> {
  return new Promise((done) => {
    const socket = connect({ host, port: Number(port), timeout: 1000 })
    const finish = (result: boolean) => {
      socket.destroy()
      done(result)
    }
    socket.once('connect', () => finish(true))
    socket.once('timeout', () => finish(false))
    socket.once('error', () => finish(false))
  })
}

async function health(port: string): Promise<boolean> {
  try {
    const response = await fetch(`http://localhost:${port}/api/v1/health`, { signal: AbortSignal.timeout(2000) })
    const body = (await response.json()) as { status?: string }
    return response.ok && body.status === 'ok'
  } catch {
    return false
  }
}

function killTree(pid: number, signal: 'SIGTERM' | 'SIGKILL'): void {
  if (isWindows) spawnSync('taskkill', ['/pid', String(pid), '/T', '/F'], { stdio: 'ignore' })
  else {
    try {
      process.kill(-pid, signal)
    } catch {
      // already gone
    }
  }
}

// The API the smoke step started, so an interrupted run (Ctrl+C, a stopped background command) still stops it.
let runningApi: number | undefined
for (const signal of ['SIGINT', 'SIGTERM'] as const) {
  process.on(signal, () => {
    if (runningApi !== undefined) killTree(runningApi, 'SIGKILL')
    process.exit(signal === 'SIGINT' ? 130 : 143)
  })
}

/** Starts the API on --port, waits for /api/v1/health to say ok, then stops it and everything it started. */
async function smokeApi(step: Step, path: string, built: boolean): Promise<{ ok: boolean; note?: string }> {
  const port = values.port
  // Any listener counts: another session's API may still be starting, or bound to only one of IPv4 and IPv6.
  if ((await listening('127.0.0.1', port)) || (await listening('::1', port))) {
    writeFileSync(path, `Something already listens on port ${port}.\n`)
    return { ok: false, note: `port ${port} is in use (another session's API?): pass --port with a free one` }
  }
  const out = createWriteStream(path)
  out.on('error', () => {})
  // After backend:build in the same run, start at once: a build would leave the port open to another session longer.
  const child = spawn(`${step.command}${built ? ' --no-build' : ''} --urls http://localhost:${port}`, {
    cwd: resolve(root, step.cwd), shell: true, env: childEnv, detached: !isWindows,
  })
  runningApi = child.pid
  child.stdout.pipe(out, { end: false })
  child.stderr.pipe(out, { end: false })
  let exited = false
  child.once('exit', () => { exited = true })
  const closed = new Promise<void>((r) => child.once('close', () => r()))
  const deadline = Date.now() + 180_000
  let ok = false
  let note: string
  while (!exited && Date.now() < deadline) {
    if (await health(port)) {
      ok = true
      break
    }
    await sleep(1000)
  }
  if (ok) {
    // Ours must still be running: if another process took the port while ours built, ours exits on bind.
    await sleep(1500)
    ok = !exited
    note = ok ? `health ok on :${port}, API stopped` : `another process answered on :${port} and ours exited`
  } else note = exited ? 'the API exited before it was healthy' : 'no healthy answer within 180s'
  if (child.pid !== undefined) {
    if (!exited) killTree(child.pid, 'SIGTERM')
    const stopped = await Promise.race([closed.then(() => true), sleep(10_000).then(() => false)])
    if (!stopped) {
      killTree(child.pid, 'SIGKILL')
      await Promise.race([closed, sleep(5000)])
    }
  }
  runningApi = undefined
  child.stdout.unpipe(out)
  child.stderr.unpipe(out)
  await new Promise<void>((r) => out.end(() => r()))
  return { ok, note }
}

async function runLocal(picks: string[]): Promise<number> {
  const chosen = select(picks)
  let failures = 0
  const passed = new Set<string>()
  for (const [i, step] of chosen.entries()) {
    const path = logPath(step.name)
    const start = Date.now()
    let ok: boolean
    let note: string | undefined
    // --no-build only on binaries this run built: with --keep-going after a failed build, dotnet run builds (and fails).
    if (step.name === 'smoke:api') ({ ok, note } = await smokeApi(step, path, passed.has('backend:build')))
    else ok = (await runLogged(step.command, step.cwd, path, step.env)) === 0
    if (ok) {
      passed.add(step.name)
      console.log(`pass  ${step.name}  ${seconds(start)}${note ? `  (${note})` : ''}`)
      continue
    }
    const log = readFileSync(path, 'utf8')
    printFailure(`FAIL  ${step.name}  ${seconds(start)}${note ? `  (${note})` : ''}`, log, path, classify(step.command))
    failures++
    if (!values['keep-going']) {
      const rest = chosen.slice(i + 1).map((s) => s.name)
      if (rest.length > 0) console.log(`not run: ${rest.join(', ')}`)
      return 1
    }
  }
  return failures > 0 ? 1 : 0
}

function gh(args: string[]): { status: number; stdout: string; stderr: string } {
  const repo = values.repo ? ['--repo', values.repo] : []
  const result = spawnSync('gh', [...args, ...repo], { cwd: root, encoding: 'utf8', maxBuffer: 256 * 1024 * 1024, env: childEnv })
  return { status: result.status ?? 1, stdout: result.stdout ?? '', stderr: result.stderr ?? result.error?.message ?? '' }
}

/** The PR's checks, or the error gh gave. */
function readChecks(pr: string): Check[] | Error {
  const result = gh(['pr', 'checks', pr, '--json', 'name,bucket,link,workflow'])
  return parseChecks(result.stdout, result.stderr) ?? new Error(`gh pr checks ${pr} failed: ${result.stderr.trim() || result.stdout.trim()}`)
}

async function runCi(pr: string | undefined): Promise<number> {
  if (!pr) throw new Error('Usage: node tools/verify/run.ts ci <PR number> [--wait]')
  const deadline = Date.now() + Number(values.timeout) * 60_000
  let read = readChecks(pr)
  // A first read that fails is a wrong PR, repo or login: say so now, not after the timeout.
  if (read instanceof Error) throw read
  // Waits silently (no check table on every poll) and rides out up to 3 failed gh calls in a row.
  let errorsInARow = 0
  const waiting = () => read instanceof Error || read.length === 0 || describeChecks(read).pending.length > 0
  while (values.wait && waiting() && Date.now() < deadline) {
    await sleep(30_000)
    read = readChecks(pr)
    errorsInARow = read instanceof Error ? errorsInARow + 1 : 0
    if (errorsInARow >= 3) break
  }
  if (read instanceof Error) throw read
  const checks = read
  const { failed, pending, lines } = describeChecks(checks)
  for (const line of lines) console.log(line)
  for (const check of failed) {
    const id = jobId(check.link)
    if (!id) {
      console.log(`  ${check.name}: not a GitHub Actions job, see ${check.link}`)
      continue
    }
    const result = gh(['run', 'view', '--job', id, '--log-failed'])
    const path = logPath(`ci-${id}`)
    writeFileSync(path, result.stdout + result.stderr)
    const failedSteps = parseFailedLog(result.stdout)
    if (failedSteps.length === 0) {
      printFailure(`FAIL  ${check.name} (no failed step log: the job may have timed out, been cancelled or lost its runner)`, result.stdout + result.stderr, path, 'tail')
      continue
    }
    for (const failedStep of failedSteps) printFailure(`FAIL  ${failedStep.job} › ${failedStep.step}`, failedStep.log, path)
  }
  if (failed.length > 0) return 1
  return pending.length > 0 || checks.length === 0 ? 2 : 0
}

try {
  process.exitCode = positionals[0] === 'ci' ? await runCi(positionals[1]) : await runLocal(positionals)
} catch (error) {
  console.error(error instanceof Error ? error.message : String(error))
  process.exitCode = 1
}
