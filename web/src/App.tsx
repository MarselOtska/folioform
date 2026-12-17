import { Book } from './components/Book'
import { type FormEvent, useEffect, useState, useRef } from 'react'
import { v4 as uuidv4 } from 'uuid'
import {
  AlertCircle,
  X,
  ChevronDown,
  ChevronUp,
  FileText,
  ArrowRight,
} from 'lucide-react'
import { Header } from './components/Header'
import { DocumentUpload } from './components/DocumentUpload'
import { ChatMessageItem } from './components/ChatMessageItem'
import { ChatInput } from './components/ChatInput'
import { LoadingIndicator } from './components/LoadingIndicator'
import type { ChatMessage, ProcessingStage } from './types/chat'
import { express_api } from './axios'
import { getErrorMessage } from './utils/error'

const SUGGESTION_PROMPTS = [
  'Summarize the core syllabus units',
  'What are the key exam-oriented topics?',
  'List high-yield definitions and formulas',
]

function App() {
  const [question, setQuestion] = useState('')
  const [notesFiles, setNotesFiles] = useState<File[]>([])
  const [syllabusFiles, setSyllabusFiles] = useState<File[]>([])
  const [messages, setMessages] = useState<ChatMessage[]>([])
  const [loading, setLoading] = useState(false)
  const [stage, setStage] = useState<ProcessingStage>('idle')
  const [chat, setChat] = useState<boolean>(false)
  const [error, setError] = useState('')
  const [uid, setUid] = useState<string>('')
  const [isDocsCollapsed, setIsDocsCollapsed] = useState(false)

  const messagesEndRef = useRef<HTMLDivElement>(null)

  // Initialize unique session ID
  useEffect(() => {
    setUid(uuidv4())
  }, [])

  // Auto-scroll to latest message or indicator
  useEffect(() => {
    if (messages.length > 0 || loading) {
      messagesEndRef.current?.scrollIntoView({
        behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches
          ? 'instant'
          : 'smooth',
      })
    }
  }, [messages, loading, stage])

  useEffect(() => {
    if (error && !chat)
      document
        .querySelector('[role="alert"]')
        ?.scrollIntoView({ block: 'nearest' })
  }, [error, chat])

  // Reset session handler
  const handleResetSession = () => {
    if (loading) return
    setUid(uuidv4())
    setNotesFiles([])
    setSyllabusFiles([])
    setMessages([])
    setQuestion('')
    setChat(false)
    setError('')
    setStage('idle')
    setIsDocsCollapsed(false)
  }

  // For sequential Polling
  const pollForResult = async (sessionId: string, currentQ: string) => {
    const maxAttempts = 150 // 150 * 2000 / 60 = 5mins
    const pollingInterval = 2000 // 2s

    for (let attempt = 0; attempt < maxAttempts; attempt++) {
      await new Promise((resolve) => setTimeout(resolve, pollingInterval))
      let pollRes
      try {
        pollRes = await express_api.get(`/express/result/${sessionId}`)
      } catch (pollErr) {
        // If server connection failed on the final attempts, throw error
        if (attempt >= maxAttempts - 1) {
          throw pollErr
        }
        continue
      }

      const pollData = pollRes.data

      if (pollData.status === 'success') {
        setStage('answering')

        const chatsRes = await express_api.post('/api/chat', {
          session_id: sessionId,
          question: currentQ,
        })
        const chatData = chatsRes.data

        if (chatData.error || !chatData.answer) {
          throw new Error(
            chatData.error ||
              'AI service did not return an answer. Please try asking again.',
          )
        }

        const newMessage: ChatMessage = {
          id: uuidv4(),
          question: currentQ,
          answer: chatData.answer,
          createdAt: new Date().toISOString(),
        }

        setMessages((prev) => [...prev, newMessage])
        setQuestion('')
        setChat(true)
        setIsDocsCollapsed(true)

        return
      }

      if (pollData.status === 'failed') {
        throw new Error(
          pollData.error || 'Document processing failed on the backend worker.',
        )
      }
    }
    throw new Error(
      'Document processing timed out. Your files are still selected. Please try again.',
    )
  }

  // Initial Document Upload + First Question Submit
  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault()
    const trimmedQuestion = question.trim()

    if (!trimmedQuestion) {
      setError('Please provide a question about your documents.')
      return
    }

    if (notesFiles.length === 0) {
      setError('Please upload at least one notes document.')
      return
    }

    if (syllabusFiles.length !== 1) {
      setError('Please upload 1 syllabus document.')
      return
    }

    setLoading(true)
    setStage('uploading')
    setError('')
    const currentQ = trimmedQuestion

    try {
      const formData = new FormData()
      formData.append('question', currentQ)
      notesFiles.forEach((file) => formData.append('notes_pdfs', file))
      syllabusFiles.forEach((file) => formData.append('syllabus_pdf', file))
      formData.append('session_id', uid)

      const { data } = await express_api.post('/express/upload', formData)
      if (data.error) throw new Error(data.error)
      setStage('processing')
      await pollForResult(uid, currentQ)
    } catch (error) {
      setError(
        getErrorMessage(
          error,
          'Could not process your files. Please try again.',
        ),
      )
      // A retry must not reuse a session with partially processed documents.
      setUid(uuidv4())
    } finally {
      setLoading(false)
      setStage('idle')
    }
  }

  // Follow-up Chat Submit
  const handleSubmitChat = async (event: FormEvent) => {
    event.preventDefault()
    const trimmedQuestion = question.trim()
    if (!trimmedQuestion || loading) return

    setLoading(true)
    setStage('answering')
    setError('')
    const currentQ = trimmedQuestion
    setQuestion('')

    try {
      const response = await express_api.post(`/api/chat`, {
        session_id: uid,
        question: currentQ,
      })
      const data = response.data

      if (data.error || !data.answer) {
        const errMsg =
          data.error || 'The backend was unable to provide an answer.'
        setError(errMsg)
        const errorMsg: ChatMessage = {
          id: uuidv4(),
          question: currentQ,
          answer: `⚠️ **Assistant Error**: ${errMsg}`,
          createdAt: new Date().toISOString(),
          isError: true,
        }
        setMessages((prev) => [...prev, errorMsg])
        return
      }

      const newMessage: ChatMessage = {
        id: uuidv4(),
        question: currentQ,
        answer: data.answer,
        createdAt: new Date().toISOString(),
      }

      setMessages((prev) => [...prev, newMessage])
    } catch (err) {
      const errMsg = getErrorMessage(
        err,
        'Could not reach the chat backend. Please try again.',
      )
      setError(errMsg)
      const errorMsg: ChatMessage = {
        id: uuidv4(),
        question: currentQ,
        answer: `⚠️ **Connection Error**: ${errMsg}`,
        createdAt: new Date().toISOString(),
        isError: true,
      }
      setMessages((prev) => [...prev, errorMsg])
    } finally {
      setLoading(false)
      setStage('idle')
    }
  }

  const isFormValid =
    question.trim().length > 0 &&
    notesFiles.length > 0 &&
    notesFiles.length <= 3 &&
    syllabusFiles.length === 1

  return (
    <div className={chat ? 'page-shell conversation' : 'page-shell desk'}>
      {/* Top Application Header */}
      <Header
        onReset={handleResetSession}
        hasSession={!!uid}
        notesCount={notesFiles.length}
        hasSyllabus={syllabusFiles.length === 1}
        isChatActive={chat}
      />

      <main className="main-content">
        {/* Error notification banner */}
        {error && (
          <div className="status-toast error-toast" role="alert">
            <AlertCircle size={18} className="toast-icon" />
            <span className="toast-text">{error}</span>
            <button
              type="button"
              onClick={() => setError('')}
              className="toast-close-btn"
              aria-label="Dismiss error"
            >
              <X size={15} />
            </button>
          </div>
        )}

        {/* Initial Hero Section (shown only before chat begins) */}
        {!chat && (
          <section className="hero-panel">
            <div className="cover-copy">
              <h1>
                Ask your
                <br />
                <em>notes.</em>
              </h1>
              <p>
                Turn lecture notes and a syllabus into a conversation about your
                course.
              </p>
            </div>
            <Book />
          </section>
        )}

        {/* Collapsible Document Summary Bar (when chat is active) */}
        {chat && (
          <div className="active-docs-bar">
            <div className="docs-bar-info">
              <div className="docs-status-indicator">
                <span className="pulse-dot" />
                <span className="docs-bar-heading">Course materials</span>
              </div>
              <div className="docs-bar-tags">
                <span className="doc-tag">
                  <FileText size={13} />
                  {notesFiles.length} notes{' '}
                  {notesFiles.length === 1 ? 'document' : 'documents'}
                </span>
                <span className="doc-tag">
                  <FileText size={13} />1 syllabus
                </span>
              </div>
            </div>

            <button
              type="button"
              onClick={() => setIsDocsCollapsed((prev) => !prev)}
              className="docs-toggle-btn"
              aria-expanded={!isDocsCollapsed}
              title={
                isDocsCollapsed ? 'Show document files' : 'Hide document files'
              }
            >
              <span>{isDocsCollapsed ? 'Show files' : 'Collapse'}</span>
              {isDocsCollapsed ? (
                <ChevronDown size={15} />
              ) : (
                <ChevronUp size={15} />
              )}
            </button>
          </div>
        )}

        {/* Document Upload Area (collapsible when chat active, always visible before chat) */}
        {(!chat || !isDocsCollapsed) && (
          <div className={chat ? 'documents-drawer' : 'workspace'}>
            {!chat && (
              <div className="materials-title">
                <h2>Course materials</h2>
                <p>Add your notes and syllabus, then ask a question.</p>
              </div>
            )}
            <DocumentUpload
              notesFiles={notesFiles}
              syllabusFiles={syllabusFiles}
              onNotesChange={setNotesFiles}
              onSyllabusChange={setSyllabusFiles}
              disabled={loading || chat}
              onError={(msg) => setError(msg)}
            />
          </div>
        )}

        {/* Initial Question Form (shown only before chat starts) */}
        {!chat && (
          <section className="initial-query-section">
            <form className="query-card" onSubmit={handleSubmit}>
              <label htmlFor="initial-question" className="query-label">
                Your question
              </label>
              <div className="query-input-box">
                <textarea
                  id="initial-question"
                  value={question}
                  onChange={(e) => setQuestion(e.target.value)}
                  placeholder="Which topics should I focus on for my next exam?"
                  rows={2}
                  disabled={loading}
                  className="initial-textarea"
                />
              </div>
              <div className="prompts" aria-label="Starter questions">
                {[
                  [
                    'Exam prep',
                    'Which topics should I focus on for my next exam?',
                  ],
                  [
                    'Summarize',
                    'Summarize the main ideas in my notes by syllabus unit.',
                  ],
                  [
                    'Quiz me',
                    'Ask me one practice question at a time based on my notes.',
                  ],
                ].map(([label, prompt]) => (
                  <button
                    type="button"
                    key={label}
                    disabled={loading}
                    aria-pressed={question === prompt}
                    onClick={() => {
                      setQuestion(prompt)
                      document.getElementById('initial-question')?.focus()
                    }}
                  >
                    {label}
                  </button>
                ))}
              </div>
              <div className="query-footer">
                <span className="requirements-summary" aria-live="polite">
                  {!notesFiles.length && !syllabusFiles.length
                    ? 'Both uploads are required'
                    : !notesFiles.length
                      ? 'Add your notes to continue'
                      : !syllabusFiles.length
                        ? 'Add your syllabus to continue'
                        : question.trim()
                          ? 'Course materials ready'
                          : 'Type a question or choose a prompt'}
                </span>

                <button
                  type="submit"
                  className="generate-button"
                  disabled={loading || !isFormValid}
                >
                  <span>{loading ? 'Processing…' : 'Ask a question'}</span>
                  <ArrowRight size={17} />
                </button>
              </div>
            </form>
          </section>
        )}

        {/* Chat Message Thread */}
        {messages.length > 0 && (
          <section className="chat-thread" aria-label="Conversation thread">
            {messages.map((message) => (
              <ChatMessageItem key={message.id} message={message} />
            ))}
          </section>
        )}

        {/* Live Processing Indicator */}
        {loading && <LoadingIndicator stage={stage} />}

        {/* Ref for auto-scrolling */}
        <div ref={messagesEndRef} className="scroll-anchor" />
      </main>

      {/* Sticky Bottom Chat Input Bar (active once conversation has started) */}
      {chat && (
        <footer className="sticky-footer">
          <div className="sticky-footer-inner">
            <ChatInput
              value={question}
              onChange={setQuestion}
              onSubmit={handleSubmitChat}
              loading={loading}
              isSticky={true}
              placeholder="Ask a follow-up question…"
              suggestionPrompts={
                messages.length === 1 ? SUGGESTION_PROMPTS : undefined
              }
              onSelectSuggestion={(prompt) => {
                setQuestion(prompt)
              }}
            />
          </div>
        </footer>
      )}
    </div>
  )
}

export default App
