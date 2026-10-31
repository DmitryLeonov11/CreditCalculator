import { createContext } from 'react'
import type { AuthSession, AuthTokensResponse } from './authTypes'

export type AuthContextValue = {
  session: AuthSession | null
  // Пока не прошла тихая ротация при загрузке страницы: не надо перебрасывать
  // на логин человека с живой сессией.
  initializing: boolean
  signIn: (tokens: AuthTokensResponse) => void
  signOut: () => void
}

export const AuthContext = createContext<AuthContextValue | null>(null)
