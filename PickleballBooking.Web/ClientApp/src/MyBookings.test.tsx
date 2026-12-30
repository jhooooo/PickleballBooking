import { fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import MyBookings from './MyBookings'

const session = { isAuthenticated: true, antiforgeryHeaderName: 'X-CSRF-TOKEN', antiforgeryToken: 'token' }
const bookings = [
  { id: 1, courtNumber: 1, startLocal: '2027-01-08T16:00:00+08:00', priceSgd: 60, canCancel: true },
  { id: 2, courtNumber: 2, startLocal: '2027-01-08T17:00:00+08:00', priceSgd: 60, canCancel: false },
]

function json(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json' } })
}

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

describe('My bookings', () => {
  it('shows Singapore times and only offers cancellation when the service allows it', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(url === '/api/session' ? session : bookings))))
    render(<MyBookings initialNotice="" />)

    expect(await screen.findByText('16:00–17:00 Singapore time')).toBeInTheDocument()
    const cards = screen.getAllByRole('article')
    expect(within(cards[0]).getByText('COURT 1')).toBeInTheDocument()
    expect(within(cards[0]).getByText('SGD 60')).toBeInTheDocument()
    expect(within(cards[0]).getByRole('button', { name: 'Cancel booking' })).toBeInTheDocument()
    expect(within(cards[1]).queryByRole('button', { name: 'Cancel booking' })).not.toBeInTheDocument()
  })

  it('does not cancel when confirmation is declined', async () => {
    const fetchMock = vi.fn((url: string) => Promise.resolve(json(url === '/api/session' ? session : bookings)))
    vi.stubGlobal('fetch', fetchMock)
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    render(<MyBookings initialNotice="" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel booking' }))
    expect(window.confirm).toHaveBeenCalledWith('Cancel this booking?')
    expect(fetchMock).not.toHaveBeenCalledWith('/api/bookings/1/cancel', expect.anything())
  })

  it('cancels after confirmation and shows the existing success message', async () => {
    let cancelled = false
    const fetchMock = vi.fn((url: string) => {
      if (url === '/api/session') return Promise.resolve(json(session))
      if (url === '/api/bookings/1/cancel') {
        cancelled = true
        return Promise.resolve(json({ message: 'Your booking was cancelled. The court is open again.' }))
      }
      return Promise.resolve(json(cancelled ? [bookings[1]] : bookings))
    })
    vi.stubGlobal('fetch', fetchMock)
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<MyBookings initialNotice="" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel booking' }))

    expect(await screen.findByText('Your booking was cancelled. The court is open again.')).toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledWith('/api/bookings/1/cancel', expect.objectContaining({
      method: 'POST', headers: expect.objectContaining({ 'X-CSRF-TOKEN': 'token' }),
    }))
    expect(screen.queryByText('COURT 1')).not.toBeInTheDocument()
  })

  it('shows a cancellation error without removing the booking', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
      url === '/api/bookings/1/cancel' ? json({ message: 'Cancellation is only allowed at least 25 hours before the slot starts.' }, 409)
        : json(url === '/api/session' ? session : bookings),
    )))
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<MyBookings initialNotice="" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel booking' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('at least 25 hours')
    expect(screen.getByText('COURT 1')).toBeInTheDocument()
  })
})
