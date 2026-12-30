import { useEffect, useState, type FormEvent } from 'react'

type Session = {
  isAuthenticated: boolean
  antiforgeryHeaderName: string
  antiforgeryToken: string
  today: string
  maxDate: string
}

type Slot = { courtNumber: number; startHour: number; priceSgd: number }
type Availability = { date: string; minDate: string; maxDate: string; slots: Slot[] }
type SearchResult = {
  date: string | null
  startHour: number | null
  endHour: number | null
  displayRange: string | null
  message: string
  slots: Slot[]
}

async function request<T>(url: string, options?: RequestInit): Promise<T> {
  const response = await fetch(url, { credentials: 'same-origin', ...options })
  if (!response.ok) {
    const body: unknown = await response.json().catch(() => null)
    if (typeof body === 'object' && body !== null && 'message' in body && typeof body.message === 'string') {
      throw new Error(body.message)
    }
    throw new Error(`Request failed (${response.status}). Please try again.`)
  }
  return response.json() as Promise<T>
}

function post(session: Session, body?: unknown): RequestInit {
  return {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', [session.antiforgeryHeaderName]: session.antiforgeryToken },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  }
}

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Something went wrong. Please try again.'
}

function bookingDate(date: string): string {
  return new Intl.DateTimeFormat('en-GB', {
    weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC',
  }).format(new Date(`${date}T00:00:00Z`)).replace(',', '')
}

