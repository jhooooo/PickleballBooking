import { useEffect, useRef, useState, type FormEvent } from 'react'
import { errorMessage, post, request, type Session } from './api'
import AppDialog from './AppDialog'
import MyBookings from './MyBookings'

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

function bookingDate(date: string): string {
  return new Intl.DateTimeFormat('en-GB', {
    weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC',
  }).format(new Date(`${date}T00:00:00Z`)).replace(',', '')
}

function distinct(values: number[]) {
  return [...new Set(values)].sort((a, b) => a - b)
}

type Limits = Pick<Session, 'maxCourts' | 'maxHours'>

function count(number: number, unit: string) {
  return `${number} ${unit}${number === 1 ? '' : 's'}`
}

function courtList(courts: number[]) {
  return courts.length === 1
    ? `Court ${courts[0]}`
    : `Courts ${courts.slice(0, -1).join(', ')} and ${courts[courts.length - 1]}`
}

// A booking is a block: the same back-to-back hours on every selected court.
// Returns the selection after clicking a cell, or null when the cell cannot be added to the block.
function nextSelection(selected: Slot[], clicked: Slot, slots: Slot[], { maxCourts, maxHours }: Limits): Slot[] | null {
  const courts = distinct(selected.map(slot => slot.courtNumber))
  const hours = distinct(selected.map(slot => slot.startHour))
  if (selected.length === 0) return [clicked]

  const { courtNumber: court, startHour: hour } = clicked
  const hasCourt = courts.includes(court)
  const hasHour = hours.includes(hour)
  const block = (blockCourts: number[], blockHours: number[]) => {
    const cells = blockHours.flatMap(h => blockCourts.map(c => slots.find(s => s.courtNumber === c && s.startHour === h)))
    return cells.every(cell => cell !== undefined) ? cells as Slot[] : null
  }

  if (hasCourt && hasHour) {
    return hours.length > 1 && (hour === hours[0] || hour === hours[hours.length - 1])
      ? selected.filter(slot => slot.startHour !== hour)
      : selected.filter(slot => slot.courtNumber !== court)
  }
  if (hasHour) return courts.length < maxCourts ? block([...courts, court], hours) : null
  if (hasCourt && (hour === hours[0] - 1 || hour === hours[hours.length - 1] + 1)) {
    return hours.length < maxHours ? block(courts, [...hours, hour]) : null
  }
  return null
}


export default function App() {
  const [path, setPath] = useState(window.location.pathname.toLowerCase())
  const [bookingNotice, setBookingNotice] = useState('')

  useEffect(() => {
    const onPopState = () => {
      setPath(window.location.pathname.toLowerCase())
      setBookingNotice('')
    }
    window.addEventListener('popstate', onPopState)
    return () => window.removeEventListener('popstate', onPopState)
  }, [])

  function showBookings(message: string) {
    window.history.pushState(null, '', '/Bookings/Mine')
    setBookingNotice(message)
    setPath('/bookings/mine')
  }

  return path === '/bookings/mine'
    ? <MyBookings initialNotice={bookingNotice} />
    : <Home onBooked={showBookings} />
}

