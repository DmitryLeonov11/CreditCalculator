import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link, useSearchParams } from 'react-router-dom'
import { z } from 'zod'
import { authApi } from './authApi'
import { getAuthErrorMessage } from './authErrors'
import AuthPageLayout from './AuthPageLayout'

const resetPasswordSchema = z
  .object({
    password: z
      .string()
      .min(8, 'Пароль должен содержать не менее 8 символов.')
      .max(128, 'Пароль не должен быть длиннее 128 символов.')
      .regex(
        /^(?=.*\p{L})(?=.*\d).+$/u,
        'Пароль должен содержать хотя бы одну букву и одну цифру.',
      ),
    confirmPassword: z.string(),
  })
  .refine((values) => values.password === values.confirmPassword, {
    path: ['confirmPassword'],
    message: 'Пароли не совпадают.',
  })

type ResetPasswordFormValues = z.infer<typeof resetPasswordSchema>

export default function ResetPasswordPage() {
  const [searchParams] = useSearchParams()
  const token = searchParams.get('token')
  const [reset, setReset] = useState(false)
  const [serverError, setServerError] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<ResetPasswordFormValues>({
    resolver: zodResolver(resetPasswordSchema),
    defaultValues: { password: '', confirmPassword: '' },
  })

  async function onSubmit(values: ResetPasswordFormValues) {
    setServerError(null)
    try {
      await authApi.resetPassword(token ?? '', values.password)
      setReset(true)
    } catch (error) {
      setServerError(getAuthErrorMessage(error, 'Не удалось сменить пароль.'))
    }
  }

  if (!token) {
    return (
      <AuthPageLayout
        title="Ссылка недействительна"
        description="В ссылке нет токена восстановления пароля."
        footer={
          <>
            Нужен новый? <Link to="/forgot-password">Восстановить пароль</Link>
          </>
        }
      >
        <div className="auth-notice">
          Откройте письмо со ссылкой заново или запросите восстановление пароля
          ещё раз.
        </div>
      </AuthPageLayout>
    )
  }

  if (reset) {
    return (
      <AuthPageLayout
        title="Пароль изменён"
        description="Все прежние сессии завершены — войдите с новым паролем."
        footer={
          <>
            Забыли его снова?{' '}
            <Link to="/forgot-password">Восстановить пароль</Link>
          </>
        }
      >
        <div className="auth-notice" role="status">
          <Link to="/login">Перейти на страницу входа</Link>
        </div>
      </AuthPageLayout>
    )
  }

  return (
    <AuthPageLayout
      title="Новый пароль"
      description="Придумайте пароль для входа в личный кабинет."
      footer={
        <>
          Ссылка не открывается?{' '}
          <Link to="/forgot-password">Запросить новую</Link>
        </>
      }
    >
      <form className="auth-form" onSubmit={handleSubmit(onSubmit)} noValidate>
        <label className="auth-field" htmlFor="reset-password">
          Новый пароль
          <input
            id="reset-password"
            type="password"
            autoComplete="new-password"
            aria-invalid={Boolean(errors.password)}
            aria-describedby={
              errors.password ? 'reset-password-error' : undefined
            }
            {...register('password')}
          />
          {errors.password && (
            <span className="field-error" id="reset-password-error">
              {errors.password.message}
            </span>
          )}
        </label>
        <label className="auth-field" htmlFor="reset-confirm-password">
          Повторите пароль
          <input
            id="reset-confirm-password"
            type="password"
            autoComplete="new-password"
            aria-invalid={Boolean(errors.confirmPassword)}
            aria-describedby={
              errors.confirmPassword
                ? 'reset-confirm-password-error'
                : undefined
            }
            {...register('confirmPassword')}
          />
          {errors.confirmPassword && (
            <span className="field-error" id="reset-confirm-password-error">
              {errors.confirmPassword.message}
            </span>
          )}
        </label>
        {serverError && (
          <p className="auth-error" role="alert">
            {serverError}
          </p>
        )}
        <button className="auth-submit" type="submit" disabled={isSubmitting}>
          {isSubmitting ? 'Сохраняем…' : 'Сохранить пароль'}
        </button>
      </form>
    </AuthPageLayout>
  )
}
