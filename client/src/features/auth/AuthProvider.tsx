import type { ReactNode } from 'react'
import { useEffect, useRef, useState } from 'react'
import type { AuthSession, AuthTokensResponse, UserRole } from './authTypes'
import { AuthContext } from './authContext'
import { authApi } from './authApi'
import {
  clearTokens,
  getStoredTokens,
  storeTokens,
  subscribeToSessionChanges,
} from './tokenStorage'

function createSession(tokens: AuthTokensResponse | null): AuthSession | null {
  if (!tokens) return null

  try {
    const payload = tokens.accessToken.split('.')[1]
    if (!payload) return null

    const base64 = payload.replace(/-/g, '+').replace(/_/g, '/')
    const claims = JSON.parse(atob(base64)) as { role?: unknown }
    const role = claims.role

    if (role !== 'Client' && role !== 'Employee') return null
    return { ...tokens, role: role as UserRole }
  } catch {
    return null
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState(() => createSession(getStoredTokens()))
  const [initializing, setInitializing] = useState(() => !getStoredTokens())
  const bootstrapped = useRef(false)

  useEffect(
    () =>
      subscribeToSessionChanges(() =>
        setSession(createSession(getStoredTokens())),
      ),
    [],
  )

  useEffect(() => {
    if (bootstrapped.current) return
    bootstrapped.current = true
    if (getStoredTokens()) return

    // Перезагрузка страницы: токен в памяти потерян, но httpOnly-cookie жива —
    // тихая ротация восстанавливает сессию без перелогина. Истёкшая cookie
    // оставит сессию пустой — пользователь просто увидит вход.
    authApi
      .refresh()
      .then(() => setSession(createSession(getStoredTokens())))
      .catch(() => undefined)
      .finally(() => setInitializing(false))
  }, [])

  function signIn(tokens: AuthTokensResponse) {
    storeTokens(tokens)
    setSession(createSession(tokens))
    setInitializing(false)
  }

  function signOut() {
    // Отзываем refresh-cookie на сервере и чистим память страницы.
    // Ошибка сети при выходе не должна держать пользователя в приложении.
    void authApi.logout().catch(() => undefined)
    clearTokens()
    setSession(null)
  }

  return (
    <AuthContext.Provider value={{ session, initializing, signIn, signOut }}>
      {children}
    </AuthContext.Provider>
  )
}
