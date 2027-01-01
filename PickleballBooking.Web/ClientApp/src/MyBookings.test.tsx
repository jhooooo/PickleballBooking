import { fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import MyBookings from './MyBookings'

// jsdom does not implement the modal dialog methods.
beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = function () { this.open = false }
})

const session = { isAuthenticated: true, antiforgeryHeaderName: 'X-CSRF-TOKEN', antiforgeryToken: 'token' }
const bookings = [
  { id: 1, courtNumber: 1, courtNumbers: [1], startLocal: '2027-01-08T16:00:00+08:00', durationHours: 1, priceSgd: 60, canCancel: true },
  { id: 2, courtNumber: 2, courtNumbers: [2], startLocal: '2027-01-08T17:00:00+08:00', durationHours: 1, priceSgd: 60, canCancel: false },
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
    render(<MyBookings initialNotice="" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel booking' }))
    expect(screen.getByRole('dialog')).toHaveTextContent('COURT 1')
    fireEvent.click(screen.getByRole('button', { name: 'Keep booking' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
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
    render(<MyBookings initialNotice="" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel booking' }))
    fireEvent.click(screen.getByRole('button', { name: 'Yes, cancel it' }))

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
    render(<MyBookings initialNotice="" />)
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel booking' }))
    fireEvent.click(screen.getByRole('button', { name: 'Yes, cancel it' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('at least 25 hours')
    expect(screen.getByText('COURT 1')).toBeInTheDocument()
  })

  it('shows both courts under one booking and confirms cancellation of both', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(url === '/api/session' ? session : [
      { ...bookings[0], courtNumbers: [1, 2], durationHours: 3, priceSgd: 360 },
    ]))))
    render(<MyBookings initialNotice="" />)
    expect(await screen.findByText('COURTS 1, 2')).toBeInTheDocument()
    expect(screen.getByText('16:00–19:00 Singapore time')).toBeInTheDocument()
    expect(screen.getByText('SGD 360')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Cancel booking' }))
    expect(screen.getByRole('dialog')).toHaveTextContent('COURTS 1, 2')
    expect(screen.getByRole('dialog')).toHaveTextContent('16:00–19:00')
  })
})
