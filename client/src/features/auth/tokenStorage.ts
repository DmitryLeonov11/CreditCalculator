import type { AuthTokensResponse } from './authTypes'

// Access-токен живёт только в памяти страницы: никакие хранилища браузера
// (sessionStorage/localStorage) его не касаются — XSS не может прочитать его
// оттуда при перезагрузке. Refresh-токен вообще недоступен коду страницы —
// он в httpOnly-cookie, и при загрузке страницы сессия восстанавливается
// тихой ротацией (см. AuthProvider).
let accessToken: AuthTokensResponse | null = null

const sessionChangedEvent = 'credit-calculator:session-changed'

export function getStoredTokens(): AuthTokensResponse | null {
  return accessToken
}

export function storeTokens(tokens: AuthTokensResponse) {
  accessToken = tokens
  window.dispatchEvent(new Event(sessionChangedEvent))
}

export function clearTokens() {
  if (accessToken === null) return
  accessToken = null
  window.dispatchEvent(new Event(sessionChangedEvent))
}

export function subscribeToSessionChanges(callback: () => void) {
  window.addEventListener(sessionChangedEvent, callback)
  return () => window.removeEventListener(sessionChangedEvent, callback)
}
