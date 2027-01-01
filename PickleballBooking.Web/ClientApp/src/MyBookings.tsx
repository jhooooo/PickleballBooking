import { useEffect, useState } from 'react'
import { errorMessage, post, request, type Session } from './api'
import AppDialog from './AppDialog'

type Booking = {
  id: number
  courtNumber: number
  courtNumbers: number[]
  startLocal: string
  priceSgd: number
  canCancel: boolean
  durationHours: number
}

const dateFormat = new Intl.DateTimeFormat('en-GB', {
  weekday: 'short', day: '2-digit', month: 'short', year: 'numeric', timeZone: 'Asia/Singapore',
})
const timeFormat = new Intl.DateTimeFormat('en-GB', {
  hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZone: 'Asia/Singapore',
})

export default function MyBookings({ initialNotice }: { initialNotice: string }) {
  const [session, setSession] = useState<Session | null>(null)
  const [bookings, setBookings] = useState<Booking[] | null>(null)
  const [notice, setNotice] = useState(initialNotice)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [pendingCancel, setPendingCancel] = useState<Booking | null>(null)

  useEffect(() => {
    let active = true
    async function load() {
      try {
        const currentSession = await request<Session>('/api/session')
        if (!active) return
        setSession(currentSession)
        if (!currentSession.isAuthenticated) return
        const result = await request<Booking[]>('/api/bookings')
        if (active) setBookings(result)
      } catch (reason) {
        if (active) setError(errorMessage(reason))
      }
    }
    void load()
    return () => { active = false }
  }, [])

  async function cancel(booking: Booking) {
    if (!session) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const result = await request<{ message: string }>(`/api/bookings/${booking.id}/cancel`, post(session))
      setNotice(result.message)
      setBookings(await request<Booking[]>('/api/bookings'))
    } catch (reason) {
      setError(errorMessage(reason))
    } finally {
      setBusy(false)
    }
  }

  function courtLabel(booking: Booking) {
    return `${booking.courtNumbers.length === 1 ? 'COURT' : 'COURTS'} ${booking.courtNumbers.join(', ')}`
  }

  function timeRange(booking: Booking) {
    const start = new Date(booking.startLocal)
    const end = new Date(start.getTime() + booking.durationHours * 60 * 60 * 1000)
    return `${timeFormat.format(start)}–${timeFormat.format(end)} Singapore time`
  }

  return <>
    <section className="booking-hero">
      <p className="eyebrow">YOUR COURT TIME</p>
      <h1>My bookings</h1>
      <p className="hero-copy">Your active court reservations.</p>
    </section>
    {notice && <div className="notice-card booking-success" role="status">{notice}</div>}
    {error && <div className="notice-card notice-error" role="alert">{error}</div>}
    <section className="availability-panel" aria-label="My bookings">
      {session && !session.isAuthenticated
        ? <p>Please <a href="/Account/Login?returnUrl=%2FBookings%2FMine">sign in</a> to see your bookings.</p>
        : bookings?.length === 0
          ? <div className="empty-state"><h3>You have no bookings yet</h3><p>Browse available times and book a court for your next game.</p><a className="primary-button account-submit" href="/">Find a court</a></div>
          : bookings && <div className="my-bookings-list">
            {bookings.map(booking => <article className="my-booking-card" key={booking.id}>
              <div><span className="slot-court">{courtLabel(booking)}</span>
                <h2>{dateFormat.format(new Date(booking.startLocal))}</h2>
                <p className="my-booking-time">{timeRange(booking)}</p></div>
              <span className="slot-price">SGD {booking.priceSgd}</span>
              {booking.canCancel && <button className="cancel-booking-button" disabled={busy} onClick={() => setPendingCancel(booking)}>Cancel booking</button>}
            </article>)}
          </div>}
    </section>
    {pendingCancel && <AppDialog eyebrow="CANCEL BOOKING" title="Cancel this booking?"
      cancelText="Keep booking" confirmText="Yes, cancel it" onCancel={() => setPendingCancel(null)}
      onConfirm={() => { setPendingCancel(null); void cancel(pendingCancel) }}>
      <p><strong>{courtLabel(pendingCancel)}</strong></p>
      <p>{dateFormat.format(new Date(pendingCancel.startLocal))}, <strong>{timeRange(pendingCancel)}</strong></p>
    </AppDialog>}
  </>
}