function Home({ onBooked }: { onBooked: (message: string) => void }) {
  const [session, setSession] = useState<Session | null>(null)
  const [availability, setAvailability] = useState<Availability | null>(null)
  const [date, setDate] = useState('')
  const [search, setSearch] = useState('')
  const [searchResult, setSearchResult] = useState<SearchResult | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [selectedSlots, setSelectedSlots] = useState<Slot[]>([])
  const [pendingSlot, setPendingSlot] = useState<Slot | null>(null)
  const [pendingBooking, setPendingBooking] = useState<{ chosen: Slot[]; date: string } | null>(null)
  const errorRef = useRef<HTMLDivElement>(null)

  // The bottom Book button is far below the error message.
  useEffect(() => {
    if (error) errorRef.current?.scrollIntoView?.({ block: 'nearest' })
  }, [error])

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
    setSelectedSlots([])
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
    setSelectedSlots([])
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

  function selectSlot(slot: Slot, slots: Slot[]) {
    if (!session) return
    const next = nextSelection(selectedSlots, slot, slots, session)
    if (next) setSelectedSlots(next)
    else setPendingSlot(slot)
  }

  async function book(chosen: Slot[], selectedDate: string) {
    if (!session || chosen.length === 0) return
    const courts = distinct(chosen.map(slot => slot.courtNumber))
    const hours = distinct(chosen.map(slot => slot.startHour))
    const startHour = hours[0]
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const result = await request<{ message: string }>('/api/bookings', post(session, {
        date: selectedDate,
        ...(courts.length === 1 ? { courtNumber: courts[0] } : { courtNumbers: courts }),
        startHour,
        ...(hours.length > 1 && { durationHours: hours.length }),
      }))
      onBooked(result.message)
    } catch (reason) {
      setSelectedSlots([])
      const bookingError = errorMessage(reason)
      try {
        const latest = await request<Availability>(`/api/availability?date=${encodeURIComponent(selectedDate)}`)
        setAvailability(latest)
        setSearchResult(current => current?.date === selectedDate
          ? {
              ...current,
              message: 'Availability refreshed. Select courts again.',
              slots: latest.slots.filter(item =>
                item.startHour >= (current.startHour ?? 7) && item.startHour < (current.endHour ?? 23)),
            }
          : current)
        setError(bookingError)
      } catch (refreshError) {
        setError(`${bookingError} Could not refresh availability: ${errorMessage(refreshError)}`)
      }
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
  const showResults = searchResult !== null || availability !== null
  const selectedTotal = selectedSlots.reduce((sum, slot) => sum + slot.priceSgd, 0)
  const pendingHours = distinct(pendingBooking?.chosen.map(slot => slot.startHour) ?? [])
  const bookAction = session?.isAuthenticated
    ? <button type="button" className="primary-button" disabled={busy || selectedSlots.length === 0} onClick={() => setPendingBooking({ chosen: selectedSlots, date: selectedDate })}>
      {selectedSlots.length === 0 ? 'Book' : `Book (SGD ${selectedTotal})`}
    </button>
    : <a className="primary-button" href="/Account/Login">Sign in to book</a>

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
        {error && <div ref={errorRef} className="notice-card notice-error" role="alert">{error}</div>}
        {searchResult?.displayRange && <div className="notice-card" role="status">{searchResult.displayRange}</div>}
        {showResults && searchResult && slots.length === 0
          ? <div className="empty-state"><h3>No matching slots</h3><p>{searchResult.message}</p></div>
          : showResults && !searchResult && selectedDate === session?.today && slots.length === 0
            ? <div className="empty-state"><h3>No more slots available today</h3><p>Choose another date to see upcoming court times.</p></div>
            : showResults && <>
              {searchResult && <div className="notice-card" role="status">{searchResult.message}</div>}
              <div className="results-heading"><h3>{searchResult ? 'Matching timeslots' : 'Timeslots by court'}</h3><span>{slots.length} available</span></div>
              {slots.length === 0 && <div className="notice-card">No free slots on this date. Try another date within the next 14 days.</div>}
              {slots.length > 0 && <div className="booking-actions">
                {session?.isAuthenticated && <p>Select up to {count(session.maxCourts, 'court')} and up to {count(session.maxHours, 'hour')} in a row, then book.</p>}
                {selectedSlots.length > 0 && <button type="button" className="clear-selection" disabled={busy} onClick={() => setSelectedSlots([])}>Clear selection</button>}
                {bookAction}
              </div>}
              <div className="availability-legend" aria-label="Availability legend"><span><i className="legend-dot legend-dot-open" />Available</span><span><i className="legend-dot legend-dot-selected" />Selected</span><span><i className="legend-dot legend-dot-closed" />Unavailable</span></div>
              <div className="availability-grid-scroll" role="region" aria-label="Timeslots by court" tabIndex={0}>
                <table className="availability-table">
                  <thead><tr><th scope="col" className="time-column-heading">TIME</th>{[1, 2, 3].map(court => <th scope="col" key={court}>COURT {court}</th>)}</tr></thead>
                  <tbody>{hours.map(hour => <tr key={hour}>
                    <th scope="row" className="availability-time">{String(hour).padStart(2, '0')}:00</th>
                    {[1, 2, 3].map(court => {
                      const slot = slots.find(item => item.courtNumber === court && item.startHour === hour)
                      const selected = selectedSlots.some(item => item.courtNumber === court && item.startHour === hour)
                      return <td key={court}>{!slot
                        ? <div className="grid-slot grid-slot-unavailable">Unavailable</div>
                        : !session?.isAuthenticated
                          ? <div className="grid-slot grid-slot-open"><span className="grid-slot-price">SGD {slot.priceSgd}</span></div>
                          : <button type="button" className={`grid-slot grid-slot-button ${selected ? 'grid-slot-selected' : 'grid-slot-open'}`}
                            aria-pressed={selected} aria-label={`Court ${court} at ${String(hour).padStart(2, '0')}:00, SGD ${slot.priceSgd}`}
                            disabled={busy}
                            onClick={() => selectSlot(slot, slots)}>
                            <span className="grid-slot-price">SGD {slot.priceSgd}</span>
                            {selected && <span aria-hidden="true">✓</span>}
                          </button>}</td>
                    })}
                  </tr>)}</tbody>
                </table>
              </div>
              {slots.length > 0 && <div className="booking-actions booking-actions-bottom">{bookAction}</div>}
            </>}
      </section>
      {pendingSlot && session && <AppDialog eyebrow="BOOKING LIMIT" title="Start a new selection?"
        cancelText="Keep my selection" confirmText="Clear and continue" onCancel={() => setPendingSlot(null)}
        onConfirm={() => { setSelectedSlots([pendingSlot]); setPendingSlot(null) }}>
        <p>This slot can't be added to your selection. A booking is up to <strong>{count(session.maxCourts, 'court')}</strong> for up to <strong>{count(session.maxHours, 'hour')} in a row</strong>, with the same free hours on each court.</p>
        <p>If you continue, your current selection will be cleared.</p>
      </AppDialog>}
      {pendingBooking && <AppDialog eyebrow="CONFIRM BOOKING" title="Book this time?"
        cancelText="Go back" confirmText="Confirm booking" onCancel={() => setPendingBooking(null)}
        onConfirm={() => { setPendingBooking(null); void book(pendingBooking.chosen, pendingBooking.date) }}>
        <p><strong>{courtList(distinct(pendingBooking.chosen.map(slot => slot.courtNumber)))}</strong></p>
        <p>{bookingDate(pendingBooking.date)}, <strong>{pendingHours[0]}:00–{pendingHours[0] + pendingHours.length}:00</strong></p>
        <p>Total: <strong>SGD {pendingBooking.chosen.reduce((sum, slot) => sum + slot.priceSgd, 0)}</strong></p>
      </AppDialog>}
    </>
  )
}
