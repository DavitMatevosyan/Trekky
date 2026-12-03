// Renders Mermaid blocks with the Mermaid CLI's renderer in a headless browser (TREK-77): a block that does not
// render here would show an error in the Trekky viewer and on GitHub. Mermaid is pinned to the frontend's version.

import { renderMermaid } from '@mermaid-js/mermaid-cli'
import puppeteer from 'puppeteer'
import { mermaidBlocks, type Finding } from './checks.ts'

export async function renderBlocks(files: { path: string; text: string }[]): Promise<{ findings: Finding[]; rendered: number }> {
  const blocks = files.flatMap((f) => mermaidBlocks(f.text).map((b) => ({ ...b, file: f.path })))
  if (blocks.length === 0) return { findings: [], rendered: 0 }
  // Ubuntu runners refuse Chrome's sandbox for unprivileged user namespaces; the runner is thrown away after the job.
  const args = process.platform === 'linux' && process.env.CI === 'true' ? ['--no-sandbox'] : []
  const browser = await puppeteer.launch({ headless: true, args })
  const findings: Finding[] = []
  try {
    for (const block of blocks) {
      try {
        await renderMermaid(browser, block.definition, 'svg', { mermaidConfig: { securityLevel: 'strict' } })
      } catch (error) {
        const message = error instanceof Error ? error.message : String(error)
        const first = message
          .split(/\r?\n/)
          .map((l) => l.trim())
          .filter((l) => l !== '' && !l.startsWith('at '))
          .slice(0, 3)
          .join(' ')
        findings.push({ file: block.file, line: block.line, message: `Mermaid block does not render: ${first}` })
      }
    }
  } finally {
    await browser.close()
  }
  return { findings, rendered: blocks.length }
}
