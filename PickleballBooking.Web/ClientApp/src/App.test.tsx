import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import App from './App'

// jsdom does not implement the modal dialog methods.
beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true }
  HTMLDialogElement.prototype.close = function () { this.open = false }
})

const session = {
  isAuthenticated: true, antiforgeryHeaderName: 'X-CSRF-TOKEN', antiforgeryToken: 'token',
  today: '2027-01-08', maxDate: '2027-01-22', maxCourts: 2, maxHours: 3,
}
const availability = {
  date: '2027-01-08', minDate: '2027-01-08', maxDate: '2027-01-22',
  slots: [{ courtNumber: 1, startHour: 15, priceSgd: 50 }, { courtNumber: 2, startHour: 16, priceSgd: 60 }],
}

function json(data: unknown, status = 200) {
  return new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json' } })
}

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
  window.history.replaceState(null, '', '/')
})

describe('Home', () => {
  it('renders the grid and prices, with sign-in instead of selection, for signed-out visitors', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
      json(url === '/api/session' ? { ...session, isAuthenticated: false } : availability),
    )))
    render(<App />)

    expect(await screen.findByText('SGD 50')).toBeInTheDocument()
    expect(screen.getByText('SGD 60')).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: 'Sign in to book' })[0]).toHaveAttribute('href', '/Account/Login')
    expect(screen.queryByRole('button', { name: /Court \d at/ })).not.toBeInTheDocument()
    expect(within(screen.getByRole('row', { name: /15:00/ })).getAllByText('Unavailable')).toHaveLength(2)
  })

  it('shows only the half-open search range and sends the anti-forgery token', async () => {
    const fetchMock = vi.fn((url: string) => Promise.resolve(json(
      url === '/api/session' ? session : url === '/api/availability' ? availability : {
        date: '2027-01-08', startHour: 15, endHour: 17, displayRange: 'Friday 15:00–17:00',
        message: 'Found 2 matching free slot(s).', slots: availability.slots,
      },
    )))
    vi.stubGlobal('fetch', fetchMock)
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.change(screen.getByLabelText('Describe when you want to play'), { target: { value: 'friday afternoon' } })
    fireEvent.click(screen.getByRole('button', { name: 'Find matching slots' }))

    expect(await screen.findByText('Friday 15:00–17:00')).toBeInTheDocument()
    expect(screen.getByRole('rowheader', { name: '15:00' })).toBeInTheDocument()
    expect(screen.getByRole('rowheader', { name: '16:00' })).toBeInTheDocument()
    expect(screen.queryByRole('rowheader', { name: '17:00' })).not.toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledWith('/api/availability/search', expect.objectContaining({
      method: 'POST', headers: expect.objectContaining({ 'X-CSRF-TOKEN': 'token' }),
    }))
  })

  it.each([[7, 12], [12, 18], [18, 21], [19, 23], [19, 20], [null, null]])(
    'renders exactly the hours in search range %s to %s',
    async (startHour, endHour) => {
      vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(
        url === '/api/session' ? session : url === '/api/availability' ? availability : {
          date: '2027-01-08', startHour, endHour, displayRange: null,
          message: 'Found a matching slot.', slots: availability.slots,
        },
      ))))
      render(<App />)
      await screen.findByText('SGD 50')
      fireEvent.click(screen.getByRole('button', { name: 'Find matching slots' }))
      await screen.findByText('Found a matching slot.')
      const actual = screen.getAllByRole('rowheader').map(row => row.textContent)
      const first = startHour ?? 7
      const last = endHour ?? 23
      const expected = Array.from({ length: last - first }, (_, index) => `${String(first + index).padStart(2, '0')}:00`)
      expect(actual).toEqual(expected)
    },
  )

  it('shows the 429 message and allows another date search', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
      url === '/api/availability/search' ? json({ message: 'Please wait one minute, or search by date below.' }, 429)
        : json(url === '/api/session' ? session : availability),
    )))
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.click(screen.getByRole('button', { name: 'Find matching slots' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Please wait one minute')
    fireEvent.click(screen.getByRole('button', { name: 'Show availability' }))
    expect(await screen.findByText('SGD 50')).toBeInTheDocument()
  })

  it('shows the booking details and does not book when the user goes back', async () => {
    const fetchMock = vi.fn((url: string) => Promise.resolve(json(url === '/api/session' ? session : availability)))
    vi.stubGlobal('fetch', fetchMock)
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.click(screen.getByRole('button', { name: 'Court 1 at 15:00, SGD 50' }))
    fireEvent.click(screen.getAllByRole('button', { name: 'Book (SGD 50)' })[0])

    for (const detail of ['Court 1', 'Fri 8 Jan 2027, 15:00–16:00', 'Total: SGD 50']) {
      expect(screen.getByRole('dialog')).toHaveTextContent(detail)
    }
    fireEvent.click(screen.getByRole('button', { name: 'Go back' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(fetchMock).not.toHaveBeenCalledWith('/api/bookings', expect.anything())
  })

  it('books only after confirmation and opens my bookings', async () => {
    const fetchMock = vi.fn((url: string) => Promise.resolve(json(
      url === '/api/session' ? session : url === '/api/bookings'
        ? [] : availability,
    )))
    fetchMock.mockImplementation((url: string, options?: RequestInit) => Promise.resolve(json(
      url === '/api/session' ? session : url === '/api/bookings'
        ? options?.method === 'POST' ? { message: 'Your court is booked.' } : []
        : availability,
    )))
    vi.stubGlobal('fetch', fetchMock)
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.click(screen.getByRole('button', { name: 'Court 1 at 15:00, SGD 50' }))
    fireEvent.click(screen.getAllByRole('button', { name: 'Book (SGD 50)' })[1])
    fireEvent.click(screen.getByRole('button', { name: 'Confirm booking' }))

    expect(await screen.findByText('Your court is booked.')).toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledWith('/api/bookings', expect.objectContaining({
      method: 'POST',
      headers: expect.objectContaining({ 'X-CSRF-TOKEN': 'token' }),
      body: JSON.stringify({ date: '2027-01-08', courtNumber: 1, startHour: 15 }),
    }))
    expect(await screen.findByRole('heading', { name: 'My bookings' })).toBeInTheDocument()
    expect(window.location.pathname).toBe('/Bookings/Mine')
  })

  it('keeps the availability grid visible when a booking fails', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
      url === '/api/bookings' ? json({ message: 'That slot was just booked. Choose another.' }, 409)
        : json(url === '/api/session' ? session : availability),
    )))
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.click(screen.getByRole('button', { name: 'Court 1 at 15:00, SGD 50' }))
    fireEvent.click(screen.getAllByRole('button', { name: 'Book (SGD 50)' })[0])
    fireEvent.click(screen.getByRole('button', { name: 'Confirm booking' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('That slot was just booked.')
    expect(screen.getByRole('region', { name: 'Timeslots by court' })).toBeInTheDocument()
  })

  it('highlights up to two courts at one time and books them with their total price', async () => {
    const sameHour = { ...availability, slots: [
      { courtNumber: 1, startHour: 15, priceSgd: 50 },
      { courtNumber: 2, startHour: 15, priceSgd: 50 },
      { courtNumber: 3, startHour: 15, priceSgd: 50 },
    ] }
    const fetchMock = vi.fn((url: string, options?: RequestInit) => Promise.resolve(json(
      url === '/api/session' ? session : url === '/api/bookings'
        ? options?.method === 'POST' ? { message: 'Your courts are booked.' } : []
        : sameHour,
    )))
    vi.stubGlobal('fetch', fetchMock)
    render(<App />)
    const first = await screen.findByRole('button', { name: 'Court 1 at 15:00, SGD 50' })
    for (const button of screen.getAllByRole('button', { name: 'Book' })) expect(button).toBeDisabled()
    fireEvent.click(first)
    fireEvent.click(screen.getByRole('button', { name: 'Court 2 at 15:00, SGD 50' }))

    expect(first).toHaveAttribute('aria-pressed', 'true')
    expect(first).toHaveClass('grid-slot-selected')
    const bookButtons = screen.getAllByRole('button', { name: 'Book (SGD 100)' })
    expect(bookButtons).toHaveLength(2)
    fireEvent.click(bookButtons[0])

    for (const detail of ['Courts 1 and 2', 'Fri 8 Jan 2027, 15:00–16:00', 'Total: SGD 100']) {
      expect(screen.getByRole('dialog')).toHaveTextContent(detail)
    }
    fireEvent.click(screen.getByRole('button', { name: 'Confirm booking' }))
    await waitFor(() => expect(fetchMock).toHaveBeenCalledWith('/api/bookings', expect.objectContaining({
      body: JSON.stringify({ date: '2027-01-08', courtNumbers: [1, 2], startHour: 15 }),
    })))
  })

  it('selects up to two courts for up to three hours in a row and books the block', async () => {
    const slot = (courtNumber: number, startHour: number) => ({ courtNumber, startHour, priceSgd: 50 })
    const grid = { ...availability, slots: [
      slot(1, 15), slot(2, 15), slot(3, 15),
      slot(1, 16), slot(2, 16),
      slot(1, 17), slot(2, 17),
      slot(1, 18), slot(3, 19),
    ] }
    const fetchMock = vi.fn((url: string, options?: RequestInit) => Promise.resolve(json(
      url === '/api/session' ? session : url === '/api/bookings'
        ? options?.method === 'POST' ? { message: 'Your courts are booked.' } : []
        : grid,
    )))
    vi.stubGlobal('fetch', fetchMock)
    render(<App />)
    const cell = (court: number, hour: number) => screen.getByRole('button', { name: `Court ${court} at ${hour}:00, SGD 50` })
    await screen.findByRole('button', { name: 'Court 1 at 15:00, SGD 50' })
    for (const [court, hour] of [[1, 15], [2, 15], [1, 16], [2, 17]]) fireEvent.click(cell(court, hour))

    expect(screen.getAllByRole('button', { pressed: true })).toHaveLength(6)
    fireEvent.click(screen.getAllByRole('button', { name: 'Book (SGD 300)' })[0])

    for (const detail of ['Courts 1 and 2', 'Fri 8 Jan 2027, 15:00–18:00', 'Total: SGD 300']) {
      expect(screen.getByRole('dialog')).toHaveTextContent(detail)
    }
    fireEvent.click(screen.getByRole('button', { name: 'Confirm booking' }))
    await waitFor(() => expect(fetchMock).toHaveBeenCalledWith('/api/bookings', expect.objectContaining({
      body: JSON.stringify({ date: '2027-01-08', courtNumbers: [1, 2], startHour: 15, durationHours: 3 }),
    })))
  })

  it('warns before replacing the selection with a slot that cannot be added to it', async () => {
    const slot = (courtNumber: number, startHour: number) => ({ courtNumber, startHour, priceSgd: 50 })
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(
      url === '/api/session' ? session : { ...availability, slots: [
        slot(1, 15), slot(2, 15), slot(3, 15), slot(1, 16), slot(2, 16), slot(1, 17), slot(2, 17), slot(1, 18),
      ] },
    ))))
    render(<App />)
    const cell = (court: number, hour: number) => screen.getByRole('button', { name: `Court ${court} at ${hour}:00, SGD 50` })
    await screen.findByRole('button', { name: 'Court 1 at 15:00, SGD 50' })
    for (const [court, hour] of [[1, 15], [2, 15], [1, 16], [1, 17]]) fireEvent.click(cell(court, hour))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()

    fireEvent.click(cell(1, 18))
    expect(screen.getByRole('dialog')).toHaveTextContent('your current selection will be cleared')
    fireEvent.click(screen.getByRole('button', { name: 'Keep my selection' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(screen.getAllByRole('button', { pressed: true })).toHaveLength(6)
    expect(cell(1, 18)).toHaveAttribute('aria-pressed', 'false')

    fireEvent.click(cell(3, 15))
    fireEvent.click(screen.getByRole('button', { name: 'Clear and continue' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(screen.getAllByRole('button', { pressed: true })).toEqual([cell(3, 15)])
  })

  it('does not extend the block over a taken hour and can clear the selection', async () => {
    const slot = (courtNumber: number, startHour: number) => ({ courtNumber, startHour, priceSgd: 50 })
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(
      url === '/api/session' ? session : { ...availability, slots: [slot(1, 15), slot(2, 15), slot(1, 16)] },
    ))))
    render(<App />)
    fireEvent.click(await screen.findByRole('button', { name: 'Court 1 at 15:00, SGD 50' }))
    fireEvent.click(screen.getByRole('button', { name: 'Court 2 at 15:00, SGD 50' }))

    fireEvent.click(screen.getByRole('button', { name: 'Court 1 at 16:00, SGD 50' }))
    fireEvent.click(screen.getByRole('button', { name: 'Keep my selection' }))
    expect(screen.getByRole('button', { name: 'Court 1 at 16:00, SGD 50' })).toHaveAttribute('aria-pressed', 'false')
    fireEvent.click(screen.getByRole('button', { name: 'Clear selection' }))
    expect(screen.queryByRole('button', { pressed: true })).not.toBeInTheDocument()
  })

  it('follows the limits sent by the server', async () => {
    const slot = (courtNumber: number, startHour: number) => ({ courtNumber, startHour, priceSgd: 50 })
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(json(
      url === '/api/session' ? { ...session, maxCourts: 3, maxHours: 1 }
        : { ...availability, slots: [slot(1, 15), slot(2, 15), slot(3, 15), slot(1, 16)] },
    ))))
    render(<App />)
    await screen.findByRole('button', { name: 'Court 1 at 15:00, SGD 50' })
    for (const court of [1, 2, 3]) fireEvent.click(screen.getByRole('button', { name: `Court ${court} at 15:00, SGD 50` }))

    fireEvent.click(screen.getAllByRole('button', { name: 'Book (SGD 150)' })[0])
    expect(screen.getByRole('dialog')).toHaveTextContent('Courts 1, 2 and 3')
    fireEvent.click(screen.getByRole('button', { name: 'Go back' }))
    fireEvent.click(screen.getByRole('button', { name: 'Court 1 at 16:00, SGD 50' }))
    expect(screen.getByRole('dialog')).toHaveTextContent('up to 3 courts for up to 1 hour in a row')
  })

  it('clears the selection and refreshes availability when a court is taken', async () => {
    const first = { courtNumber: 1, startHour: 15, priceSgd: 50 }
    const second = { courtNumber: 2, startHour: 15, priceSgd: 50 }
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
      url === '/api/session' ? json(session)
        : url === '/api/bookings' ? json({ message: 'A court was taken. Select again.' }, 409)
          : json({ ...availability, slots: url.includes('?date=') ? [first] : [first, second] }),
    )))
    render(<App />)
    fireEvent.click(await screen.findByRole('button', { name: 'Court 1 at 15:00, SGD 50' }))
    fireEvent.click(screen.getByRole('button', { name: 'Court 2 at 15:00, SGD 50' }))
    fireEvent.click(screen.getAllByRole('button', { name: 'Book (SGD 100)' })[0])
    fireEvent.click(screen.getByRole('button', { name: 'Confirm booking' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Select again')
    expect(screen.queryByRole('button', { name: 'Court 2 at 15:00, SGD 50' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Court 1 at 15:00, SGD 50' })).toHaveAttribute('aria-pressed', 'false')
  })
})
