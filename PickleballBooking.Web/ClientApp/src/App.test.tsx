import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import App from './App'

const session = {
  isAuthenticated: true, antiforgeryHeaderName: 'X-CSRF-TOKEN', antiforgeryToken: 'token',
  today: '2027-01-08', maxDate: '2027-01-22',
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
  it('renders the grid, prices and sign-in links for signed-out visitors', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string) => Promise.resolve(
      json(url === '/api/session' ? { ...session, isAuthenticated: false } : availability),
    )))
    render(<App />)

    expect(await screen.findByText('SGD 50')).toBeInTheDocument()
    expect(screen.getByText('SGD 60')).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: 'Sign in' })[0]).toHaveAttribute('href', '/Account/Login')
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

  it('keeps the existing native booking confirmation and does not book when declined', async () => {
    const fetchMock = vi.fn((url: string) => Promise.resolve(json(url === '/api/session' ? session : availability)))
    vi.stubGlobal('fetch', fetchMock)
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.click(screen.getAllByRole('button', { name: 'Book' })[0])

    expect(confirm).toHaveBeenCalledWith('Confirm booking: Court 1, Fri 8 Jan 2027, 15:00–16:00.')
    await waitFor(() => expect(fetchMock).not.toHaveBeenCalledWith('/api/bookings', expect.anything()))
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
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.click(screen.getAllByRole('button', { name: 'Book' })[0])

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
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<App />)
    await screen.findByText('SGD 50')
    fireEvent.click(screen.getAllByRole('button', { name: 'Book' })[0])

    expect(await screen.findByRole('alert')).toHaveTextContent('That slot was just booked.')
    expect(screen.getByRole('region', { name: 'Timeslots by court' })).toBeInTheDocument()
  })
})
