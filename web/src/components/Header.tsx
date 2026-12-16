import { RotateCcw, HelpCircle } from 'lucide-react'

interface HeaderProps {
  onReset: () => void
  hasSession: boolean
  notesCount: number
  hasSyllabus: boolean
  isChatActive: boolean
}

export function Header({
  onReset,
  notesCount,
  hasSyllabus,
  isChatActive,
}: HeaderProps) {
  return (
    <header className="app-header">
      <div className="brand">
        <img src="/favicon.svg" width="36" alt="" />
        Folioform
      </div>
      <nav aria-label="Workspace">
        {(isChatActive || notesCount > 0 || hasSyllabus) && (
          <button type="button" onClick={onReset}>
            <RotateCcw size={16} />
            Start over
          </button>
        )}
        <details>
          <summary>
            <HelpCircle size={17} />
            How it works
          </summary>
          <div className="guide">
            <strong>Start a study session</strong>
            <ol>
              <li>
                Add one to three sets of notes and a syllabus. Each file can be
                up to 10 MB.
              </li>
              <li>
                Ask a question. Your files are uploaded for processing when you
                submit it.
              </li>
              <li>
                Ask follow-ups using the same materials. Check important answers
                against your sources.
              </li>
            </ol>
            Use documents with selectable text. Scans and photos aren’t
            supported.
          </div>
        </details>
      </nav>
    </header>
  )
}
