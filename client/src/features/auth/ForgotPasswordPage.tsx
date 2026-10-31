import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link } from 'react-router-dom'
import { z } from 'zod'
import { authApi } from './authApi'
import { getAuthErrorMessage } from './authErrors'
import AuthPageLayout from './AuthPageLayout'

const forgotPasswordSchema = z.object({
  email: z
    .string()
    .trim()
    .min(1, 'Укажите email.')
    .email('Некорректный формат email.'),
})

type ForgotPasswordFormValues = z.infer<typeof forgotPasswordSchema>

export default function ForgotPasswordPage() {
  const [sent, setSent] = useState(false)
  const [serverError, setServerError] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<ForgotPasswordFormValues>({
    resolver: zodResolver(forgotPasswordSchema),
    defaultValues: { email: '' },
  })

  async function onSubmit(values: ForgotPasswordFormValues) {
    setServerError(null)
    try {
      await authApi.forgotPassword(values.email)
      setSent(true)
    } catch (error) {
      setServerError(getAuthErrorMessage(error, 'Не удалось отправить письмо.'))
    }
  }

  if (sent) {
    // Сообщение едино для любого адреса: по ответу API нельзя проверить,
    // зарегистрирован ли этот email.
    return (
      <AuthPageLayout
        title="Проверьте почту"
        description="Если аккаунт с этим адресом существует, мы отправили письмо со ссылкой для смены пароля."
        footer={
          <>
            Вспомнили пароль? <Link to="/login">Войти</Link>
          </>
        }
      >
        <div className="auth-notice" role="status">
          Ссылка действует один час. Не пришло письмо — проверьте папку «Спам»
          или попробуйте восстановить пароль ещё раз.
        </div>
      </AuthPageLayout>
    )
  }

  return (
    <AuthPageLayout
      title="Восстановление пароля"
      description="Отправим на почту ссылку для смены пароля."
      footer={
        <>
          Вспомнили пароль? <Link to="/login">Войти</Link>
        </>
      }
    >
      <form className="auth-form" onSubmit={handleSubmit(onSubmit)} noValidate>
        <label className="auth-field" htmlFor="forgot-email">
          Email
          <input
            id="forgot-email"
            type="email"
            autoComplete="email"
            aria-invalid={Boolean(errors.email)}
            aria-describedby={errors.email ? 'forgot-email-error' : undefined}
            {...register('email')}
          />
          {errors.email && (
            <span className="field-error" id="forgot-email-error">
              {errors.email.message}
            </span>
          )}
        </label>
        {serverError && (
          <p className="auth-error" role="alert">
            {serverError}
          </p>
        )}
        <button className="auth-submit" type="submit" disabled={isSubmitting}>
          {isSubmitting ? 'Отправка…' : 'Отправить ссылку'}
        </button>
      </form>
    </AuthPageLayout>
  )
}