export default function App() {
  const [session, setSession] = useState<Session | null>(null)
  const [availability, setAvailability] = useState<Availability | null>(null)
  const [date, setDate] = useState('')
  const [search, setSearch] = useState('')
  const [searchResult, setSearchResult] = useState<SearchResult | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    let active = true
    async function load() {
      try {
        const currentSession = await request<Session>('/api/session')
        if (!active) return
        setSession(currentSession)
        setDate(currentSession.today)
        const result = await request<Availability>('/api/availability')
        if (active) setAvailability(result)
      } catch (reason) {
        if (active) setError(errorMessage(reason))
      }
    }
    void load()
    return () => { active = false }
  }, [])

  async function showAvailability(event: FormEvent) {
    event.preventDefault()
    setBusy(true)
    setError('')
    setNotice('')
    setSearchResult(null)
    try {
      const result = await request<Availability>(`/api/availability?date=${encodeURIComponent(date)}`)
      setAvailability(result)
      setDate(result.date)
    } catch (reason) {
      setAvailability(null)
      setError(errorMessage(reason))
    } finally {
      setBusy(false)
    }
  }

  async function searchAvailability(event: FormEvent) {
    event.preventDefault()
    if (!session) return
    setBusy(true)
    setError('')
    setNotice('')
    setSearchResult(null)
    try {
      const result = await request<SearchResult>('/api/availability/search', post(session, { request: search }))
      setSearchResult(result)
      if (result.date) setDate(result.date)
    } catch (reason) {
      setAvailability(null)
      setError(errorMessage(reason))
    } finally {
      setBusy(false)
    }
  }

  async function book(slot: Slot, selectedDate: string) {
    if (!session || !window.confirm(`Confirm booking: Court ${slot.courtNumber}, ${bookingDate(selectedDate)}, ${slot.startHour}:00–${slot.startHour + 1}:00.`)) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const result = await request<{ message: string }>('/api/bookings', post(session, {
        date: selectedDate, courtNumber: slot.courtNumber, startHour: slot.startHour,
      }))
      setNotice(result.message)
      const refreshed = await request<Availability>(`/api/availability?date=${encodeURIComponent(selectedDate)}`)
      setAvailability(refreshed)
      setSearchResult(null)
    } catch (reason) {
      setError(errorMessage(reason))
    } finally {
      setBusy(false)
    }
  }

  const slots = searchResult?.slots ?? availability?.slots ?? []
  const selectedDate = searchResult?.date ?? availability?.date ?? date
  const firstHour = !searchResult && selectedDate === session?.today && slots.length > 0
    ? Math.min(...slots.map(slot => slot.startHour)) : 7
  const startHour = searchResult?.startHour ?? firstHour
  const endHour = searchResult?.endHour ?? 23
  const hours = Array.from({ length: Math.max(0, endHour - startHour) }, (_, index) => startHour + index)
  const showResults = !error && (searchResult !== null || availability !== null)

  return (
    <>
      <section className="booking-hero">
        <p className="eyebrow">PICKLEBALL · SINGAPORE</p>
        <h1>Make room for<br /><span>one more game.</span></h1>
        <p className="hero-copy">Find a court and a time that works for you.</p>
      </section>
      <section className="availability-panel" aria-labelledby="availability-heading">
        <div className="panel-heading">
          <div><p className="eyebrow">COURT AVAILABILITY</p><h2 id="availability-heading">Choose your time</h2></div>
          <p className="venue-hours">Open daily <strong>07:00–23:00</strong></p>
        </div>
        <form className="natural-language-search" onSubmit={searchAvailability}>
          <label htmlFor="searchRequest">Describe when you want to play</label>
          <div className="date-picker-controls">
            <input id="searchRequest" type="text" maxLength={200} value={search} onChange={event => setSearch(event.target.value)} placeholder="For example, tomorrow 7pm" />
            <button className="primary-button" disabled={!session || busy}>Find matching slots</button>
          </div>
        </form>
        <form className="date-picker" onSubmit={showAvailability}>
          <label htmlFor="date">Booking date</label>
          <div className="date-picker-controls">
            <input id="date" type="date" value={date} min={session?.today} max={session?.maxDate} onChange={event => setDate(event.target.value)} required />
            <button className="primary-button" disabled={!session || busy}>Show availability</button>
          </div>
        </form>
        {notice && <div className="notice-card booking-success" role="status">{notice}</div>}
        {error && <div className="notice-card notice-error" role="alert">{error}</div>}
        {searchResult?.displayRange && <div className="notice-card" role="status">{searchResult.displayRange}</div>}
        {showResults && searchResult && slots.length === 0
          ? <div className="empty-state"><h3>No matching slots</h3><p>{searchResult.message}</p></div>
          : showResults && !searchResult && selectedDate === session?.today && slots.length === 0
            ? <div className="empty-state"><h3>No more slots available today</h3><p>Choose another date to see upcoming court times.</p></div>
            : showResults && <>
              {searchResult && <div className="notice-card" role="status">{searchResult.message}</div>}
              <div className="results-heading"><h3>{searchResult ? 'Matching timeslots' : 'Timeslots by court'}</h3><span>{slots.length} available</span></div>
              {slots.length === 0 && <div className="notice-card">No free slots on this date. Try another date within the next 14 days.</div>}
              <div className="availability-legend" aria-label="Availability legend"><span><i className="legend-dot legend-dot-open" />Available</span><span><i className="legend-dot legend-dot-closed" />Unavailable</span></div>
              <div className="availability-grid-scroll" role="region" aria-label="Timeslots by court" tabIndex={0}>
                <table className="availability-table">
                  <thead><tr><th scope="col" className="time-column-heading">TIME</th>{[1, 2, 3].map(court => <th scope="col" key={court}>COURT {court}</th>)}</tr></thead>
                  <tbody>{hours.map(hour => <tr key={hour}>
                    <th scope="row" className="availability-time">{String(hour).padStart(2, '0')}:00</th>
                    {[1, 2, 3].map(court => {
                      const slot = slots.find(item => item.courtNumber === court && item.startHour === hour)
                      return <td key={court}>{slot
                        ? <div className="grid-slot grid-slot-open"><span className="grid-slot-price">SGD {slot.priceSgd}</span>
                          {session?.isAuthenticated
                            ? <button className="grid-book-button" disabled={busy} onClick={() => void book(slot, selectedDate)}>Book</button>
                            : <a className="grid-book-button" href="/Account/Login">Sign in</a>}
                        </div>
                        : <div className="grid-slot grid-slot-unavailable">Unavailable</div>}</td>
                    })}
                  </tr>)}</tbody>
                </table>
              </div>
            </>}
      </section>
    </>
  )
}
