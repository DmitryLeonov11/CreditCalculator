import axios from 'axios'
import type { AxiosError, InternalAxiosRequestConfig } from 'axios'
import {
  clearTokens,
  getStoredTokens,
  storeTokens,
} from '../features/auth/tokenStorage'
import type { AuthTokensResponse } from '../features/auth/authTypes'

type RetriableRequestConfig = InternalAxiosRequestConfig & {
  _retry?: boolean
}

export const httpClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL ?? '/api/v1',
  headers: {
    'Content-Type': 'application/json',
  },
})

const refreshClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL ?? '/api/v1',
})

// Refresh-токен приходит и уходит httpOnly-cookie: для прямого (не через
// прокси) адреса API нужен кросс-доменный запрос с учётными данными.
refreshClient.defaults.withCredentials = true

let refreshInProgress: Promise<string> | null = null

// Тихая ротация по httpOnly-cookie. Один запрос на все параллельные 401:
// cookie ротируется за первый же вызов, дубль получил бы 401 и убил бы
// только что восстановленную сессию.
export function refreshAccessToken(): Promise<string> {
  refreshInProgress ??= refreshClient
    .post<AuthTokensResponse>('/auth/refresh')
    .then(({ data: tokens }) => {
      storeTokens(tokens)
      return tokens.accessToken
    })
    .finally(() => {
      refreshInProgress = null
    })

  return refreshInProgress
}

httpClient.interceptors.request.use((config) => {
  const accessToken = getStoredTokens()?.accessToken
  if (accessToken) config.headers.set('Authorization', `Bearer ${accessToken}`)
  return config
})

httpClient.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const request = error.config as RetriableRequestConfig | undefined
    const isAuthRequest = request?.url?.includes('/auth/')

    if (
      error.response?.status !== 401 ||
      !request ||
      request._retry ||
      isAuthRequest
    ) {
      return Promise.reject(error)
    }

    request._retry = true

    try {
      const accessToken = await refreshAccessToken()
      request.headers.set('Authorization', `Bearer ${accessToken}`)
      return httpClient(request)
    } catch (refreshError) {
      // Cookie недействительна: сессия истекла, чистим память — AuthProvider
      // увидит событие и переведёт приложение в разлогиненное состояние.
      clearTokens()
      return Promise.reject(refreshError)
    }
  },
)
