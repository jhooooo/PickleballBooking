export type Session = {
  isAuthenticated: boolean
  antiforgeryHeaderName: string
  antiforgeryToken: string
  today: string
  maxDate: string
  maxCourts: number
  maxHours: number
}

export async function request<T>(url: string, options?: RequestInit): Promise<T> {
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

export function post(session: Session, body?: unknown): RequestInit {
  return {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', [session.antiforgeryHeaderName]: session.antiforgeryToken },
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  }
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Something went wrong. Please try again.'
}
