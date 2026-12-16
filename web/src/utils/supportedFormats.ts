// Mirrors NotesRag.Core.Documents.SupportedDocuments on the API side. Keep the two lists in sync.
export const SUPPORTED_EXTENSIONS = [
  '.pdf',
  '.docx',
  '.pptx',
  '.txt',
  '.md',
  '.markdown',
  '.csv',
  '.html',
  '.htm',
] as const

export const ACCEPT_ATTR = SUPPORTED_EXTENSIONS.join(',')

export const FORMAT_LABEL = 'PDF, DOCX, PPTX, TXT, MD, CSV, HTML'

export function isSupportedFile(name: string): boolean {
  const lower = name.toLowerCase()
  return SUPPORTED_EXTENSIONS.some((ext) => lower.endsWith(ext))
}
