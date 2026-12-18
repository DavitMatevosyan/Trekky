import type { DocListing } from '../docs/useDocs.ts'

/** The docs whose title or path contains every typed word, case ignored, in the tree's path order; linked ones left out. */
export function matchingDocs(files: readonly DocListing[], query: string, excluded: ReadonlySet<string>): DocListing[] {
  const words = query.toLowerCase().split(/\s+/).filter(Boolean)
  return files.filter((file) => {
    if (excluded.has(file.path)) return false
    const text = `${file.title} ${file.path}`.toLowerCase()
    return words.every((word) => text.includes(word))
  })
}
