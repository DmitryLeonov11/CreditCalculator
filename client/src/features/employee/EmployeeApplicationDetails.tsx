import { Alert, Button, Descriptions, Empty, Spin, Typography } from 'antd'
import { CheckCircle, XCircle } from '@phosphor-icons/react'
import { useQuery } from '@tanstack/react-query'
import { applicationsApi } from '../../api/applicationsApi'
import { getApiErrorMessage } from '../../lib/apiErrorMessage'
import { formatCurrency, formatDate, formatPercent } from '../../lib/formatters'
import { statusTag } from './statusMeta'

export type Decision = 'approve' | 'reject'

type EmployeeApplicationDetailsProps = {
  applicationId: string
  onDecision: (decision: Decision) => void
}

export default function EmployeeApplicationDetails({
  applicationId,
  onDecision,
}: EmployeeApplicationDetailsProps) {
  const detailsQuery = useQuery({
    queryKey: ['employee-application', applicationId],
    queryFn: ({ signal }) =>
      applicationsApi.getEmployeeById(applicationId, signal),
  })

  if (detailsQuery.isPending) {
    return (
      <div className="employee-detail-loading">
        <Spin size="large" />
        <Typography.Text type="secondary">Загружаем заявку</Typography.Text>
      </div>
    )
  }

  if (detailsQuery.isError || !detailsQuery.data) {
    return (
      <Alert
        type="error"
        showIcon
        message="Не удалось загрузить заявку"
        description={getApiErrorMessage(
          detailsQuery.error,
          'Попробуйте обновить данные.',
        )}
        action={
          <Button size="small" onClick={() => void detailsQuery.refetch()}>
            Повторить
          </Button>
        }
      />
    )
  }

  const { application, proposedSchedule, scoringResults } = detailsQuery.data
  const canApprove =
    application.status === 'UnderReview' ||
    application.status === 'AutoApproved'

  return (
    <div className="employee-detail-content">
      <div className="employee-detail-title">
        <div>
          <Typography.Text className="employee-detail-kicker">
            ЗАЯВКА
          </Typography.Text>
          <Typography.Title level={3}>
            {application.productName}
          </Typography.Title>
        </div>
        {statusTag(application.status)}
      </div>

      <Descriptions bordered size="small" column={{ xs: 1, sm: 2 }}>
        <Descriptions.Item label="Сумма">
          {formatCurrency(application.amount)}
        </Descriptions.Item>
        <Descriptions.Item label="Срок">
          {application.termMonths} мес.
        </Descriptions.Item>
        <Descriptions.Item label="Ставка">
          {formatPercent(application.interestRate)}
        </Descriptions.Item>
        <Descriptions.Item label="Балл скоринга">
          {application.score ?? 'Нет оценки'}
        </Descriptions.Item>
        <Descriptions.Item label="Доход на дату заявки">
          {application.incomeAtApply === null
            ? 'Не указан'
            : formatCurrency(application.incomeAtApply)}
        </Descriptions.Item>
        <Descriptions.Item label="Текущие платежи">
          {application.existingPaymentsAtApply === null
            ? 'Не указаны'
            : formatCurrency(application.existingPaymentsAtApply)}
        </Descriptions.Item>
        <Descriptions.Item label="Возраст на дату заявки">
          {application.ageAtApply === null
            ? 'Не указан'
            : `${application.ageAtApply} лет`}
        </Descriptions.Item>
        <Descriptions.Item label="Подана">
          {formatDate(application.createdAt)}
        </Descriptions.Item>
      </Descriptions>

      <section className="employee-detail-section">
        <div className="employee-section-heading">
          <div>
            <Typography.Text className="employee-detail-kicker">
              ОБЪЯСНИМОЕ РЕШЕНИЕ
            </Typography.Text>
            <Typography.Title level={4}>Результаты скоринга</Typography.Title>
          </div>
          {application.score !== null && (
            <span className="employee-score">
              {application.score}
              <small> / 100</small>
            </span>
          )}
        </div>
        {scoringResults.length === 0 ? (
          <Empty
            image={Empty.PRESENTED_IMAGE_SIMPLE}
            description="Результаты ещё не сформированы"
          />
        ) : (
          <div className="employee-scoring-list">
            {scoringResults.map((result) => (
              <article className="employee-scoring-item" key={result.ruleCode}>
                {result.passed ? (
                  <CheckCircle size={20} weight="regular" aria-hidden="true" />
                ) : (
                  <XCircle size={20} weight="regular" aria-hidden="true" />
                )}
                <div>
                  <strong>{result.ruleName}</strong>
                  <p>{result.details}</p>
                </div>
                <span
                  className={
                    result.points < 0 ? 'employee-points-negative' : ''
                  }
                >
                  {result.points > 0 ? '+' : ''}
                  {result.points}
                </span>
              </article>
            ))}
          </div>
        )}
      </section>

      <section className="employee-detail-section">
        <div className="employee-section-heading">
          <div>
            <Typography.Text className="employee-detail-kicker">
              ПРЕДЛОЖЕНИЕ
            </Typography.Text>
            <Typography.Title level={4}>
              Предварительный график
            </Typography.Title>
          </div>
        </div>
        <div className="employee-schedule-summary">
          <div>
            <span>Первый платёж</span>
            <strong>{formatDate(proposedSchedule.firstPaymentDate)}</strong>
          </div>
          <div>
            <span>Всего выплат</span>
            <strong>
              {formatCurrency(proposedSchedule.schedule.totalPaid)}
            </strong>
          </div>
          <div>
            <span>Переплата</span>
            <strong>
              {formatCurrency(proposedSchedule.schedule.overpayment)}
            </strong>
          </div>
        </div>
        <div className="employee-schedule-table-wrap">
          <table className="employee-schedule-table">
            <thead>
              <tr>
                <th>№</th>
                <th>Дата</th>
                <th>Платёж</th>
                <th>Проценты</th>
                <th>Остаток</th>
              </tr>
            </thead>
            <tbody>
              {proposedSchedule.schedule.payments.map((payment) => (
                <tr key={payment.number}>
                  <td>{payment.number}</td>
                  <td>{formatDate(payment.date)}</td>
                  <td>{formatCurrency(payment.payment)}</td>
                  <td>{formatCurrency(payment.interestPart)}</td>
                  <td>{formatCurrency(payment.remainingBalance)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      {application.statusHistory.length > 0 && (
        <section className="employee-detail-section">
          <div className="employee-section-heading">
            <div>
              <Typography.Text className="employee-detail-kicker">
                ИЗМЕНЕНИЯ
              </Typography.Text>
              <Typography.Title level={4}>История статусов</Typography.Title>
            </div>
          </div>
          <div className="employee-history-list">
            {application.statusHistory.map((entry, index) => (
              <div
                className="employee-history-item"
                key={`${entry.changedAt}-${index}`}
              >
                <span>{statusTag(entry.toStatus)}</span>
                <time>{formatDate(entry.changedAt)}</time>
                {entry.comment && <p>{entry.comment}</p>}
              </div>
            ))}
          </div>
        </section>
      )}

      {canApprove && (
        <div className="employee-decision-actions">
          {application.status === 'UnderReview' && (
            <Button
              danger
              icon={<XCircle size={18} />}
              onClick={() => onDecision('reject')}
            >
              Отклонить
            </Button>
          )}
          <Button
            type="primary"
            icon={<CheckCircle size={18} />}
            onClick={() => onDecision('approve')}
          >
            Одобрить
          </Button>
        </div>
      )}
    </div>
  )
}
