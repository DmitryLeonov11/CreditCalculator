import { Tag } from 'antd'
import type { ApplicationStatus } from '../../api/applications.types'

export const statusLabels: Record<ApplicationStatus, string> = {
  Draft: 'Черновик',
  Submitted: 'Подана',
  Scoring: 'Скоринг',
  AutoApproved: 'Автоодобрена',
  UnderReview: 'На рассмотрении',
  Approved: 'Одобрена',
  Rejected: 'Отклонена',
  Withdrawn: 'Отозвана',
}

const statusColors: Record<ApplicationStatus, string> = {
  Draft: 'default',
  Submitted: 'blue',
  Scoring: 'processing',
  AutoApproved: 'green',
  UnderReview: 'gold',
  Approved: 'success',
  Rejected: 'error',
  Withdrawn: 'default',
}

export const statusOptions = Object.entries(statusLabels).map(
  ([value, label]) => ({ value, label }),
)

export function statusTag(status: ApplicationStatus) {
  return <Tag color={statusColors[status]}>{statusLabels[status]}</Tag>
}
