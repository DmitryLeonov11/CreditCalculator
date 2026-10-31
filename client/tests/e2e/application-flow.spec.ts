import { test, expect } from '@playwright/test'
import { Client } from 'pg'

test.use({ storageState: { cookies: [], origins: [] } })

const databaseUrl = process.env.E2E_DATABASE_URL

// Подтверждение email напрямую в БД: письмо в e2e некому получать, а
// единственный честный способ довести регистрацию до конца — пометить
// запись подтверждённой, как это делает GET /auth/confirm-email.
async function confirmEmail(email: string) {
  const client = new Client({ connectionString: databaseUrl })
  await client.connect()
  try {
    const result = await client.query(
      'UPDATE "Users" SET "EmailConfirmed" = true WHERE "Email" = $1',
      [email],
    )
    expect(result.rowCount).toBe(1)
  } finally {
    await client.end()
  }
}

test.describe('End-to-end: регистрация → анкета → заявка → решение', () => {
  // E2E гоняется против живого стенда (API + PostgreSQL). Без адреса БД
  // регистрацию не довести до конца — честнее скипнуться, чем падать.
  test.skip(
    !databaseUrl,
    'нужен E2E_DATABASE_URL: e2e требует живого стенда с БД',
  )

  const uniqueEmail = `e2e.${Date.now()}.${Math.floor(Math.random() * 1_000_000)}@example.by`
  const password = 'TestPass123'

  test('полный сценарий: регистрация, вход, анкета, заявка, скоринг', async ({
    page,
    request,
  }) => {
    // 1. Регистрация через API и подтверждение записи в БД.
    const registerResponse = await request.post('/api/v1/auth/register', {
      data: {
        email: uniqueEmail,
        password,
        personalDataConsent: true,
      },
    })
    expect(registerResponse.ok()).toBeTruthy()
    await confirmEmail(uniqueEmail)

    // 2. Вход через UI: access-токен остаётся в памяти страницы,
    //    refresh — в httpOnly-cookie.
    await page.goto('/login')
    await page.fill('#login-email', uniqueEmail)
    await page.fill('#login-password', password)
    await page.click('button[type="submit"]')
    await expect(page).toHaveURL('/')

    // 3. Анкета: для нового профиля форма открыта сразу.
    await page.getByRole('link', { name: 'Анкета' }).click()
    await expect(page.locator('#profile-name')).toBeVisible()
    await page.fill('#profile-name', 'Иванов Иван Иванович')
    await page.fill('#profile-birth-date', '1990-05-15')
    await page.selectOption('#profile-gender', 'Male')
    await page.fill('#profile-income', '3000')
    await page.fill('#profile-employment', '36')
    await page.fill('#profile-payments', '0')
    await page.fill('#profile-dependents', '0')
    await page.click('button:has-text("Сохранить анкету")')
    // Сохранённая анкета выходит из режима редактирования: проверяем вид с данными.
    await expect(
      page.getByRole('button', { name: 'Редактировать' }),
    ).toBeVisible()
    await expect(page.getByText('Иванов Иван Иванович')).toBeVisible()

    // 4. Заявка: первый сид-продукт — потребительский, без первоначального взноса.
    await page.getByRole('link', { name: 'Новая заявка' }).click()
    await expect(page.locator('#application-amount')).toBeVisible()
    await page.fill('#application-amount', '45000')
    await page.fill('#application-term', '60')
    await page.click('button.application-submit')
    await expect(page).toHaveURL('/applications')

    // 5. Решение по заявке видно в списке: статус выставлен синхронным скорингом.
    const decision = page
      .getByText('Автоодобрена')
      .or(page.getByText('На рассмотрении'))
      .or(page.getByText('Отклонена'))
    await expect(decision.first()).toBeVisible()
  })
})
