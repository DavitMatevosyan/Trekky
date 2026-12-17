// The local verification steps (TREK-92): the same commands as CI (.github/workflows/ci.yml), run quietly.

export interface Step {
  /** `<group>:<name>`, the name used to pick steps on the command line. */
  name: string
  group: string
  /** Folder relative to the repo root. */
  cwd: string
  command: string
  /** Extra environment variables for the command. */
  env?: Record<string, string>
  /** Not part of a default run: only when picked by name or group. */
  optIn?: boolean
}

const toolFolders = ['notion-import', 'token-usage', 'verify', 'doc-checks']
const toolTests = ['notion-import/plan.test.ts', 'token-usage/usage.test.ts', 'verify/verify.test.ts', 'doc-checks/checks.test.ts']

export const steps: Step[] = [
  { name: 'backend:restore', group: 'backend', cwd: 'backend', command: 'dotnet restore' },
  { name: 'backend:build', group: 'backend', cwd: 'backend', command: 'dotnet build --no-restore' },
  { name: 'backend:test', group: 'backend', cwd: 'backend', command: 'dotnet test --no-build' },
  { name: 'frontend:install', group: 'frontend', cwd: 'frontend', command: 'npm ci' },
  { name: 'frontend:lint', group: 'frontend', cwd: 'frontend', command: 'npm run lint' },
  // Dot reporter; console output of passing tests (React's act() warnings) is left out.
  { name: 'frontend:test', group: 'frontend', cwd: 'frontend', command: 'npm test -- --reporter=dot --silent=passed-only' },
  { name: 'frontend:build', group: 'frontend', cwd: 'frontend', command: 'npm run build' },
  // The docs checks (TREK-77) are the one tool with dependencies. Their tests need no browser, so Mermaid's headless
  // Chrome is not downloaded here (as in CI); `npm ci` in tools/doc-checks fetches it for `check.ts mermaid`.
  { name: 'tools:install', group: 'tools', cwd: 'tools/doc-checks', command: 'npm ci', env: { PUPPETEER_SKIP_DOWNLOAD: 'true' } },
  // The tools are type-checked with the frontend's TypeScript, as in CI.
  { name: 'tools:types', group: 'tools', cwd: 'frontend', command: toolFolders.map((t) => `npx tsc -p ../tools/${t}`).join(' && ') },
  { name: 'tools:test', group: 'tools', cwd: 'tools', command: `node --test --test-reporter=spec ${toolTests.join(' ')}` },
  { name: 'smoke:infra', group: 'smoke', cwd: '.', command: 'docker compose up -d --wait' },
  // smoke:api is run by run.ts itself: start the API, wait for /api/v1/health, stop it.
  { name: 'smoke:api', group: 'smoke', cwd: '.', command: 'dotnet run --project backend/src/Trekky.Api' },
  { name: 'e2e:playwright', group: 'e2e', cwd: 'frontend', command: 'npx playwright test --reporter=line', optIn: true },
]

/** The steps a command line picks, in run order: groups (`backend`) or steps (`backend:test`); none = the default run. */
export function select(picks: string[]): Step[] {
  if (picks.length === 0) return steps.filter((s) => !s.optIn)
  const unknown = picks.filter((p) => !steps.some((s) => s.name === p || s.group === p))
  if (unknown.length > 0) throw new Error(`Unknown step: ${unknown.join(', ')}. Steps: ${steps.map((s) => s.name).join(', ')}`)
  return steps.filter((s) => picks.some((p) => s.name === p || s.group === p))
}
