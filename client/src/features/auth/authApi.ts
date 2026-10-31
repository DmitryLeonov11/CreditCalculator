import { httpClient, refreshAccessToken } from '../../api/httpClient'
import type {
  AuthTokensResponse,
  LoginRequest,
  RegisterRequest,
} from './authTypes'

export const authApi = {
  async register(request: RegisterRequest): Promise<void> {
    await httpClient.post('/auth/register', request)
  },

  async login(request: LoginRequest): Promise<AuthTokensResponse> {
    const response = await httpClient.post<AuthTokensResponse>(
      '/auth/login',
      request,
    )
    return response.data
  },

  async forgotPassword(email: string): Promise<void> {
    await httpClient.post('/auth/forgot-password', { email })
  },

  async resetPassword(token: string, newPassword: string): Promise<void> {
    await httpClient.post('/auth/reset-password', { token, newPassword })
  },

  // Тихая ротация по httpOnly-cookie: тело не нужно, cookie уходит автоматически.
  // Новая пара уже записана в память (refreshAccessToken), вызывающему остаётся
  // перечитать сессию. 401 при истёкшей cookie прокатывается наверх.
  async refresh(): Promise<void> {
    await refreshAccessToken()
  },

  async logout(): Promise<void> {
    await httpClient.post('/auth/logout')
  },
}
