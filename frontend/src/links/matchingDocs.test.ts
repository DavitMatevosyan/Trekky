import { describe, expect, it } from 'vitest'
import { matchingDocs } from './matchingDocs.ts'

const files = [
  { path: 'README.md', title: 'Handbook', size: 10, tooLarge: false },
  { path: 'guide/deploy.md', title: 'Deploying', size: 10, tooLarge: false },
  { path: 'guide/setup.md', title: 'Setting up', size: 10, tooLarge: false },
]

describe('matchingDocs', () => {
  it('keeps every doc but the linked ones for an empty query', () => {
    expect(matchingDocs(files, '  ', new Set(['README.md'])).map((f) => f.path)).toEqual(['guide/deploy.md', 'guide/setup.md'])
  })

  it('needs every word in the title or the path, case ignored', () => {
    expect(matchingDocs(files, 'GUIDE set', new Set()).map((f) => f.path)).toEqual(['guide/setup.md'])
    expect(matchingDocs(files, 'handbook', new Set()).map((f) => f.path)).toEqual(['README.md'])
    expect(matchingDocs(files, 'nothing', new Set())).toEqual([])
  })
})
